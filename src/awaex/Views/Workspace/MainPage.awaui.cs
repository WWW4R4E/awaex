using awaex.Platform.Updates;
using awaex.Windowing;
using awaex.Shell.Interaction;
using awaex.Shell.Services;
using awaex.Shell.ViewModels;

namespace awaex.Views.Workspace;

// 单例原生菜单栏取当前窗口的实时状态，菜单点击再转给本窗口的命令处理。
public sealed partial class MainPage : INativeMenuTarget
{
  NativeAppMenuBar.Entry? _nativeMenuEntry;

  static MainViewModel? Vm => AppComposition.Main;
  static RexAppService Server => AppComposition.RexApp;

  NativeMenuState INativeMenuTarget.MenuState => new(
    Server.Windows,
    Server.Sessions,
    Server.ActiveWindowId,
    Server.CurrentSessionId,
    UiPresentation.DescribeChord,
    UpdateService.HasUpdate);

  void INativeMenuTarget.RunMenuCommand(string id)
  {
    if (Vm is null) return;
    if (!Vm.ExecuteCommand(id)) Vm.RunMenuActionAsync(id);
  }
  void INativeMenuTarget.SelectWindow(string id)
  {
    Vm?.Shell.CloseActivityCommand.Execute(null);
    Vm?.Hosts.SelectWindowCommand.Execute(id);
  }
  void INativeMenuTarget.SelectSession(string id)
  {
    Vm?.Shell.CloseSessionSwitcherCommand.Execute(null);
    Vm?.Hosts.SelectSessionCommand.Execute(id);
  }
  void INativeMenuTarget.CheckForUpdates() => Vm?.Shell.CheckUpdatesFromAbout();
  void INativeMenuTarget.DownloadUpdate() => _ = UpdateBridge.DownloadUpdate?.Invoke();

  void AttachNativeMenuBar()
  {
    var menuBar = NativeAppMenuBar.GetOrCreate(Platform);
    if (menuBar is not null) _nativeMenuEntry = menuBar.Register(this, HostWindow);
  }

  void DetachNativeMenuBar()
  {
    _nativeMenuEntry?.Unregister();
    _nativeMenuEntry = null;
  }

  static void RefreshNativeMenu() => NativeAppMenuBar.Current?.Refresh();
}
