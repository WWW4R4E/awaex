using System;
using System.ComponentModel;
using AwAUI.Mvvm;
using Awaex;
using awaex.Platform;
using awaex.Settings;
using awaex.Shell.Models;
using awaex.Shell.Services;

namespace awaex.Shell.ViewModels;

// 设备/会话/窗口树投影与连接、切换、窗口管理命令。
public sealed class HostViewModel : ObservableObject
{
  readonly RexAppService _server;
  readonly ShellViewModel? _shell;

  string _collapsedSessions = string.Empty;
  string _collapsedHosts = string.Empty;

  public HostViewModel(RexAppService server, ShellViewModel? shell = null)
  {
    _server = server;
    _shell = shell;
    ((INotifyPropertyChanged)_server).PropertyChanged += OnServerPropertyChanged;
    if (_shell is not null) _shell.PropertyChanged += OnShellPropertyChanged;

    ConnectHostCommand = new RelayCommand<HostGroup>(d =>
    {
      if (d is not null) _ = _server.ConnectHostAsync(d);
    });
    ReconnectHostCommand = new RelayCommand<HostGroup>(d =>
    {
      if (d is not null) _ = _server.ConnectHostAsync(d, force: true);
    });
    DisconnectHostCommand = new RelayCommand<HostGroup>(d =>
    {
      if (d is not null) _ = _server.DisconnectHostAsync(d);
    });
    RemoveHostCommand = new RelayCommand<HostGroup>(d =>
    {
      if (d is not null) _ = _server.RemoveHostAsync(d);
    });
    ConnectRemoteCommand = new RelayCommand<(RemoteTarget, string?)>(p =>
      _ = ConnectRemoteCoreAsync(p.Item1, p.Item2));
    ToggleSessionCollapsedCommand = new RelayCommand<string>(id =>
    {
      if (!string.IsNullOrEmpty(id))
        CollapsedSessions = ShellViewModel.ToggleCollapsed(CollapsedSessions, id);
    });
    ToggleHostCollapsedCommand = new RelayCommand<string>(id =>
    {
      if (!string.IsNullOrEmpty(id))
        CollapsedHosts = ShellViewModel.ToggleCollapsed(CollapsedHosts, id);
    });
    SelectSessionCommand = new RelayCommand<string>(id =>
    {
      if (string.IsNullOrEmpty(id)) return;
      if (_shell is not null) { _shell.WelcomeSelected = false; _shell.ActionHint = string.Empty; }
      _ = _server.Controller?.SelectSessionAsync(id);
    });
    SelectWindowCommand = new RelayCommand<string>(id =>
    {
      if (string.IsNullOrEmpty(id)) return;
      if (_shell is not null) _shell.WelcomeSelected = false;
      _ = FocusSessionWindowAsync(CurrentSessionId, id);
    });
    FocusSessionWindowCommand = new RelayCommand<(string?, string, string)>(p =>
    {
      if (_shell is not null) { _shell.WelcomeSelected = false; _shell.ActionHint = string.Empty; }
      _ = FocusHostSessionWindowAsync(p.Item1, p.Item2, p.Item3);
    });
    NewSessionCommand = new RelayCommand(() => _ = _server.Controller?.CreateSessionAsync());
    NewWindowCommand = new RelayCommand(() => _ = _server.Controller?.NewWindowAsync());
    CloseWindowCommand = new RelayCommand<string>(id => _ = CloseWindowAsync(id ?? string.Empty));
    CloseOtherWindowsCommand = new RelayCommand<string>(keep =>
    {
      if (!string.IsNullOrEmpty(keep)) _ = _server.Controller?.CloseOtherWindowsAsync(keep);
    });
    MoveWindowCommand = new RelayCommand<(string, int)>(p => MoveWindowByDelta(p.Item1, p.Item2));
    MoveHostCommand = new RelayCommand<(string, string?)>(p => _server.MoveHost(p.Item1, p.Item2));
    MoveSessionCommand = new RelayCommand<(string, string?)>(p =>
      _ = _server.Controller?.MoveSessionAsync(p.Item1, p.Item2));
    MoveWindowToCommand = new RelayCommand<(string, string, string?)>(p =>
      _ = _server.Controller?.MoveWindowAsync(p.Item1, p.Item2, p.Item3));
    CloseCurrentSessionCommand = new RelayCommand(() => _ = CloseCurrentSessionAsync());
    CloseSessionCommand = new RelayCommand<string>(id => _ = CloseSessionAsync(id ?? string.Empty));
    CloseOtherSessionsCommand = new RelayCommand(() => _ = CloseOtherSessionsAsync());
    CloseOtherSessionsExceptCommand = new RelayCommand<string>(id => _ = CloseOtherSessionsAsync(id));
    CycleSessionCommand = new RelayCommand<int>(CycleSession);
    GoToWindowCommand = new RelayCommand<int>(GoToWindow);
  }

  // ── 投影属性 ──

  public IReadOnlyList<HostGroup> Hosts => _server.Hosts;
  public IReadOnlyList<RexSessionEntryInfo> Sessions => _server.Sessions;
  public IReadOnlyList<RexWindowInfo> Windows => _server.Windows;
  public string ActiveWindowId { get => _server.ActiveWindowId; set => _server.ActiveWindowId = value; }
  public string CurrentSessionId { get => _server.CurrentSessionId; set => _server.CurrentSessionId = value; }
  public string WorkspaceLabel { get => _server.WorkspaceLabel; set => _server.WorkspaceLabel = value; }
  public RexConnectionState ConnectionState => _server.ConnectionState;
  public string StatusMessage { get => _server.StatusMessage; set => _server.StatusMessage = value; }
  public string CollapsedSessions
  {
    get => _shell is not null ? _shell.CollapsedSessions : _collapsedSessions;
    set
    {
      if (_shell is not null) _shell.CollapsedSessions = value;
      else SetProperty(ref _collapsedSessions, value);
    }
  }
  public string CollapsedHosts
  {
    get => _shell is not null ? _shell.CollapsedHosts : _collapsedHosts;
    set
    {
      if (_shell is not null) _shell.CollapsedHosts = value;
      else SetProperty(ref _collapsedHosts, value);
    }
  }
  public IReadOnlyList<SessionGroup> SessionGroups => _server.BuildSessionGroups();
  public bool ShowHostLevel => _server.Hosts.Count > 1;

  // ── 命令 ──

  public RelayCommand<HostGroup> ConnectHostCommand { get; }
  public RelayCommand<HostGroup> ReconnectHostCommand { get; }
  public RelayCommand<HostGroup> DisconnectHostCommand { get; }
  public RelayCommand<HostGroup> RemoveHostCommand { get; }
  public RelayCommand<(RemoteTarget, string?)> ConnectRemoteCommand { get; }
  public RelayCommand<string> ToggleSessionCollapsedCommand { get; }
  public RelayCommand<string> ToggleHostCollapsedCommand { get; }
  public RelayCommand<string> SelectSessionCommand { get; }
  public RelayCommand<string> SelectWindowCommand { get; }
  public RelayCommand<(string?, string, string)> FocusSessionWindowCommand { get; }
  public RelayCommand NewSessionCommand { get; }
  public RelayCommand NewWindowCommand { get; }
  public RelayCommand<string> CloseWindowCommand { get; }
  public RelayCommand<string> CloseOtherWindowsCommand { get; }
  public RelayCommand<(string, int)> MoveWindowCommand { get; }
  public RelayCommand<(string, string?)> MoveHostCommand { get; }
  public RelayCommand<(string, string?)> MoveSessionCommand { get; }
  public RelayCommand<(string, string, string?)> MoveWindowToCommand { get; }
  public RelayCommand CloseCurrentSessionCommand { get; }
  public RelayCommand<string> CloseSessionCommand { get; }
  public RelayCommand<int> CycleSessionCommand { get; }
  public RelayCommand<int> GoToWindowCommand { get; }
  public RelayCommand CloseOtherSessionsCommand { get; }
  public RelayCommand<string> CloseOtherSessionsExceptCommand { get; }

  async Task ConnectRemoteCoreAsync(RemoteTarget target, string? secret)
  {
    var outcome = await _server.ConnectRemoteAsync(target, secret);
    if (outcome.NeedsSecret && _shell is not null)
      _shell.OpenAddHostWith(target.Label + "=" + target.Endpoint, secretVisible: true);
    if (!string.IsNullOrEmpty(outcome.Message) && _shell is not null)
      _shell.ActionHint = outcome.Message;
  }

  // 点非活动设备下的 tab 时先切到该设备，避免用当前设备的客户端去 focus 别人的窗口。
  async Task FocusHostSessionWindowAsync(string? hostId, string sessionId, string windowId)
  {
    if (!string.IsNullOrEmpty(hostId) &&
        !string.Equals(hostId, _server.ActiveHostId, StringComparison.Ordinal))
    {
      var host = _server.Hosts.FirstOrDefault(d => string.Equals(d.Id, hostId, StringComparison.Ordinal));
      if (host is null) return;
      await _server.ConnectHostAsync(host);
    }
    await FocusSessionWindowAsync(sessionId, windowId);
  }

  // 切 tab 时按协议先 attach 到目标会话（幂等），再发 session.focus_window。
  public async Task FocusSessionWindowAsync(string sessionId, string windowId)
  {
    var controller = _server.Controller;
    if (controller is null || string.IsNullOrEmpty(windowId)) return;
    if (!string.IsNullOrEmpty(sessionId) &&
        !string.Equals(sessionId, controller.AttachedSessionId, StringComparison.Ordinal) &&
        !await controller.SelectSessionAsync(sessionId)) return;
    if (!await controller.FocusWindowAsync(windowId)) return;
    _server.FollowOfficialTab(windowId);
  }

  // 关掉某个 session 内最后一个标签时按设置决定保留空 session 还是关闭 session。
  public async Task CloseWindowAsync(string id)
  {
    if (id.Length == 0) return;
    var controller = _server.Controller;
    if (controller is null) return;

    string sid = FindSessionForWindow(id);
    var group = sid.Length == 0 ? null : _server.BuildSessionGroups().FirstOrDefault(g => g.Id == sid);
    int windowCount = group?.Windows.Count ?? _server.Windows.Count;
    if (sid.Length == 0 || windowCount > 1)
    {
      await controller.CloseWindowAsync(id);
      return;
    }

    string behavior = SettingsStore.GetString("interface.closing_last_tab");
    if (behavior == "Keep Session")
    {
      // 最后一个标签关掉后立即进入空 session，不保留撤销期也不自动补建标签。
      await controller.CloseWindowAsync(id, destroyEmptySession: false, keepUndo: false);
      return;
    }
    if (behavior == "New Session")
    {
      await controller.CloseWindowAsync(id, destroyEmptySession: true, keepUndo: false);
      if (await controller.ListSessionsAsync() is { Count: 0 })
        await controller.CreateSessionAsync();
      return;
    }
    await controller.CloseSessionAsync(sid, keepUndo: false);
    if (await controller.ListSessionsAsync() is { Count: 0 })
      _server.GetHostWindow()?.Close();
  }

  public Task CloseCurrentSessionAsync() => CloseSessionAsync(_server.CurrentSessionId);

  public async Task CloseSessionAsync(string sessionId)
  {
    var controller = _server.Controller;
    if (controller is null || string.IsNullOrEmpty(sessionId)) return;
    await controller.CloseSessionAsync(sessionId);
    if (await controller.ListSessionsAsync() is { Count: 0 })
      _server.GetHostWindow()?.Close();
  }

  string FindSessionForWindow(string windowId)
  {
    foreach (var group in _server.BuildSessionGroups())
      foreach (var w in group.Windows)
        if (string.Equals(w.Id, windowId, StringComparison.Ordinal)) return group.Id;
    return string.Empty;
  }

  public async Task CloseOtherSessionsAsync(string? keepSessionId = null)
  {
    var controller = _server.Controller;
    if (controller is null) return;
    string keep = string.IsNullOrEmpty(keepSessionId) ? _server.CurrentSessionId : keepSessionId!;
    if (keep.Length == 0) return;
    if (!string.Equals(keep, _server.CurrentSessionId, StringComparison.Ordinal))
      await controller.SelectSessionAsync(keep);
    foreach (var s in _server.Sessions)
    {
      if (s is null || string.IsNullOrEmpty(s.Id)) continue;
      if (string.Equals(s.Id, keep, StringComparison.Ordinal)) continue;
      await controller.CloseSessionAsync(s.Id);
    }
  }

  public void CycleSession(int delta)
  {
    var sessions = _server.Sessions;
    if (sessions.Count < 2) return;
    var current = _server.CurrentSessionId;
    int i = 0;
    for (int k = 0; k < sessions.Count; k++)
      if (string.Equals(sessions[k].Id, current, StringComparison.Ordinal)) { i = k; break; }
    int next = ((i + delta) % sessions.Count + sessions.Count) % sessions.Count;
    _ = _server.Controller?.SelectSessionAsync(sessions[next].Id);
  }

  public void GoToWindow(int index)
  {
    if (!SettingsStore.GetBool("interface.keep_go_to_tab_current_session"))
    {
      var all = new List<(string SessionId, string WindowId)>();
      foreach (var group in _server.BuildSessionGroups())
        foreach (var w in group.Windows)
          all.Add((group.Id, w.Id));
      if (all.Count == 0) return;
      int j = index == 8 ? all.Count - 1 : index;
      if (j < 0 || j >= all.Count) return;
      FocusSessionWindowCommand.Execute(((string?, string, string))(null, all[j].SessionId, all[j].WindowId));
      return;
    }
    var windows = _server.Windows;
    if (windows.Count == 0) return;
    int i = index == 8 ? windows.Count - 1 : index;
    if (i < 0 || i >= windows.Count) return;
    SelectWindowCommand.Execute(windows[i].Id);
  }

  // 上移插到前一窗口之前，下移插到后一窗口之后（末尾 before 传 null）。
  public void MoveWindowByDelta(string windowId, int delta)
  {
    var windows = _server.Windows;
    int index = -1;
    for (int i = 0; i < windows.Count; i++)
      if (string.Equals(windows[i].Id, windowId, StringComparison.Ordinal)) { index = i; break; }
    if (index < 0) return;
    int target = index + delta;
    if (target < 0 || target >= windows.Count) return;
    string? before = delta < 0 ? windows[target].Id
      : (target + 1 < windows.Count ? windows[target + 1].Id : null);
    _ = _server.Controller?.MoveWindowAsync(windowId, before);
  }

  public void MoveHostByDelta(string hostId, int delta)
  {
    var hosts = _server.Hosts;
    int index = -1;
    for (int i = 0; i < hosts.Count; i++)
      if (string.Equals(hosts[i].Id, hostId, StringComparison.Ordinal)) { index = i; break; }
    if (index < 0) return;
    int target = index + delta;
    if (target < 0 || target >= hosts.Count) return;
    string? before = delta < 0 ? hosts[target].Id
      : (target + 1 < hosts.Count ? hosts[target + 1].Id : null);
    _server.MoveHost(hostId, before);
  }

  public void MoveSessionByDelta(string sessionId, int delta)
  {
    var groups = _server.BuildSessionGroups();
    int index = -1;
    for (int i = 0; i < groups.Count; i++)
      if (string.Equals(groups[i].Id, sessionId, StringComparison.Ordinal)) { index = i; break; }
    if (index < 0) return;
    int target = index + delta;
    if (target < 0 || target >= groups.Count) return;
    string? before = delta < 0 ? groups[target].Id
      : (target + 1 < groups.Count ? groups[target + 1].Id : null);
    _ = _server.Controller?.MoveSessionAsync(sessionId, before);
  }

  void OnShellPropertyChanged(object? sender, PropertyChangedEventArgs e)
  {
    if (e.PropertyName == nameof(ShellViewModel.CollapsedSessions))
      RaisePropertyChanged(nameof(CollapsedSessions));
    else if (e.PropertyName == nameof(ShellViewModel.CollapsedHosts))
      RaisePropertyChanged(nameof(CollapsedHosts));
  }

  void OnServerPropertyChanged(object? sender, PropertyChangedEventArgs e)
  {
    switch (e.PropertyName)
    {
      case nameof(RexAppService.ActiveWindowId):
      case nameof(RexAppService.CurrentSessionId):
      case nameof(RexAppService.WorkspaceLabel):
      case nameof(RexAppService.StatusMessage):
        RaisePropertyChanged(e.PropertyName!);
        break;
      case nameof(RexAppService.Hosts):
        RaisePropertyChanged(nameof(Hosts));
        RaisePropertyChanged(nameof(ShowHostLevel));
        RaisePropertyChanged(nameof(SessionGroups));
        break;
      case nameof(RexAppService.Sessions):
      case nameof(RexAppService.Windows):
        RaisePropertyChanged(e.PropertyName!);
        RaisePropertyChanged(nameof(SessionGroups));
        break;
      case nameof(RexAppService.ConnectionState):
        RaisePropertyChanged(nameof(ConnectionState));
        break;
    }
  }
}
