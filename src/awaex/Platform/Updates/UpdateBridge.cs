using System;
using System.Threading.Tasks;
using awaex.UI;

namespace awaex.Platform.Updates;

// 把菜单与设置页的更新入口接到主窗口的 UpdateCoordinator；
// 由 MainPage.OnMount 注册、OnUnmount 清空。
public static class UpdateBridge
{
  // 可用更新变化时触发，始终在 UI 线程上回调。
  public static event Action? Changed;

  public static Func<bool, Task<UpdateCheckResult>>? CheckForUpdates { get; set; }
  public static Func<Task>? DownloadUpdate { get; set; }
  public static Func<Task>? DownloadRexUpdate { get; set; }
  public static Action? OpenReleasesPage { get; set; }

  public static void NotifyChanged() => Changed?.Invoke();

  public static void Clear()
  {
    CheckForUpdates = null;
    DownloadUpdate = null;
    DownloadRexUpdate = null;
    OpenReleasesPage = null;
  }
}
