using System;
using awaex.Shell.Interaction;
using awaex.Shell.Models;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using AwAUI.Mvvm;
using AwAUI.Platform;
using AwAUI.UI;
using Awaex;
using Awaex.Protocol;
using awaex.I18n;
using awaex.Notification;
using awaex.Platform;
using awaex.Settings;
using awaex.Settings.Catalogs;
using AwAUI.Shadcn;
using awaex.Windowing;

namespace awaex.Shell.Services;

// 应用级唯一权威服务，与一个 Rex Server 对齐；所有主界面状态以 INPC 属性暴露给 ViewModel。
public sealed class RexAppService : ObservableObject
{
  public Action<Action> PostToUi { get; set; } = a => a();
  public Action<Action> PostToUiDeferred { get; set; } = a => a();
  public Func<Window?> GetHostWindow { get; set; } = () => null;
  public Func<UIRoot?> GetRoot { get; set; } = () => null;
  public Func<PlatformServices> GetPlatform { get; set; } = () => throw new InvalidOperationException();
  public Func<AppPreferences> GetPreferences { get; set; } = () => AppPreferences.Load();
  public ToastStore ToastStore { get; } = new();
  public Func<string, string> T { get; set; } = s => s;
  public Func<string, object[], string> TFormat { get; set; } = (s, _) => s;

  readonly Dictionary<string, HostConnection> _connections = new(StringComparer.Ordinal);
  ManagedHostWatcher? _hostWatcher;
  string? _connectingToastId;
  // 多窗口共用本服务：记下每个窗口的控制器及其本机客户端，卸载时只释放自己的那份。
  readonly List<SessionController> _attachedControllers = new();
  readonly Dictionary<SessionController, IRexSessionClient?> _localClients = new();

  SessionController? _controller;
  public SessionController? Controller
  {
    get => _controller;
    private set
    {
      if (ReferenceEquals(_controller, value)) return;
      _controller = value;
      RaisePropertyChanged(nameof(Controller));
    }
  }

  RexConnectionState _connectionState = RexConnectionState.Disconnected;
  public RexConnectionState ConnectionState
  {
    get => _connectionState;
    set
    {
      SetProperty(ref _connectionState, value);
      RaisePropertyChanged(nameof(ShowBlockError));
    }
  }

  string _statusMessage = "未连接";
  public string StatusMessage
  {
    get => _statusMessage;
    set
    {
      SetProperty(ref _statusMessage, value);
      RaisePropertyChanged(nameof(ShowBlockError));
    }
  }

  string _workspaceLabel = "未连接";
  public string WorkspaceLabel
  {
    get => _workspaceLabel;
    set => SetProperty(ref _workspaceLabel, value);
  }

  IReadOnlyList<RexSessionEntryInfo> _sessions = [];
  public IReadOnlyList<RexSessionEntryInfo> Sessions
  {
    get => _sessions;
    set => SetProperty(ref _sessions, value);
  }

  IReadOnlyList<RexWindowInfo> _windows = [];
  public IReadOnlyList<RexWindowInfo> Windows
  {
    get => _windows;
    set
    {
      SetProperty(ref _windows, value);
      RaisePropertyChanged(nameof(WindowTitleText));
    }
  }

  string _currentSessionId = string.Empty;
  public string CurrentSessionId
  {
    get => _currentSessionId;
    set => SetProperty(ref _currentSessionId, value);
  }

  string _activeWindowId = string.Empty;
  public string ActiveWindowId
  {
    get => _activeWindowId;
    set
    {
      SetProperty(ref _activeWindowId, value);
      RaisePropertyChanged(nameof(WindowTitleText));
    }
  }

  string _endpoint = AppPreferences.DefaultEndpoint;
  public string Endpoint
  {
    get => _endpoint;
    set => SetProperty(ref _endpoint, value);
  }

  string _activeHostId = string.Empty;
  public string ActiveHostId
  {
    get => _activeHostId;
    set => SetProperty(ref _activeHostId, value);
  }

  IReadOnlyList<HostGroup> _hosts = [];
  public IReadOnlyList<HostGroup> Hosts
  {
    get => _hosts;
    set => SetProperty(ref _hosts, value);
  }

  IReadOnlyList<TerminalBlock> _blocks = [];
  public IReadOnlyList<TerminalBlock> Blocks
  {
    get => _blocks;
    set => SetProperty(ref _blocks, value);
  }

  IReadOnlyList<DividerRect> _dividers = [];
  public IReadOnlyList<DividerRect> Dividers
  {
    get => _dividers;
    set => SetProperty(ref _dividers, value);
  }

  IReadOnlyList<RexLayerInfo> _floats = [];
  public IReadOnlyList<RexLayerInfo> Layers
  {
    get => _floats;
    set => SetProperty(ref _floats, value);
  }

  string _focusedBlockId = string.Empty;
  public string FocusedBlockId
  {
    get => _focusedBlockId;
    set => SetProperty(ref _focusedBlockId, value);
  }

  int _rows = 32;
  public int Rows
  {
    get => _rows;
    set => SetProperty(ref _rows, value);
  }

  bool _canvasReady;
  public bool CanvasReady
  {
    get => _canvasReady;
    set => SetProperty(ref _canvasReady, value);
  }

  CommonSettings.TerminalOptions _terminalOptions = CommonSettings.ReadTerminalOptions();
  public CommonSettings.TerminalOptions TerminalOptions
  {
    get => _terminalOptions;
    set => SetProperty(ref _terminalOptions, value);
  }

  string _actionHint = string.Empty;
  public string ActionHint
  {
    get => _actionHint;
    set => SetProperty(ref _actionHint, value);
  }

  string _language = LanguageService.Current;
  public string Language
  {
    get => _language;
    set => SetProperty(ref _language, value);
  }

  int _notificationSettingsVersion;
  public int NotificationSettingsVersion
  {
    get => _notificationSettingsVersion;
    set
    {
      SetProperty(ref _notificationSettingsVersion, value);
      RaisePropertyChanged(nameof(WindowTitleText));
    }
  }

  string _toastPositionSetting = SettingsStore.GetString(ToastCenter.PositionSettingKey);
  public string ToastPositionSetting
  {
    get => _toastPositionSetting;
    set
    {
      SetProperty(ref _toastPositionSetting, value);
      RaisePropertyChanged(nameof(ToastPosition));
    }
  }

  string _titlebarMode = SettingsStore.GetString("interface.titlebar_mode");
  public string TitlebarMode
  {
    get => _titlebarMode;
    set => SetProperty(ref _titlebarMode, value);
  }

  bool _showWindowControls = SettingsStore.GetBool("interface.show_window_controls");
  public bool ShowWindowControls
  {
    get => _showWindowControls;
    set => SetProperty(ref _showWindowControls, value);
  }

  bool _transparentRoot = WindowAppearance.TransparentRoot;
  public bool TransparentRoot
  {
    get => _transparentRoot;
    set
    {
      SetProperty(ref _transparentRoot, value);
      RaisePropertyChanged(nameof(RootClass));
    }
  }

  Thickness _titleBarInsets;
  public Thickness TitleBarInsets
  {
    get => _titleBarInsets;
    set => SetProperty(ref _titleBarInsets, value);
  }

  bool _maximized;
  public bool Maximized
  {
    get => _maximized;
    set => SetProperty(ref _maximized, value);
  }

  bool _sidebarOpen = true;
  public bool SidebarOpen
  {
    get => _sidebarOpen;
    set
    {
      SetProperty(ref _sidebarOpen, value);
      RaisePropertyChanged(nameof(SidebarOnLeft));
      RaisePropertyChanged(nameof(MainBlockClass));
      RaisePropertyChanged(nameof(TopbarClass));
    }
  }

  double _sidebarWidth = 20;
  public double SidebarWidth
  {
    get => _sidebarWidth;
    set => SetProperty(ref _sidebarWidth, value);
  }

  string _tabPlacement = "Right";
  public string TabPlacement
  {
    get => _tabPlacement;
    set
    {
      SetProperty(ref _tabPlacement, value);
      RaisePropertyChanged(nameof(SidebarOnLeft));
      RaisePropertyChanged(nameof(MainBlockClass));
      RaisePropertyChanged(nameof(TopbarClass));
    }
  }

  bool _showHello;
  public bool ShowHello
  {
    get => _showHello;
    set => SetProperty(ref _showHello, value);
  }

  bool _welcomeSelected;
  public bool WelcomeSelected
  {
    get => _welcomeSelected;
    set => SetProperty(ref _welcomeSelected, value);
  }

  IReadOnlyList<string> _paletteCommandIds = [];
  public IReadOnlyList<string> PaletteCommandIds
  {
    get => _paletteCommandIds;
    set => SetProperty(ref _paletteCommandIds, value);
  }

  string _dismissedBlockError = string.Empty;
  public string DismissedBlockError
  {
    get => _dismissedBlockError;
    set
    {
      SetProperty(ref _dismissedBlockError, value);
      RaisePropertyChanged(nameof(ShowBlockError));
    }
  }

  public event Action? TerminalFramePainted;
  public event Action<RexActivityState>? ActivityChanged;
  public event Action? TerminalInputSent;
  // SSH 设备缺口令或远程主机要求登录时，由视图层弹出添加主机浮层。
  public event Action<string, bool>? AddHostRequested;

  public bool ShowBlockError => ConnectionState == RexConnectionState.Error &&
    !string.IsNullOrWhiteSpace(StatusMessage) && StatusMessage != DismissedBlockError;

  public string WindowTitleText
  {
    get
    {
      _ = NotificationSettingsVersion;
      return UiPresentation.WindowTitleText(Windows, ActiveWindowId);
    }
  }

  public ToasterPosition ToastPosition => ToastCenter.ToPosition(ToastPositionSetting);
  public bool SidebarOnLeft => SidebarOpen && TabPlacement == "Left";
  public string RootClass => "flex h-full w-full flex-col text-foreground" +
    (TransparentRoot ? " awaex-root-transparent" : " bg-background");
  public string LayoutRowClass => "flex min-h-0 flex-1 awaex-layout-row";
  public string MainBlockClass => "flex min-w-0 flex-1 flex-col" + (SidebarOnLeft ? " order-1" : string.Empty);
  public string TopbarClass => MainUiStyles.TopbarClass(SidebarOpen, TabPlacement);

  public void AttachController(SessionController controller)
  {
    if (!_attachedControllers.Contains(controller)) _attachedControllers.Add(controller);
    if (ReferenceEquals(_controller, controller)) return;
    // 其他窗口的控制器仍在其窗口里工作，换当前控制器时只解绑不释放。
    if (_controller is { } previous)
    {
      previous.StateChanged -= OnControllerStateChanged;
      previous.GridChanged -= OnControllerGridChanged;
      previous.SessionListChanged -= OnControllerSessionListChanged;
      previous.ActivityChanged -= OnControllerActivityChanged;
      previous.BlocksChanged -= OnControllerBlocksChanged;
      previous.TerminalFramePainted -= OnControllerTerminalFramePainted;
      previous.TerminalInputSent -= OnControllerTerminalInputSent;
    }
    controller.StateChanged += OnControllerStateChanged;
    controller.GridChanged += OnControllerGridChanged;
    controller.SessionListChanged += OnControllerSessionListChanged;
    controller.ActivityChanged += OnControllerActivityChanged;
    controller.BlocksChanged += OnControllerBlocksChanged;
    controller.TerminalFramePainted += OnControllerTerminalFramePainted;
    controller.TerminalInputSent += OnControllerTerminalInputSent;
    Controller = controller;
    // 控制器在挂载阶段才创建，需显式刷新一次把自绘画布挂到树上。
    CanvasReady = controller.Canvas is not null;
    TerminalFramePainted?.Invoke();
  }

  public void DetachController()
  {
    var controller = _controller;
    if (controller is null) return;
    controller.StateChanged -= OnControllerStateChanged;
    controller.GridChanged -= OnControllerGridChanged;
    controller.SessionListChanged -= OnControllerSessionListChanged;
    controller.ActivityChanged -= OnControllerActivityChanged;
    controller.BlocksChanged -= OnControllerBlocksChanged;
    controller.TerminalFramePainted -= OnControllerTerminalFramePainted;
    controller.TerminalInputSent -= OnControllerTerminalInputSent;
    Controller = null;
    controller.Dispose();
  }

  // 窗口卸载：只释放该窗口的控制器与它持有的连接，本机设备条目转交给仍在的窗口；
  // 最后一个窗口离开时才整体清理。
  public void ReleaseController(SessionController? controller)
  {
    if (controller is not null)
    {
      _attachedControllers.Remove(controller);
      _localClients.Remove(controller);
      if (ReferenceEquals(_controller, controller)) DetachController();
      else controller.Dispose();
      // 当前控制器所属窗口离开后，把仍在的窗口顶上，设置页等桥接操作才有落点。
      if (_controller is null && _attachedControllers.FirstOrDefault() is { } next) AttachController(next);
      var client = controller.Client;
      var heir = _localClients.Values.FirstOrDefault(c => !ReferenceEquals(c, client));
      foreach (var conn in _connections.Values.Where(c => ReferenceEquals(c.Client, client)).ToArray())
      {
        if (conn.IsLocal && heir is not null) conn.Rebind(heir);
        else UnregisterConnection(conn.Id);
      }
      if (!_connections.ContainsKey(ActiveHostId))
        ActiveHostId = _connections.Values.FirstOrDefault(c => c.IsLocal)?.Id
          ?? _connections.Values.FirstOrDefault()?.Id ?? string.Empty;
      Hosts = BuildHosts();
    }
    if (_attachedControllers.Count == 0) DisposeConnections();
  }

  void OnControllerStateChanged(RexConnectionState state, string message) => PostToUi(() =>
  {
    bool becameConnected = state == RexConnectionState.Connected &&
      ConnectionState != RexConnectionState.Connected;
    string text = state == RexConnectionState.Connected && string.IsNullOrWhiteSpace(message)
      ? "已连接"
      : message ?? string.Empty;
    ConnectionState = state;
    StatusMessage = text;
    if (becameConnected)
    {
      DismissedBlockError = string.Empty;
      if (WorkspaceLabel == "未连接") WorkspaceLabel = "Rex 会话";
      Hosts = BuildHosts();
    }
  });

  // 主界面当前会话/窗口状态一律取自活动设备的 HostConnection，避免活动/非活动设备两套口径。
  void SyncActiveHostState()
  {
    if (!_connections.TryGetValue(ActiveHostId, out var conn) || conn.View is not { } view) return;
    WorkspaceLabel = string.IsNullOrEmpty(view.Label) ? "Rex 会话" : view.Label!;
    Windows = view.Windows;
    if (view.Sessions is not null) Sessions = view.Sessions;
    if (!string.IsNullOrEmpty(view.SessionId)) CurrentSessionId = view.SessionId!;
    ActiveWindowId = view.ActiveWindowId ?? string.Empty;
  }

  void OnControllerGridChanged(int cols, int rows, double cellWidthPx, double cellHeightPx) =>
    PostToUi(() => Rows = rows);

  void OnControllerSessionListChanged(IReadOnlyList<RexSessionEntryInfo> sessions) =>
    PostToUi(() => Sessions = sessions);

  void OnControllerActivityChanged(RexActivityState state) => PostToUi(() => ActivityChanged?.Invoke(state));

  void OnControllerBlocksChanged() => PostToUi(() =>
  {
    if (Controller is not { } c) return;
    Blocks = c.Blocks;
    Dividers = c.Dividers;
    Layers = c.Layers;
    FocusedBlockId = c.FocusedBlockId ?? string.Empty;
    // 无窗格时显示兜底主画布，重建后须重绘以免残留上一会话画面。
    if (c.Blocks.Count == 0) c.Canvas?.InvalidatePaint();
  });

  void OnControllerTerminalFramePainted() => TerminalFramePainted?.Invoke();
  void OnControllerTerminalInputSent() => TerminalInputSent?.Invoke();

  // 侧栏会话树：当前会话用实时 Windows 列表，其余会话用目录缓存。
  public IReadOnlyList<SessionGroup> BuildSessionGroups()
  {
    var sessions = Sessions;
    var windows = Windows;
    var currentId = CurrentSessionId;
    var groups = new List<SessionGroup>(sessions.Count + 1);
    bool hasCurrent = false;
    foreach (var s in sessions)
    {
      if (s is null) continue;
      bool isCurrent = string.Equals(s.Id, currentId, StringComparison.Ordinal);
      if (isCurrent) hasCurrent = true;
      IReadOnlyList<RexWindowInfo> rows = isCurrent && windows.Count > 0
        ? windows
        : s.Windows ?? [];
      groups.Add(new SessionGroup(s.Id, string.IsNullOrEmpty(s.Label) ? s.Id : s.Label, rows, isCurrent,
        isCurrent ? ActiveWindowId : s.ActiveWindowId));
    }
    if (!hasCurrent && windows.Count > 0)
    {
      var label = string.IsNullOrEmpty(WorkspaceLabel) ? "会话" : WorkspaceLabel;
      groups.Insert(0, new SessionGroup(currentId, label, windows, true, ActiveWindowId));
    }
    return groups;
  }

  void RegisterConnection(HostConnection conn)
  {
    _connections[conn.Id] = conn;
    conn.Changed += OnHostConnectionChanged;
  }

  void UnregisterConnection(string id)
  {
    if (!_connections.Remove(id, out var conn)) return;
    conn.Changed -= OnHostConnectionChanged;
    _ = conn.DisposeAsync();
  }

  public void DisposeConnections()
  {
    _ = _hostWatcher?.DisposeAsync();
    _hostWatcher = null;
    foreach (var conn in _connections.Values)
      _ = conn.DisposeAsync();
    _connections.Clear();
  }

  void OnHostConnectionChanged() => PostToUi(() =>
  {
    SyncActiveHostState();
    Hosts = BuildHosts();
  });

  public IReadOnlyList<HostGroup> BuildHosts()
  {
    var activeId = ActiveHostId;
    var activeConnect = Endpoint;
    var result = new List<HostGroup>();
    var seen = new HashSet<string>(StringComparer.Ordinal);
    foreach (var conn in _connections.Values)
    {
      seen.Add(conn.Id);
      result.Add(new HostGroup(conn.Id, conn.Label, conn.Endpoint,
        string.Equals(conn.Id, activeId, StringComparison.Ordinal),
        conn.IsLocal, conn.BuildSessionGroups(), conn.State));
    }
    foreach (var host in ManagedHostCatalog.Hosts)
    {
      if (seen.Contains(host.Id)) continue;
      var endpoint = HostCatalog.PreferredEndpoint(host);
      if (endpoint is null) continue;
      result.Add(new HostGroup(host.Id, host.Label, endpoint, false,
        RexManagement.IsLocalEndpoint(endpoint)));
    }
    if (seen.Count == 0 && RexManagement.IsLocalEndpoint(activeConnect))
    {
      var status = ServerCatalog.Status;
      var id = status?.HostId ?? status?.InstanceId ?? activeConnect;
      result.Insert(0, new HostGroup(id, Environment.MachineName, activeConnect, true, true));
    }
    // Rex hosts.list 按标签排序，设备顺序只保存在本地设置里。
    var order = HostOrder;
    if (order.Count > 0)
    {
      var ranks = new Dictionary<string, int>(StringComparer.Ordinal);
      for (int i = 0; i < order.Count; i++) ranks[order[i]] = i;
      return result.Select((d, i) => (Host: d, Index: i))
        .OrderBy(x => ranks.TryGetValue(x.Host.Id, out var r) ? r : int.MaxValue)
        .ThenBy(x => x.Index)
        .Select(x => x.Host)
        .ToList();
    }
    return result;
  }

  public IReadOnlyList<string> HostOrder =>
    SettingsStore.GetString("interface.host_order")
      .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

  // 设备拖动排序只影响本机 UI；Rex hosts.list 自身按标签排序，没有服务端顺序字段。
  public void MoveHost(string hostId, string? beforeHostId)
  {
    if (string.IsNullOrEmpty(hostId) || string.Equals(hostId, beforeHostId, StringComparison.Ordinal)) return;
    var ids = new List<string>(HostOrder);
    foreach (var d in Hosts)
      if (!ids.Contains(d.Id)) ids.Add(d.Id);
    if (!ids.Remove(hostId)) return;
    int index = string.IsNullOrEmpty(beforeHostId) ? ids.Count : ids.IndexOf(beforeHostId!);
    if (index < 0) return;
    ids.Insert(index, hostId);
    SettingsStore.SetString("interface.host_order", string.Join(';', ids));
    Hosts = BuildHosts();
  }

  public async Task RefreshManagedHostsAsync()
  {
    try
    {
      var hosts = await RexManagement.ListHostsAsync(AppPreferences.DefaultEndpoint);
      ManagedHostCatalog.Update(hosts);
      PostToUi(() => Hosts = BuildHosts());
    }
    catch { }
  }

  public async Task ConnectWithAutoStartAsync(string endpoint)
  {
    var controller = Controller;
    if (controller is null) return;
    bool attempted = false, started = false;
    string startOutput = string.Empty;
    try
    {
      (attempted, started, startOutput) =
        await ServerProcess.EnsureLocalServerStartedAsync(endpoint, Environment.GetEnvironmentVariable);
    }
    catch (Exception ex) { startOutput = ex.Message; }
    if (Controller is null) return;

    var status = ServerCatalog.Status;
    var id = status?.HostId ?? status?.InstanceId ?? "local:" + endpoint;
    // 同一台本机 server 只登记一条设备：后挂载的窗口接管它并连自己的客户端，不再多出一条。
    var local = _connections.Values.FirstOrDefault(c =>
      c.IsLocal && RexManagement.SameEndpoint(c.Endpoint, endpoint));
    if (local is null)
    {
      local = new HostConnection(id, Environment.MachineName, endpoint, isLocal: true, client: controller.Client);
      RegisterConnection(local);
    }
    else local.Rebind(controller.Client);
    _localClients[controller] = local.Client;
    ActiveHostId = local.Id;
    Hosts = BuildHosts();
    string? failure = attempted && !started
      ? TFormat("Could not start Rex Server: {0}", [string.IsNullOrWhiteSpace(startOutput) ? T("Server is not running.") : startOutput])
      : null;
    bool connected = false;
    try { connected = await local.ConnectAsync(endpoint); }
    catch (Exception ex) { failure ??= ConnectionErrors.Describe(endpoint, ex); }
    if (!connected)
    {
      ShowConnectToast(failure ?? T("Server is not running."), ToastKind.Error);
    }
    else
    {
      // AttachClient 是幂等的（同一个 Client），这里只刷新视图把会话与标签挂上。
      await controller.RefreshViewAsync();
    }
    await RefreshManagedHostsAsync();
    _hostWatcher ??= new ManagedHostWatcher(AppPreferences.DefaultEndpoint, OnManagedHostsChanged);
    // 启动时把托管主机接入，状态与官方客户端保持一致；不切换当前活动设备。
    _ = AutoConnectManagedHostsAsync();
  }

  // 官方在 home 服务里添加/移除主机时同步目录，并清掉已不在目录里的远端连接。
  void OnManagedHostsChanged() => PostToUi(() => _ = SyncManagedHostsAsync());

  async Task SyncManagedHostsAsync()
  {
    await RefreshManagedHostsAsync();
    var hosts = ManagedHostCatalog.Hosts;
    var stale = new List<HostConnection>();
    foreach (var conn in _connections.Values)
    {
      if (conn.IsLocal) continue;
      bool listed = hosts.Any(h => string.Equals(h.Id, conn.Id, StringComparison.Ordinal) ||
        h.Endpoints.Any(e => RexManagement.SameEndpoint(e, conn.Endpoint)));
      if (!listed) stale.Add(conn);
    }
    foreach (var conn in stale) UnregisterConnection(conn.Id);
    if (stale.Count > 0 &&
        stale.Any(c => string.Equals(c.Id, ActiveHostId, StringComparison.Ordinal)))
    {
      var fallback = _connections.Values.FirstOrDefault(c => c.IsLocal)
        ?? _connections.Values.FirstOrDefault();
      if (fallback is not null) await ActivateHostAsync(fallback);
    }
    Hosts = BuildHosts();
    // 官方连上/断开主机时，与启动一样自动发现并复用它的隧道，不用等用户点 tab。
    await AutoConnectManagedHostsAsync();
  }

  async Task AutoConnectManagedHostsAsync()
  {
    var pending = new List<HostGroup>();
    foreach (var host in BuildHosts())
    {
      if (host.IsLocal || _connections.ContainsKey(host.Id)) continue;
      var connect = await ResolveConnectAsync(host, askForSecret: false);
      if (connect is null) { pending.Add(host); continue; }
      try { await ConnectHostAsync(host, activate: false, connectOverride: connect); }
      catch (Exception ex) { Diag.Write($"AUTOCONNECT error {host.Label}: {ex.Message}"); }
    }
    // 官方客户端可能比 awaex 稍晚建好隧道，补一次短延迟探测，不必等用户点 tab。
    if (pending.Count > 0)
    {
      await Task.Delay(3000);
      foreach (var host in pending)
      {
        if (_connections.ContainsKey(host.Id)) continue;
        var connect = await ResolveConnectAsync(host, askForSecret: false);
        if (connect is null) continue;
        try { await ConnectHostAsync(host, activate: false, connectOverride: connect); }
        catch (Exception ex) { Diag.Write($"AUTOCONNECT error {host.Label}: {ex.Message}"); }
      }
    }
  }

  // 统一的 SSH 拨号地址解析：有内存口令时自己拨号，否则复用官方隧道；启动与点击共用。
  async Task<string?> ResolveConnectAsync(HostGroup host, bool askForSecret)
  {
    string endpoint = host.Endpoint;
    if (string.IsNullOrEmpty(endpoint) ||
        !endpoint.StartsWith("ssh://", StringComparison.OrdinalIgnoreCase)) return endpoint;
    if (!string.IsNullOrEmpty(await SshSecrets.GetAsync(SshTarget.Parse(endpoint).Key)))
    {
      var parsed = RemoteTargetParser.TryParse(endpoint, ManagedHostCatalog.Hosts,
          out var target, out _) && target is not null ? target : null;
      return parsed?.Connect ?? endpoint;
    }
    string? shared = await OfficialTunnelCatalog.FindLocalEndpointAsync(endpoint);
    if (shared is null && askForSecret)
      PostToUi(() => AddHostRequested?.Invoke(host.Label + "=" + endpoint, true));
    return shared;
  }

  public void ConnectFromSettings(string endpoint)
  {
    var host = BuildHosts().FirstOrDefault(d => RexManagement.SameEndpoint(d.Endpoint, endpoint));
    if (host is null)
    {
      host = new HostGroup(endpoint, RemoteTargetParser.DeriveLabel(endpoint), endpoint,
        false, RexManagement.IsLocalEndpoint(endpoint));
    }
    _ = ConnectHostAsync(host);
    GetPreferences().Endpoint = endpoint;
    GetPreferences().Save(GetPlatform());
  }

  public async Task ReconnectAsync()
  {
    if (_connections.TryGetValue(ActiveHostId, out var conn))
      await ConnectHostAsync(new HostGroup(conn.Id, conn.Label, conn.Endpoint, true, conn.IsLocal), true);
    else if (Controller is not null)
      await Controller.ConnectAsync(Endpoint);
  }

  // 远程连接浮层：试连通过后新增一台设备并登记到本机 Rex 的管理列表，原设备保持在线。
  public async Task<RemoteConnectOutcome> ConnectRemoteAsync(RemoteTarget target, string? secret)
  {
    var controller = Controller;
    if (controller is null) return RemoteConnectOutcome.Failure(T("The Rex client is unavailable."));

    // pair:// 与 tailnet:// 只能由 Rex 自己拨号，awaex 只负责登记。
    if (target.Kind == RemoteTargetKind.RexManaged)
    {
      bool saved = await RegisterHostAsync(controller, target.Label, target.Endpoint, target.Endpoint);
      return saved
        ? RemoteConnectOutcome.Success(TFormat("Saved {0}.", [target.Label]))
        : RemoteConnectOutcome.Failure(T("Could not save the host."));
    }

    // Connect 是 awaex 自己的拨号写法；Endpoint 只用于写进 Rex 主机列表。
    string connect = target.Connect ?? target.Endpoint;
    var ssh = target.Kind == RemoteTargetKind.Ssh ? SshTarget.Parse(connect) : default;
    if (target.Kind == RemoteTargetKind.Ssh && !string.IsNullOrEmpty(secret))
      SshSecrets.Set(ssh.Key, secret);

    var connecting = TFormat("Connecting to {0}…", [target.Label]);
    PostToUi(() => ActionHint = connecting);
    ShowConnectToast(connecting, ToastKind.Working);

    var probe = await controller.ProbeAsync(connect);
    if (probe.NeedsSecret)
    {
      PostToUi(() =>
      {
        ActionHint = string.Empty;
        AddHostRequested?.Invoke(target.Label + "=" + target.Endpoint, true);
      });
      return RemoteConnectOutcome.Secret(TFormat("{0} asked to sign in. Enter its SSH secret.", [ssh.Key]));
    }
    if (!probe.Ok)
    {
      PostToUi(() => ActionHint = string.Empty);
      ShowConnectToast(probe.Message, ToastKind.Error);
      return RemoteConnectOutcome.Failure(probe.Message);
    }

    string id = target.Label + "@" + target.Endpoint;
    // 每台设备持有独立会话客户端：连上远程是「添加」，不是替换当前设备。
    var host = new HostConnection(id, target.Label, target.Endpoint, connect,
      RexManagement.IsLocalEndpoint(connect));
    try
    {
      if (!await host.ConnectAsync(connect))
      {
        await host.DisposeAsync();
        PostToUi(() => ActionHint = string.Empty);
        string failed = awaex.I18n.LanguageService.Format("error.connect.failed", target.Label);
        ShowConnectToast(failed, ToastKind.Error);
        return RemoteConnectOutcome.Failure(failed);
      }
    }
    catch (Exception ex)
    {
      await host.DisposeAsync();
      PostToUi(() => ActionHint = string.Empty);
      string message = ConnectionErrors.Describe(connect, ex);
      ShowConnectToast(message, ToastKind.Error);
      return RemoteConnectOutcome.Failure(message);
    }

    if (target.Persist)
    {
      await RegisterHostAsync(controller, target.Label, target.Endpoint, connect);
      var managedHost = ManagedHostCatalog.Hosts.FirstOrDefault(h =>
          h.Endpoints.Any(e => RexManagement.SameEndpoint(e, target.Endpoint)));
      if (managedHost is not null) { id = managedHost.Id; host.Id = id; }
      // 官方开启远程控制时让它连同一台主机，两个前端就能共享远端 Server 的会话视图。
      _ = OfficialHostBridge.ConnectHostAsync(AppPreferences.DefaultEndpoint, target.Label);
    }

    // 同一台机器经另一种通道接入时丢弃旧连接，用新连接顶替，避免同一主机出现两次。
    string? hostId = host.HostId ?? ServerCatalog.Status?.HostId;
    var existing = _connections.Values.FirstOrDefault(c =>
      string.Equals(c.Id, host.Id, StringComparison.Ordinal) ||
      (!string.IsNullOrEmpty(hostId) && !string.IsNullOrEmpty(c.HostId) &&
      string.Equals(c.HostId, hostId, StringComparison.Ordinal)) ||
      RexManagement.SameEndpoint(c.Endpoint, target.Endpoint) ||
      RexManagement.SameEndpoint(c.Connect, connect));
    RegisterConnection(host);
    await ActivateHostAsync(host);
    if (existing is not null)
    {
      existing.Changed -= OnHostConnectionChanged;
      await existing.DisposeAsync();
    }
    if (target.Persist) ConnectHistory.Record(target.Label, target.Endpoint);
    PostToUi(() => ActionHint = string.Empty);
    var ok = TFormat("Connected to {0}.", [target.Label]);
    ShowConnectToast(ok, ToastKind.Success);
    return RemoteConnectOutcome.Success(ok);
  }

  void ShowConnectToast(string title, ToastKind kind, bool replaceConnecting = true) => PostToUi(() =>
  {
    if (replaceConnecting && _connectingToastId is not null)
    {
      ToastCenter.Dismiss(_connectingToastId);
      _connectingToastId = null;
    }
    // 统一走 ToastCenter 队列，由 ToastHost 的过期定时器保证 6 秒后自动关闭。
    var item = ToastCenter.Show(kind, title);
    if (kind == ToastKind.Working && item is not null) _connectingToastId = item.Id;
  });

  // 本端切 tab 后，按设置请求官方客户端同步选中同一个 tab；静默降级，不阻断本端连接。
  public void FollowOfficialTab(string windowId)
  {
    if (!OfficialTabFollowSettings.FollowInOfficial || string.IsNullOrEmpty(windowId)) return;
    if (!_connections.TryGetValue(ActiveHostId, out var conn) || conn.View is not { } view) return;
    string sid = view.SessionId ?? string.Empty;
    if (sid.Length == 0) return;
    int index = 1;
    for (int i = 0; i < view.Windows.Count; i++)
      if (string.Equals(view.Windows[i].Id, windowId, StringComparison.Ordinal)) { index = i + 1; break; }
    _ = OfficialHostBridge.FocusTabAsync(AppPreferences.DefaultEndpoint, sid, windowId, index);
  }

  public async Task ActivateHostAsync(HostConnection host)
  {
    var controller = Controller;
    if (controller is null) return;
    ActiveHostId = host.Id;
    Endpoint = host.Connect;
    controller.AttachClient(host.Client);
    SyncActiveHostState();
    Hosts = BuildHosts();
    HostCatalog.SetActiveEndpoint(host.Connect);
    try { await controller.RefreshViewAsync(); } catch { }
    Hosts = BuildHosts();
  }

  // 设备登记进了本机 Rex 服务的共享主机目录 hosts.list，侧栏设备树据此分层。
  public async Task<bool> RegisterHostAsync(SessionController controller, string label, string endpoint, string connect)
  {
    bool saved = false;
    try { saved = await RexManagement.PutHostAsync(AppPreferences.DefaultEndpoint, label, endpoint); }
    catch { }
    // 本机服务不可用时退回当前服务器，至少保证当前 Rex 知道这个主机。
    if (!saved) saved = await controller.PutHostAsync(null, label, [endpoint]);
    await RefreshManagedHostsAsync();
    Hosts = BuildHosts();
    return saved;
  }

  // 点击侧栏/顶栏设备节点：启动与 hosts_changed 已预先接入设备；未接入时走同一套隧道解析，
  // 复用官方隧道，否则缺口令时回到浮层补口令。
  public async Task ConnectHostAsync(HostGroup host, bool force = false, bool activate = true,
    string? connectOverride = null)
  {
    var controller = Controller;
    if (controller is null) return;
    bool reconnected = false;
    if (!_connections.TryGetValue(host.Id, out var conn))
    {
      string? connect = connectOverride ?? await ResolveConnectAsync(host, askForSecret: true);
      if (connect is null) return;
      bool shared = connect.StartsWith("ws://", StringComparison.OrdinalIgnoreCase);
      conn = new HostConnection(host.Id, host.Label, host.Endpoint, connect, host.IsLocal);
      try
      {
        if (!await conn.ConnectAsync(connect))
        {
          await conn.DisposeAsync();
          PostToUi(() => ActionHint = string.Empty);
          ShowConnectToast(ConnectionErrors.Describe(connect, null), ToastKind.Error);
          return;
        }
      }
      catch (Exception ex)
      {
        await conn.DisposeAsync();
        PostToUi(() => ActionHint = string.Empty);
        ShowConnectToast(ConnectionErrors.Describe(connect, ex), ToastKind.Error);
        return;
      }
      RegisterConnection(conn);
      if (!host.IsLocal && !shared)
        _ = OfficialHostBridge.ConnectHostAsync(AppPreferences.DefaultEndpoint, host.Label);
    }
    else if (force || conn.State != RexConnectionState.Connected)
    {
      string? connect = connectOverride ?? await ResolveConnectAsync(host, askForSecret: true);
      if (connect is null) return;
      bool shared = connect.StartsWith("ws://", StringComparison.OrdinalIgnoreCase);
      conn.Connect = connect;
      try
      {
        if (!await conn.ConnectAsync(connect))
        {
          PostToUi(() => ActionHint = string.Empty);
          ShowConnectToast(ConnectionErrors.Describe(connect, null), ToastKind.Error);
          return;
        }
      }
      catch (Exception ex)
      {
        PostToUi(() => ActionHint = string.Empty);
        ShowConnectToast(ConnectionErrors.Describe(connect, ex), ToastKind.Error);
        return;
      }
      reconnected = true;
      if (!host.IsLocal && !shared)
        _ = OfficialHostBridge.ConnectHostAsync(AppPreferences.DefaultEndpoint, host.Label);
    }
    if (activate && (!host.IsActive || force || reconnected)) await ActivateHostAsync(conn);
  }

  // 断开远端设备但保留 hosts.list 登记，下次点「重新连接」即可恢复。
  public async Task DisconnectHostAsync(HostGroup host)
  {
    if (host.IsLocal || !_connections.ContainsKey(host.Id)) return;
    UnregisterConnection(host.Id);
    _ = OfficialHostBridge.DisconnectHostAsync(AppPreferences.DefaultEndpoint, host.Label);
    if (string.Equals(ActiveHostId, host.Id, StringComparison.Ordinal))
    {
      var fallback = _connections.Values.FirstOrDefault(c => c.IsLocal)
          ?? _connections.Values.FirstOrDefault();
      if (fallback is not null) await ActivateHostAsync(fallback);
    }
    Hosts = BuildHosts();
  }

  public async Task RemoveHostAsync(HostGroup host)
  {
    var controller = Controller;
    if (controller is null) return;
    bool removed = false;
    try { removed = await RexManagement.RemoveHostAsync(AppPreferences.DefaultEndpoint, host.Id); }
    catch { }
    if (!removed) removed = await controller.RemoveHostAsync(host.Id);
    if (!host.IsLocal)
      _ = OfficialHostBridge.DisconnectHostAsync(AppPreferences.DefaultEndpoint, host.Label);
    ConnectHistory.Remove(host.Endpoint);
    UnregisterConnection(host.Id);
    if (string.Equals(ActiveHostId, host.Id, StringComparison.Ordinal))
    {
      var fallback = _connections.Values.FirstOrDefault(c => c.IsLocal)
          ?? _connections.Values.FirstOrDefault();
      if (fallback is not null) await ActivateHostAsync(fallback);
    }
    await RefreshManagedHostsAsync();
    Hosts = BuildHosts();
  }
}
