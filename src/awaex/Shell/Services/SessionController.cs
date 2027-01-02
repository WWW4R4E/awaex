using System;
using awaex.Shell.Interaction;
using awaex.Shell.Models;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using AwAUI.Platform;
using AwAUI.UI;
using awaex.Plugins;
using awaex.Settings;
using awaex.Settings.Catalogs;
using Awaex;
using Awaex.Protocol;

namespace awaex.Shell.Services;

public sealed class TerminalBlock
{
  internal TerminalBlock(string blockId, ITerminalEngine engine, ITerminalCanvas canvas, bool ownsEngine)
  {
    BlockId = blockId;
    Engine = engine;
    Canvas = canvas;
    OwnsEngine = ownsEngine;
  }

  public string BlockId { get; }
  public ITerminalEngine Engine { get; }
  public ITerminalCanvas Canvas { get; }

  public int Cols { get; internal set; }
  public int Rows { get; internal set; }

  // 布局期望的网格尺寸，用于忽略过时的 resize 回显。
  public int RequestedCols { get; internal set; }
  public int RequestedRows { get; internal set; }

  public TerminalFrame? LastFrame { get; internal set; }
  public RexTerminalColors? Colors { get; internal set; }

  public BlockRect Rect { get; internal set; }

  public RexLayerInfo? Layer { get; internal set; }
  public bool IsLayer => Layer is not null;

  public bool Visible { get; internal set; } = true;
  public bool IsFocused { get; internal set; }

  internal bool OwnsEngine { get; }
  internal bool IsPrimary { get; set; }
  internal bool ThemeSent { get; set; }
}

// 每个 block 只保留最新 resize 目标；空 key 表示单终端兜底。
readonly record struct GridTarget(int Cols, int Rows, int CellWidthPx, int CellHeightPx);

// 每个 block 各有本地引擎副本与自绘画布。
// 高频 VT/快照回调合并到 UI 线程派发，协议回调中不写 State<T>。
public sealed class SessionController : IDisposable
{
  readonly Action<Action>? _postToUi;
  readonly Action<Action>? _postDeferredToUi;
  readonly Action<Action>? _postAfterLayout;
  // 缓存 block 的整个引擎与画布：数据流常驻写入，切 tab 只重新挂载，不重建空引擎。
  readonly Dictionary<string, TerminalBlock> _blockCache = new(StringComparer.Ordinal);
  readonly Dictionary<string, byte[]> _pendingSnapshots = new(StringComparer.Ordinal);
  readonly Dictionary<string, TerminalBlock> _blockById = new(StringComparer.Ordinal);
  readonly List<TerminalBlock> _blockList = new();
  IReadOnlyList<DividerRect> _dividers = Array.Empty<DividerRect>();
  readonly object _gate = new();
  readonly object _resizeSendGate = new();
  // 每个 block 最多一个在途 resize，最新目标暂存 _resizePending。
  readonly Dictionary<string, GridTarget> _resizeInFlight = new(StringComparer.Ordinal);
  readonly Dictionary<string, GridTarget> _resizePending = new(StringComparer.Ordinal);
  readonly Queue<WorkItem> _pending = new();
  bool _flushPosted;
  bool _disposed;
  bool _blockEventsSeen;
  long _lastBellAtMs;
  // 宿主提供的 primary 引擎只给首个 block 用一次；后续 tab 必须各自独立，避免 VT 输出串台。
  bool _primaryConsumed;
  string _lastLayoutSignature = string.Empty;

  readonly ITerminalEngine? _primaryEngine;
  readonly ITerminalCanvas? _primaryCanvas;

  RexLayoutNode? _layout;
  IReadOnlyList<RexLayerInfo> _floats = Array.Empty<RexLayerInfo>();
  string? _zoomedBlockId;
  string? _focusedBlockId;
  double _viewportWidth;
  double _viewportHeight;

  int _requestedCols;
  int _requestedRows;
  double _requestedCellWidthPx;
  double _requestedCellHeightPx;
  bool _themeSent;

  public SessionController(AppPreferences preferences, Action<Action>? postToUi = null,
    Action<Action>? postDeferredToUi = null, Action<Action>? postAfterLayout = null,
    ITerminalEngine? primaryEngine = null,
    ITerminalCanvas? primaryCanvas = null)
  {
    _postToUi = postToUi;
    _postDeferredToUi = postDeferredToUi ?? postToUi;
    _postAfterLayout = postAfterLayout ?? _postDeferredToUi;
    Options = CommonSettings.ReadTerminalOptions();
    FontFamily = preferences.FontFamily;
    FontSizePx = preferences.FontSizePx;
    LineHeight = preferences.LineHeight;
    Dark = preferences.Dark;
    Endpoint = preferences.Endpoint;
    CellWidthPx = ComputeCellWidth(FontSizePx);
    CellHeightPx = ComputeCellHeight(FontSizePx, LineHeight);

    _client = AppServices.RexClientFactory?.Invoke();
    _primaryEngine = primaryEngine ?? AppServices.TerminalEngineFactory?.Invoke();
    _primaryCanvas = primaryCanvas ?? AppServices.TerminalCanvasFactory?.Invoke();

    _primaryCanvas?.SetFont(FontFamily, FontSizePx, LineHeight);
    _primaryCanvas?.SetAppearance(CanvasAppearance());
    if (_primaryCanvas is not null)
      _primaryCanvas.CellMetricsChanged += OnCanvasCellMetricsChanged;
    SettingsStore.Changed += OnSettingsChanged;
    ThemePalette.ThemeChanged += OnThemeChanged;
    ApplyThemeToEngines();

    SubscribeClient(_client);

    if (!IsReady)
      EmitState(RexConnectionState.Error, "终端组件未就绪：缺少平台客户端 / 引擎 / 画布工厂");
  }

  IRexSessionClient? _client;
  public IRexSessionClient? Client => _client;

  // 切换活动设备：只把终端事件租约换到目标设备的客户端，原设备的客户端继续在后台保活。
  public void AttachClient(IRexSessionClient? client)
  {
    if (ReferenceEquals(_client, client)) return;
    UnsubscribeClient(_client);
    foreach (var cached in _blockCache.Values) DisposeBlock(cached);
    _blockCache.Clear();
    _pendingSnapshots.Clear();
    _client = client;
    SubscribeClient(_client);
    _themeSent = false;
    _lastViewInfo = null;
    _lastSessionList = null;
    _lastLayoutSignature = string.Empty;
    lock (_resizeSendGate)
    {
      _resizeInFlight.Clear();
      _resizePending.Clear();
    }
    if (_client is not null)
    {
      // 客户端在接入前已 bootstrap 并缓存了视图，去重会跳过 RefreshViewAsync；这里补发快照对齐主界面状态。
      _client.PublishCurrentState();
      EmitState(RexConnectionState.Connected, "已连接");
      // 后台设备保活的数据流不重发快照；切回时重开流以取得最新画面。
      if (_client is IRexStreamRefresh refresh) _ = refresh.RefreshActiveStreamsAsync();
    }
  }

  void SubscribeClient(IRexSessionClient? client)
  {
    if (client is null) return;
    client.StateChanged += OnClientStateChanged;
    client.SessionTitleChanged += OnClientTitleChanged;
    client.SessionViewChanged += OnClientViewChanged;
    client.GridSizeChanged += OnClientGridSizeChanged;
    client.ColorsChanged += OnClientColorsChanged;
    client.SnapshotReceived += OnClientSnapshotReceived;
    client.VtDataReceived += OnClientVtDataReceived;
    client.ChildExited += OnClientChildExited;
    client.SessionListChanged += OnClientSessionListChanged;
    client.HostListChanged += OnClientHostListChanged;
    client.ActivityChanged += OnClientActivityChanged;
    client.BlockSnapshotReceived += OnClientBlockSnapshotReceived;
    client.BlockVtDataReceived += OnClientBlockVtDataReceived;
    client.BlockGridSizeChanged += OnClientBlockGridSizeChanged;
    client.BlockColorsChanged += OnClientBlockColorsChanged;
    client.BlockChildExited += OnClientBlockChildExited;
  }

  void UnsubscribeClient(IRexSessionClient? client)
  {
    if (client is null) return;
    client.StateChanged -= OnClientStateChanged;
    client.SessionTitleChanged -= OnClientTitleChanged;
    client.SessionViewChanged -= OnClientViewChanged;
    client.GridSizeChanged -= OnClientGridSizeChanged;
    client.ColorsChanged -= OnClientColorsChanged;
    client.SnapshotReceived -= OnClientSnapshotReceived;
    client.VtDataReceived -= OnClientVtDataReceived;
    client.ChildExited -= OnClientChildExited;
    client.SessionListChanged -= OnClientSessionListChanged;
    client.HostListChanged -= OnClientHostListChanged;
    client.ActivityChanged -= OnClientActivityChanged;
    client.BlockSnapshotReceived -= OnClientBlockSnapshotReceived;
    client.BlockVtDataReceived -= OnClientBlockVtDataReceived;
    client.BlockGridSizeChanged -= OnClientBlockGridSizeChanged;
    client.BlockColorsChanged -= OnClientBlockColorsChanged;
    client.BlockChildExited -= OnClientBlockChildExited;
  }
  public ITerminalEngine? Engine => _primaryEngine;
  public ITerminalCanvas? Canvas => _primaryCanvas;
  public bool IsReady => Client is not null && _primaryEngine is not null && _primaryCanvas is not null;

  public RexConnectionState State { get; private set; } = RexConnectionState.Disconnected;
  public string StatusMessage { get; private set; } = "未连接";
  public string? SessionTitle { get; private set; }
  public string? CurrentSessionId { get; private set; }
  // 客户端当前 attach 的会话（同步读取，避免工作队列滞后导致多余的 session.attach）。
  public string? AttachedSessionId => Client?.SessionId;
  public RexTerminalColors? Colors { get; private set; }
  public string? Endpoint { get; private set; }
  public string FontFamily { get; private set; }
  public double FontSizePx { get; private set; }
  public double LineHeight { get; private set; }
  public CommonSettings.TerminalOptions Options { get; private set; }
  public bool Dark { get; private set; }
  public int Cols { get; private set; } = 120;
  public int Rows { get; private set; } = 32;
  public double CellWidthPx { get; private set; }
  public double CellHeightPx { get; private set; }

  public BlockCanvasViewport GetCanvasViewport(TerminalBlock block) =>
    BlockLayout.ComputeCanvasViewport(
      block.Rect,
      block.Layer is not null,
      SettingsStore.GetString("interface.block_style"),
      SettingsStore.GetDouble("interface.padding_x"),
      SettingsStore.GetDouble("interface.padding_y"));

  BlockCanvasViewport GetHostCanvasViewport(double width, double height) =>
    BlockLayout.ComputeCanvasViewport(
      new BlockRect(string.Empty, 0, 0, width, height),
      false,
      SettingsStore.GetString("interface.block_style"),
      SettingsStore.GetDouble("interface.padding_x"),
      SettingsStore.GetDouble("interface.padding_y"));

  public IReadOnlyList<TerminalBlock> Blocks => _blockList.ToArray();

  public IReadOnlyList<DividerRect> Dividers => _dividers;

  // 按后到前的层次顺序排列。
  public IReadOnlyList<RexLayerInfo> Layers => _floats;

  public TerminalBlock? GetBlock(string blockId) => FindBlock(blockId);

  public string? FocusedBlockId => _focusedBlockId;
  public string? ZoomedBlockId => _zoomedBlockId;
  public RexLayoutNode? Layout => _layout;

  public event Action<RexConnectionState, string>? StateChanged;
  public event Action<string>? TitleChanged;
  public event Action<RexSessionInfo>? ViewChanged;
  public event Action<int, int, double, double>? GridChanged;
  public event Action<RexTerminalColors>? ColorsChanged;
  public event Action<IReadOnlyList<RexSessionEntryInfo>>? SessionListChanged;
  public event Action<IReadOnlyList<RexHostInfo>>? HostListChanged;
  public event Action<RexActivityState>? ActivityChanged;
  // 在 UI 线程触发：block、矩形、焦点或缩放变化时。
  public event Action? BlocksChanged;
  // 帧绘制后在 UI 线程触发，供光标/IME 位置跟踪。
  public event Action? TerminalFramePainted;
  // 用户向终端键入时在 UI 线程触发，供视图层做"输入时隐藏指针"等反馈。
  public event Action? TerminalInputSent;

  public static double ComputeCellWidth(double fontSizePx) => Math.Max(4.0, fontSizePx * 0.6);
  public static double ComputeCellHeight(double fontSizePx, double lineHeight) =>
    Math.Max(6.0, fontSizePx * lineHeight);

  public async Task<bool> ConnectAsync(string endpoint, CancellationToken ct = default)
  {
    if (_disposed) return false;
    Endpoint = endpoint;
    if (!IsReady)
    {
      EmitState(RexConnectionState.Error, "终端组件未就绪：缺少平台工厂");
      return false;
    }

    EmitState(RexConnectionState.Connecting, $"正在连接 {endpoint} ...");
    _themeSent = false;
    try
    {
      await Client!.ConnectAsync(endpoint, ct).ConfigureAwait(false);
      // 客户端的 StateChanged 走异步队列，这里同步发布 Connected，避免调用方读到过时的 Connecting。
      EmitState(RexConnectionState.Connected, "已连接");
      return true;
    }
    catch (OperationCanceledException)
    {
      EmitState(RexConnectionState.Disconnected, "连接已取消");
      return false;
    }
    catch (Exception ex)
    {
      EmitState(RexConnectionState.Error, ex.Message);
      return false;
    }
  }

  // 远程连接浮层的试探：只建控制连接，不动当前会话，也不广播主界面状态。
  // 需要 SSH 口令时单独返回，让浮层就地追问，而不是当成连接失败。
  public async Task<(bool Ok, string Message, bool NeedsSecret)> ProbeAsync(
    string endpoint, CancellationToken ct = default)
  {
    var probe = new RexControlClient("awaex", awaex.AppVersion.Current);
    try
    {
      await probe.ConnectAsync(endpoint, ct).ConfigureAwait(false);
      return probe.State == RexConnectionState.Connected
        ? (true, string.Empty, false)
        : (false, awaex.I18n.LanguageService.Format("error.connect.failed",
            ConnectionErrors.DisplayTarget(endpoint)), false);
    }
    catch (RexSshSecretRequiredException)
    {
      return (false, string.Empty, true);
    }
    catch (Exception ex)
    {
      return (false, ConnectionErrors.Describe(endpoint, ex), false);
    }
    finally
    {
      try { await probe.DisposeAsync().ConfigureAwait(false); } catch { }
    }
  }

  public Task SendKeyAsync(string key, CancellationToken ct = default)
  {
    if (Client is null || string.IsNullOrEmpty(key) || _disposed) return Task.CompletedTask;
    TerminalInputSent?.Invoke();
    return SafeClientCall(c => c.SendKeyAsync(key, ct));
  }

  public Task SendTextAsync(string text, CancellationToken ct = default)
  {
    if (Client is null || string.IsNullOrEmpty(text) || _disposed) return Task.CompletedTask;
    TerminalInputSent?.Invoke();
    return SafeClientCall(c => c.SendTextAsync(text, ct));
  }

  public Task SendPasteAsync(string text, CancellationToken ct = default) =>
    Client is null || string.IsNullOrEmpty(text) || _disposed
      ? Task.CompletedTask
      : SafeClientCall(c => c.SendPasteAsync(text, ct));

  public Task SendPasteToBlockAsync(string blockId, string text, CancellationToken ct = default) =>
    Client is null || string.IsNullOrEmpty(text) || _disposed
      ? Task.CompletedTask
      : SafeClientCall(c => c.SendPasteToBlockAsync(blockId, text, ct));

  public Task SendMouseAsync(string blockId, string action, string? button, IReadOnlyList<string>? buttons,
    string mods, int col, int row, CancellationToken ct = default) =>
    Client is null || _disposed
      ? Task.CompletedTask
      : SafeClientCall(c => c.SendMouseAsync(blockId, action, button, buttons, mods, col, row, ct));

  public Task SendWheelAsync(string blockId, double deltaX, double deltaY, string deltaMode,
    string mods, int col, int row, CancellationToken ct = default) =>
    Client is null || _disposed
      ? Task.CompletedTask
      : SafeClientCall(c => c.SendWheelAsync(blockId, deltaX, deltaY, deltaMode, mods, col, row, ct));

  public Task<bool> FocusWindowAsync(string windowId, CancellationToken ct = default) =>
    SafeClientCall(c => c.FocusWindowAsync(windowId, ct), false);

  public async Task<bool> FocusWindowInSessionAsync(string sessionId, string windowId, CancellationToken ct = default)
  {
    if (string.IsNullOrEmpty(windowId)) return false;
    if (!string.IsNullOrEmpty(sessionId) && !string.Equals(sessionId, CurrentSessionId, StringComparison.Ordinal))
    {
      if (!await SelectSessionAsync(sessionId, ct).ConfigureAwait(false)) return false;
    }
    return await FocusWindowAsync(windowId, ct).ConfigureAwait(false);
  }

  public Task<bool> CycleWindowAsync(bool next, CancellationToken ct = default) =>
    SafeClientCall(c => c.CycleWindowAsync(next, ct), false);

  public Task<string?> CreateSessionAsync(CancellationToken ct = default) =>
    SafeClientCall(c => c.CreateSessionAsync(ct), (string?)null);

  public Task<string?> NewWindowAsync(CancellationToken ct = default) =>
    SafeClientCall(c => c.NewWindowAsync(ct), (string?)null);

  public Task<string?> NewWindowAsync(string? shellPath, CancellationToken ct = default) =>
    SafeClientCall(c => c.NewWindowAsync(shellPath, ct), (string?)null);

  public Task CloseWindowAsync(string windowId, bool destroyEmptySession = true, bool keepUndo = true, CancellationToken ct = default) =>
    SafeClientCall(c => c.CloseWindowAsync(windowId, destroyEmptySession, keepUndo, ct));

  public Task NewSplitAsync(string direction, CancellationToken ct = default) =>
    SafeClientCall(c => c.NewSplitAsync(direction, ct));

  public Task FocusDirectionAsync(string direction, CancellationToken ct = default) =>
    SafeClientCall(c => c.FocusDirectionAsync(direction, ct));

  public Task<bool> FocusNextBlockAsync(bool previous = false, CancellationToken ct = default) =>
    SafeClientCall(c => c.FocusNextBlockAsync(previous, ct), false);

  public Task CloseBlockAsync(string blockId, bool undoable = true, CancellationToken ct = default) =>
    SafeClientCall(c => c.CloseBlockAsync(blockId, undoable, ct));

  public Task ClearTerminalAsync(string blockId, CancellationToken ct = default) =>
    SafeClientCall(c => c.ClearTerminalAsync(blockId, ct));

  public Task ResetTerminalAsync(string blockId, CancellationToken ct = default) =>
    SafeClientCall(c => c.ResetTerminalAsync(blockId, ct));

  public void ScrollToTop()
  {
    if (_disposed) return;
    var block = FindFocusedBlock();
    if (block is not null)
    {
      try { block.Engine.ScrollToTop(); PaintBlock(block); } catch { }
      return;
    }
    if (_primaryEngine is null || _primaryCanvas is null) return;
    try { _primaryEngine.ScrollToTop(); PaintCurrentFrame(); } catch { }
  }

  public void ScrollToBottom()
  {
    if (_disposed) return;
    var block = FindFocusedBlock();
    if (block is not null)
    {
      try { block.Engine.ScrollToBottom(); PaintBlock(block); } catch { }
      return;
    }
    if (_primaryEngine is null || _primaryCanvas is null) return;
    try { _primaryEngine.ScrollToBottom(); PaintCurrentFrame(); } catch { }
  }

  public void ScrollToRow(string blockId, int row)
  {
    if (_disposed || row < 0) return;
    var block = FindBlock(blockId);
    if (block is not null)
    {
      try { block.Engine.ScrollToRow(row); PaintBlock(block); } catch { }
      return;
    }
    if (_primaryEngine is null || _primaryCanvas is null) return;
    try { _primaryEngine.ScrollToRow(row); PaintCurrentFrame(); } catch { }
  }

  // 先本地立即切换焦点，再通知服务端 session.focus_block。
  public Task<bool> FocusBlockAsync(string blockId, CancellationToken ct = default)
  {
    if (string.IsNullOrEmpty(blockId)) return Task.FromResult(false);
    if (!string.Equals(_focusedBlockId, blockId, StringComparison.Ordinal))
    {
      _focusedBlockId = blockId;
      UpdateFocusFlags();
      RaiseBlocksChanged();
    }
    return SafeClientCall(c => c.FocusBlockAsync(blockId, ct), false);
  }

  public Task<bool> ResizeBlockAsync(string beforeBlockId, string afterBlockId, string direction,
    double ratio, CancellationToken ct = default)
  {
    if (string.IsNullOrEmpty(beforeBlockId) || string.IsNullOrEmpty(afterBlockId)) return Task.FromResult(false);
    var sid = CurrentSessionId ?? string.Empty;
    return SafeClientCall(c => c.ResizeBlockAsync(sid, beforeBlockId, afterBlockId, direction, ratio, ct), false);
  }

  public Task<bool> ZoomBlockAsync(string? blockId = null, bool? zoom = null, CancellationToken ct = default) =>
    SafeClientCall(c => c.ZoomBlockAsync(blockId, zoom, ct), false);

  public Task<bool> SwapBlocksAsync(string blockId, string otherBlockId, CancellationToken ct = default) =>
    SafeClientCall(c => c.SwapBlocksAsync(blockId, otherBlockId, ct), false);

  public Task<bool> MoveBlockAsync(string blockId, string anchorBlockId, string side, string direction,
    double ratio = 0.5, CancellationToken ct = default) =>
    SafeClientCall(c => c.MoveBlockAsync(blockId, anchorBlockId, side, direction, ratio, ct), false);

  // ── Floating layers ──

  public Task<string?> NewLayerAsync(double x, double y, double w, double h, string? flavor = null,
    bool focus = true, CancellationToken ct = default) =>
    SafeClientCall(c => c.NewLayerAsync(x, y, w, h, flavor, focus, ct), (string?)null);

  public Task<string?> LayerBlockAsync(string blockId, double x, double y, double w, double h,
    CancellationToken ct = default) =>
    SafeClientCall(c => c.LayerBlockAsync(blockId, x, y, w, h, ct), (string?)null);

  public Task<bool> ResizeLayerAsync(string layerId, double x, double y, double w, double h,
    CancellationToken ct = default) =>
    SafeClientCall(c => c.ResizeLayerAsync(layerId, x, y, w, h, ct), false);

  public Task<bool> SetLayerStateAsync(string layerId, bool minimized, bool focus = false,
    CancellationToken ct = default) =>
    SafeClientCall(c => c.SetLayerStateAsync(layerId, minimized, focus, ct), false);

  public Task<bool> CloseLayerAsync(string layerId, CancellationToken ct = default) =>
    SafeClientCall(c => c.CloseLayerAsync(layerId, ct), false);

  public Task<bool> RaiseLayerAsync(string layerId, string? relativeLayerId = null, CancellationToken ct = default) =>
    SafeClientCall(c => c.RaiseLayerAsync(layerId, relativeLayerId, ct), false);

  public Task<bool> LowerLayerAsync(string layerId, string? relativeLayerId = null, CancellationToken ct = default) =>
    SafeClientCall(c => c.LowerLayerAsync(layerId, relativeLayerId, ct), false);

  public async Task<bool> FocusLayerBlockAsync(string blockId, string? layerId, CancellationToken ct = default)
  {
    if (!string.IsNullOrEmpty(layerId))
      await RaiseLayerAsync(layerId!, null, ct).ConfigureAwait(false);
    return await FocusBlockAsync(blockId, ct).ConfigureAwait(false);
  }

  public async Task<bool> BalanceBlocksAsync(CancellationToken ct = default)
  {
    if (_disposed || _layout is null) return false;
    var ops = BlockLayout.ComputeBalance(_layout);
    if (ops.Count == 0) return true;
    foreach (var op in ops)
    {
      bool ok = await ResizeBlockAsync(op.BeforeBlockId, op.AfterBlockId, op.Direction, op.Ratio, ct)
        .ConfigureAwait(false);
      if (!ok) return false;
    }
    return true;
  }

  public Task UndoCloseAsync(CancellationToken ct = default) =>
    SafeClientCall(c => c.UndoCloseAsync(ct));

  public Task RefreshViewAsync(CancellationToken ct = default) =>
    SafeClientCall(c => c.RefreshViewAsync(ct));

  public Task<IReadOnlyList<RexSessionEntryInfo>> ListSessionsAsync(CancellationToken ct = default) =>
    SafeClientCall(c => c.ListSessionsAsync(ct), Array.Empty<RexSessionEntryInfo>());

  public Task<bool> SelectSessionAsync(string sessionId, CancellationToken ct = default) =>
    SafeClientCall(c => c.SelectSessionAsync(sessionId, ct), false);

  public Task<bool> RenameSessionAsync(string sessionId, string label, CancellationToken ct = default) =>
    SafeClientCall(c => c.RenameSessionAsync(sessionId, label, ct), false);

  public Task<bool> CloseSessionAsync(string sessionId, CancellationToken ct = default, bool keepUndo = true) =>
    SafeClientCall(c => c.CloseSessionAsync(sessionId, ct, keepUndo), false);

  public Task<IReadOnlyList<RexHostInfo>> ListHostsAsync(CancellationToken ct = default) =>
    SafeClientCall(c => c.ListHostsAsync(ct), Array.Empty<RexHostInfo>());

  public Task<bool> PutHostAsync(string? id, string label, IReadOnlyList<string> endpoints, CancellationToken ct = default) =>
    SafeClientCall(c => c.PutHostAsync(id, label, endpoints, ct), false);

  public Task<bool> RemoveHostAsync(string id, CancellationToken ct = default) =>
    SafeClientCall(c => c.RemoveHostAsync(id, ct), false);

  // ── Local Rex server management (server.status / version / stop / tailscale) ──

  public async Task<RexServerStatus?> RefreshServerAsync(CancellationToken ct = default)
  {
    if (Client is not IRexServerControl server || _disposed) return ServerCatalog.Status;
    try
    {
      await server.ServerStatusAsync(ct).ConfigureAwait(false);
      await server.ServerVersionAsync(ct).ConfigureAwait(false);
    }
    catch (Exception ex)
    {
      if (State == RexConnectionState.Connected)
        ServerCatalog.PublishConnection(State, Endpoint, ex.Message);
    }
    return ServerCatalog.Status;
  }

  public async Task<ServerCommandResult> StopServerAsync(CancellationToken ct = default)
  {
    if (Client is not IRexServerControl server || _disposed)
      return new(false, "Server control is unavailable.");
    try
    {
      await server.ServerStopAsync(ifIdle: false, ct).ConfigureAwait(false);
      ServerCatalog.MarkStopped();
      return new(true, "Server stopped.");
    }
    catch (Exception ex) { return new(false, ex.Message); }
  }

  public async Task<string> TailscaleSignInAsync(CancellationToken ct = default)
  {
    if (Client is not IRexServerControl server || _disposed)
      return "Server control is unavailable.";
    try
    {
      await server.ServerStatusAsync(ct).ConfigureAwait(false);
      if (ServerCatalog.Status?.Tailscale is null)
        return "Built-in Tailscale is not supported by this server.";
      if (ServerCatalog.Status.Tailscale.State == "disabled")
        await server.TailscaleEnableAsync(allowTailnetMembers: false, ct).ConfigureAwait(false);
      await server.TailscaleLoginAsync(ct).ConfigureAwait(false);
      return ServerCatalog.TailscaleAuthUrl ?? "Waiting for the Tailscale sign-in link…";
    }
    catch (Exception ex) { return ex.Message; }
  }

  public async Task<string> TailscaleSignOutAsync(CancellationToken ct = default)
  {
    if (Client is not IRexServerControl server || _disposed)
      return "Server control is unavailable.";
    try
    {
      await server.TailscaleLogoutAsync(ct).ConfigureAwait(false);
      ServerCatalog.PublishTailscaleAuthUrl(null);
      return "Signed out of Tailscale.";
    }
    catch (Exception ex) { return ex.Message; }
  }

  public Task<bool> RenameWindowAsync(string windowId, string label, CancellationToken ct = default) =>
    SafeClientCall(c => c.RenameWindowAsync(windowId, label, ct), false);

  public Task<bool> MoveSessionAsync(string sessionId, string? beforeSessionId, CancellationToken ct = default) =>
    SafeClientCall(c => c.MoveSessionAsync(sessionId, beforeSessionId, ct), false);

  public Task<bool> MoveWindowAsync(string windowId, string? beforeWindowId, CancellationToken ct = default) =>
    SafeClientCall(c => c.MoveWindowAsync(windowId, beforeWindowId, ct), false);

  public Task<bool> MoveWindowAsync(string sessionId, string windowId, string? beforeWindowId, CancellationToken ct = default) =>
    SafeClientCall(c => c.MoveWindowAsync(sessionId, windowId, beforeWindowId, ct), false);

  public Task<bool> CloseOtherWindowsAsync(string keepWindowId, CancellationToken ct = default) =>
    SafeClientCall(c => c.CloseOtherWindowsAsync(keepWindowId, ct), false);

  public Task<IReadOnlyList<RexProgramStatusRecord>> GetProgramStatusAsync(string blockId, CancellationToken ct = default) =>
    SafeClientCall(c => c.GetProgramStatusAsync(blockId, ct), Array.Empty<RexProgramStatusRecord>());

  public Task SubscribeActivityAsync(CancellationToken ct = default) =>
    SafeClientCall(c => c.SubscribeActivityAsync(ct));

  public Task<ClientScriptResult> SetScriptAsync(IReadOnlyList<ClientScript> scripts, CancellationToken ct = default) =>
    SafeClientCall(c => c.SetScriptAsync(scripts, ct), ClientScriptResult.Empty);

  public Task<ClientKeymapInfo> GetKeymapAsync(IReadOnlyList<ClientAction>? clientActions = null, CancellationToken ct = default) =>
    SafeClientCall(c => c.GetKeymapAsync(clientActions, ct), ClientKeymapInfo.Empty);

  public Task<IReadOnlyList<ClientDiagnostic>> ServerConfigReloadAsync(CancellationToken ct = default) =>
    SafeClientCall(c => c.ServerConfigReloadAsync(ct), (IReadOnlyList<ClientDiagnostic>)Array.Empty<ClientDiagnostic>());

  public Task PerformClientActionAsync(string action, string? sessionId = null, string? blockId = null,
    JsonObject? args = null, string? origin = null, CancellationToken ct = default) =>
    SafeClientCall(c => c.PerformClientActionAsync(action, sessionId, blockId, args, origin, ct));

  public Task ReplyClientCallAsync(string callId, JsonElement? result = null,
    string? errorCode = null, string? errorMessage = null, CancellationToken ct = default) =>
    SafeClientCall(c => c.ReplyClientCallAsync(callId, result, errorCode, errorMessage, ct));

  public Task SendFocusAsync(bool focused, CancellationToken ct = default) =>
    Client is null || _disposed
      ? Task.CompletedTask
      : SafeClientCall(c => c.SendFocusAsync(focused, ct));

  public void SetFont(string fontFamily, double fontSizePx, double lineHeightFactor)
  {
    FontFamily = SystemFontCatalog.ResolveTerminalFamily(fontFamily);
    FontSizePx = Math.Clamp(fontSizePx, AppPreferences.MinFontSizePx, AppPreferences.MaxFontSizePx);
    LineHeight = Math.Clamp(lineHeightFactor, AppPreferences.MinLineHeight, AppPreferences.MaxLineHeight);
    CellWidthPx = Math.Max(4.0, ComputeCellWidth(FontSizePx) + Math.Clamp(Options.CharacterSpacing, -4.0, 16.0));
    CellHeightPx = ComputeCellHeight(FontSizePx, LineHeight);

    try { _primaryCanvas?.SetFont(FontFamily, FontSizePx, LineHeight); } catch { }
    foreach (var block in _blockList)
    {
      try { block.Canvas.SetFont(FontFamily, FontSizePx, LineHeight); } catch { }
    }
    // Re-send the current appearance so font weight/style/spacing/features from
    // CommonSettings stay authoritative after the font family/size changes.
    ApplyAppearanceToCanvases();
    Enqueue(new WorkItem(null, null, false, () => GridChanged?.Invoke(Cols, Rows, CellWidthPx, CellHeightPx)));
  }

  // 经 _postToUi 派发（与协议工作项一致），避免后台线程直接改画布状态。
  public void ApplyTerminalOptions(CommonSettings.TerminalOptions options)
  {
    if (_disposed || options is null) return;
    bool fontStyleChanged =
      Options.FontStyle != options.FontStyle ||
      Math.Abs(Options.FontWeight - options.FontWeight) > 0.5 ||
      Options.RenderBoldItalic != options.RenderBoldItalic ||
      Options.ForceBoldItalicStyles != options.ForceBoldItalicStyles ||
      Math.Abs(Options.CharacterSpacing - options.CharacterSpacing) > 0.01 ||
      Options.Ligatures != options.Ligatures ||
      Options.FontFeatures != options.FontFeatures;

    Options = options;
    CellWidthPx = Math.Max(4.0, ComputeCellWidth(FontSizePx) + Math.Clamp(options.CharacterSpacing, -4.0, 16.0));

    void Apply()
    {
      if (_disposed) return;
      if (fontStyleChanged)
      {
        try { _primaryCanvas?.SetFont(FontFamily, FontSizePx, LineHeight); } catch { }
        foreach (var block in _blockList)
        {
          try { block.Canvas.SetFont(FontFamily, FontSizePx, LineHeight); } catch { }
        }
      }
      ApplyAppearanceToCanvases();
      if (fontStyleChanged)
        Enqueue(new WorkItem(null, null, false, () => GridChanged?.Invoke(Cols, Rows, CellWidthPx, CellHeightPx)));
    }

    if (_postToUi is null) Apply();
    else
    {
      try { _postToUi(Apply); }
      catch { Apply(); }
    }
  }

  void ApplyAppearanceToCanvases()
  {
    var appearance = CanvasAppearance();
    try { _primaryCanvas?.SetAppearance(appearance); } catch { }
    foreach (var block in _blockList)
    {
      try { block.Canvas.SetAppearance(appearance); } catch { }
    }
    foreach (var block in _blockCache.Values)
    {
      try { block.Canvas.SetAppearance(appearance); } catch { }
    }
  }

  CommonSettings.TerminalOptions CanvasAppearance() => Options with
  {
    SelectionForeground = CommonSettings.ResolveSelectionColor("terminal.selection_foreground", true),
    SelectionBackground = CommonSettings.ResolveSelectionColor("terminal.selection_background", false),
  };

  void OnThemeChanged()
  {
    void Apply()
    {
      if (_disposed) return;
      ApplyThemeToEngines();
      Options = CommonSettings.ReadTerminalOptions();
      ApplyAppearanceToCanvases();
      if (_blockList.Count > 0)
      {
        foreach (var block in _blockList) PaintBlock(block);
      }
      else
      {
        PaintCurrentFrame();
      }
    }

    if (_postToUi is null) Apply();
    else
    {
      try { _postToUi(Apply); }
      catch { Apply(); }
    }
  }

  void ApplyThemeToEngines()
  {
    ApplyTheme(_primaryEngine);
    foreach (var block in _blockList) ApplyTheme(block.Engine);
    foreach (var block in _blockCache.Values) ApplyTheme(block.Engine);
  }

  void ApplyTheme(ITerminalEngine? engine)
  {
    bool dark = CommonSettings.ResolveDark();
    if (engine is ITerminalThemeEngine themed) themed.ApplyTheme(ThemePalette.TerminalTheme(dark));
  }

  // 窗口背景/透明度变化时仅重绘画布。
  public void InvalidateCanvases()
  {
    if (_disposed) return;
    void Apply()
    {
      if (_disposed) return;
      try { _primaryCanvas?.InvalidatePaint(); } catch { }
      foreach (var block in _blockList)
      {
        try { block.Canvas.InvalidatePaint(); } catch { }
      }
    }
    if (_postToUi is null) Apply();
    else
    {
      try { _postToUi(Apply); }
      catch { Apply(); }
    }
  }

  public Task SetDark(bool dark, CancellationToken ct = default)
  {
    Dark = dark;
    if (_blockList.Count > 0)
    {
      var tasks = new List<Task>(_blockList.Count);
      foreach (var block in _blockList)
      {
        block.ThemeSent = true;
        tasks.Add(SafeClientCall(c => c.SetBlockThemeAsync(block.BlockId, dark, ct)));
      }
      return Task.WhenAll(tasks);
    }
    return SafeClientCall(c => c.SetThemeAsync(dark, ct));
  }

  // 拖动分隔条时先改本地布局让 VT 网格实时重排，松手才提交 ResizeBlockAsync。
  // 中间帧由 QueueServerResize 合并。
  public void PreviewLayoutShares(IReadOnlyList<int> path, IReadOnlyList<double> shares)
  {
    if (_layout is null || path is null || shares is null || shares.Count == 0)
      return;
    _layout = BlockLayout.WithShares(_layout, path, shares);
    if (_viewportWidth > 0 && _viewportHeight > 0)
      _ = ResizeBlocksCore();
  }

  public void PreviewLayerBounds(string layerId, double x, double y, double w, double h)
  {
    if (string.IsNullOrEmpty(layerId) || _floats.Count == 0) return;
    bool changed = false;
    var floats = new List<RexLayerInfo>(_floats.Count);
    foreach (var f in _floats)
    {
      if (string.Equals(f.LayerId, layerId, StringComparison.Ordinal))
      {
        floats.Add(f with { X = x, Y = y, W = w, H = h });
        changed = true;
      }
      else floats.Add(f);
    }
    if (!changed) return;
    _floats = floats;
    foreach (var block in _blockList)
      if (block.Layer is { } pf && string.Equals(pf.LayerId, layerId, StringComparison.Ordinal))
        block.Layer = pf with { X = x, Y = y, W = w, H = h };
    if (_viewportWidth > 0 && _viewportHeight > 0)
      _ = ResizeBlocksCore();
  }

  public Task ResizeToViewport(double viewportWidthPx, double viewportHeightPx, CancellationToken ct = default)
  {
    _viewportWidth = Math.Max(0, viewportWidthPx);
    _viewportHeight = Math.Max(0, viewportHeightPx);
    return ResizeBlocksCore(ct);
  }

  public Task ResizeToGrid(int cols, int rows, CancellationToken ct = default)
  {
    cols = Math.Clamp(cols, 10, 400);
    rows = Math.Clamp(rows, 4, 200);
    Cols = cols;
    Rows = rows;
    _requestedCols = cols;
    _requestedRows = rows;
    _requestedCellWidthPx = CellWidthPx;
    _requestedCellHeightPx = CellHeightPx;

    int cellW = (int)Math.Round(CellWidthPx);
    int cellH = (int)Math.Round(CellHeightPx);
    var block = FindFocusedBlock();
    if (block is not null)
    {
      block.RequestedCols = cols;
      block.RequestedRows = rows;
      block.Cols = cols;
      block.Rows = rows;
      try { block.Engine.Resize(cols, rows); } catch { }
      PaintBlock(block);
      QueueServerResize(block, new GridTarget(cols, rows, cellW, cellH));
      return Task.CompletedTask;
    }

    try { _primaryEngine?.Resize(cols, rows); } catch { }
    PaintCurrentFrame();
    QueueServerResize(null, new GridTarget(cols, rows, cellW, cellH));
    return Task.CompletedTask;
  }

  async Task ResizeBlocksCore(CancellationToken ct = default)
  {
    if (_disposed) return;
    double w = _viewportWidth;
    double h = _viewportHeight;
    if (_blockList.Count == 0 || (_layout is null && _floats.Count == 0))
    {
      if (w > 0 && h > 0)
      {
        var viewport = GetHostCanvasViewport(w, h);
        int cols = Math.Clamp((int)Math.Floor(viewport.Width / CellWidthPx), 10, 400);
        int rows = Math.Clamp((int)Math.Floor(viewport.Height / CellHeightPx), 4, 200);
        await ResizeToGrid(cols, rows, ct).ConfigureAwait(false);
      }
      return;
    }

    var result = _layout is not null
      ? BlockLayout.ComputeRects(_layout, 0, 0, w, h, BlockLayout.DefaultGap)
      : new BlockLayoutResult(Array.Empty<BlockRect>(), Array.Empty<DividerRect>());
    var byBlock = new Dictionary<string, BlockRect>(StringComparer.Ordinal);
    foreach (var r in result.Blocks) byBlock[r.BlockId] = r;

    var floatRects = new Dictionary<string, BlockRect>(StringComparer.Ordinal);
    if (w > 0 && h > 0)
    {
      foreach (var f in _floats)
        foreach (var r in BlockLayout.ComputeLayerRects(f, w, h, BlockLayout.DefaultGap))
          floatRects[r.BlockId] = r;
    }

    string? zoomed = _zoomedBlockId;
    _dividers = zoomed is null ? result.Dividers : Array.Empty<DividerRect>();

    foreach (var block in _blockList)
    {
      bool isLayer = block.Layer is not null;
      if (isLayer)
      {
        var info = block.Layer!;
        block.Visible = !info.Minimized;
        block.Rect = floatRects.TryGetValue(block.BlockId, out var fr)
          ? fr
          : new BlockRect(block.BlockId, 0, 0, 0, 0);
      }
      else
      {
        bool visible = zoomed is null || string.Equals(block.BlockId, zoomed, StringComparison.Ordinal);
        block.Visible = visible;
        if (zoomed is not null && visible)
          block.Rect = new BlockRect(block.BlockId, 0, 0, w, h);
        else if (byBlock.TryGetValue(block.BlockId, out var rect))
          block.Rect = rect;
        else
          block.Rect = new BlockRect(block.BlockId, 0, 0, 0, 0);
      }

      if (!block.Visible || w <= 0 || h <= 0) continue;
      var viewport = GetCanvasViewport(block);
      int cols = Math.Clamp((int)Math.Floor(viewport.Width / CellWidthPx), 10, 400);
      int rows = Math.Clamp((int)Math.Floor(viewport.Height / CellHeightPx), 4, 200);
      if (cols == block.RequestedCols && rows == block.RequestedRows) continue;

      block.RequestedCols = cols;
      block.RequestedRows = rows;
      block.Cols = cols;
      block.Rows = rows;
      try { block.Engine.Resize(cols, rows); } catch { }
      PaintBlock(block);
      // Local VT reflow is immediate (live while dragging); the server resize is
      // coalesced latest-wins so rapid drag frames cannot queue stale grid echoes.
      QueueServerResize(block, new GridTarget(cols, rows,
        (int)Math.Round(CellWidthPx), (int)Math.Round(CellHeightPx)));
    }

    UpdateFocusedGridProperties();
    RaiseBlocksChanged();
    await Task.CompletedTask.ConfigureAwait(false);
  }

  // 每个 block 最多一个在途 resize；本地引擎每帧照常重排，仅合并控制面消息，
  // 避免快速拖动时堆积乱序的 resize 回显。
  void QueueServerResize(TerminalBlock? block, GridTarget target)
  {
    string key = block?.BlockId ?? string.Empty;
    lock (_resizeSendGate)
    {
      if (_disposed) return;
      if (_resizeInFlight.TryGetValue(key, out var active) && active.Equals(target))
      {
        _resizePending.Remove(key);
        return;
      }
      if (_resizeInFlight.ContainsKey(key))
      {
        _resizePending[key] = target;
        return;
      }
      _resizeInFlight[key] = target;
    }
    _ = DrainServerResizeAsync(key, block, target);
  }

  async Task DrainServerResizeAsync(string key, TerminalBlock? block, GridTarget target)
  {
    while (true)
    {
      try
      {
        Task call = block is not null
          ? SafeClientCall(c => c.ResizeBlockAsync(block.BlockId, target.Cols, target.Rows,
            target.CellWidthPx, target.CellHeightPx))
          : SafeClientCall(c => c.ResizeAsync(target.Cols, target.Rows,
            target.CellWidthPx, target.CellHeightPx));
        await call.ConfigureAwait(false);
      }
      catch
      {
        // Resize failures must never break the drag/UI loop.
      }

      lock (_resizeSendGate)
      {
        if (_disposed)
        {
          _resizeInFlight.Remove(key);
          _resizePending.Remove(key);
          return;
        }
        if (_resizePending.TryGetValue(key, out var next) && !next.Equals(target))
        {
          _resizeInFlight[key] = next;
          _resizePending.Remove(key);
          target = next;
          continue;
        }
        _resizePending.Remove(key);
        _resizeInFlight.Remove(key);
        return;
      }
    }
  }

  bool IsResizeActive(string key)
  {
    lock (_resizeSendGate)
      return _resizeInFlight.ContainsKey(key) || _resizePending.ContainsKey(key);
  }

  void OnCanvasCellMetricsChanged(double cellWidthPx, double cellHeightPx)
  {
    if (_disposed || cellWidthPx <= 0 || cellHeightPx <= 0) return;
    if (Math.Abs(CellWidthPx - cellWidthPx) < 0.01 &&
      Math.Abs(CellHeightPx - cellHeightPx) < 0.01) return;
    CellWidthPx = cellWidthPx;
    CellHeightPx = cellHeightPx;
    Action queue = () => Enqueue(new WorkItem(null, null, false, () =>
    {
      if (_disposed) return;
      if (_viewportWidth > 0 && _viewportHeight > 0)
        _ = ResizeBlocksCore();
      else
        GridChanged?.Invoke(Cols, Rows, CellWidthPx, CellHeightPx);
    }));
    if (_postDeferredToUi is not null) _postDeferredToUi(queue);
    else queue();
  }

  void OnSettingsChanged(string key)
  {
    if (key is ThemePalette.KeyAppearance or ThemePalette.KeyLightTheme or ThemePalette.KeyDarkTheme or
      "terminal.selection_foreground" or "terminal.selection_background")
    {
      ApplyThemeToEngines();
      if (key.StartsWith("terminal.selection_", StringComparison.Ordinal))
      {
        Options = CommonSettings.ReadTerminalOptions();
        ApplyAppearanceToCanvases();
      }
    }
    if (key is not ("interface.padding_x" or "interface.padding_y" or "interface.block_style")) return;
    void Resize()
    {
      if (!_disposed && _viewportWidth > 0 && _viewportHeight > 0)
        _ = ResizeBlocksCore();
    }
    if (_postDeferredToUi is not null) _postDeferredToUi(Resize);
    else Resize();
  }

  public void ScrollBy(int deltaLines)
  {
    if (deltaLines == 0 || _disposed) return;
    var block = FindFocusedBlock();
    if (block is not null)
    {
      try
      {
        block.Engine.ScrollBy(deltaLines);
        PaintBlock(block);
      }
      catch { }
      return;
    }
    if (_primaryEngine is null || _primaryCanvas is null) return;
    try
    {
      _primaryEngine.ScrollBy(deltaLines);
      PaintCurrentFrame();
    }
    catch { }
  }

  // ── Find Bar (focused block; libghostty-vt ghostty_search_*) ──

  ITerminalEngine? FindFocusedEngine() => FindFocusedBlock()?.Engine ?? _primaryEngine;

  void PaintFocusedOrPrimary()
  {
    var block = FindFocusedBlock();
    if (block is not null) PaintBlock(block);
    else PaintCurrentFrame();
  }

  public void SetSearchNeedle(string? needle)
  {
    if (_disposed) return;
    try { FindFocusedEngine()?.SetSearchNeedle(needle); } catch { }
  }

  public void RunSearch()
  {
    if (_disposed) return;
    try
    {
      FindFocusedEngine()?.RunSearch();
      var block = FindFocusedBlock();
      if (block is not null) PaintBlock(block);
      else PaintCurrentFrame();
    }
    catch { }
  }

  public bool SearchSelect(bool previous)
  {
    if (_disposed) return false;
    bool ok = false;
    try
    {
      ok = FindFocusedEngine()?.SearchSelect(previous) == true;
      var block = FindFocusedBlock();
      if (block is not null) PaintBlock(block);
      else PaintCurrentFrame();
    }
    catch { }
    return ok;
  }

  public int SearchTotalMatches
  {
    get
    {
      try { return FindFocusedEngine()?.SearchTotalMatches ?? 0; } catch { return 0; }
    }
  }

  public int SearchSelectedIndex
  {
    get
    {
      try { return FindFocusedEngine()?.SearchSelectedIndex ?? -1; } catch { return -1; }
    }
  }

  public void SetSearchMode(bool regex, bool caseSensitive)
  {
    if (_disposed) return;
    try { FindFocusedEngine()?.SetSearchMode(regex, caseSensitive); } catch { }
  }

  // ── Selection / copy (focused block; falls back to the primary engine) ──

  public bool HasSelection
  {
    get
    {
      try { return FindFocusedEngine()?.HasSelection == true; } catch { return false; }
    }
  }

  public void SelectAll()
  {
    if (_disposed) return;
    try
    {
      var engine = FindFocusedEngine();
      if (engine is null) return;
      engine.SelectAll();
      PaintFocusedOrPrimary();
    }
    catch { }
  }

  public void ClearSelection()
  {
    if (_disposed) return;
    try
    {
      var engine = FindFocusedEngine();
      if (engine is null) return;
      engine.ClearSelection();
      PaintFocusedOrPrimary();
    }
    catch { }
  }

  public void SetSelection(int startRow, int startCol, int endRow, int endCol, bool rectangle = false)
  {
    if (_disposed) return;
    try
    {
      var engine = FindFocusedEngine();
      if (engine is null) return;
      engine.SetSelection(startRow, startCol, endRow, endCol, rectangle);
      PaintFocusedOrPrimary();
    }
    catch { }
  }

  public string? GetSelectedText()
  {
    if (_disposed) return null;
    try { return FindFocusedEngine()?.GetSelectedText(); } catch { return null; }
  }

  // 复制成功后闪烁焦点 block 的选区高亮。
  public void FlashSelection()
  {
    if (_disposed) return;
    try
    {
      var block = FindFocusedBlock();
      if (block is not null) block.Canvas.FlashSelection();
      else _primaryCanvas?.FlashSelection();
    }
    catch { }
  }

  // 桌面端按键的 KeyEvent.Text 为空，实际输入字符另经 ITextInputClient 送达。
  // 用布局相关的逻辑键 Key（Shift+A 为 "A"），不能按物理键转小写，否则大写会退化。
  public static string FormatKey(KeyEvent e) =>
    e is null ? string.Empty : FormatKey(e.Key, e.Text, e.PhysicalKey, e.Modifiers, e.IsComposing);

  // FormatKey 产出的可打印字符描述（含空格），决定是否交给 OS text-input 通道。
  public static bool IsPlainTextKey(string key) =>
    key == "space" || (key.Length == 1 && key[0] >= ' ');

  // 无 KeyEvent 依赖的纯函数重载；其属性为 internal set，无头测试直接调用此重载。
  public static string FormatKey(string? key, string? text, PhysicalKey physical,
    KeyModifiers mods, bool isComposing = false)
  {
    if (isComposing) return string.Empty;
    if (physical == (PhysicalKey)0 && string.IsNullOrEmpty(key) && string.IsNullOrEmpty(text))
      return string.Empty;

    bool ctrl = (mods & KeyModifiers.Control) != 0;
    bool alt = (mods & KeyModifiers.Alt) != 0;
    bool shift = (mods & KeyModifiers.Shift) != 0;
    bool meta = (mods & KeyModifiers.Meta) != 0;

    string? logical = !string.IsNullOrEmpty(text) ? text : null;
    if (logical is null && !string.IsNullOrEmpty(key)) logical = key;

    // Printable characters: the logical key carries Shift/AltGr/layout so RexKeyMap can
    // reconstruct mods + text + unshifted_codepoint (e.g. "A" -> shift, "A", 'a').
    if (!ctrl && !alt && !meta && logical is { Length: 1 } && logical[0] >= ' ')
      return logical == " " ? "space" : logical;

    string name = PhysicalKeyName(physical, logical ?? string.Empty);
    if (!ctrl && !alt && !shift && !meta) return name;

    var sb = new StringBuilder(16);
    if (ctrl) sb.Append("ctrl+");
    if (alt) sb.Append("alt+");
    if (shift) sb.Append("shift+");
    if (meta) sb.Append("super+");
    sb.Append(name);
    return sb.ToString();
  }

  static string PhysicalKeyName(PhysicalKey physical, string logical)
  {
    if (physical is >= PhysicalKey.KeyA and <= PhysicalKey.KeyZ)
      return ((char)('a' + (int)(physical - PhysicalKey.KeyA))).ToString();
    if (physical is >= PhysicalKey.Digit0 and <= PhysicalKey.Digit9)
      return ((char)('0' + (int)(physical - PhysicalKey.Digit0))).ToString();
    if (physical is >= PhysicalKey.F1 and <= PhysicalKey.F12)
      return "f" + (1 + (int)(physical - PhysicalKey.F1));
    if (physical is >= PhysicalKey.F13 and <= PhysicalKey.F24)
      return "f" + (13 + (int)(physical - PhysicalKey.F13));

    return physical switch
    {
      PhysicalKey.Enter or PhysicalKey.NumpadEnter => "enter",
      PhysicalKey.Escape => "escape",
      PhysicalKey.Backspace => "backspace",
      PhysicalKey.Tab => "tab",
      PhysicalKey.Space => "space",
      PhysicalKey.Delete => "delete",
      PhysicalKey.Insert => "insert",
      PhysicalKey.Home => "home",
      PhysicalKey.End => "end",
      PhysicalKey.PageUp => "page_up",
      PhysicalKey.PageDown => "page_down",
      PhysicalKey.ArrowUp => "arrow_up",
      PhysicalKey.ArrowDown => "arrow_down",
      PhysicalKey.ArrowLeft => "arrow_left",
      PhysicalKey.ArrowRight => "arrow_right",
      PhysicalKey.CapsLock => "caps_lock",
      PhysicalKey.NumLock => "num_lock",
      PhysicalKey.ScrollLock => "scroll_lock",
      PhysicalKey.PrintScreen => "print_screen",
      PhysicalKey.Pause => "pause",
      PhysicalKey.ShiftLeft or PhysicalKey.ShiftRight => "shift",
      PhysicalKey.ControlLeft or PhysicalKey.ControlRight => "ctrl",
      PhysicalKey.AltLeft or PhysicalKey.AltRight => "alt",
      PhysicalKey.MetaLeft or PhysicalKey.MetaRight => "super",
      _ => ToSnakeCase(string.IsNullOrEmpty(logical) ? physical.ToString() : logical),
    };
  }

  static string ToSnakeCase(string value)
  {
    var sb = new StringBuilder(value.Length + 4);
    foreach (char c in value)
    {
      if (char.IsUpper(c))
      {
        if (sb.Length > 0 && sb[^1] != '_') sb.Append('_');
        sb.Append(char.ToLowerInvariant(c));
      }
      else sb.Append(c);
    }
    return sb.ToString();
  }

  void OnClientStateChanged(RexConnectionState state, string message) =>
    Enqueue(new WorkItem(null, null, false, () => EmitState(state, message)));

  void OnClientTitleChanged(string title) =>
    Enqueue(new WorkItem(null, null, false, () =>
    {
      SessionTitle = title;
      TitleChanged?.Invoke(title);
    }));

  RexSessionInfo? _lastViewInfo;

  void OnClientViewChanged(RexSessionInfo info) =>
    Enqueue(new WorkItem(null, null, false, () =>
    {
      // 心跳重复广播同样的视图时连 pane 重建与重绘一并跳过，避免闪烁与无谓开销。
      if (SessionViewComparison.Same(_lastViewInfo, info)) return;
      _lastViewInfo = info;
      if (!string.IsNullOrEmpty(info.SessionId)) CurrentSessionId = info.SessionId;
      ApplySessionView(info);
      ViewChanged?.Invoke(info);
    }));

  IReadOnlyList<RexSessionEntryInfo>? _lastSessionList;

  void OnClientSessionListChanged(IReadOnlyList<RexSessionEntryInfo> sessions) =>
    Enqueue(new WorkItem(null, null, false, () =>
    {
      if (SessionViewComparison.SameSessions(_lastSessionList, sessions)) return;
      _lastSessionList = sessions;
      SessionListChanged?.Invoke(sessions);
    }));

  void OnClientHostListChanged(IReadOnlyList<RexHostInfo> hosts) =>
    Enqueue(new WorkItem(null, null, false, () => HostListChanged?.Invoke(hosts)));

  void OnClientActivityChanged(RexActivityState state) =>
    Enqueue(new WorkItem(null, null, false, () => ActivityChanged?.Invoke(state)));

  // ── Legacy single-stream events (used only when the client has no per-block events) ──

  void OnClientGridSizeChanged(RexTerminalGridSize size) =>
    Enqueue(new WorkItem(null, null, false, () =>
    {
      if (_blockEventsSeen) return;
      var block = FindFocusedBlock();
      if (block is not null)
      {
        ApplyBlockGridSize(block, size);
        return;
      }
      // Ignore an intermediate resize echo from a fast drag: the local engine already
      // reflowed to _requestedCols/_requestedRows on the latest layout frame.
      if (_requestedCols > 0 && _requestedRows > 0 &&
        (size.Columns != _requestedCols || size.Rows != _requestedRows) &&
        IsResizeActive(string.Empty))
        return;

      Cols = size.Columns;
      Rows = size.Rows;

      try { _primaryEngine?.Resize(size.Columns, size.Rows); } catch { }

      // The server's resize APC is an ECHO of our request. Never issue another
      // ResizeAsync from this handler: doing so would feed back into a new APC
      // and spin the UI dispatcher forever. Resizes originate only from
      // ResizeToViewport (layout) / ResizeToGrid (explicit) / SetDark.
      if (!_themeSent)
      {
        _themeSent = true;
        _ = SafeClientCall(c => c.SetThemeAsync(Dark));
      }
      PaintCurrentFrame();
      GridChanged?.Invoke(Cols, Rows, CellWidthPx, CellHeightPx);
    }));

  void OnClientColorsChanged(RexTerminalColors colors) =>
    Enqueue(new WorkItem(null, null, false, () =>
    {
      if (_blockEventsSeen) return;
      Colors = colors;
      ColorsChanged?.Invoke(colors);
      PaintCurrentFrame();
    }));

  void OnClientSnapshotReceived(byte[] data)
  {
    // RexSessionClient raises BOTH the per-block event and this legacy event for the
    // active block. Handling both would feed every chunk (including the byte-split
    // ESC / '[' pieces from the APC filter) twice, turning `ESC[` into `ESC ESC [ [`
    // and printing the rest of the escape sequence as literal text.
    if (_blockEventsSeen) return;
    Enqueue(new WorkItem(LegacyTargetBlock(), data, true, null));
  }

  void OnClientVtDataReceived(byte[] data)
  {
    if (_blockEventsSeen) return;
    ScanTerminalAlerts(data);
    Enqueue(new WorkItem(LegacyTargetBlock(), data, false, null));
  }

  void OnClientChildExited(int exitCode) =>
    Enqueue(new WorkItem(null, null, false, () =>
    {
      if (_blockEventsSeen) return;
      EmitState(RexConnectionState.Disconnected, $"远端子进程已退出（代码 {exitCode}）");
    }));

  string? LegacyTargetBlock()
  {
    if (_blockEventsSeen) return null;
    return _blockList.Count > 0 ? _focusedBlockId ?? Client?.ActiveBlockId : null;
  }

  // ── Per-block stream events ──

  void OnClientBlockSnapshotReceived(string blockId, byte[] data)
  {
    _blockEventsSeen = true;
    Enqueue(new WorkItem(blockId, data, true, null));
  }

  void OnClientBlockVtDataReceived(string blockId, byte[] data)
  {
    _blockEventsSeen = true;
    ScanTerminalAlerts(data);
    Enqueue(new WorkItem(blockId, data, false, null));
  }

  readonly TerminalAlertParser _alertParser = new();

  void ScanTerminalAlerts(byte[] data)
  {
    if (data is null || data.Length == 0) return;
    var alerts = _alertParser.Feed(data);
    if (alerts.Bell && NotificationSettings.ShouldPlayTerminalBell())
    {
      long now = Environment.TickCount64;
      if (now - _lastBellAtMs >= 120)
      {
        _lastBellAtMs = now;
        AppServices.PlayNotificationSound?.Invoke("Bell");
      }
    }
    if (alerts.Notifications.Count > 0 && NotificationSettings.ShouldShowTerminalNotifications())
    {
      foreach (var (title, body) in alerts.Notifications)
        AppServices.ShowTerminalNotification?.Invoke(title, body);
    }
  }

  void OnClientBlockGridSizeChanged(string blockId, RexTerminalGridSize size)
  {
    _blockEventsSeen = true;
    Enqueue(new WorkItem(blockId, null, false, () =>
    {
      var block = FindBlock(blockId);
      if (block is not null) ApplyBlockGridSize(block, size);
    }));
  }

  void OnClientBlockColorsChanged(string blockId, RexTerminalColors colors)
  {
    _blockEventsSeen = true;
    Enqueue(new WorkItem(blockId, null, false, () =>
    {
      var block = FindBlock(blockId);
      if (block is null) return;
      block.Colors = colors;
      if (block.IsFocused)
      {
        Colors = colors;
        ColorsChanged?.Invoke(colors);
      }
      PaintBlock(block);
    }));
  }

  void OnClientBlockChildExited(string blockId, int exitCode)
  {
    _blockEventsSeen = true;
    Enqueue(new WorkItem(blockId, null, false, () =>
    {
      var block = FindBlock(blockId);
      if (block is null || !block.IsFocused) return;
      EmitState(RexConnectionState.Disconnected, $"远端子进程已退出（代码 {exitCode}）");
    }));
  }

  void ApplyBlockGridSize(TerminalBlock block, RexTerminalGridSize size)
  {
    // A stale echo from an earlier drag frame must not reflow the local engine back
    // to an older grid while a newer local layout has already been applied.
    if (block.RequestedCols > 0 && block.RequestedRows > 0 &&
      (size.Columns != block.RequestedCols || size.Rows != block.RequestedRows) &&
      IsResizeActive(block.BlockId))
      return;

    block.Cols = size.Columns;
    block.Rows = size.Rows;
    try { block.Engine.Resize(size.Columns, size.Rows); } catch { }
    if (!block.ThemeSent)
    {
      block.ThemeSent = true;
      _ = SafeClientCall(c => c.SetBlockThemeAsync(block.BlockId, Dark));
    }
    PaintBlock(block);
    if (block.IsFocused)
    {
      Cols = size.Columns;
      Rows = size.Rows;
      GridChanged?.Invoke(Cols, Rows, CellWidthPx, CellHeightPx);
    }
  }

  // ── View → block model ──

  void ApplySessionView(RexSessionInfo info)
  {
    var windows = info.Windows;
    RexWindowInfo? window = null;
    if (windows is not null)
    {
      if (!string.IsNullOrEmpty(info.ActiveWindowId))
      {
        foreach (var w in windows)
        {
          if (string.Equals(w.Id, info.ActiveWindowId, StringComparison.Ordinal)) { window = w; break; }
        }
      }
      if (window is null && windows.Count > 0) window = windows[0];
    }

    var floats = window?.Layers ?? Array.Empty<RexLayerInfo>();
    _floats = floats;
    var floatBlockIds = new HashSet<string>(StringComparer.Ordinal);
    foreach (var f in floats)
      foreach (var id in f.AllBlockIds)
        if (!string.IsNullOrEmpty(id)) floatBlockIds.Add(id);

    var layout = window?.Layout;
    if (layout is null && window is not null)
    {
      var ids = new List<string>();
      if (window.Blocks is not null)
      {
        foreach (var p in window.Blocks)
          if (!string.IsNullOrEmpty(p.Id) && !floatBlockIds.Contains(p.Id) &&
            !ids.Contains(p.Id, StringComparer.Ordinal)) ids.Add(p.Id);
      }
      if (ids.Count == 0 && !string.IsNullOrEmpty(window.FocusedBlockId) &&
        !floatBlockIds.Contains(window.FocusedBlockId!))
        ids.Add(window.FocusedBlockId!);
      layout = BlockLayout.BuildFallback(ids);
    }

    string? zoomed = window?.Zoomed == true && !string.IsNullOrEmpty(window.ZoomedBlockId)
      ? window.ZoomedBlockId : null;
    if (zoomed is not null && layout is not null &&
      !BlockLayout.BlockIds(layout).Contains(zoomed, StringComparer.Ordinal))
      zoomed = null;

    _layout = layout;
    _zoomedBlockId = zoomed;

    string? focused = window?.FocusedBlockId;
    if (string.IsNullOrEmpty(focused)) focused = Client?.ActiveBlockId;
    _focusedBlockId = string.IsNullOrEmpty(focused) ? null : focused;

    SyncBlocks(layout, floats);
    if (_focusedBlockId is null || !_blockById.ContainsKey(_focusedBlockId))
      _focusedBlockId = _blockList.Count > 0 ? _blockList[0].BlockId : null;
    UpdateFocusFlags();

    if (_blockList.Count == 0)
    {
      _dividers = Array.Empty<DividerRect>();
      ClearPrimaryCanvas();
      RaiseBlocksChanged();
      return;
    }

    if (_viewportWidth > 0 && _viewportHeight > 0)
      _ = ResizeBlocksCore();
    else
      RaiseBlocksChanged();
    // 新 block 挂载并完成布局后再重绘：布局前 _surfaceRef 尚未 attach，InvalidatePaint 会丢失。
    if (_postAfterLayout is not null) _postAfterLayout(InvalidateCanvases);
    else InvalidateCanvases();
  }

  void SyncBlocks(RexLayoutNode? layout, IReadOnlyList<RexLayerInfo> floats)
  {
    var ids = layout is null ? new List<string>() : BlockLayout.BlockIds(layout).ToList();
    var floatByBlock = new Dictionary<string, RexLayerInfo>(StringComparer.Ordinal);
    foreach (var f in floats)
    {
      foreach (var id in f.AllBlockIds)
      {
        if (string.IsNullOrEmpty(id)) continue;
        floatByBlock[id] = f;
        if (!ids.Contains(id, StringComparer.Ordinal)) ids.Add(id);
      }
    }
    var wanted = new HashSet<string>(ids, StringComparer.Ordinal);

    foreach (var existing in _blockList.ToArray())
    {
      if (wanted.Contains(existing.BlockId)) continue;
      _blockById.Remove(existing.BlockId);
      _blockList.Remove(existing);
      ParkBlock(existing);
    }

    var ordered = new List<TerminalBlock>(ids.Count);
    foreach (var id in ids)
    {
      if (!_blockById.TryGetValue(id, out var block))
      {
        block = RentBlock(id);
        if (block is null) continue;
        _blockById[id] = block;
      }
      block.Layer = floatByBlock.TryGetValue(id, out var info) ? info : null;
      ordered.Add(block);
    }
    _blockList.Clear();
    _blockList.AddRange(ordered);
  }

  void ParkBlock(TerminalBlock block)
  {
    lock (_resizeSendGate) _resizePending.Remove(block.BlockId);
    _blockCache[block.BlockId] = block;
  }

  TerminalBlock? RentBlock(string blockId)
  {
    if (_blockCache.Remove(blockId, out var cached))
    {
      ReplayPendingSnapshot(cached);
      return cached;
    }
    return CreateBlock(blockId);
  }

  bool ReplayPendingSnapshot(TerminalBlock block)
  {
    if (!_pendingSnapshots.Remove(block.BlockId, out var pending)) return false;
    try
    {
      if (block.Engine.LoadSnapshot(pending, out var trailing))
      {
        if (trailing.Length > 0) block.Engine.WriteVt(trailing);
        var frame = block.Engine.CaptureFrame();
        block.LastFrame = frame;
        block.Canvas.UpdateFrame(frame);
      }
    }
    catch { }
    return true;
  }

  TerminalBlock? CreateBlock(string blockId)
  {
    if (string.IsNullOrEmpty(blockId)) return null;
    ITerminalEngine? engine = null;
    ITerminalCanvas? canvas = null;
    bool owns = false;
    bool primary = false;

    if (!_primaryConsumed && _primaryEngine is not null && _primaryCanvas is not null)
    {
      engine = _primaryEngine;
      canvas = _primaryCanvas;
      _primaryConsumed = true;
      primary = true;
    }
    else if (AppServices.BlockTerminalEngineFactory is not null)
    {
      engine = AppServices.BlockTerminalEngineFactory.Invoke();
      if (engine is not null)
      {
        owns = true;
        canvas = AppServices.BlockTerminalCanvasFactory?.Invoke(engine)
          ?? AppServices.TerminalCanvasFactory?.Invoke();
      }
    }
    else
    {
      engine = AppServices.TerminalEngineFactory?.Invoke();
      canvas = AppServices.TerminalCanvasFactory?.Invoke();
      owns = false;
    }

    if (engine is null || canvas is null)
    {
      if (owns)
      {
        try { engine?.Dispose(); } catch { }
      }
      if (primary) _primaryConsumed = false;
      return null;
    }

    try { canvas.SetFont(FontFamily, FontSizePx, LineHeight); } catch { }
    try { canvas.SetAppearance(CanvasAppearance()); } catch { }
    ApplyTheme(engine);
    canvas.CellMetricsChanged += OnCanvasCellMetricsChanged;
    var block = new TerminalBlock(blockId, engine, canvas, owns) { IsPrimary = primary };
    bool replayed = ReplayPendingSnapshot(block);
    if (primary && !replayed)
      try { canvas.UpdateFrame(EmptyFrame); } catch { }
    block.ThemeSent = true;
    _ = SafeClientCall(c => c.SetBlockThemeAsync(blockId, Dark));
    return block;
  }

  void DisposeBlock(TerminalBlock block)
  {
    if (block.IsPrimary)
    {
      // 宿主 primary 引擎只属于首个 block：不能回收给其它 tab，否则两个会话的 VT 会写进同一引擎。
      return;
    }
    block.Canvas.CellMetricsChanged -= OnCanvasCellMetricsChanged;
    lock (_resizeSendGate)
    {
      _resizePending.Remove(block.BlockId);
    }
    if (!block.OwnsEngine) return;
    try { block.Engine.Dispose(); } catch { }
  }

  TerminalBlock? FindBlock(string? blockId)
  {
    if (string.IsNullOrEmpty(blockId)) return null;
    return _blockById.TryGetValue(blockId!, out var block) ? block : null;
  }

  TerminalBlock? FindFocusedBlock()
  {
    if (_focusedBlockId is not null && _blockById.TryGetValue(_focusedBlockId, out var block)) return block;
    return _blockList.Count > 0 ? _blockList[0] : null;
  }

  void UpdateFocusFlags()
  {
    foreach (var block in _blockList)
      block.IsFocused = string.Equals(block.BlockId, _focusedBlockId, StringComparison.Ordinal);
    UpdateFocusedGridProperties();
  }

  void UpdateFocusedGridProperties()
  {
    var block = FindFocusedBlock();
    if (block is null) return;
    Cols = block.Cols > 0 ? block.Cols : Cols;
    Rows = block.Rows > 0 ? block.Rows : Rows;
  }

  void RaiseBlocksChanged()
  {
    var signature = BuildLayoutSignature();
    if (string.Equals(signature, _lastLayoutSignature, StringComparison.Ordinal)) return;
    _lastLayoutSignature = signature;
    try { BlocksChanged?.Invoke(); } catch { }
  }

  string BuildLayoutSignature()
  {
    var sb = new StringBuilder(128);
    sb.Append(_focusedBlockId ?? string.Empty).Append('|');
    sb.Append(_zoomedBlockId ?? string.Empty).Append('|');
    foreach (var block in _blockList)
    {
      var r = block.Rect;
      sb.Append(block.BlockId).Append(':')
        .Append(block.IsFocused ? '1' : '0')
        .Append(block.Visible ? '1' : '0')
        .Append(block.Layer is { } fi
          ? (fi.Minimized ? "m" : "n") + fi.ZIndex.ToString(System.Globalization.CultureInfo.InvariantCulture) + (fi.LayerId ?? "") + ":"
          : "t:")
        .Append(':').Append(r.X.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture))
        .Append(',').Append(r.Y.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture))
        .Append(',').Append(r.W.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture))
        .Append(',').Append(r.H.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture))
        .Append(';');
    }
    sb.Append('|');
    foreach (var d in _dividers)
    {
      sb.Append(d.Index).Append('@')
        .Append(d.X.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture))
        .Append(',').Append(d.Y.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture))
        .Append(';');
    }
    return sb.ToString();
  }

  void EmitState(RexConnectionState state, string message)
  {
    State = state;
    StatusMessage = message ?? string.Empty;
    ServerCatalog.PublishConnection(state, Endpoint, StatusMessage);
    StateChanged?.Invoke(state, StatusMessage);
  }

  void PaintBlock(TerminalBlock block)
  {
    try
    {
      var frame = block.Engine.CaptureFrame();
      if (frame.Rows.Count == 0 && block.LastFrame is { Rows.Count: > 0 } cached)
        frame = cached;
      block.LastFrame = frame;
      block.Canvas.UpdateFrame(frame);
    }
    catch { }
    try { TerminalFramePainted?.Invoke(); } catch { }
  }

  void PaintCurrentFrame()
  {
    if (_primaryEngine is null || _primaryCanvas is null) return;
    try
    {
      var frame = _primaryEngine.CaptureFrame();
      _primaryCanvas.UpdateFrame(frame);
    }
    catch { }
    try { TerminalFramePainted?.Invoke(); } catch { }
  }

  static readonly TerminalFrame EmptyFrame =
    new(Array.Empty<IReadOnlyList<TerminalCell>>(), 0, 0, false, false, 0, 0, null, null, null);

  void ClearPrimaryCanvas()
  {
    if (_primaryCanvas is null) return;
    try { _primaryCanvas.UpdateFrame(EmptyFrame); } catch { }
  }

  void Enqueue(WorkItem item)
  {
    if (_disposed) return;
    lock (_gate)
    {
      _pending.Enqueue(item);
      if (_flushPosted) return;
      _flushPosted = true;
    }

    if (_postToUi is null) Flush();
    else
    {
      try { _postToUi(Flush); }
      catch { Flush(); }
    }
  }

  void Flush()
  {
    WorkItem[] batch;
    lock (_gate)
    {
      _flushPosted = false;
      if (_pending.Count == 0) return;
      batch = _pending.ToArray();
      _pending.Clear();
    }

    HashSet<TerminalBlock>? dirtyBlocks = null;
    bool primaryDirty = false;
    bool paintedBlock = false;

    // 先执行视图/状态回调，再写入同一批的终端字节：切设备时新建的 block 才能接住同批到达的快照。
    foreach (var item in batch)
    {
      if (_disposed) return;
      item.Callback?.Invoke();
    }

    foreach (var item in batch)
    {
      if (_disposed) return;
      if (item.Bytes is { } bytes)
      {
        TerminalBlock? block = item.BlockId is null ? FindFocusedBlock() : FindBlock(item.BlockId);
        ITerminalEngine? engine = block?.Engine ?? (block is null && _blockList.Count == 0 ? _primaryEngine : null);
        if (engine is null && item.IsSnapshot && item.BlockId is not null)
        {
          // 后台块的数据流先于 block 创建：暂存快照，等 RentBlock/CreateBlock 时回放，避免首屏永久空白。
          _pendingSnapshots[item.BlockId] = bytes;
        }
        if (engine is not null)
        {
          try
          {
            bool wrote = false;
            if (item.IsSnapshot)
            {
              bool loaded = engine.LoadSnapshot(bytes, out var trailing);
              if (loaded)
              {
                if (trailing.Length > 0) engine.WriteVt(trailing);
                wrote = true;
              }
            }
            else
            {
              engine.WriteVt(bytes);
              wrote = true;
            }
            if (wrote)
            {
              if (block is not null)
              {
                (dirtyBlocks ??= new HashSet<TerminalBlock>()).Add(block);
                paintedBlock = true;
              }
              else
              {
                primaryDirty = true;
              }
            }
          }
          catch
          {
            // A malformed frame must not tear down the UI loop.
          }
        }
      }
    }

    if (dirtyBlocks is not null)
    {
      foreach (var block in dirtyBlocks) PaintBlock(block);
    }
    if (primaryDirty || (!paintedBlock && dirtyBlocks is null)) PaintCurrentFrame();
  }

  Task SafeClientCall(Func<IRexSessionClient, Task> call)
  {
    var client = Client;
    if (client is null || _disposed || call is null) return Task.CompletedTask;
    try { return call(client) ?? Task.CompletedTask; }
    catch { return Task.CompletedTask; }
  }

  async Task<T> SafeClientCall<T>(Func<IRexSessionClient, Task<T>> call, T fallback)
  {
    var client = Client;
    if (client is null || _disposed || call is null) return fallback;
    try { return await call(client).ConfigureAwait(false); }
    catch { return fallback; }
  }

  public void Dispose()
  {
    if (_disposed) return;
    _disposed = true;

    if (_primaryCanvas is not null)
      _primaryCanvas.CellMetricsChanged -= OnCanvasCellMetricsChanged;
    SettingsStore.Changed -= OnSettingsChanged;
    ThemePalette.ThemeChanged -= OnThemeChanged;
    lock (_resizeSendGate)
    {
      _resizeInFlight.Clear();
      _resizePending.Clear();
    }

    UnsubscribeClient(_client);

    foreach (var block in _blockList)
    {
      if (block.IsPrimary) continue;
      block.Canvas.CellMetricsChanged -= OnCanvasCellMetricsChanged;
      if (block.OwnsEngine)
      {
        try { block.Engine.Dispose(); } catch { }
      }
    }
    foreach (var cached in _blockCache.Values) DisposeBlock(cached);
    _blockCache.Clear();
    _pendingSnapshots.Clear();
    _blockList.Clear();
    _blockById.Clear();

    lock (_gate)
    {
      _pending.Clear();
      _flushPosted = false;
    }
    // The host owns the primary engine/canvas instances via factories; only the client session is disposed here.
    if (Client is not null) _ = SafeDisposeAsync(Client);
  }

  static async Task SafeDisposeAsync(IRexSessionClient client)
  {
    try { await client.DisposeAsync(); } catch { }
  }

  readonly record struct WorkItem(string? BlockId, byte[]? Bytes, bool IsSnapshot, Action? Callback);
}
