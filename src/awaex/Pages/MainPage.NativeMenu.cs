using System.Collections.Generic;
using awaex.Settings;

namespace awaex.Pages;

/// <summary>
/// MainPage 的 macOS 原生菜单栏接线：把当前窗口的实时状态提供给单例菜单栏，
/// 并把原生菜单点击转给本窗口已有的命令处理逻辑。
/// </summary>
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
