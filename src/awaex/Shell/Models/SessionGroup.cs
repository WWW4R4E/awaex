using Awaex;

namespace awaex.Shell.Models;

public sealed record SessionGroup(string Id, string Label, IReadOnlyList<RexWindowInfo> Windows,
  bool IsCurrent, string? ActiveWindowId = null);

// 侧栏主机层：hosts.list 里已登记或已接入的一台机器；IsActive 表示当前终端绑定着的主机。
// State 来自主机自己的连接客户端，供右键菜单按当前连接状态渲染；Sessions 是该主机的会话快照。
public sealed record HostGroup(
  string Id, string Label, string Endpoint, bool IsActive,
  bool IsLocal = false, IReadOnlyList<SessionGroup>? Sessions = null,
  RexConnectionState State = RexConnectionState.Disconnected);
