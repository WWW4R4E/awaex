using System;
using AwAUI;
using AwAUI.Graphics;
using AwAUI.Headless;
using AwAUI.Platform;
using AwAUI.Render;
using AwAUI.Text;
using AwAUI.UI;
using awaex.Settings;
using awaex.Platform;
using Xunit;
using awaex;

namespace awaex.Tests;

public sealed class TrayServiceTests
{
	[Fact]
	public void TrayService_follows_show_tray_icon_setting()
	{
		bool wasShown = SettingsStore.GetBool(TrayService.ShowTrayIconKey);
		try
		{
			var platform = new HeadlessPlatform();
			var services = new PlatformServices(platform, null);
			SettingsStore.SetBool(TrayService.ShowTrayIconKey, true);
			using var tray = new TrayService(services, null, () => { });

			tray.Refresh();
			Assert.True(tray.IsSupported);
			Assert.True(tray.IsActive);
			var icon = Assert.Single(platform.TrayIcons.Icons);
			Assert.Same(AppIcon.Bitmap, icon.Icon);
			Assert.Equal("awaex", icon.ToolTip);
			Assert.Equal(TrayIconClickBehavior.ClickOpensActionRightClickOpensMenu, icon.ClickBehavior);
			Assert.Equal(4, icon.Menu!.Items.Count);

			SettingsStore.SetBool(TrayService.ShowTrayIconKey, false);
			tray.Refresh();
			Assert.False(tray.IsActive);
			Assert.True(icon.IsDisposed);
		}
		finally
		{
			SettingsStore.SetBool(TrayService.ShowTrayIconKey, wasShown);
		}
	}

	[Fact]
	public void TrayService_toggle_hides_all_and_close_opens_new_window_when_none_left()
	{
		bool wasShown = SettingsStore.GetBool(TrayService.ShowTrayIconKey);
		bool wasKeep = SettingsStore.GetBool(TrayService.MinimizeToTrayOnQuitKey);
		string wasLanguage = awaex.I18n.LanguageService.Current;
		var previousApp = Application.Current;
		try
		{
			SettingsStore.SetBool(TrayService.ShowTrayIconKey, true);
			SettingsStore.SetBool(TrayService.MinimizeToTrayOnQuitKey, true);
			awaex.I18n.LanguageService.SetLanguage("en");

			var platform = new HeadlessPlatform();
			var lifetime = new DesktopApplicationLifetime(platform,
				new SoftwareRenderBackend(), new DefaultTextEngine(new FontCollection()));
			SetApplication(new TestApplication(), lifetime);

			var window = new Window(new WindowOptions { Size = new Size(900, 700) })
			{
				Content = new AwAUI.UI.Text("test"),
			};
			window.Show();

			int opened = 0;
			using var tray = new TrayService(window.Platform, window, () => { }, openNewWindow: () => opened++);
			tray.Refresh();

			// 关窗是真关闭；托盘只在还有窗口时整体隐藏/显示。
			tray.HideAllWindows();
			var icon = Assert.Single(platform.TrayIcons.Icons);
			Assert.Equal("Show awaex", icon.Menu!.Items[0].Text);
			icon.Menu.Items[0].RaiseClick();
			Assert.True(window.Host!.Window.IsVisible);
			Assert.Equal("Hide awaex", icon.Menu.Items[0].Text);

			window.Close();
			Assert.True(window.IsClosed);
			Assert.Equal("Show awaex", icon.Menu.Items[0].Text);
			icon.Menu.Items[0].RaiseClick();
			Assert.Equal(1, opened);
		}
		finally
		{
			SetApplication(previousApp, previousApp?.Lifetime);
			SettingsStore.SetBool(TrayService.ShowTrayIconKey, wasShown);
			SettingsStore.SetBool(TrayService.MinimizeToTrayOnQuitKey, wasKeep);
			awaex.I18n.LanguageService.SetLanguage(wasLanguage);
		}
	}

	static void SetApplication(Application? app, ApplicationLifetime? lifetime)
	{
		const System.Reflection.BindingFlags Flags = System.Reflection.BindingFlags.Public |
			System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance |
			System.Reflection.BindingFlags.Static;
		typeof(Application).GetProperty(nameof(Application.Current), Flags)!.SetValue(null, app);
		if (app is not null)
			typeof(Application).GetProperty(nameof(Application.Lifetime), Flags)!.SetValue(app, lifetime);
	}

	sealed class TestApplication : Application
	{
		protected override Node? CreateMainView() => null;
	}
}
