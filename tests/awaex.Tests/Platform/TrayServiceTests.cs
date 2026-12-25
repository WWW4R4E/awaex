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
	public void TrayService_minimizes_to_tray_on_close_and_restores_from_menu()
	{
		bool wasShown = SettingsStore.GetBool(TrayService.ShowTrayIconKey);
		bool wasMinimize = SettingsStore.GetBool(TrayService.MinimizeToTrayOnQuitKey);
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
			var app = new TestApplication();
			SetApplication(app, lifetime);

			var window = new Window(new WindowOptions { Size = new Size(900, 700) })
			{
				Content = new AwAUI.UI.Text("test"),
			};
			window.Show();

			using var tray = new TrayService(window.Platform, window, () => { });
			tray.Refresh();
			Assert.True(tray.ShouldMinimizeToTrayOnClose);

			window.Close();
			Assert.False(window.IsClosed);
			Assert.False(window.Host!.Window.IsVisible);

			var icon = Assert.Single(platform.TrayIcons.Icons);
			Assert.Equal("Show awaex", icon.Menu!.Items[0].Text);
			icon.Menu.Items[0].RaiseClick();
			Assert.True(window.Host!.Window.IsVisible);

			SettingsStore.SetBool(TrayService.MinimizeToTrayOnQuitKey, false);
			tray.Refresh();
			Assert.False(tray.ShouldMinimizeToTrayOnClose);
			window.Close();
			Assert.True(window.IsClosed);
		}
		finally
		{
			SetApplication(previousApp, previousApp?.Lifetime);
			SettingsStore.SetBool(TrayService.ShowTrayIconKey, wasShown);
			SettingsStore.SetBool(TrayService.MinimizeToTrayOnQuitKey, wasMinimize);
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
