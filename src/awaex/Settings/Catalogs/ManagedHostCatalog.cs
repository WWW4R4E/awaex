using System;
using System.Collections.Generic;
using Awaex;

namespace awaex.Settings.Catalogs;

// 本机 home 服务的 hosts.list 共享主机目录。与 HostCatalog（当前连接服务器的 hosts.list）分开，
// 这样切到远端设备时侧栏仍能看到全部登记主机。
public static class ManagedHostCatalog
{
  static IReadOnlyList<RexHostInfo> _hosts = Array.Empty<RexHostInfo>();

  public static IReadOnlyList<RexHostInfo> Hosts => _hosts;

  public static event Action? Changed;

  public static void Update(IReadOnlyList<RexHostInfo> hosts)
  {
    _hosts = hosts ?? Array.Empty<RexHostInfo>();
    try { Changed?.Invoke(); } catch { }
  }
}
