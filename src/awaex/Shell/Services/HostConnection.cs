using System;
using awaex.Shell.Models;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Awaex;
using Awaex.Protocol;
using awaex.Settings.Catalogs;

namespace awaex.Shell.Services;

// 一台已接入的 Rex 设备：各自持有独立会话客户端，切设备时不掉其他设备的会话与终端流。
// 多窗口共用本服务时每条连接仍只属于一个窗口：协议的 attach / 焦点 / 按键都按连接计算，不能共用客户端。
public sealed class HostConnection : IAsyncDisposable
{
  public HostConnection(string id, string label, string endpoint, string? connect = null,
    bool isLocal = false, IRexSessionClient? client = null)
  {
    Id = id;
    Label = label;
    Endpoint = endpoint;
    Connect = connect ?? endpoint;
    IsLocal = isLocal;
    Rebind(client);
  }

  public string Id { get; set; }
  public string Label { get; set; }
  public string Endpoint { get; set; }
  public string Connect { get; set; }
  public bool IsLocal { get; }
  public IRexSessionClient? Client { get; private set; }
  // server.status 返回的 host_id，用来识别「同一台机器经不同通道接入」并替换旧连接。
  public string? HostId { get; private set; }
  public event Action? Changed;
  public RexConnectionState State { get; private set; } = RexConnectionState.Disconnected;
  public IReadOnlyList<RexSessionEntryInfo> Sessions { get; private set; } = [];
  public RexSessionInfo? View { get; private set; }
  public string? CurrentSessionId => View?.SessionId;
  public string? ActiveWindowId => View?.ActiveWindowId;

  // 换成本窗口的客户端（Rex 的 attach 与按键焦点按连接计算，窗口间不能共用一个客户端）；
  // 条目的 Id / 状态保留，会话缓存随新客户端的事件刷新。
  public void Rebind(IRexSessionClient? client)
  {
    client ??= AppServices.RexClientFactory?.Invoke();
    if (ReferenceEquals(Client, client)) return;
    if (Client is not null)
    {
      Client.SessionListChanged -= OnSessions;
      Client.SessionViewChanged -= OnView;
      Client.StateChanged -= OnState;
    }
    Client = client;
    if (Client is not null)
    {
      Client.SessionListChanged += OnSessions;
      Client.SessionViewChanged += OnView;
      Client.StateChanged += OnState;
    }
  }

  public async Task<bool> ConnectAsync(string endpoint, CancellationToken ct = default)
  {
    if (Client is null) return false;
    await Client.ConnectAsync(endpoint, ct).ConfigureAwait(false);
    if (Client is IRexServerControl server)
    {
      try
      {
        var status = await server.ServerStatusAsync(ct).ConfigureAwait(false);
        if (status is System.Text.Json.JsonElement el && el.ValueKind == System.Text.Json.JsonValueKind.Object &&
            el.TryGetProperty("host_id", out var hostId) && hostId.ValueKind == System.Text.Json.JsonValueKind.String)
          HostId = hostId.GetString();
      }
      catch { }
    }
    HostId ??= ServerCatalog.Status?.HostId;
    Connect = endpoint;
    State = RexConnectionState.Connected;
    try { Changed?.Invoke(); } catch { }
    return true;
  }

  public IReadOnlyList<SessionGroup> BuildSessionGroups()
  {
    var sessions = Sessions;
    var currentId = CurrentSessionId ?? string.Empty;
    var activeWindows = View?.Windows;
    var groups = new List<SessionGroup>(sessions.Count);
    foreach (var s in sessions)
    {
      if (s is null) continue;
      bool isCurrent = string.Equals(s.Id, currentId, StringComparison.Ordinal);
      // 活动会话的窗口来自 session.view，不在 session.list 里，需要合并进本设备的缓存。
      var rows = isCurrent && activeWindows is { Count: > 0 } ? activeWindows : s.Windows ?? [];
      // 每个会话的活动窗口由 RexSessionEntryInfo 维护；活动会话以最新 view 为准。
      var activeWindow = isCurrent ? (View?.ActiveWindowId ?? s.ActiveWindowId) : s.ActiveWindowId;
      groups.Add(new SessionGroup(s.Id, string.IsNullOrEmpty(s.Label) ? s.Id : s.Label, rows, isCurrent, activeWindow));
    }
    return groups;
  }

  RexSessionInfo? _lastView;
  IReadOnlyList<RexSessionEntryInfo>? _lastSessions;

  void OnSessions(IReadOnlyList<RexSessionEntryInfo> sessions)
  {
    // 与本地 SessionController 共用去重：相同目录不触发 Hosts 重建与侧栏闪烁。
    if (SessionViewComparison.SameSessions(_lastSessions, sessions)) return;
    _lastSessions = sessions;
    Sessions = sessions;
    try { Changed?.Invoke(); } catch { }
  }

  void OnView(RexSessionInfo info)
  {
    if (SessionViewComparison.Same(_lastView, info)) return;
    _lastView = info;
    View = info;
    try { Changed?.Invoke(); } catch { }
  }

  void OnState(RexConnectionState state, string _)
  {
    State = state;
    // 连接关闭后清掉该设备的会话/窗口缓存，避免侧栏还把已断开的远端 tab 当活动项显示。
    if (state is RexConnectionState.Disconnected or RexConnectionState.Error)
    {
      Sessions = [];
      View = null;
      _lastSessions = null;
      _lastView = null;
    }
    try { Changed?.Invoke(); } catch { }
  }

  public async ValueTask DisposeAsync()
  {
    if (Client is not null)
    {
      Client.SessionListChanged -= OnSessions;
      Client.SessionViewChanged -= OnView;
      Client.StateChanged -= OnState;
      try { await Client.DisposeAsync().ConfigureAwait(false); } catch { }
    }
  }
}
