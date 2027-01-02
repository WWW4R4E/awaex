using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using awaex.Notification;
using awaex.Settings;
using awaex.Plugins;
using awaex.Settings.Catalogs;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Awaex;
using awaex.Shell.Interaction;
using awaex.Shell.Services;

namespace Awaex.Protocol;

public sealed class RexSessionClient : IRexSessionClient, IRexServerControl, IRexStreamRefresh
{
  private readonly RexControlClient _control;
  private readonly SemaphoreSlim _connectGate = new(1, 1);
  private readonly CancellationTokenSource _lifetime = new();
  private readonly Dictionary<string, BlockStream> _streams = new(StringComparer.Ordinal);
  private readonly object _streamsGate = new();
  private string? _endpoint;
  private string? _sessionId;
  private string? _blockId;
  private string? _activeWindowId;
  private string? _title;
  // revision 只在单个会话内递增，各会话互不可比；按 session_id 分别记录，避免切到 revision 较小的会话时被当成旧视图丢弃。
  private readonly Dictionary<string, long> _viewRevisions = new(StringComparer.Ordinal);
  private readonly object _viewRevisionGate = new();
  private RexConnectionState _controlState = RexConnectionState.Disconnected;
  private RexConnectionState _dataState = RexConnectionState.Disconnected;
  private int _refreshInFlight;
  private int _disposed;

  // 用户主动切 tab 的待确认状态：在服务端确认前不让心跳或旧事件覆盖选中窗口。
  private sealed class FocusOperation
  {
    public string SessionId { get; init; } = string.Empty;
    public string WindowId { get; init; } = string.Empty;
    public TaskCompletionSource<bool> Confirmed { get; } =
      new(TaskCreationOptions.RunContinuationsAsynchronously);
  }

  private readonly object _focusGate = new();
  private FocusOperation? _pendingFocus;

  private long RevisionFor(string? sid)
  {
    if (sid is null) return long.MinValue;
    lock (_viewRevisionGate) return _viewRevisions.TryGetValue(sid, out var rev) ? rev : long.MinValue;
  }

  private void RememberRevision(string? sid, long revision)
  {
    if (sid is null) return;
    lock (_viewRevisionGate)
    {
      if (!_viewRevisions.TryGetValue(sid, out var current) || revision > current)
        _viewRevisions[sid] = revision;
    }
  }

  public event Action<RexConnectionState, string>? StateChanged;
  public event Action<string>? SessionTitleChanged;
  public event Action<RexSessionInfo>? SessionViewChanged;
  public event Action<RexTerminalGridSize>? GridSizeChanged;
  public event Action<RexTerminalColors>? ColorsChanged;
  public event Action<byte[]>? SnapshotReceived;
  public event Action<byte[]>? VtDataReceived;
  public event Action<int>? ChildExited;
  public event Action<IReadOnlyList<RexSessionEntryInfo>>? SessionListChanged;
  public event Action<IReadOnlyList<RexHostInfo>>? HostListChanged;
  public event Action<RexActivityState>? ActivityChanged;
  public event Action<string, byte[]>? BlockSnapshotReceived;
  public event Action<string, byte[]>? BlockVtDataReceived;
  public event Action<string, RexTerminalGridSize>? BlockGridSizeChanged;
  public event Action<string, RexTerminalColors>? BlockColorsChanged;
  public event Action<string, int>? BlockChildExited;

  public RexSessionClient() : this(awaex.AppVersion.Current)
  {
  }

  public RexSessionClient(string clientVersion)
  {
    _control = new RexControlClient("awaex", clientVersion);

    _control.StateChanged += OnControlStateChanged;
    _control.EventReceived += OnControlEvent;
    _control.Reconnected += OnControlReconnected;

    // Low-frequency unified heartbeat; field-level changes also arrive as block_event.
    _ = PeriodicRefreshAsync(_lifetime.Token);
  }

  private async Task PeriodicRefreshAsync(CancellationToken ct)
  {
    while (!ct.IsCancellationRequested && Volatile.Read(ref _disposed) == 0)
    {
      try { await Task.Delay(2000, ct).ConfigureAwait(false); }
      catch { return; }
      if (Volatile.Read(ref _sessionId) is null || HasPendingFocus()) continue;
      // 心跳只刷新标题/进程/状态等详情，不重读布局与活动焦点。
      try { await RefreshSessionViewAsync(Volatile.Read(ref _sessionId)!, ct).ConfigureAwait(false); } catch { }
    }
  }

  private RexTerminalGridSize? _gridSize;
  private RexTerminalColors? _colors;

  public string? SessionId => Volatile.Read(ref _sessionId);

  public string? BlockId => Volatile.Read(ref _blockId);

  public string? ActiveBlockId => BlockId;

  public RexConnectionState State => AggregateState();

  public async Task ConnectAsync(string endpoint, CancellationToken ct = default)
  {
    ThrowIfDisposed();
    await _connectGate.WaitAsync(ct).ConfigureAwait(false);
    try
    {
      _endpoint = endpoint;
      _controlState = RexConnectionState.Connecting;
      _dataState = RexConnectionState.Connecting;
      ReportState("connecting");

      await _control.ConnectAsync(endpoint, ct).ConfigureAwait(false);
      await BootstrapAndStartDataAsync(ct).ConfigureAwait(false);
    }
    catch (Exception ex)
    {
      _controlState = RexConnectionState.Error;
      ReportState(ConnectionErrors.Describe(endpoint, ex));
      throw;
    }
    finally
    {
      _connectGate.Release();
    }
  }

  // 连接对象是 /api/control 服务本身；无会话/终端块属于正常空状态，不算连接失败。
  // /api/data 流仅在存在终端块时按需启动。
  private async Task BootstrapAndStartDataAsync(CancellationToken ct)
  {
    var boot = await _control.BootstrapAsync(ct).ConfigureAwait(false);
    ApplyBootstrap(boot);

    // The service may hold sessions even when bootstrap does not attach a session/block
    // (e.g. a fresh client). Always subscribe to service-wide events and load session.list
    // so the sidebar reflects the server's real sessions instead of an empty "已连接" state.
    _ = SubscribeActivityAsync(ct);

    string? sid = Volatile.Read(ref _sessionId);
    if (sid is null) { ReportState("已连接到服务器，等待会话"); return; }

    var window = RexBootstrapResult.SelectActiveWindow(boot.View);
    var blockIds = CollectSessionBlockIds(boot.View);
    if (blockIds.Count == 0) { ReportState("已连接到服务器，暂无终端块"); return; }

    string? bid = Volatile.Read(ref _blockId);
    if (string.IsNullOrEmpty(bid)) Volatile.Write(ref _blockId, boot.BlockId ?? blockIds[0]);

    try
    {
      await SyncStreamsAsync(sid, window, boot.View, blockIds, boot, ct).ConfigureAwait(false);
    }
    catch (Exception ex)
    {
      // A block-level stream failure is local; the service connection stays up.
      ReportState(awaex.I18n.LanguageService.Format("error.terminal.stream", ex.Message));
      return;
    }
    ReportState("");
  }

  private void ApplyBootstrap(RexBootstrapResult boot, bool updateSession = true)
  {
    if (updateSession) Volatile.Write(ref _sessionId, boot.SessionId);
    Volatile.Write(ref _blockId, boot.BlockId);
    Volatile.Write(ref _activeWindowId, boot.ActiveWindowId);
    RememberRevision(boot.SessionId, boot.View?.Revision ?? long.MinValue);
    ServerCatalog.PublishStatus(boot.Payload.ServerStatus);
    _ = RefreshServerDetailsAsync();
    UpdateTitle(boot.Title);
    if (boot.View is null) EmitEmptyView(boot.Title);
    else EmitView(boot.View);
  }

  private async Task RefreshServerDetailsAsync()
  {
    try { await ServerStatusAsync(_lifetime.Token).ConfigureAwait(false); } catch { }
    try { await ServerVersionAsync(_lifetime.Token).ConfigureAwait(false); } catch { }
  }

  private void EmitEmptyView(string? label)
  {
    var sid = Volatile.Read(ref _sessionId);
    EmitViewIfChanged(new RexSessionInfo(label, null, Array.Empty<RexWindowInfo>(),
      _sessions, sid));
  }

  // 心跳会反复重读同一个 session.view：内容相同就跳过广播，避免父组件状态抖动导致列表闪烁与浮窗选择丢失。
  private void EmitViewIfChanged(RexSessionInfo info)
  {
    lock (_viewGate)
    {
      if (SessionViewComparison.Same(_lastEmittedView, info)) return;
      _lastEmittedView = info;
    }
    try { SessionViewChanged?.Invoke(info); } catch { }
  }

  private readonly object _viewGate = new();
  private RexSessionInfo? _lastEmittedView;

  // 先发布真实会话树，再按各窗口聚焦块补充 title / cwd / 前台进程 / OSC 7501 状态。
  // 发布前先套用上一次的详情缓存，避免“原始视图（无标题）→ 补全视图”两次广播之间界面闪一次。
  private void EmitView(RexSessionView? view)
  {
    if (view is null) return;
    var windows = BuildWindows(view);
    ApplyCachedDetails(windows);
    var sid = Volatile.Read(ref _sessionId);
    var sessions = UpdateSessionEntry(sid, view.Label, view.ActiveWindowId, windows);
    EmitViewIfChanged(new RexSessionInfo(view.Label, view.ActiveWindowId, windows, sessions, sid));
    if (sid is not null)
      _ = EnrichViewAsync(sid, view.Label, view.ActiveWindowId, windows, _lifetime.Token);
  }

  private void ApplyCachedDetails(System.Collections.Generic.List<RexWindowInfo> windows)
  {
    for (int i = 0; i < windows.Count; i++)
    {
      var w = windows[i];
      if (!string.IsNullOrEmpty(w.FocusedBlockId) && _details.TryGetValue(w.FocusedBlockId!, out var d))
        windows[i] = Apply(w, d);
    }
  }

  private readonly object _sessionsGate = new();

  private IReadOnlyList<RexSessionEntryInfo> UpdateSessionEntry(string? sessionId, string? label,
    string? activeWindowId, IReadOnlyList<RexWindowInfo> windows)
  {
    if (string.IsNullOrEmpty(sessionId)) return _sessions;
    lock (_sessionsGate)
    {
      var list = new List<RexSessionEntryInfo>(_sessions.Count);
      bool updated = false;
      foreach (var s in _sessions)
      {
        if (string.Equals(s.Id, sessionId, StringComparison.Ordinal))
        {
          list.Add(s with
          {
            Label = string.IsNullOrEmpty(label) ? s.Label : label!,
            Windows = windows,
            ActiveWindowId = activeWindowId,
          });
          updated = true;
        }
        else list.Add(s);
      }
      if (!updated) return _sessions;
      _sessions = list;
      return _sessions;
    }
  }

  private static System.Collections.Generic.List<RexWindowInfo> BuildWindows(RexSessionView view)
  {
    var windows = new System.Collections.Generic.List<RexWindowInfo>();
    if (view.Windows is null) return windows;
    foreach (var w in view.Windows)
    {
      string? creatorName = null;
      string? flavor = null;
      string? hostId = null;
      string? firstBlockId = null;
      var blocks = new System.Collections.Generic.List<RexWindowBlock>();
      if (w.Layers is not null)
      {
        foreach (var layer in w.Layers)
        {
          if (layer.Blocks is null) continue;
          foreach (var b in layer.Blocks)
          {
            if (string.IsNullOrEmpty(b.BlockId)) continue;
            firstBlockId ??= b.BlockId;
            creatorName ??= b.CreatorName;
            flavor ??= b.Flavor;
            hostId ??= b.HostId;
            blocks.Add(new RexWindowBlock(b.BlockId!, b.Label, null, null, null, null,
              b.CreatorName, b.Flavor));
          }
        }
      }

      RexLayoutNode? layout = null;
      var floats = new List<RexLayerInfo>();
      if (w.Layers is not null)
      {
        // The tiled layer is first (kind "tiled"); layers are ordered back to front and
        // unknown kinds are drawn as floating (per the session.view schema).
        foreach (var layer in w.Layers)
        {
          bool isTiled = string.IsNullOrEmpty(layer.Kind) ||
            string.Equals(layer.Kind, "tiled", StringComparison.OrdinalIgnoreCase);
          if (isTiled)
          {
            if (layout is null) layout = BlockLayout.ParseLayout(layer.Layout);
          }
          else
          {
            var f = ParseLayerInfo(layer, floats.Count);
            if (f is not null) floats.Add(f);
          }
        }
        if (layout is null)
        {
          foreach (var layer in w.Layers)
          {
            bool isTiled = string.IsNullOrEmpty(layer.Kind) ||
              string.Equals(layer.Kind, "tiled", StringComparison.OrdinalIgnoreCase);
            if (!isTiled) continue;
            layout = BlockLayout.ParseLayout(layer.Layout);
            if (layout is not null) break;
          }
        }
      }

      string? focused = !string.IsNullOrEmpty(w.FocusedBlockId) ? w.FocusedBlockId : firstBlockId;
      string? zoomedBlockId = !string.IsNullOrEmpty(w.TiledZoomedBlockId) ? w.TiledZoomedBlockId : null;
      windows.Add(new RexWindowInfo(
        w.WindowId ?? string.Empty,
        string.IsNullOrEmpty(w.Label) ? "~" : w.Label!,
        focused,
        CreatorName: creatorName,
        Flavor: flavor,
        HostId: hostId,
        BlockCount: blocks.Count,
        Blocks: blocks,
        Layout: layout,
        ZoomedBlockId: zoomedBlockId,
        Zoomed: zoomedBlockId is not null,
        Layers: floats.Count > 0 ? floats : null));
    }
    return windows;
  }

  // 解析 session.view 的浮动层：bounds 优先，缺失时回退 layout.rect；
  // z 为浮动层从后到前的序号，minimized 状态与多块布局 id 一并保留。
  public static RexLayerInfo? ParseLayerInfo(RexLayerView layer, int z = 0)
  {
    var layout = BlockLayout.ParseLayout(layer.Layout);
    var ids = new List<string>();
    if (layout is not null)
    {
      foreach (var id in BlockLayout.BlockIds(layout))
        if (!string.IsNullOrEmpty(id) && !ids.Contains(id, StringComparer.Ordinal)) ids.Add(id);
    }
    if (layer.Blocks is not null)
    {
      foreach (var b in layer.Blocks)
      {
        if (string.IsNullOrEmpty(b.BlockId)) continue;
        if (!ids.Contains(b.BlockId!, StringComparer.Ordinal)) ids.Add(b.BlockId!);
      }
    }
    if (ids.Count == 0) return null;

    double x = 0.1, y = 0.1, w = 0.8, h = 0.8;
    if (!TryReadBounds(layer.Bounds, out x, out y, out w, out h) &&
      !TryReadFractionRect(layer.Layout, out x, out y, out w, out h))
    {
      x = 0.1; y = 0.1; w = 0.8; h = 0.8;
    }
    if (double.IsNaN(x) || double.IsInfinity(x)) x = 0;
    if (double.IsNaN(y) || double.IsInfinity(y)) y = 0;
    if (double.IsNaN(w) || double.IsInfinity(w) || w <= 0) w = 0.5;
    if (double.IsNaN(h) || double.IsInfinity(h) || h <= 0) h = 0.5;
    w = Math.Clamp(w, 0.01, 1.0);
    h = Math.Clamp(h, 0.01, 1.0);
    x = Math.Clamp(x, 0.0, 1.0 - w);
    y = Math.Clamp(y, 0.0, 1.0 - h);
    bool minimized = string.Equals(layer.State, "minimized", StringComparison.OrdinalIgnoreCase);
    return new RexLayerInfo(layer.LayerId, ids[0], x, y, w, h, minimized, z, layout, ids);
  }

  private static bool TryReadBounds(JsonElement? bounds, out double x, out double y, out double w, out double h)
  {
    x = y = w = h = 0;
    if (bounds is not JsonElement el) return false;
    if (el.ValueKind == JsonValueKind.Array && el.GetArrayLength() >= 4)
    {
      return el[0].TryGetDouble(out x) && el[1].TryGetDouble(out y) &&
           el[2].TryGetDouble(out w) && el[3].TryGetDouble(out h);
    }
    if (el.ValueKind == JsonValueKind.Object)
    {
      return el.TryGetProperty("x", out var ex) && ex.TryGetDouble(out x) &&
           el.TryGetProperty("y", out var ey) && ey.TryGetDouble(out y) &&
           el.TryGetProperty("w", out var ew) && ew.TryGetDouble(out w) &&
           el.TryGetProperty("h", out var eh) && eh.TryGetDouble(out h);
    }
    return false;
  }

  private static bool TryReadFractionRect(JsonElement? layout, out double x, out double y, out double w, out double h)
  {
    x = y = w = h = 0;
    if (layout is not JsonElement el || el.ValueKind != JsonValueKind.Object) return false;
    if (!el.TryGetProperty("rect", out var rect) || rect.ValueKind != JsonValueKind.Array ||
      rect.GetArrayLength() < 4)
      return false;
    if (!rect[0].TryGetDouble(out x) || !rect[1].TryGetDouble(out y) ||
      !rect[2].TryGetDouble(out w) || !rect[3].TryGetDouble(out h))
      return false;
    return true;
  }

  private readonly System.Collections.Concurrent.ConcurrentDictionary<string, WindowDetail> _details = new();
  private IReadOnlyList<RexSessionEntryInfo> _sessions = Array.Empty<RexSessionEntryInfo>();
  private IReadOnlyList<RexHostInfo> _hosts = Array.Empty<RexHostInfo>();
  private int _enrichInFlight;
  private sealed record WindowDetail(string? Title, string? Cwd, string? Process,
    IReadOnlyList<string>? Ancestors, string? Status,
    IReadOnlyList<RexProgramStatusRecord> ProgramStatus, long Ticks);

  // 并发补充各窗口详情，并按块做短时缓存，避免 2 秒心跳和视图事件引发 RPC 风暴。
  private async Task EnrichViewAsync(string sid, string? label, string? activeWindowId,
    System.Collections.Generic.List<RexWindowInfo> windows, CancellationToken ct)
  {
    if (Interlocked.Exchange(ref _enrichInFlight, 1) != 0) return;
    try
    {
      var tasks = windows.Select(w => EnrichOneAsync(sid, w, ct)).ToArray();
      var enriched = (await Task.WhenAll(tasks).ConfigureAwait(false)).ToList();
      if (ct.IsCancellationRequested) return;
      var sessions = UpdateSessionEntry(sid, label, activeWindowId, enriched);
      EmitViewIfChanged(new RexSessionInfo(label, activeWindowId, enriched,
        sessions, Volatile.Read(ref _sessionId)));
    }
    finally { Interlocked.Exchange(ref _enrichInFlight, 0); }
  }

  private readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> _sessionViewInFlight = new();
  private int _sessionViewPending;

  private async Task RefreshOtherSessionViewsAsync(CancellationToken ct)
  {
    var active = Volatile.Read(ref _sessionId);
    var ids = new List<string>();
    IReadOnlyList<RexSessionEntryInfo> snapshot;
    lock (_sessionsGate) snapshot = _sessions;
    foreach (var s in snapshot)
      if (!string.IsNullOrEmpty(s.Id) && !string.Equals(s.Id, active, StringComparison.Ordinal))
        ids.Add(s.Id);
    if (ids.Count == 0) return;
    await Task.WhenAll(ids.Select(id => RefreshSessionViewAsync(id, ct))).ConfigureAwait(false);
  }

  private async Task RefreshSessionViewAsync(string sessionId, CancellationToken ct)
  {
    if (string.IsNullOrEmpty(sessionId) || ct.IsCancellationRequested) return;
    if (!_sessionViewInFlight.TryAdd(sessionId, 0))
    {
      Interlocked.Exchange(ref _sessionViewPending, 1);
      return;
    }
    try
    {
      var result = await _control.CallAsync("session.view",
        new JsonObject { ["session_id"] = sessionId }, ct).ConfigureAwait(false);
      var view = RexJson.Deserialize(result, RexJsonContext.Default.RexSessionView);
      if (view is null) return;
      var windows = BuildWindows(view);
      var tasks = windows.Select(w => EnrichOneAsync(sessionId, w, ct)).ToArray();
      var enriched = (await Task.WhenAll(tasks).ConfigureAwait(false)).ToList();
      if (ct.IsCancellationRequested) return;
      var updated = UpdateSessionEntry(sessionId, view.Label, view.ActiveWindowId, enriched);
      try { SessionListChanged?.Invoke(updated); } catch { }
    }
    catch { }
    finally
    {
      _sessionViewInFlight.TryRemove(sessionId, out _);
      // 在途期间的补读请求合并为一次重读。
      if (Interlocked.Exchange(ref _sessionViewPending, 0) != 0)
        _ = RefreshSessionViewAsync(sessionId, ct);
    }
  }

  private async Task<RexWindowInfo> EnrichOneAsync(string sid, RexWindowInfo w, CancellationToken ct)
  {
    var bid = w.FocusedBlockId;
    if (string.IsNullOrEmpty(bid)) return w;
    var now = Environment.TickCount64;
    if (_details.TryGetValue(bid, out var cached) && now - cached.Ticks < 1500)
      return Apply(w, cached);
    try
    {
      var t = BlockMethodAsync(sid, bid, "title", ct);
      var p = BlockMethodAsync(sid, bid, "pwd", ct);
      var pr = BlockMethodAsync(sid, bid, "process", ct);
      var st = BlockMethodAsync(sid, bid, "program_status", ct);
      await Task.WhenAll(t, p, pr, st).ConfigureAwait(false);
      var records = ProgramStatusCatalog.ParseRecords(st.Result);
      var d = new WindowDetail(GetString(t.Result, "title"), NormalizePwd(GetString(p.Result, "pwd")),
        DescribeProcess(pr.Result), DescribeAncestors(pr.Result), DescribeStatus(records), records, now);
      _details[bid] = d;
      return Apply(w, d);
    }
    catch
    {
      return _details.TryGetValue(bid, out var old) ? Apply(w, old) : w;
    }
  }

  private static RexWindowInfo Apply(RexWindowInfo w, WindowDetail d) => w with
  {
    Title = string.IsNullOrEmpty(d.Title) ? null : d.Title,
    Cwd = d.Cwd,
    Process = d.Process,
    AncestorProcesses = d.Ancestors,
    Status = d.Status,
    ProgramStatus = d.ProgramStatus,
  };

  private Task<JsonElement?> BlockMethodAsync(string sid, string bid, string method, CancellationToken ct) =>
    _control.CallAsync("block.method", new JsonObject
    {
      ["session_id"] = sid,
      ["block_id"] = bid,
      ["method"] = method,
    }, ct);

  private static string? GetString(JsonElement? result, string name)
  {
    if (result is JsonElement el && el.ValueKind == JsonValueKind.Object &&
      el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String)
      return v.GetString();
    return null;
  }

  private static string? NormalizePwd(string? pwd)
  {
    if (string.IsNullOrEmpty(pwd)) return null;
    if (pwd.StartsWith("file://", StringComparison.OrdinalIgnoreCase) &&
      Uri.TryCreate(pwd, UriKind.Absolute, out var uri))
    {
      var path = Uri.UnescapeDataString(uri.LocalPath);
      // OSC 7 URLs such as file://localhost/home/zd may arrive as an UNC-looking path.
      if (path.StartsWith("\\\\localhost\\", StringComparison.OrdinalIgnoreCase))
        return "/" + path.Substring("\\\\localhost\\".Length).Replace('\\', '/');
      return path;
    }
    return pwd;
  }

  private static string? DescribeProcess(JsonElement? result)
  {
    if (result is not JsonElement el || el.ValueKind != JsonValueKind.Object) return null;
    if (!el.TryGetProperty("foreground", out var fg) || fg.ValueKind != JsonValueKind.Object) return null;
    return DescribeProcessName(fg);
  }

  // Rex 的 process 结果带有 ancestors（离前台最近优先，末端是终端程序），用作图标的父进程候选。
  private static IReadOnlyList<string>? DescribeAncestors(JsonElement? result)
  {
    if (result is not JsonElement el || el.ValueKind != JsonValueKind.Object) return null;
    if (!el.TryGetProperty("ancestors", out var arr) || arr.ValueKind != JsonValueKind.Array) return null;
    var names = new List<string>();
    foreach (var item in arr.EnumerateArray())
      if (item.ValueKind == JsonValueKind.Object && DescribeProcessName(item) is { Length: > 0 } name)
        names.Add(name);
    return names.Count > 0 ? names : null;
  }

  private static string? DescribeProcessName(JsonElement el)
  {
    foreach (var name in new[] { "script", "argv0", "name" })
    {
      if (!el.TryGetProperty(name, out var v) || v.ValueKind != JsonValueKind.String) continue;
      string? raw = v.GetString();
      if (string.IsNullOrEmpty(raw)) continue;
      string file = System.IO.Path.GetFileName(raw.TrimStart('-')) ?? string.Empty;
      if (file.Length > 0) return file;
    }
    return null;
  }

  private static string? DescribeStatus(IReadOnlyList<RexProgramStatusRecord> records)
  {
    if (records.Count == 0) return null;
    string tone = ProgramStatusCatalog.ToneOf(records);
    string? brief = ProgramStatusCatalog.BriefOf(records);
    return brief is null ? tone : tone + ": " + brief;
  }

  private async Task OnControlReconnected(CancellationToken ct)
  {
    if (Volatile.Read(ref _disposed) != 0) return;
    try
    {
      var boot = await _control.BootstrapAsync(ct).ConfigureAwait(false);
      ApplyBootstrap(boot);
      var sid = Volatile.Read(ref _sessionId);
      var window = RexBootstrapResult.SelectActiveWindow(boot.View);
      var blockIds = CollectSessionBlockIds(boot.View);
      if (sid is not null && blockIds.Count > 0)
      {
        if (string.IsNullOrEmpty(Volatile.Read(ref _blockId)))
          Volatile.Write(ref _blockId, boot.BlockId ?? blockIds[0]);
        // Data streams resume independently via their own reconnect tokens; this
        // creates streams for any new blocks and releases streams of gone blocks.
        await SyncStreamsAsync(sid, window, boot.View, blockIds, boot, ct).ConfigureAwait(false);
      }
    }
    catch (OperationCanceledException) when (ct.IsCancellationRequested)
    {
    }
    catch
    {
      // Control reconnected; data reconnect loop or subsequent calls will report failures.
    }
  }

  private async Task<string> RequestFreshTicketForBlockAsync(string blockId, CancellationToken ct)
  {
    string? sid = Volatile.Read(ref _sessionId);
    if (sid is null)
    {
      var boot = await _control.BootstrapAsync(ct).ConfigureAwait(false);
      ApplyBootstrap(boot, updateSession: false);
      sid = Volatile.Read(ref _sessionId);
      if (sid is null)
        throw new RexProtocolException("not_found", "No terminal block available for a data ticket.", 404);
    }
    try
    {
      return await _control.GetDataTicketAsync(sid, blockId, ct).ConfigureAwait(false);
    }
    catch (RexProtocolException ex) when (ex.Code is "not_found" or "session_not_found" or "conflict")
    {
      // The block or session may have been replaced; re-read state once.
      var boot = await _control.BootstrapAsync(ct).ConfigureAwait(false);
      ApplyBootstrap(boot, updateSession: false);
      sid = Volatile.Read(ref _sessionId);
      if (sid is null) throw;
      return await _control.GetDataTicketAsync(sid, blockId, ct).ConfigureAwait(false);
    }
  }

  // ─────────────────────────── Per-block data streams ───────────────────────────

  private sealed class BlockStream
  {
    public string BlockId { get; }
    public RexDataClient Data { get; }
    public int Starting;
    public bool Started;
    public long NextAttemptTicks;
    public RexTerminalGridSize? GridSize;
    public RexTerminalColors? Colors;

    public BlockStream(string blockId, Func<CancellationToken, Task<string>> ticketProvider)
    {
      BlockId = blockId;
      Data = new RexDataClient(ticketProvider);
    }
  }

  // 数据流按整个会话保活：切 tab 只切换焦点与画布，不销毁重建 SSH/WebSocket 连接。
  private static IReadOnlyList<string> CollectSessionBlockIds(RexSessionView? view)
  {
    var ids = new List<string>();
    if (view?.Windows is null) return ids;
    foreach (var window in view.Windows)
      foreach (var id in CollectWindowBlockIds(window))
        if (!ids.Contains(id, StringComparer.Ordinal)) ids.Add(id);
    return ids;
  }

  private static IReadOnlyList<string> CollectWindowBlockIds(RexWindowView? window)
  {
    var ids = new List<string>();
    if (window is not null)
    {
      if (window.Layers is not null)
      {
        foreach (var layer in window.Layers)
        {
          var fromLayout = BlockLayout.BlockIds(BlockLayout.ParseLayout(layer.Layout));
          foreach (var id in fromLayout)
            if (!ids.Contains(id, StringComparer.Ordinal)) ids.Add(id);
          if (layer.Blocks is not null)
          {
            foreach (var b in layer.Blocks)
            {
              if (string.IsNullOrEmpty(b.BlockId)) continue;
              if (!ids.Contains(b.BlockId!, StringComparer.Ordinal)) ids.Add(b.BlockId!);
            }
          }
        }
      }
      if (ids.Count == 0 && !string.IsNullOrEmpty(window.FocusedBlockId))
        ids.Add(window.FocusedBlockId!);
    }
    return ids;
  }

  private BlockStream CreateStream(string blockId)
  {
    var stream = new BlockStream(blockId, ct => RequestFreshTicketForBlockAsync(blockId, ct));
    stream.Data.SnapshotComplete = AppServices.SnapshotCompleteProbe;
    stream.Data.SnapshotReceived += bytes => OnStreamSnapshot(stream, bytes);
    stream.Data.VtDataReceived += bytes => OnStreamVtData(stream, bytes);
    stream.Data.ResizeReceived += size => OnStreamResize(stream, size);
    stream.Data.ThemeReceived += colors => OnStreamTheme(stream, colors);
    stream.Data.ChildExited += code => OnStreamChildExited(stream, code);
    stream.Data.StateChanged += (state, detail) => OnStreamStateChanged(stream, state, detail);
    stream.Data.PermanentClosed += (status, reason) =>
    {
      // The stream ended because its block closed (or we rebound to another block).
      // Recover by attaching to the active block instead of declaring a disconnection.
      if (status == 4000 || status == 1000 ||
        reason.Equals("block closed", StringComparison.OrdinalIgnoreCase))
        _ = RecoverFromBlockClosedAsync();
    };
    return stream;
  }

  private void OnStreamSnapshot(BlockStream stream, byte[] bytes)
  {
    try { BlockSnapshotReceived?.Invoke(stream.BlockId, bytes); } catch { }
    if (stream.BlockId == Volatile.Read(ref _blockId))
    {
      try { SnapshotReceived?.Invoke(bytes); } catch { }
    }
  }

  private void OnStreamVtData(BlockStream stream, byte[] bytes)
  {
    try { BlockVtDataReceived?.Invoke(stream.BlockId, bytes); } catch { }
    if (stream.BlockId == Volatile.Read(ref _blockId))
    {
      try { VtDataReceived?.Invoke(bytes); } catch { }
    }
  }

  private void OnStreamResize(BlockStream stream, RexTerminalGridSize size)
  {
    stream.GridSize = size;
    try { BlockGridSizeChanged?.Invoke(stream.BlockId, size); } catch { }
    if (stream.BlockId == Volatile.Read(ref _blockId))
    {
      _gridSize = size;
      try { GridSizeChanged?.Invoke(size); } catch { }
    }
  }

  private void OnStreamTheme(BlockStream stream, RexTerminalColors colors)
  {
    stream.Colors = colors;
    try { BlockColorsChanged?.Invoke(stream.BlockId, colors); } catch { }
    if (stream.BlockId == Volatile.Read(ref _blockId))
    {
      _colors = colors;
      try { ColorsChanged?.Invoke(colors); } catch { }
    }
  }

  private void OnStreamChildExited(BlockStream stream, int code)
  {
    try { BlockChildExited?.Invoke(stream.BlockId, code); } catch { }
    if (stream.BlockId == Volatile.Read(ref _blockId))
    {
      try { ChildExited?.Invoke(code); } catch { }
    }
  }

  private void OnStreamStateChanged(BlockStream stream, RexConnectionState state, string detail)
  {
    if (stream.BlockId != Volatile.Read(ref _blockId)) return;
    _dataState = state;
    ReportState(detail);
  }

  // 后台设备重新成为活动设备时，重开该会话的数据流以取得最新完整快照。
  public async Task RefreshActiveStreamsAsync(CancellationToken ct = default)
  {
    var sid = Volatile.Read(ref _sessionId);
    if (sid is null || _endpoint is null || ct.IsCancellationRequested) return;
    try
    {
      var result = await _control.CallAsync("session.view", new JsonObject { ["session_id"] = sid }, ct)
        .ConfigureAwait(false);
      var view = RexJson.Deserialize(result, RexJsonContext.Default.RexSessionView);
      if (view is null) return;
      var window = RexBootstrapResult.SelectActiveWindow(view);
      var blockIds = CollectSessionBlockIds(view);
      if (blockIds.Count == 0) return;
      await SyncStreamsAsync(sid, window, view, blockIds, null, ct, restart: true).ConfigureAwait(false);
    }
    catch { }
  }

  // 会话内每个块对应一个 RexDataClient；票据优先取自 bootstrap 的 data_tickets，否则调 data.connect。
  private async Task SyncStreamsAsync(string sid, RexWindowView? window, RexSessionView? view,
    IReadOnlyList<string> blockIds, RexBootstrapResult? boot, CancellationToken ct, bool restart = false)
  {
    if (_endpoint is null) return;
    var toDispose = new List<BlockStream>();
    var toStart = new List<BlockStream>();
    lock (_streamsGate)
    {
      if (restart)
      {
        toDispose.AddRange(_streams.Values);
        _streams.Clear();
        foreach (var blockId in blockIds)
        {
          var created = CreateStream(blockId);
          _streams[blockId] = created;
          toStart.Add(created);
        }
      }
      else
      {
        var wanted = new HashSet<string>(blockIds, StringComparer.Ordinal);
        foreach (var key in _streams.Keys.ToArray())
        {
          if (wanted.Contains(key)) continue;
          if (_streams.Remove(key, out var removed)) toDispose.Add(removed);
        }
        foreach (var blockId in blockIds)
        {
          if (_streams.TryGetValue(blockId, out var existing))
          {
            if (!existing.Started) toStart.Add(existing);
            continue;
          }
          var created = CreateStream(blockId);
          _streams[blockId] = created;
          toStart.Add(created);
        }
      }
    }
    if (restart)
      await Task.WhenAll(toDispose.Select(DisposeStreamAsync)).ConfigureAwait(false);
    else
      foreach (var stream in toDispose) _ = DisposeStreamAsync(stream);
    if (toStart.Count == 0) return;

    var tasks = new List<Task>(toStart.Count);
    foreach (var stream in toStart) tasks.Add(StartStreamAsync(sid, stream, boot, ct));
    await Task.WhenAll(tasks).ConfigureAwait(false);

    var active = Volatile.Read(ref _blockId);
    if (active is not null && _streams.TryGetValue(active, out var activeStream) && !activeStream.Started)
      throw new RexProtocolException("stream_unavailable", "Active terminal stream could not start.", 503);
  }

  private async Task StartStreamAsync(string sid, BlockStream stream, RexBootstrapResult? boot, CancellationToken ct)
  {
    if (stream.Started) return;
    long now = Environment.TickCount64;
    if (now < Volatile.Read(ref stream.NextAttemptTicks)) return;
    if (Interlocked.Exchange(ref stream.Starting, 1) != 0) return;
    try
    {
      Volatile.Write(ref stream.NextAttemptTicks, now + 3000);
      string? ticket = boot?.FindTicket(sid, stream.BlockId, RexJson.TerminalDataRef, RexJson.DataProtocol)
        ?? await _control.GetDataTicketAsync(sid, stream.BlockId, ct).ConfigureAwait(false);
      await stream.Data.StartAsync(_endpoint!, ticket, ct).ConfigureAwait(false);
      stream.Started = true;
    }
    catch
    {
      // A missing/non-terminal block must not tear down the other blocks.
    }
    finally
    {
      Interlocked.Exchange(ref stream.Starting, 0);
    }
  }

  private void RemoveStream(string blockId)
  {
    BlockStream? removed = null;
    lock (_streamsGate)
    {
      if (_streams.Remove(blockId, out var s)) removed = s;
    }
    if (removed is not null) _ = DisposeStreamAsync(removed);
  }

  private void ClearStreams()
  {
    List<BlockStream> removed;
    lock (_streamsGate)
    {
      removed = _streams.Values.ToList();
      _streams.Clear();
    }
    foreach (var stream in removed) _ = DisposeStreamAsync(stream);
  }

  private static async Task DisposeStreamAsync(BlockStream stream)
  {
    try { await stream.Data.DisposeAsync().ConfigureAwait(false); } catch { }
  }

  private bool HasPendingFocus()
  {
    lock (_focusGate) return _pendingFocus is not null;
  }

  private void CompleteFocusIfMatches(string? sessionId, string? windowId)
  {
    if (string.IsNullOrEmpty(windowId)) return;
    FocusOperation? pending;
    lock (_focusGate) pending = _pendingFocus;
    if (pending is null || !string.Equals(sessionId, pending.SessionId, StringComparison.Ordinal) ||
        !string.Equals(windowId, pending.WindowId, StringComparison.Ordinal)) return;
    pending.Confirmed.TrySetResult(true);
  }

  // 待确认期间服务端若先广播旧窗口，忽略它以免覆盖刚发起的切 tab。
  private bool IsStaleActiveChange(string? sessionId, string? windowId)
  {
    if (string.IsNullOrEmpty(windowId)) return false;
    FocusOperation? pending;
    lock (_focusGate) pending = _pendingFocus;
    return pending is not null &&
      string.Equals(sessionId, pending.SessionId, StringComparison.Ordinal) &&
      !string.Equals(windowId, pending.WindowId, StringComparison.Ordinal);
  }

  private void ClearPendingFocus(FocusOperation pending)
  {
    lock (_focusGate)
    {
      if (ReferenceEquals(_pendingFocus, pending)) _pendingFocus = null;
    }
    pending.Confirmed.TrySetResult(false);
  }

  private void OnControlEvent(RexControlEvent ev)
  {
    switch (ev.InnerType)
    {
      case "window_label_changed":
        if (ev.TryGetProperty("window_id", out var wid) &&
          wid.ValueKind == JsonValueKind.String &&
          wid.GetString() == Volatile.Read(ref _activeWindowId) &&
          ev.TryGetProperty("label", out var label) &&
          label.ValueKind == JsonValueKind.String)
        {
          UpdateTitle(label.GetString());
        }
        if (!string.IsNullOrEmpty(ev.SessionId) &&
          !string.Equals(ev.SessionId, Volatile.Read(ref _sessionId), StringComparison.Ordinal))
          _ = RefreshSessionViewAsync(ev.SessionId!, _lifetime.Token);
        break;
      case "session_label_changed":
        _ = ListSessionsAsync();
        break;
      case "active_window_changed":
        // 协议保证 active_window_changed 先于 session_view_changed 到达；
        // 后者的 revision 可能已被 bootstrap 追平，因此必须直接按事件重读视图。
        var activeChangedSid = ev.SessionId;
        string? changedWindowId = ev.TryGetProperty("window_id", out var activeWid) &&
          activeWid.ValueKind == JsonValueKind.String ? activeWid.GetString() : null;
        CompleteFocusIfMatches(activeChangedSid, changedWindowId);
        if (IsStaleActiveChange(activeChangedSid, changedWindowId)) break;
        if (string.IsNullOrEmpty(activeChangedSid) ||
            string.Equals(activeChangedSid, Volatile.Read(ref _sessionId), StringComparison.Ordinal))
          _ = RefreshViewCoreAsync(_lifetime.Token);
        else
          _ = RefreshSessionViewAsync(activeChangedSid!, _lifetime.Token);
        break;
      case "session_view_changed":
        if (ev.TryGetProperty("revision", out var rev) &&
          rev.ValueKind == JsonValueKind.Number &&
          rev.TryGetInt64(out var newRevision))
        {
          var eventSid = ev.SessionId;
          var activeSid = Volatile.Read(ref _sessionId);
          if (!string.IsNullOrEmpty(eventSid) &&
            !string.Equals(eventSid, activeSid, StringComparison.Ordinal))
          {
            _ = RefreshSessionViewAsync(eventSid!, _lifetime.Token);
          }
          else if (newRevision > RevisionFor(eventSid))
          {
            _ = RefreshViewCoreAsync();
          }
        }
        break;
      case "block_closed":
        if (ev.TryGetProperty("block_id", out var bid) && bid.ValueKind == JsonValueKind.String)
        {
          var id = bid.GetString();
          if (id is not null)
          {
            _details.TryRemove(id, out _);
            RemoveStream(id);
          }
          // Never poison _controlState here: it reflects the control WebSocket only.
          // A closed block/window is normal and the session keeps running.
          if (id == Volatile.Read(ref _blockId)) _ = RecoverFromBlockClosedAsync();
          else _ = RefreshViewCoreAsync();
        }
        break;
      case "session_created":
      case "session_moved":
      case "session_destroyed":
        _ = ListSessionsAsync();
        if (ev.InnerType == "session_destroyed" &&
          ev.TryGetProperty("session_id", out var destroyed) &&
          destroyed.ValueKind == JsonValueKind.String &&
          destroyed.GetString() == Volatile.Read(ref _sessionId))
        {
          // The session we were showing is gone; pick another one from the service.
          _ = RecoverFromDestroyedSessionAsync();
        }
        break;
      case "block_event":
        if (ev.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String)
        {
          var kind = name.GetString();
          // Title / cwd / process / OSC 7501 activity change without a view revision.
          // Invalidate the cached detail for this block and re-read immediately.
          if (kind is "title_changed" or "pwd_changed" or "program_status_changed" or "process_changed")
          {
            if (ev.TryGetProperty("block_id", out var beBid) && beBid.ValueKind == JsonValueKind.String)
            {
              var id = beBid.GetString();
              if (id is not null) _details.TryRemove(id, out _);
            }
            // 元数据变化只刷新侧栏详情，不重读布局、焦点或重绑数据流。
            string? detailSid = !string.IsNullOrEmpty(ev.SessionId)
              ? ev.SessionId : Volatile.Read(ref _sessionId);
            if (!string.IsNullOrEmpty(detailSid))
              _ = RefreshSessionViewAsync(detailSid!, _lifetime.Token);
            if (kind is "program_status_changed" or "activity_changed")
            {
              string? beBlock = null;
              if (ev.TryGetProperty("block_id", out var ab) && ab.ValueKind == JsonValueKind.String)
                beBlock = ab.GetString();
              _ = EmitActivityAsync(beBlock, Volatile.Read(ref _activeWindowId));
            }
          }
          if (kind == "title_changed" &&
            ev.TryGetProperty("payload", out var payload) &&
            payload.ValueKind == JsonValueKind.Object &&
            payload.TryGetProperty("title", out var title) &&
            title.ValueKind == JsonValueKind.String)
          {
            UpdateTitle(title.GetString());
          }
        }
        break;
      case "client_perform_requested":
        _ = HandleClientPerformRequestedAsync(ev);
        break;
      case "client_call_requested":
      case "client_prompt_requested":
        // The client does not perform cross-server calls or prompts yet; answer
        // explicitly so the requesting side never hangs.
        if (ev.TryGetProperty("call_id", out var pendingCallId) &&
          pendingCallId.ValueKind == JsonValueKind.String)
        {
          _ = ReplyClientCallAsync(pendingCallId.GetString() ?? string.Empty,
            errorCode: "not_supported",
            errorMessage: "awaex does not support this client request yet.");
        }
        break;
      default:
        break;
    }
  }

  private async Task HandleClientPerformRequestedAsync(RexControlEvent ev)
  {
    string? callId = null;
    if (ev.TryGetProperty("call_id", out var cid) && cid.ValueKind == JsonValueKind.String)
      callId = cid.GetString();
    if (string.IsNullOrEmpty(callId)) return;

    string? action = null;
    if (ev.TryGetProperty("action", out var a) && a.ValueKind == JsonValueKind.String)
      action = a.GetString();
    try
    {
      if (await PerformRequestedClientActionAsync(action).ConfigureAwait(false))
        await ReplyClientCallAsync(callId!).ConfigureAwait(false);
      else
        await ReplyClientCallAsync(callId!, errorCode: "not_supported",
          errorMessage: $"Unsupported client action: {action}").ConfigureAwait(false);
    }
    catch (Exception ex)
    {
      await ReplyClientCallAsync(callId!, errorCode: "internal", errorMessage: ex.Message).ConfigureAwait(false);
    }
  }

  private async Task<bool> PerformRequestedClientActionAsync(string? action)
  {
    switch (action)
    {
      case "block.split":
      case "block.splitRight": await NewSplitAsync("horizontal").ConfigureAwait(false); return true;
      case "block.splitDown": await NewSplitAsync("vertical").ConfigureAwait(false); return true;
      case "block.focusLeft": await FocusDirectionAsync("left").ConfigureAwait(false); return true;
      case "block.focusRight": await FocusDirectionAsync("right").ConfigureAwait(false); return true;
      case "block.focusUp": await FocusDirectionAsync("up").ConfigureAwait(false); return true;
      case "block.focusDown": await FocusDirectionAsync("down").ConfigureAwait(false); return true;
      case "block.zoom": await ZoomBlockAsync(null, null).ConfigureAwait(false); return true;
      case "tab.new": await NewWindowAsync().ConfigureAwait(false); return true;
      case "session.new": await CreateSessionAsync().ConfigureAwait(false); return true;
      default: return false;
    }
  }

  // ── Client Lua / plugins (Rex server-side Lua) ──

  public async Task<ClientScriptResult> SetScriptAsync(IReadOnlyList<ClientScript> scripts, CancellationToken ct = default)
  {
    ThrowIfDisposed();
    try
    {
      var arr = new JsonArray();
      if (scripts is not null)
      {
        foreach (var s in scripts)
        {
          if (s is null) continue;
          arr.Add((JsonNode?)new JsonObject { ["name"] = s.Name, ["source"] = s.Source });
        }
      }
      var payload = new JsonObject { ["scripts"] = arr };
      var result = await _control.CallAsync("client.set_script", payload, ct).ConfigureAwait(false);
      return result is { } r ? ClientKeymapParser.ParseScriptResult(r) : ClientScriptResult.Empty;
    }
    catch { return ClientScriptResult.Empty; }
  }

  public async Task<ClientKeymapInfo> GetKeymapAsync(IReadOnlyList<ClientAction>? clientActions = null, CancellationToken ct = default)
  {
    ThrowIfDisposed();
    try
    {
      var payload = new JsonObject();
      if (clientActions is { Count: > 0 })
      {
        var actions = new JsonArray();
        foreach (var a in clientActions)
        {
          if (a is null) continue;
          var o = new JsonObject { ["name"] = a.Name, ["kind"] = "client" };
          if (!string.IsNullOrEmpty(a.Title)) o["title"] = a.Title;
          if (!string.IsNullOrEmpty(a.Description)) o["description"] = a.Description;
          if (!string.IsNullOrEmpty(a.Category)) o["category"] = a.Category;
          actions.Add((JsonNode?)o);
        }
        payload["actions"] = actions;
      }
      var result = await _control.CallAsync("client.keymap", payload, ct).ConfigureAwait(false);
      return result is { } r ? ClientKeymapParser.Parse(r) : ClientKeymapInfo.Empty;
    }
    catch { return ClientKeymapInfo.Empty; }
  }

  // 对应 server.config_reload：让服务器重读原生配置（rexpkg 装完插件后调用），
  // 服务器会通知所有客户端重取 keymap。
  public async Task<IReadOnlyList<ClientDiagnostic>> ServerConfigReloadAsync(CancellationToken ct = default)
  {
    ThrowIfDisposed();
    try
    {
      var result = await _control.CallAsync("server.config_reload", new JsonObject(), ct).ConfigureAwait(false);
      if (result is { } r && r.TryGetProperty("diagnostics", out var diagnostics))
        return ClientKeymapParser.ParseDiagnostics(diagnostics);
      return Array.Empty<ClientDiagnostic>();
    }
    catch { return Array.Empty<ClientDiagnostic>(); }
  }

  public async Task PerformClientActionAsync(string action, string? sessionId = null, string? blockId = null,
    JsonObject? args = null, string? origin = null, CancellationToken ct = default)
  {
    ThrowIfDisposed();
    if (string.IsNullOrEmpty(action)) return;
    try
    {
      var payload = new JsonObject { ["action"] = action };
      var sid = string.IsNullOrEmpty(sessionId) ? Volatile.Read(ref _sessionId) : sessionId;
      if (!string.IsNullOrEmpty(sid)) payload["session_id"] = sid;
      var bid = string.IsNullOrEmpty(blockId) ? Volatile.Read(ref _blockId) : blockId;
      if (!string.IsNullOrEmpty(bid)) payload["block_id"] = bid;
      if (args is not null) payload["args"] = args;
      if (!string.IsNullOrEmpty(origin)) payload["origin"] = origin;
      await _control.CallOrderedAsync("client.action", payload, ct).ConfigureAwait(false);
      await RefreshViewCoreAsync(ct).ConfigureAwait(false);
    }
    catch { }
  }

  public async Task ReplyClientCallAsync(string callId, JsonElement? result = null,
    string? errorCode = null, string? errorMessage = null, CancellationToken ct = default)
  {
    if (string.IsNullOrEmpty(callId) || Volatile.Read(ref _disposed) != 0) return;
    try
    {
      var payload = new JsonObject { ["call_id"] = callId };
      if (!string.IsNullOrEmpty(errorCode))
      {
        payload["error"] = new JsonObject
        {
          ["code"] = errorCode,
          ["message"] = errorMessage ?? errorCode,
        };
      }
      else if (result is { } r)
      {
        payload["result"] = JsonNode.Parse(r.GetRawText());
      }
      else
      {
        payload["result"] = null;
      }
      await _control.CallAsync("client.reply", payload, ct).ConfigureAwait(false);
    }
    catch { }
  }

  private int _refreshPending;

  private async Task RefreshViewCoreAsync(CancellationToken ct = default)
  {
    if (Interlocked.Exchange(ref _refreshInFlight, 1) != 0)
    {
      // 事件在重读期间到达时标记补读一次，避免丢掉 active_window_changed。
      Interlocked.Exchange(ref _refreshPending, 1);
      return;
    }
    try
    {
      do
      {
        Interlocked.Exchange(ref _refreshPending, 0);
        // 仅当配置选择 New Session 时才自动补建标签，其余策略保留空 session。
        if (!await ReadViewAndRebindAsync(ct).ConfigureAwait(false) &&
            ShouldAutoCreateWindow() && Volatile.Read(ref _sessionId) is { } sid)
        {
          if (await EnsureWindowAsync(sid, ct).ConfigureAwait(false))
            await ReadViewAndRebindAsync(ct, force: true).ConfigureAwait(false);
        }
      } while (Volatile.Read(ref _refreshPending) != 0 && !ct.IsCancellationRequested);
    }
    catch
    {}
    finally
    {
      Interlocked.Exchange(ref _refreshInFlight, 0);
    }
  }

  private void UpdateTitle(string? title)
  {
    if (string.IsNullOrEmpty(title) || title == _title) return;
    _title = title;
    try { SessionTitleChanged?.Invoke(title); } catch { }
  }

  public async Task SendKeyAsync(string key, CancellationToken ct = default)
  {
    ThrowIfDisposed();
    var sid = RequireSession();
    var keyObject = RexKeyMap.Parse(key); // Validate before issuing the request.
    var payload = new JsonObject
    {
      ["session_id"] = sid,
      ["key"] = keyObject,
    };
    await _control.CallOrderedAsync("client.key", payload, ct).ConfigureAwait(false);
  }

  // OS 输入法提交的文本：单字符走 client.key，以保留 Lua 和布局相关绑定；
  // 多字符（IME 词组、死键、非美式布局）走终端 write 方法。
  public async Task SendTextAsync(string text, CancellationToken ct = default)
  {
    ThrowIfDisposed();
    if (string.IsNullOrEmpty(text)) return;
    if (text.Length == 1 && text != " " && RexKeyMap.TryParse(text, out _, out _))
    {
      await SendKeyAsync(text, ct).ConfigureAwait(false);
      return;
    }
    if (text == " " && RexKeyMap.TryParse("space", out _, out _))
    {
      await SendKeyAsync("space", ct).ConfigureAwait(false);
      return;
    }
    var sid = RequireSession();
    var bid = RequireBlock();
    await _control.CallOrderedAsync("com.superlogical.terminal.write", new JsonObject
    {
      ["session_id"] = sid,
      ["block_id"] = bid,
      ["args"] = new JsonObject { ["data"] = text },
    }, ct).ConfigureAwait(false);
  }

  public async Task SendPasteAsync(string text, CancellationToken ct = default)
  {
    ThrowIfDisposed();
    var sid = RequireSession();
    var bid = RequireBlock();
    await SendPasteToBlockCoreAsync(sid, bid, text, ct).ConfigureAwait(false);
  }

  public Task SendPasteToBlockAsync(string blockId, string text, CancellationToken ct = default)
  {
    ThrowIfDisposed();
    var sid = RequireSession();
    var bid = string.IsNullOrEmpty(blockId) ? RequireBlock() : blockId;
    return SendPasteToBlockCoreAsync(sid, bid, text, ct);
  }

  private async Task SendPasteToBlockCoreAsync(string sid, string bid, string text, CancellationToken ct)
  {
    var payload = new JsonObject
    {
      ["session_id"] = sid,
      ["block_id"] = bid,
      ["event"] = new JsonObject
      {
        ["type"] = "paste",
        ["payload"] = new JsonObject { ["text"] = text ?? string.Empty },
      },
    };
    await _control.CallOrderedAsync("block.event", payload, ct).ConfigureAwait(false);
  }

  public async Task SendMouseAsync(string blockId, string action, string? button, IReadOnlyList<string>? buttons,
    string mods, int col, int row, CancellationToken ct = default)
  {
    ThrowIfDisposed();
    var sid = RequireSession();
    var bid = string.IsNullOrEmpty(blockId) ? RequireBlock() : blockId;
    var payload = new JsonObject
    {
      ["session_id"] = sid,
      ["block_id"] = bid,
      ["event"] = new JsonObject
      {
        ["type"] = "mouse",
        ["payload"] = RexMouseMap.BuildMousePayload(action, button, buttons, mods, col, row),
      },
    };
    await _control.CallOrderedAsync("block.event", payload, ct).ConfigureAwait(false);
  }

  public async Task SendWheelAsync(string blockId, double deltaX, double deltaY, string deltaMode,
    string mods, int col, int row, CancellationToken ct = default)
  {
    ThrowIfDisposed();
    var sid = RequireSession();
    var bid = string.IsNullOrEmpty(blockId) ? RequireBlock() : blockId;
    var payload = new JsonObject
    {
      ["session_id"] = sid,
      ["block_id"] = bid,
      ["event"] = new JsonObject
      {
        ["type"] = "wheel",
        ["payload"] = RexMouseMap.BuildWheelPayload(deltaX, deltaY, deltaMode, mods, col, row),
      },
    };
    await _control.CallOrderedAsync("block.event", payload, ct).ConfigureAwait(false);
  }

  public async Task SendFocusAsync(bool focused, CancellationToken ct = default)
  {
    ThrowIfDisposed();
    var sid = RequireSession();
    var bid = RequireBlock();
    var payload = new JsonObject
    {
      ["session_id"] = sid,
      ["block_id"] = bid,
      ["event"] = new JsonObject
      {
        ["type"] = "focus",
        ["payload"] = new JsonObject { ["action"] = focused ? "in" : "out" },
      },
    };
    await _control.CallOrderedAsync("block.event", payload, ct).ConfigureAwait(false);
  }

  public async Task<bool> FocusWindowAsync(string windowId, CancellationToken ct = default)
  {
    ThrowIfDisposed();
    if (string.IsNullOrEmpty(windowId)) return false;
    var sid = RequireSession();
    string? emittedActive;
    lock (_viewGate) emittedActive = _lastEmittedView?.ActiveWindowId;
    // 协议规定目标窗口已激活时 session.focus_window 不改变任何状态；跳过无意义 RPC。
    if (string.Equals(windowId, Volatile.Read(ref _activeWindowId), StringComparison.Ordinal) &&
        string.Equals(windowId, emittedActive, StringComparison.Ordinal))
    {
      return true;
    }

    var pending = new FocusOperation { SessionId = sid, WindowId = windowId };
    lock (_focusGate) _pendingFocus = pending;
    try
    {
      await _control.CallOrderedAsync("session.focus_window", new JsonObject
      {
        ["session_id"] = sid,
        ["window_id"] = windowId,
      }, ct).ConfigureAwait(false);
      using var confirmCts = CancellationTokenSource.CreateLinkedTokenSource(ct, _lifetime.Token);
      confirmCts.CancelAfter(TimeSpan.FromSeconds(3));
      try { await pending.Confirmed.Task.WaitAsync(confirmCts.Token).ConfigureAwait(false); }
      catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
      return true;
    }
    catch { return false; }
    finally
    {
      ClearPendingFocus(pending);
      // 确认或超时后与服务端权威状态对齐；revision 未变时重读会直接跳过。
      if (!ct.IsCancellationRequested) _ = RefreshViewCoreAsync();
    }
  }

  public async Task<bool> CycleWindowAsync(bool next, CancellationToken ct = default)
  {
    ThrowIfDisposed();
    var sid = RequireSession();
    try
    {
      await _control.CallOrderedAsync(next ? "session.focus_next_window" : "session.focus_previous_window",
        new JsonObject { ["session_id"] = sid }, ct).ConfigureAwait(false);
      await RefreshViewAndRebindAsync(ct).ConfigureAwait(false);
      return true;
    }
    catch { return false; }
  }

  private int _ensureInFlight;
  private long _lastEnsureTicks;
  private string? _lastEnsureSid;

  // 重读 session.view，并在聚焦块变化时重启数据流；空 session 是否自动补建由关闭最后一个标签的设置决定。
  private async Task<bool> RefreshViewAndRebindAsync(CancellationToken ct, bool force = false)
    => await RefreshViewAndRebindAsync(ct, force,
      allowAutoCreateWindow: ShouldAutoCreateWindow()).ConfigureAwait(false);

  static bool ShouldAutoCreateWindow()
    => SettingsStore.GetString("interface.closing_last_tab") == "New Session";

  private async Task<bool> RefreshViewAndRebindAsync(CancellationToken ct, bool force, bool allowAutoCreateWindow)
  {
    if (await ReadViewAndRebindAsync(ct, force).ConfigureAwait(false)) return true;
    var sid = Volatile.Read(ref _sessionId);
    if (sid is null || !allowAutoCreateWindow) return false;
    if (!await EnsureWindowAsync(sid, ct).ConfigureAwait(false)) return false;
    return await ReadViewAndRebindAsync(ct, force: true).ConfigureAwait(false);
  }

  private async Task<bool> ReadViewAndRebindAsync(CancellationToken ct, bool force = false)
  {
    var sid = Volatile.Read(ref _sessionId);
    if (sid is null)
    {
      ClearActiveBlock("没有可用的终端块");
      EmitEmptyView(null);
      return false;
    }
    var result = await _control.CallAsync("session.view", new JsonObject { ["session_id"] = sid }, ct)
      .ConfigureAwait(false);
    var view = RexJson.Deserialize(result, RexJsonContext.Default.RexSessionView);
    if (view is null) return false;
    FocusOperation? pending;
    lock (_focusGate) pending = _pendingFocus;
    bool focusLocked = !force && pending is not null &&
      string.Equals(pending.SessionId, sid, StringComparison.Ordinal);
    // 用户刚点了目标 tab 但服务端仍是旧窗口：保持乐观状态，不推进 revision，
    // 待 active_window_changed 确认或超时后再接受权威视图。
    if (focusLocked && !string.Equals(view.ActiveWindowId, pending!.WindowId, StringComparison.Ordinal))
      return true;
    if (view.Revision is long rev)
    {
      long known = RevisionFor(sid);
      if (!force && (rev < known || rev == known)) return true;
      RememberRevision(sid, rev);
    }
    var window = RexBootstrapResult.SelectActiveWindow(view);
    Volatile.Write(ref _activeWindowId, window?.WindowId ?? view.ActiveWindowId);
    UpdateTitle(!string.IsNullOrEmpty(window?.Label) ? window!.Label : view.Label);
    EmitView(view);

    string? bid = window?.FocusedBlockId;
    if (string.IsNullOrEmpty(bid))
    {
      var windows = BuildWindows(view);
      foreach (var w in windows)
        if (w.Id == Volatile.Read(ref _activeWindowId)) { bid = w.FocusedBlockId; break; }
    }
    if (string.IsNullOrEmpty(bid))
    {
      ClearActiveBlock("没有可用的终端块");
      return false;
    }
    Volatile.Write(ref _blockId, bid);
    var blockIds = CollectSessionBlockIds(view).ToList();
    if (!blockIds.Contains(bid!, StringComparer.Ordinal)) blockIds.Add(bid!);
    try
    {
      await SyncStreamsAsync(sid, window, view, blockIds, null, ct).ConfigureAwait(false);
    }
    catch (Exception ex)
    {
      ReportState(awaex.I18n.LanguageService.Format("error.terminal.stream", ex.Message));
    }
    return true;
  }

  // 清空活动块必须触发状态通知：SessionController 在 Flush 时据此清画布，避免残留旧终端画面。
  private void ClearActiveBlock(string reason)
  {
    bool hadBlock = Volatile.Read(ref _blockId) is not null;
    Volatile.Write(ref _blockId, null);
    ClearStreams();
    if (!hadBlock) return;
    ReportState(reason);
  }

  private async Task<bool> EnsureWindowAsync(string sid, CancellationToken ct)
  {
    if (Interlocked.Exchange(ref _ensureInFlight, 1) != 0) return false;
    try
    {
      var now = Environment.TickCount64;
      // Debounce only rapid retries for the SAME session (e.g. repeated recovery
      // events); creating/switching to another empty session must not be blocked.
      if (string.Equals(_lastEnsureSid, sid, StringComparison.Ordinal) &&
        now - _lastEnsureTicks < 5000) return false;
      _lastEnsureTicks = now;
      _lastEnsureSid = sid;
      await _control.CallOrderedAsync("session.new_window", new JsonObject
      {
        ["session_id"] = sid,
        ["idempotency_key"] = "awaex-recreate-tab-" + sid,
        ["layout"] = new JsonObject
        {
          ["block"] = ShellBlock(),
        },
      }, ct).ConfigureAwait(false);
      return true;
    }
    catch { return false; }
    finally { Interlocked.Exchange(ref _ensureInFlight, 0); }
  }

  // 块关闭只是本地事件，控制连接与会话仍存活；重新绑定到活动块即可，
  // 不能标记整机断连（否则会残留“连接已断开”遮罩）。
  private async Task RecoverFromBlockClosedAsync(CancellationToken ct = default)
  {
    if (Volatile.Read(ref _disposed) != 0) return;
    try
    {
      if (await RefreshViewAndRebindAsync(ct).ConfigureAwait(false))
      {
        ReportState(""); // control + data are connected again
        return;
      }
      // 空 session 是用户选择的正常状态，不报成缺块错误。
      if (!ShouldAutoCreateWindow()) ReportState("");
      else ReportState("没有可用的终端块");
    }
    catch { ReportState("terminal block closed"); }
  }

  private async Task RecoverFromDestroyedSessionAsync(CancellationToken ct = default)
  {
    var sessions = await ListSessionsAsync(ct).ConfigureAwait(false);
    var next = sessions.FirstOrDefault();
    if (next is not null)
    {
      await SelectSessionAsync(next.Id, ct).ConfigureAwait(false);
      return;
    }
    Volatile.Write(ref _sessionId, null);
    ClearActiveBlock("会话已关闭");
    EmitEmptyView(null);
  }

  // 用 flavor 而不是 creator 来创建 block；shell flavor 接受 options.cwd / options.shell。
  public static JsonObject ShellBlock(string? flavor = null, string? shellPath = null)
  {
    var block = new JsonObject { ["flavor"] = string.IsNullOrEmpty(flavor) ? RexJson.TerminalShellFlavor : flavor };
    if (!string.IsNullOrEmpty(flavor)) return block;
    var options = new JsonObject();
    var cwd = CommonSettings.ResolveDefaultFolder();
    if (cwd.Length > 0) options["cwd"] = cwd;
    string shell = string.IsNullOrEmpty(shellPath)
      ? ShellCatalog.ResolveStartupShellPath() ?? string.Empty
      : shellPath;
    if (shell.Length > 0) options["shell"] = shell;
    if (options.Count > 0) block["options"] = options;
    return block;
  }

  public Task<string?> CreateSessionAsync(CancellationToken ct = default) =>
    CreateSessionAsync(null, ct);

  public async Task<string?> CreateSessionAsync(string? shellPath, CancellationToken ct = default)
  {
    ThrowIfDisposed();
    try
    {
      // Create the session WITH its first shell window in one call. Creating an empty
      // session and relying on a follow-up session.new_window left a blank session
      // (and a global debounce blocked creating a second one right away).
      var result = await _control.CallOrderedAsync("session.create",
        new JsonObject
        {
          ["initial_windows"] = new JsonArray(new JsonObject
          {
            ["layout"] = new JsonObject
            {
              ["block"] = ShellBlock(shellPath: shellPath),
            },
          }),
        }, ct).ConfigureAwait(false);
      var sid = GetString(result, "session_id");
      if (string.IsNullOrEmpty(sid)) return null;
      Volatile.Write(ref _sessionId, sid);
      // session.create does not attach the connection to the new session.
      await _control.CallOrderedAsync("session.attach",
        new JsonObject { ["session_id"] = sid }, ct).ConfigureAwait(false);
      await RefreshViewAndRebindAsync(ct).ConfigureAwait(false);
      ReportState("");
      return sid;
    }
    catch { return null; }
  }

  public Task<string?> NewWindowAsync(CancellationToken ct = default) =>
    NewWindowAsync(null, ct);

  public async Task<string?> NewWindowAsync(string? shellPath, CancellationToken ct = default)
  {
    ThrowIfDisposed();
    if (Volatile.Read(ref _sessionId) is null)
    {
      await CreateSessionAsync(shellPath, ct).ConfigureAwait(false);
      return null;
    }
    var sid = RequireSession();
    try
    {
      var result = await _control.CallOrderedAsync("session.new_window", new JsonObject
      {
        ["session_id"] = sid,
        ["layout"] = new JsonObject
        {
          ["block"] = ShellBlock(shellPath: shellPath),
        },
      }, ct).ConfigureAwait(false);
      var id = GetString(result, "window_id");
      await RefreshViewAndRebindAsync(ct).ConfigureAwait(false);
      return id;
    }
    catch { return null; }
  }

  public async Task CloseWindowAsync(string windowId, bool destroyEmptySession = true, bool keepUndo = true, CancellationToken ct = default)
  {
    ThrowIfDisposed();
    var sid = RequireSession();
    bool wasLastWindow = EmitOptimisticWindowRemoved(sid, windowId);

    try
    {
      await _control.CallOrderedAsync("session.close_window", new JsonObject
      {
        ["session_id"] = sid,
        ["window_id"] = windowId,
        ["undoable_for_secs"] = keepUndo ? CommonSettings.ResolveUndoCloseSeconds() : 0,
      }, ct).ConfigureAwait(false);

      if (!destroyEmptySession)
      {
        // 保留空 session：刷新视图但不自动补建标签页，让上层显示 Empty Session 页面。
        await RefreshViewAndRebindAsync(ct, force: true, allowAutoCreateWindow: false).ConfigureAwait(false);
        return;
      }

      // Closing the last window of a session closes the session group as well instead of
      // leaving an empty session behind (or auto-recreating a shell tab).
      if (wasLastWindow)
      {
        await CloseSessionAsync(sid, ct, keepUndo: false).ConfigureAwait(false);
        return;
      }
      await RefreshViewAndRebindAsync(ct).ConfigureAwait(false);
    }
    catch { }
  }

  // 关闭前把窗口从当前视图与各会话目录里滤掉并立即广播；返回该窗口是否是会话的最后一个。
  bool EmitOptimisticWindowRemoved(string sid, string windowId)
  {
    bool wasLast = false;
    lock (_viewGate)
    {
      var current = _lastEmittedView;
      if (current is not null && string.Equals(current.SessionId, sid, StringComparison.Ordinal))
      {
        wasLast = current.Windows.Count == 1 &&
          string.Equals(current.Windows[0].Id, windowId, StringComparison.Ordinal);
        var windows = current.Windows.Where(w => !string.Equals(w.Id, windowId, StringComparison.Ordinal)).ToList();
        var sessions = UpdateSessionEntry(sid, current.Label, current.ActiveWindowId == windowId ? null : current.ActiveWindowId, windows);
        _lastEmittedView = new RexSessionInfo(current.Label,
          current.ActiveWindowId == windowId ? null : current.ActiveWindowId, windows, sessions, current.SessionId);
        try { SessionViewChanged?.Invoke(_lastEmittedView); } catch { }
        try { SessionListChanged?.Invoke(sessions); } catch { }
      }
    }
    if (string.Equals(windowId, Volatile.Read(ref _activeWindowId), StringComparison.Ordinal))
      Volatile.Write(ref _activeWindowId, null);
    return wasLast;
  }

  public async Task NewSplitAsync(string direction, CancellationToken ct = default)
  {
    ThrowIfDisposed();
    var sid = RequireSession();
    string axis;
    string side;
    switch (direction)
    {
      case "vertical":
      case "down": axis = "vertical"; side = "after"; break;
      case "up": axis = "vertical"; side = "before"; break;
      case "left": axis = "horizontal"; side = "before"; break;
      case "horizontal":
      case "right":
      default: axis = "horizontal"; side = "after"; break;
    }
    try
    {
      await _control.CallOrderedAsync("session.new_split", new JsonObject
      {
        ["session_id"] = sid,
        ["direction"] = axis,
        ["side"] = side,
        ["focus"] = true,
        ["layout"] = new JsonObject
        {
          ["block"] = ShellBlock(),
        },
      }, ct).ConfigureAwait(false);
      await RefreshViewAndRebindAsync(ct).ConfigureAwait(false);
    }
    catch { }
  }

  public async Task FocusDirectionAsync(string direction, CancellationToken ct = default)
  {
    ThrowIfDisposed();
    var sid = RequireSession();
    try
    {
      await _control.CallOrderedAsync("session.focus_direction", new JsonObject
      {
        ["session_id"] = sid,
        ["direction"] = direction,
        ["wrap"] = true,
      }, ct).ConfigureAwait(false);
      await RefreshViewAndRebindAsync(ct).ConfigureAwait(false);
    }
    catch { }
  }

  public async Task<bool> FocusNextBlockAsync(bool previous = false, CancellationToken ct = default)
  {
    ThrowIfDisposed();
    var sid = RequireSession();
    try
    {
      await _control.CallOrderedAsync(
        previous ? "session.focus_previous_pane" : "session.focus_next_pane",
        new JsonObject { ["session_id"] = sid, ["wrap"] = true }, ct).ConfigureAwait(false);
      await RefreshViewAndRebindAsync(ct).ConfigureAwait(false);
      return true;
    }
    catch { return false; }
  }

  public async Task CloseBlockAsync(string blockId, bool undoable = true, CancellationToken ct = default)
  {
    ThrowIfDisposed();
    if (string.IsNullOrEmpty(blockId)) return;
    var sid = RequireSession();
    try
    {
      await _control.CallOrderedAsync("block.close", new JsonObject
      {
        ["session_id"] = sid,
        ["block_id"] = blockId,
        ["undoable_for_secs"] = undoable ? CommonSettings.ResolveUndoCloseSeconds() : 0,
      }, ct).ConfigureAwait(false);
      _details.TryRemove(blockId, out _);
      RemoveStream(blockId);
      await RefreshViewAndRebindAsync(ct).ConfigureAwait(false);
    }
    catch { }
  }

  public async Task ClearTerminalAsync(string blockId, CancellationToken ct = default)
  {
    ThrowIfDisposed();
    if (string.IsNullOrEmpty(blockId)) return;
    var sid = RequireSession();
    try
    {
      await _control.CallOrderedAsync("com.superlogical.terminal.clear", new JsonObject
      {
        ["session_id"] = sid,
        ["block_id"] = blockId,
        ["args"] = new JsonObject(),
      }, ct).ConfigureAwait(false);
      await RefreshViewCoreAsync(ct).ConfigureAwait(false);
    }
    catch { }
  }

  public async Task ResetTerminalAsync(string blockId, CancellationToken ct = default)
  {
    ThrowIfDisposed();
    if (string.IsNullOrEmpty(blockId)) return;
    var sid = RequireSession();
    try
    {
      await _control.CallOrderedAsync("com.superlogical.terminal.reset", new JsonObject
      {
        ["session_id"] = sid,
        ["block_id"] = blockId,
        ["args"] = new JsonObject(),
      }, ct).ConfigureAwait(false);
      await RefreshViewCoreAsync(ct).ConfigureAwait(false);
    }
    catch { }
  }

  public async Task<bool> FocusBlockAsync(string blockId, CancellationToken ct = default)
  {
    ThrowIfDisposed();
    if (string.IsNullOrEmpty(blockId)) return false;
    var sid = RequireSession();
    try
    {
      await _control.CallOrderedAsync("session.focus_block", new JsonObject
      {
        ["session_id"] = sid,
        ["block_id"] = blockId,
      }, ct).ConfigureAwait(false);
      Volatile.Write(ref _blockId, blockId);
      await RefreshViewAndRebindAsync(ct).ConfigureAwait(false);
      return true;
    }
    catch { return false; }
  }

  public async Task<bool> ResizeBlockAsync(string sessionId, string beforeBlockId, string afterBlockId,
    string direction, double ratio, CancellationToken ct = default)
  {
    ThrowIfDisposed();
    if (string.IsNullOrEmpty(beforeBlockId) || string.IsNullOrEmpty(afterBlockId)) return false;
    try
    {
      string sid = string.IsNullOrEmpty(sessionId) ? RequireSession() : sessionId;
      await _control.CallOrderedAsync("session.resize_pane", new JsonObject
      {
        ["session_id"] = sid,
        ["before_block_id"] = beforeBlockId,
        ["after_block_id"] = afterBlockId,
        ["direction"] = string.Equals(direction, "vertical", StringComparison.OrdinalIgnoreCase)
          ? "vertical" : "horizontal",
        ["ratio"] = Math.Clamp(ratio, 0.01, 0.99),
      }, ct).ConfigureAwait(false);
      await RefreshViewCoreAsync(ct).ConfigureAwait(false);
      return true;
    }
    catch { return false; }
  }

  public async Task<bool> ZoomBlockAsync(string? blockId = null, bool? zoom = null, CancellationToken ct = default)
  {
    ThrowIfDisposed();
    var sid = RequireSession();
    try
    {
      var payload = new JsonObject { ["session_id"] = sid };
      if (!string.IsNullOrEmpty(blockId)) payload["block_id"] = blockId;
      if (zoom.HasValue) payload["zoom"] = zoom.Value;
      await _control.CallOrderedAsync("session.zoom_block", payload, ct).ConfigureAwait(false);
      if (!string.IsNullOrEmpty(blockId)) Volatile.Write(ref _blockId, blockId);
      await RefreshViewAndRebindAsync(ct).ConfigureAwait(false);
      return true;
    }
    catch { return false; }
  }

  public async Task<bool> SwapBlocksAsync(string blockId, string otherBlockId, CancellationToken ct = default)
  {
    ThrowIfDisposed();
    if (string.IsNullOrEmpty(blockId) || string.IsNullOrEmpty(otherBlockId)) return false;
    var sid = RequireSession();
    try
    {
      await _control.CallOrderedAsync("session.swap_blocks", new JsonObject
      {
        ["session_id"] = sid,
        ["block_id"] = blockId,
        ["other_block_id"] = otherBlockId,
      }, ct).ConfigureAwait(false);
      await RefreshViewAndRebindAsync(ct).ConfigureAwait(false);
      return true;
    }
    catch { return false; }
  }

  public async Task<bool> MoveBlockAsync(string blockId, string anchorBlockId, string side, string direction,
    double ratio = 0.5, CancellationToken ct = default)
  {
    ThrowIfDisposed();
    if (string.IsNullOrEmpty(blockId) || string.IsNullOrEmpty(anchorBlockId)) return false;
    var sid = RequireSession();
    try
    {
      await _control.CallOrderedAsync("session.move_block", new JsonObject
      {
        ["session_id"] = sid,
        ["block_id"] = blockId,
        ["anchor_block_id"] = anchorBlockId,
        ["side"] = string.Equals(side, "before", StringComparison.OrdinalIgnoreCase) ? "before" : "after",
        ["direction"] = string.Equals(direction, "vertical", StringComparison.OrdinalIgnoreCase)
          ? "vertical" : "horizontal",
        ["ratio"] = Math.Clamp(ratio, 0.01, 0.99),
      }, ct).ConfigureAwait(false);
      await RefreshViewAndRebindAsync(ct).ConfigureAwait(false);
      return true;
    }
    catch { return false; }
  }

  private static JsonArray BoundsArray(double x, double y, double w, double h)
  {
    var arr = new JsonArray();
    arr.Add((JsonNode?)JsonValue.Create(x));
    arr.Add((JsonNode?)JsonValue.Create(y));
    arr.Add((JsonNode?)JsonValue.Create(w));
    arr.Add((JsonNode?)JsonValue.Create(h));
    return arr;
  }

  public async Task<string?> NewLayerAsync(double x, double y, double w, double h,
    string? flavor = null, bool focus = true, CancellationToken ct = default)
  {
    ThrowIfDisposed();
    var sid = RequireSession();
    try
    {
      var result = await _control.CallOrderedAsync("session.new_layer", new JsonObject
      {
        ["session_id"] = sid,
        ["bounds"] = BoundsArray(x, y, w, h),
        ["layout"] = new JsonObject
        {
          ["block"] = ShellBlock(flavor),
        },
        ["focus"] = focus,
      }, ct).ConfigureAwait(false);
      await RefreshViewAndRebindAsync(ct).ConfigureAwait(false);
      return GetString(result, "layer_id");
    }
    catch { return null; }
  }

  public async Task<string?> LayerBlockAsync(string blockId, double x, double y, double w, double h,
    CancellationToken ct = default)
  {
    ThrowIfDisposed();
    if (string.IsNullOrEmpty(blockId)) return null;
    var sid = RequireSession();
    try
    {
      var result = await _control.CallOrderedAsync("session.float_block", new JsonObject
      {
        ["session_id"] = sid,
        ["block_id"] = blockId,
        ["bounds"] = BoundsArray(x, y, w, h),
      }, ct).ConfigureAwait(false);
      await RefreshViewAndRebindAsync(ct).ConfigureAwait(false);
      return GetString(result, "layer_id");
    }
    catch { return null; }
  }

  public async Task<bool> ResizeLayerAsync(string layerId, double x, double y, double w, double h,
    CancellationToken ct = default)
  {
    ThrowIfDisposed();
    if (string.IsNullOrEmpty(layerId)) return false;
    var sid = RequireSession();
    try
    {
      await _control.CallOrderedAsync("session.resize_layer", new JsonObject
      {
        ["session_id"] = sid,
        ["layer_id"] = layerId,
        ["bounds"] = BoundsArray(x, y, w, h),
      }, ct).ConfigureAwait(false);
      await RefreshViewAndRebindAsync(ct).ConfigureAwait(false);
      return true;
    }
    catch { return false; }
  }

  public async Task<bool> SetLayerStateAsync(string layerId, bool minimized, bool focus = false,
    CancellationToken ct = default)
  {
    ThrowIfDisposed();
    if (string.IsNullOrEmpty(layerId)) return false;
    var sid = RequireSession();
    try
    {
      var payload = new JsonObject
      {
        ["session_id"] = sid,
        ["layer_id"] = layerId,
        ["state"] = minimized ? "minimized" : "normal",
      };
      if (focus) payload["focus"] = true;
      await _control.CallOrderedAsync("session.set_layer_state", payload, ct).ConfigureAwait(false);
      await RefreshViewAndRebindAsync(ct).ConfigureAwait(false);
      return true;
    }
    catch { return false; }
  }

  public async Task<bool> CloseLayerAsync(string layerId, CancellationToken ct = default)
  {
    ThrowIfDisposed();
    if (string.IsNullOrEmpty(layerId)) return false;
    var sid = RequireSession();
    try
    {
      await _control.CallOrderedAsync("session.close_layer", new JsonObject
      {
        ["session_id"] = sid,
        ["layer_id"] = layerId,
      }, ct).ConfigureAwait(false);
      await RefreshViewAndRebindAsync(ct).ConfigureAwait(false);
      return true;
    }
    catch { return false; }
  }

  public Task<bool> RaiseLayerAsync(string layerId, string? relativeLayerId = null, CancellationToken ct = default) =>
    ReorderLayerAsync("session.raise_layer", layerId, relativeLayerId, ct);

  public Task<bool> LowerLayerAsync(string layerId, string? relativeLayerId = null, CancellationToken ct = default) =>
    ReorderLayerAsync("session.lower_layer", layerId, relativeLayerId, ct);

  private async Task<bool> ReorderLayerAsync(string method, string layerId, string? relativeLayerId, CancellationToken ct)
  {
    ThrowIfDisposed();
    if (string.IsNullOrEmpty(layerId)) return false;
    var sid = RequireSession();
    try
    {
      var payload = new JsonObject
      {
        ["session_id"] = sid,
        ["layer_id"] = layerId,
      };
      if (!string.IsNullOrEmpty(relativeLayerId)) payload["relative_layer_id"] = relativeLayerId;
      await _control.CallOrderedAsync(method, payload, ct).ConfigureAwait(false);
      await RefreshViewAndRebindAsync(ct).ConfigureAwait(false);
      return true;
    }
    catch { return false; }
  }

  public async Task UndoCloseAsync(CancellationToken ct = default)
  {
    ThrowIfDisposed();
    try
    {
      await _control.CallOrderedAsync("client.undo_close", new JsonObject(), ct).ConfigureAwait(false);
      await RefreshViewAndRebindAsync(ct).ConfigureAwait(false);
    }
    catch { }
  }

  public Task RefreshViewAsync(CancellationToken ct = default) => RefreshViewCoreAsync(ct);

  public void PublishCurrentState()
  {
    IReadOnlyList<RexSessionEntryInfo> sessions;
    lock (_sessionsGate) sessions = _sessions;
    try { SessionListChanged?.Invoke(sessions); } catch { }
    RexSessionInfo? view;
    lock (_viewGate) view = _lastEmittedView;
    if (view is not null)
    {
      try { SessionViewChanged?.Invoke(view); } catch { }
    }
  }

  // ─────────────────────────── Service-level objects: sessions ───────────────────────────

  private static IReadOnlyList<RexSessionEntryInfo> ParseSessions(JsonElement? result)
  {
    var list = new List<RexSessionEntryInfo>();
    if (result is not JsonElement el || el.ValueKind != JsonValueKind.Object) return list;
    if (!el.TryGetProperty("sessions", out var arr) || arr.ValueKind != JsonValueKind.Array) return list;
    foreach (var item in arr.EnumerateArray())
    {
      if (item.ValueKind != JsonValueKind.Object) continue;
      var id = GetString(item, "session_id");
      var label = GetString(item, "label");
      if (!string.IsNullOrEmpty(id))
        list.Add(new RexSessionEntryInfo(id!, string.IsNullOrEmpty(label) ? id! : label!));
    }
    return list;
  }

  private void PublishSessions(IReadOnlyList<RexSessionEntryInfo> sessions)
  {
    IReadOnlyList<RexSessionEntryInfo> published;
    lock (_sessionsGate)
    {
      var previous = _sessions;
      var merged = new List<RexSessionEntryInfo>(sessions.Count);
      foreach (var s in sessions)
      {
        RexSessionEntryInfo? old = null;
        foreach (var p in previous)
          if (string.Equals(p.Id, s.Id, StringComparison.Ordinal)) { old = p; break; }
        merged.Add(old is null ? s : s with { Windows = old.Windows, ActiveWindowId = old.ActiveWindowId });
      }
      _sessions = merged;
      published = _sessions;
    }
    try { SessionListChanged?.Invoke(published); } catch { }
    // Populate the sidebar's other session groups, then refresh the attached session's view.
    _ = RefreshOtherSessionViewsAsync(_lifetime.Token);
    _ = RefreshViewCoreAsync();
  }

  public async Task<IReadOnlyList<RexSessionEntryInfo>> ListSessionsAsync(CancellationToken ct = default)
  {
    ThrowIfDisposed();
    try
    {
      var result = await _control.CallAsync("session.list", new JsonObject(), ct).ConfigureAwait(false);
      var sessions = ParseSessions(result);
      PublishSessions(sessions);
      return sessions;
    }
    catch { return _sessions; }
  }

  public async Task<bool> SelectSessionAsync(string sessionId, CancellationToken ct = default)
  {
    ThrowIfDisposed();
    if (string.IsNullOrEmpty(sessionId)) return false;
    try
    {
      // session.attach starts receiving this session's events and returns its view.
      await _control.CallAsync("session.attach",
        new JsonObject { ["session_id"] = sessionId }, ct).ConfigureAwait(false);
      FocusOperation? stale;
      lock (_focusGate) { stale = _pendingFocus; _pendingFocus = null; }
      stale?.Confirmed.TrySetResult(false);
      Volatile.Write(ref _sessionId, sessionId);
      // 切会话必须强制重读：目标会话的 revision 通常小于当前会话，不能沿用去重判断。
      await RefreshViewAndRebindAsync(ct, force: true).ConfigureAwait(false);
      try { SessionListChanged?.Invoke(_sessions); } catch { }
      ReportState("");
      return true;
    }
    catch { return false; }
  }

  public async Task<bool> RenameSessionAsync(string sessionId, string label, CancellationToken ct = default)
  {
    ThrowIfDisposed();
    try
    {
      await _control.CallOrderedAsync("session.set_label", new JsonObject
      {
        ["session_id"] = sessionId,
        ["label"] = label,
      }, ct).ConfigureAwait(false);
      await ListSessionsAsync(ct).ConfigureAwait(false);
      return true;
    }
    catch { return false; }
  }

  public async Task<bool> CloseSessionAsync(string sessionId, CancellationToken ct = default, bool keepUndo = true)
  {
    ThrowIfDisposed();
    try
    {
      // 乐观移除：先从本地目录滤掉该会话并广播，销毁 RPC 异步对账。
      EmitOptimisticSessionRemoved(sessionId);
      await _control.CallOrderedAsync("session.destroy", new JsonObject
      {
        ["session_id"] = sessionId,
        ["undoable_for_secs"] = keepUndo ? CommonSettings.ResolveUndoCloseSeconds() : 0,
      }, ct).ConfigureAwait(false);
      await ListSessionsAsync(ct).ConfigureAwait(false);
      if (Volatile.Read(ref _sessionId) == sessionId)
      {
        var next = _sessions.FirstOrDefault();
        if (next is not null) await SelectSessionAsync(next.Id, ct).ConfigureAwait(false);
        else { Volatile.Write(ref _sessionId, null); ClearActiveBlock("会话已关闭"); EmitEmptyView(null); }
      }
      return true;
    }
    catch { return false; }
  }

  // 销毁会话前先把它从本地会话目录滤掉并立即广播；界面随即更新，不等 RPC 返回。
  void EmitOptimisticSessionRemoved(string sessionId)
  {
    lock (_sessionsGate)
    {
      if (_sessions.All(s => !string.Equals(s.Id, sessionId, StringComparison.Ordinal))) return;
      _sessions = _sessions.Where(s => !string.Equals(s.Id, sessionId, StringComparison.Ordinal)).ToList();
      try { SessionListChanged?.Invoke(_sessions); } catch { }
    }
    lock (_viewGate)
    {
      var current = _lastEmittedView;
      if (current is not null && string.Equals(current.SessionId, sessionId, StringComparison.Ordinal))
      {
        _lastEmittedView = new RexSessionInfo(current.Label, null, [], _sessions, current.SessionId);
        try { SessionViewChanged?.Invoke(_lastEmittedView); } catch { }
      }
    }
  }

  // ─────────────────────────── Service-level objects: hosts ───────────────────────────

  private static IReadOnlyList<RexHostInfo> ParseHosts(JsonElement? result)
  {
    var list = new List<RexHostInfo>();
    if (result is not JsonElement el || el.ValueKind != JsonValueKind.Object) return list;
    if (!el.TryGetProperty("hosts", out var arr) || arr.ValueKind != JsonValueKind.Array) return list;
    foreach (var item in arr.EnumerateArray())
    {
      if (item.ValueKind != JsonValueKind.Object) continue;
      var id = GetString(item, "id");
      var label = GetString(item, "label");
      var endpoints = new List<string>();
      if (item.TryGetProperty("endpoints", out var eps) && eps.ValueKind == JsonValueKind.Array)
        foreach (var ep in eps.EnumerateArray())
          if (ep.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(ep.GetString()))
            endpoints.Add(ep.GetString()!);
      if (!string.IsNullOrEmpty(id))
        list.Add(new RexHostInfo(id!, string.IsNullOrEmpty(label) ? id! : label!, endpoints,
          GetString(item, "host_id"), GetString(item, "icon"), GetString(item, "source")));
    }
    return list;
  }

  private void PublishHosts(IReadOnlyList<RexHostInfo> hosts)
  {
    _hosts = hosts;
    HostCatalog.Update(hosts);
    try { HostListChanged?.Invoke(hosts); } catch { }
  }

  public async Task<IReadOnlyList<RexHostInfo>> ListHostsAsync(CancellationToken ct = default)
  {
    ThrowIfDisposed();
    try
    {
      var result = await _control.CallAsync("hosts.list", new JsonObject(), ct).ConfigureAwait(false);
      var hosts = ParseHosts(result);
      PublishHosts(hosts);
      return hosts;
    }
    catch { return _hosts; }
  }

  public async Task<bool> PutHostAsync(string? id, string label, IReadOnlyList<string> endpoints,
    CancellationToken ct = default)
  {
    ThrowIfDisposed();
    if (string.IsNullOrWhiteSpace(label) || endpoints.Count == 0) return false;
    try
    {
      var arr = new JsonArray(endpoints.Select(e => (JsonNode?)JsonValue.Create(e)).ToArray());
      var host = new JsonObject { ["label"] = label.Trim(), ["endpoints"] = arr };
      if (!string.IsNullOrEmpty(id)) host["id"] = id;
      await _control.CallOrderedAsync("hosts.put", new JsonObject { ["host"] = host }, ct)
        .ConfigureAwait(false);
      await ListHostsAsync(ct).ConfigureAwait(false);
      return true;
    }
    catch { return false; }
  }

  public async Task<bool> RemoveHostAsync(string id, CancellationToken ct = default)
  {
    ThrowIfDisposed();
    if (string.IsNullOrEmpty(id)) return false;
    try
    {
      await _control.CallOrderedAsync("hosts.remove", new JsonObject { ["id"] = id }, ct)
        .ConfigureAwait(false);
      await ListHostsAsync(ct).ConfigureAwait(false);
      return true;
    }
    catch { return false; }
  }

  // ─────────────────────────── Tabs / windows (multi-tab editing) ───────────────────────────

  public async Task<bool> RenameWindowAsync(string windowId, string label, CancellationToken ct = default)
  {
    ThrowIfDisposed();
    var sid = Volatile.Read(ref _sessionId);
    if (sid is null || string.IsNullOrEmpty(windowId)) return false;
    try
    {
      await _control.CallOrderedAsync("session.set_window_label", new JsonObject
      {
        ["session_id"] = sid,
        ["window_id"] = windowId,
        ["label"] = label,
      }, ct).ConfigureAwait(false);
      await RefreshViewCoreAsync(ct).ConfigureAwait(false);
      return true;
    }
    catch { return false; }
  }

  public async Task<bool> MoveSessionAsync(string sessionId, string? beforeSessionId, CancellationToken ct = default)
  {
    ThrowIfDisposed();
    if (string.IsNullOrEmpty(sessionId)) return false;
    try
    {
      var payload = new JsonObject { ["session_id"] = sessionId };
      if (!string.IsNullOrEmpty(beforeSessionId)) payload["before_session_id"] = beforeSessionId;
      await _control.CallOrderedAsync("session.move", payload, ct).ConfigureAwait(false);
      await ListSessionsAsync(ct).ConfigureAwait(false);
      return true;
    }
    catch { return false; }
  }

  public Task<bool> MoveWindowAsync(string windowId, string? beforeWindowId, CancellationToken ct = default)
    => MoveWindowAsync(Volatile.Read(ref _sessionId) ?? string.Empty, windowId, beforeWindowId, ct);

  public async Task<bool> MoveWindowAsync(string sessionId, string windowId, string? beforeWindowId, CancellationToken ct = default)
  {
    ThrowIfDisposed();
    if (string.IsNullOrEmpty(sessionId) || string.IsNullOrEmpty(windowId)) return false;
    try
    {
      var payload = new JsonObject { ["session_id"] = sessionId, ["window_id"] = windowId };
      if (!string.IsNullOrEmpty(beforeWindowId)) payload["before_window_id"] = beforeWindowId;
      await _control.CallOrderedAsync("session.move_window", payload, ct).ConfigureAwait(false);
      if (string.Equals(sessionId, Volatile.Read(ref _sessionId), StringComparison.Ordinal))
        await RefreshViewCoreAsync(ct).ConfigureAwait(false);
      else
        await RefreshSessionViewAsync(sessionId, ct).ConfigureAwait(false);
      return true;
    }
    catch { return false; }
  }

  public async Task<bool> CloseOtherWindowsAsync(string keepWindowId, CancellationToken ct = default)
  {
    ThrowIfDisposed();
    var sid = Volatile.Read(ref _sessionId);
    if (sid is null || string.IsNullOrEmpty(keepWindowId)) return false;
    try
    {
      var result = await _control.CallAsync("session.view", new JsonObject { ["session_id"] = sid }, ct)
        .ConfigureAwait(false);
      var view = RexJson.Deserialize(result, RexJsonContext.Default.RexSessionView);
      if (view?.Windows is null) return false;
      foreach (var w in view.Windows)
      {
        if (string.IsNullOrEmpty(w.WindowId) || w.WindowId == keepWindowId) continue;
        await _control.CallOrderedAsync("session.close_window", new JsonObject
        {
          ["session_id"] = sid,
          ["window_id"] = w.WindowId,
          ["undoable_for_secs"] = CommonSettings.ResolveUndoCloseSeconds(),
        }, ct).ConfigureAwait(false);
      }
      await RefreshViewCoreAsync(ct).ConfigureAwait(false);
      return true;
    }
    catch { return false; }
  }

  // ─────────────────────────── OSC 7501 program status ───────────────────────────

  public async Task<IReadOnlyList<RexProgramStatusRecord>> GetProgramStatusAsync(string blockId,
    CancellationToken ct = default)
  {
    ThrowIfDisposed();
    var sid = Volatile.Read(ref _sessionId);
    if (sid is null || string.IsNullOrEmpty(blockId)) return Array.Empty<RexProgramStatusRecord>();
    try
    {
      var result = await BlockMethodAsync(sid, blockId, "program_status", ct).ConfigureAwait(false);
      return ProgramStatusCatalog.ParseRecords(result);
    }
    catch { return Array.Empty<RexProgramStatusRecord>(); }
  }

  // event_scope="all" 订阅所有会话及 block_event（OSC 7501）。
  public async Task SubscribeActivityAsync(CancellationToken ct = default)
  {
    ThrowIfDisposed();
    try
    {
      var result = await _control.CallAsync("session.attach_all",
        new JsonObject { ["event_scope"] = "all" }, ct).ConfigureAwait(false);
      var sessions = ParseSessions(result);
      if (sessions.Count > 0) PublishSessions(sessions);
      else await ListSessionsAsync(ct).ConfigureAwait(false);
      await ListHostsAsync(ct).ConfigureAwait(false);
    }
    catch { }
  }

  private async Task EmitActivityAsync(string? blockId, string? windowId, CancellationToken ct = default)
  {
    var records = string.IsNullOrEmpty(blockId)
      ? Array.Empty<RexProgramStatusRecord>()
      : await GetProgramStatusAsync(blockId!, ct).ConfigureAwait(false);
    var tone = ProgramStatusCatalog.ToneOf(records);
    var brief = ProgramStatusCatalog.BriefOf(records);
    var state = new RexActivityState(blockId, windowId, Volatile.Read(ref _sessionId), records, tone, brief);
    try { ActivityChanged?.Invoke(state); } catch { }
  }

  public Task ResizeAsync(int cols, int rows, int cellWidthPx, int cellHeightPx, CancellationToken ct = default)
    => ResizeBlockAsync(RequireBlock(), cols, rows, cellWidthPx, cellHeightPx, ct);

  public async Task ResizeBlockAsync(string blockId, int cols, int rows, int cellWidthPx, int cellHeightPx,
    CancellationToken ct = default)
  {
    ThrowIfDisposed();
    if (string.IsNullOrEmpty(blockId)) return;
    var sid = RequireSession();
    int c = Math.Clamp(cols, 1, 65535);
    int r = Math.Clamp(rows, 1, 65535);
    int w = Math.Clamp(cellWidthPx, 1, 65535);
    int h = Math.Clamp(cellHeightPx, 1, 65535);

    // Claim ownership first so the requested terminal size applies immediately.
    await _control.CallOrderedAsync("session.own_block", new JsonObject
    {
      ["session_id"] = sid,
      ["block_ids"] = new JsonArray(JsonValue.Create(blockId)),
      ["mode"] = "take",
    }, ct).ConfigureAwait(false);

    await _control.CallAsync("com.superlogical.terminal.resize", new JsonObject
    {
      ["session_id"] = sid,
      ["block_id"] = blockId,
      ["args"] = new JsonObject
      {
        ["columns"] = c,
        ["rows"] = r,
        ["cell_width_px"] = w,
        ["cell_height_px"] = h,
      },
    }, ct).ConfigureAwait(false);

    var size = new RexTerminalGridSize(c, r, w, h);
    BlockStream? stream = null;
    lock (_streamsGate) _streams.TryGetValue(blockId, out stream);
    if (stream is not null) stream.GridSize = size;
    try { BlockGridSizeChanged?.Invoke(blockId, size); } catch { }
    if (blockId == Volatile.Read(ref _blockId))
    {
      _gridSize = size;
      try { GridSizeChanged?.Invoke(size); } catch { }
    }
  }

  public Task SetThemeAsync(bool dark, CancellationToken ct = default)
    => SetBlockThemeAsync(RequireBlock(), dark, ct);

  public async Task SetBlockThemeAsync(string blockId, bool dark, CancellationToken ct = default)
  {
    ThrowIfDisposed();
    if (string.IsNullOrEmpty(blockId)) return;
    var sid = RequireSession();
    string scheme = dark ? "dark" : "light";
    string fg = dark ? "d6deeb" : "1f2937";
    string bg = dark ? "011627" : "ffffff";
    string cursor = dark ? "80a4c2" : "2563eb";

    await _control.CallAsync("com.superlogical.terminal.set_theme", new JsonObject
    {
      ["session_id"] = sid,
      ["block_id"] = blockId,
      ["args"] = new JsonObject
      {
        ["scheme"] = scheme,
        ["foreground"] = fg,
        ["background"] = bg,
        ["cursor"] = cursor,
      },
    }, ct).ConfigureAwait(false);

    var colors = new RexTerminalColors(fg, bg, cursor, scheme);
    BlockStream? stream = null;
    lock (_streamsGate) _streams.TryGetValue(blockId, out stream);
    if (stream is not null) stream.Colors = colors;
    try { BlockColorsChanged?.Invoke(blockId, colors); } catch { }
    if (blockId == Volatile.Read(ref _blockId))
    {
      _colors = colors;
      try { ColorsChanged?.Invoke(colors); } catch { }
    }
  }

  public RexTerminalGridSize? GridSize => _gridSize;

  public RexTerminalColors? Colors => _colors;

  private string RequireSession()
    => Volatile.Read(ref _sessionId) ?? throw new InvalidOperationException("Rex session is not connected.");

  private string RequireBlock()
    => Volatile.Read(ref _blockId) ?? throw new InvalidOperationException("No active Rex terminal block.");

  private void OnControlStateChanged(RexConnectionState state, string detail)
  {
    _controlState = state;
    ReportState(detail);
  }

  // 对外状态代表 /api/control 连接；/api/data 只是子状态，
  // 没有块或块关闭导致的流结束都不能报成“已断开”。
  private RexConnectionState AggregateState()
  {
    var control = _controlState;
    if (control != RexConnectionState.Connected) return control;
    if (Volatile.Read(ref _blockId) is null) return RexConnectionState.Connected;
    if (_dataState == RexConnectionState.Error) return RexConnectionState.Error;
    if (_dataState == RexConnectionState.Reconnecting) return RexConnectionState.Reconnecting;
    return RexConnectionState.Connected;
  }

  // ─────────────────────────── Server settings (local Rex service) ───────────────────────────

  public async Task<JsonElement?> ServerStatusAsync(CancellationToken ct = default)
  {
    ThrowIfDisposed();
    var result = await _control.CallAsync("server.status", new JsonObject(), ct).ConfigureAwait(false);
    ServerCatalog.PublishStatus(result);
    return result;
  }

  public async Task<JsonElement?> ServerVersionAsync(CancellationToken ct = default)
  {
    ThrowIfDisposed();
    var result = await _control.CallAsync("server.version", new JsonObject(), ct).ConfigureAwait(false);
    ServerCatalog.PublishVersion(result);
    return result;
  }

  public async Task ServerStopAsync(bool ifIdle = false, CancellationToken ct = default)
  {
    ThrowIfDisposed();
    var payload = new JsonObject();
    if (ifIdle) payload["if_idle"] = true;
    await _control.CallAsync("server.stop", payload, ct).ConfigureAwait(false);
  }

  public async Task<JsonElement?> TailscaleEnableAsync(bool allowTailnetMembers = false,
    CancellationToken ct = default)
  {
    ThrowIfDisposed();
    var result = await _control.CallAsync("server.tailscale.enable",
      new JsonObject { ["allow_tailnet_members"] = allowTailnetMembers }, ct).ConfigureAwait(false);
    PublishTailscale(result);
    return result;
  }

  public async Task<JsonElement?> TailscaleLoginAsync(CancellationToken ct = default)
  {
    ThrowIfDisposed();
    var result = await _control.CallAsync("server.tailscale.login", new JsonObject(), ct).ConfigureAwait(false);
    PublishTailscale(result);
    return result;
  }

  public async Task<JsonElement?> TailscaleLogoutAsync(CancellationToken ct = default)
  {
    ThrowIfDisposed();
    var result = await _control.CallAsync("server.tailscale.logout", new JsonObject(), ct).ConfigureAwait(false);
    PublishTailscale(result);
    return result;
  }

  private static void PublishTailscale(JsonElement? result)
  {
    if (result is JsonElement el && el.ValueKind == JsonValueKind.Object &&
      el.TryGetProperty("tailscale", out var ts) && ts.ValueKind == JsonValueKind.Object)
    {
      ServerCatalog.PublishTailscaleAuthUrl(
        ts.TryGetProperty("auth_url", out var url) && url.ValueKind == JsonValueKind.String
          ? url.GetString() : null);
    }
  }

  private void ReportState(string detail)
  {
    try { StateChanged?.Invoke(AggregateState(), detail); } catch { }
  }

  private void ThrowIfDisposed()
  {
    if (Volatile.Read(ref _disposed) != 0) throw new ObjectDisposedException(nameof(RexSessionClient));
  }

  public async ValueTask DisposeAsync()
  {
    if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
    _lifetime.Cancel();
    List<BlockStream> streams;
    lock (_streamsGate)
    {
      streams = _streams.Values.ToList();
      _streams.Clear();
    }
    foreach (var stream in streams) await DisposeStreamAsync(stream).ConfigureAwait(false);
    await _control.DisposeAsync().ConfigureAwait(false);
    _connectGate.Dispose();
    _lifetime.Dispose();
  }
}
