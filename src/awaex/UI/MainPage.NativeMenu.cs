using System.Collections.Generic;
using awaex.Platform.Updates;
using awaex.Windowing;

namespace awaex.UI;

// 单例原生菜单栏取当前窗口的实时状态，菜单点击再转给本窗口的命令处理。
public sealed partial class MainPage : INativeMenuTarget
{
  NativeAppMenuBar.Entry? _nativeMenuEntry;

  NativeMenuState INativeMenuTarget.MenuState => new(
    Windows,
    Sessions,
    ActiveWindowId,
    CurrentSessionId,
    DescribeChord,
    UpdateService.HasUpdate);

  void INativeMenuTarget.RunMenuCommand(string id) => RunMenuCommand(id);
  void INativeMenuTarget.SelectWindow(string id) => SelectActivityWindow(id);
  void INativeMenuTarget.SelectSession(string id) => SelectSession(id);
  void INativeMenuTarget.CheckForUpdates() => CheckUpdatesFromAbout();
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

  void RefreshNativeMenu() => NativeAppMenuBar.Current?.Refresh();
}
