using System;
using AwAUI;
using AwAUI.Platform;
using AwAUI.UI;
using awaex.I18n;

namespace awaex.Settings;

/// <summary>
/// System tray / status-bar integration driven by Settings ▸ Interface ▸ App:
/// <c>interface.show_tray_icon</c> and <c>interface.minimize_to_tray_on_quit</c>.
///
/// Owns the native <see cref="TrayIcon"/> lifetime, its context menu, the
/// <see cref="Window.ClosingRequested"/> minimize-to-tray hook and the desktop
/// shutdown policy (explicit shutdown only while tray-resident).
/// </summary>
public sealed class TrayService : IDisposable
{
	public const string ShowTrayIconKey = "interface.show_tray_icon";
	public const string MinimizeToTrayOnQuitKey = "interface.minimize_to_tray_on_quit";

	readonly PlatformServices _platform;
	readonly Window? _mainWindow;
	readonly Action _openSettings;
	readonly Action _quit;
	TrayIcon? _icon;
	NativeMenu? _menu;
	NativeMenuItem? _toggleItem;
	bool _mainWindowHidden;
	bool _disposed;

	public TrayService(PlatformServices platform, Window? mainWindow, Action openSettings, Action? quit = null)
	{
		_platform = platform;
		_mainWindow = mainWindow;
		_openSettings = openSettings;
		_quit = quit ?? (() =>
		{
			if (Application.Current?.Lifetime is { } lifetime) lifetime.Shutdown(0);
			else _platform.Backend?.Exit();
		});

		if (mainWindow is not null)
		{
			mainWindow.ClosingRequested += OnWindowClosingRequested;
			mainWindow.Activated += OnWindowActivated;
		}
		LanguageService.Changed += OnLanguageChanged;
		if (Application.Current?.Lifetime is { } appLifetime)
			appLifetime.Exit += OnLifetimeExit;
	}

	/// <summary>Whether the active platform backend implements a tray icon provider.</summary>
	public bool IsSupported => _platform.Tray.IsSupported;

	/// <summary>True while a native tray icon is installed.</summary>
	public bool IsActive => _icon is not null;

	/// <summary>True when closing the window should hide it to the tray instead of quitting.</summary>
	public bool ShouldMinimizeToTrayOnClose =>
		_icon is not null &&
		_mainWindow is { IsClosed: false } &&
		SettingsStore.GetBool(MinimizeToTrayOnQuitKey, true);

	/// <summary>
	/// Reconcile native tray state and shutdown mode with the current settings.
	/// Safe to call repeatedly (startup, settings changes, language changes).
	/// </summary>
	public void Refresh()
	{
		if (_disposed) return;

		bool showTray = SettingsStore.GetBool(ShowTrayIconKey, true);
		bool minimizeOnQuit = SettingsStore.GetBool(MinimizeToTrayOnQuitKey, true);

		if (showTray && IsSupported && _icon is null)
			CreateIcon();

		if (!showTray && _icon is not null)
		{
			DestroyIcon();
			// Never leave the user with an unreachable hidden window after disabling the tray icon.
			if (_mainWindowHidden) RestoreMainWindow();
		}

		if (Application.Current?.Lifetime is DesktopApplicationLifetime desktop)
			desktop.ShutdownMode = _icon is not null && minimizeOnQuit
				? ShutdownMode.OnExplicitShutdown
				: ShutdownMode.OnLastWindowClose;

		UpdateMenu();
	}

	/// <summary>Hide the main window to the tray (called when the user clicks X / Quit).</summary>
	public void HideMainWindow()
	{
		if (_mainWindow is null || _mainWindow.IsClosed) return;
		_mainWindow.Hide();
		_mainWindowHidden = true;
		UpdateMenu();
	}

	/// <summary>Show and activate the main window from the tray.</summary>
	public void RestoreMainWindow()
	{
		if (_mainWindow is null || _mainWindow.IsClosed) return;
		_mainWindow.BringToFront();
		_mainWindowHidden = false;
		UpdateMenu();
	}

	public void ToggleMainWindow()
	{
		if (_mainWindowHidden || _mainWindow is { IsVisible: false })
			RestoreMainWindow();
		else
			HideMainWindow();
	}

	public void Dispose()
	{
		if (_disposed) return;
		_disposed = true;
		if (_mainWindow is not null)
		{
			_mainWindow.ClosingRequested -= OnWindowClosingRequested;
			_mainWindow.Activated -= OnWindowActivated;
		}
		LanguageService.Changed -= OnLanguageChanged;
		if (Application.Current?.Lifetime is { } lifetime)
			lifetime.Exit -= OnLifetimeExit;
		DestroyIcon();
		if (Application.Current?.Lifetime is DesktopApplicationLifetime desktop)
			desktop.ShutdownMode = ShutdownMode.OnLastWindowClose;
	}

	void CreateIcon()
	{
		try
		{
			_toggleItem = new NativeMenuItem(LanguageService.T("tray.hide"), ToggleMainWindow);
			var settingsItem = new NativeMenuItem(LanguageService.T("tray.settings"), () =>
			{
				RestoreMainWindow();
				_openSettings();
			});
			var quitItem = new NativeMenuItem(LanguageService.T("tray.quit"), _quit)
			{
				Role = NativeMenuItemRole.Quit,
			};

			_menu = new NativeMenu();
			_menu.Items.Add(_toggleItem);
			_menu.Items.Add(settingsItem);
			_menu.Items.Add(NativeMenuItem.Separator());
			_menu.Items.Add(quitItem);

			var icon = _platform.Tray.Create();
			icon.Icon = AppIcon.Bitmap;
			icon.ToolTip = "awaex · Rex";
			icon.Title = "awaex";
			icon.IsTemplateIcon = true;
			icon.ClickBehavior = TrayIconClickBehavior.ClickOpensActionRightClickOpensMenu;
			icon.Menu = _menu;
			icon.Clicked += ToggleMainWindow;
			icon.IsVisible = true;
			_icon = icon;
		}
		catch
		{
			// A missing or busy shell tray (e.g. headless Linux) must not prevent startup.
			DestroyIcon();
		}
	}

	void DestroyIcon()
	{
		if (_icon is not null)
		{
			try { _icon.Dispose(); }
			catch { /* Best-effort removal of the native icon. */ }
			_icon = null;
		}
		_menu = null;
		_toggleItem = null;
	}

	void UpdateMenu()
	{
		if (_menu is null) return;
		if (_toggleItem is not null)
			_toggleItem.Text = LanguageService.T(_mainWindowHidden ? "tray.show" : "tray.hide");
		try { _menu.NotifyChanged(); }
		catch { /* Platform may have no native menu watcher. */ }
	}

	void OnWindowClosingRequested(WindowClosingEventArgs e)
	{
		// ApplicationShutdown is the tray Quit path; all other close requests
		// (native WM_CLOSE and the custom caption X button) minimize to tray.
		if (e.Reason == WindowCloseReason.ApplicationShutdown) return;
		if (!ShouldMinimizeToTrayOnClose) return;
		e.Cancel = true;
		HideMainWindow();
	}

	void OnWindowActivated(Window _)
	{
		if (!_mainWindowHidden) return;
		_mainWindowHidden = false;
		UpdateMenu();
	}
	void OnLanguageChanged(string _) => UpdateMenu();
	void OnLifetimeExit(ExitEventArgs _) => Dispose();
}
