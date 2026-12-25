using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Awaex;
using Awaex.Protocol;
using awaex.Settings;
using awaex.UI;

namespace awaex.Settings.Catalogs;

// 设置窗口与主窗口共享的 hosts.list 服务级列表；主会话客户端通过 Update 发布，
// 各设置页订阅 Changed 以保持多窗口同步。
public static class HostCatalog
{
  private static IReadOnlyList<RexHostInfo> _hosts = Array.Empty<RexHostInfo>();

  public static IReadOnlyList<RexHostInfo> Hosts => _hosts;

  public static event Action? Changed;

  public static void Update(IReadOnlyList<RexHostInfo> hosts)
  {
    _hosts = hosts ?? Array.Empty<RexHostInfo>();
    try { Changed?.Invoke(); } catch { }
  }

  public static string? PreferredEndpoint(RexHostInfo host)
    => host.Endpoints.FirstOrDefault(e => !string.IsNullOrWhiteSpace(e));

  // 设置页「远程主机」所选端点的持久化键。
  public const string ActiveEndpointKey = "remote_hosts.active_endpoint";

  public static string ActiveEndpoint => SettingsStore.GetString(ActiveEndpointKey);

  public static void SetActiveEndpoint(string endpoint) => SettingsStore.SetString(ActiveEndpointKey, endpoint);

  public static bool NotifyOnBlocked => SettingsStore.GetBool("notifications.blocked");
}

// 连接设置页「远程主机」与运行中的会话客户端；由 MainPage.OnMount 注册、OnUnmount 清理。
public static class HostBridge
{
  public static Func<Task<IReadOnlyList<RexHostInfo>>>? Refresh { get; set; }
  public static Func<string, IReadOnlyList<string>, Task<bool>>? Add { get; set; }
  public static Func<string, Task<bool>>? Remove { get; set; }
  public static Func<string, Task<bool>>? Connect { get; set; }

  public static void Clear()
  {
    Refresh = null;
    Add = null;
    Remove = null;
    Connect = null;
  }
}
