using System;
using System.Collections.Generic;
using AwAUI;
using AwAUI.Platform;
using AwAUI.UI;
using awaex.I18n;

namespace awaex.Settings;

/// <summary>
/// Process-wide system tray / status-bar integration driven by Settings ▸ Interface ▸ App:
/// <c>interface.show_tray_icon</c> and <c>interface.minimize_to_tray_on_quit</c>.
///
/// awaex runs as ONE process with multiple windows, so this service is a singleton owning a single
/// native <see cref="TrayIcon"/> and tracking every registered window. Closing a window minimizes
/// it to that shared tray; the tray icon hides/restores all windows together and Quit exits the
/// whole application. All windows share the one <see cref="SettingsStore"/> cache.
/// </summary>
public sealed class TrayService : IDisposable
{
	public const string ShowTrayIconKey = "interface.show_tray_icon";
	public const string MinimizeToTrayOnQuitKey = "interface.minimize_to_tray_on_quit";

	static readonly object Sync = new();
	static TrayService? _current;

	readonly PlatformServices _platform;
	readonly List<WindowEntry> _windows = new();
	readonly HashSet<Window> _forceClose = new(ReferenceEqualityComparer.Instance);
	readonly Action _quit;
	readonly Action _openNewWindow;
	Action? _openSettings;
	TrayIcon? _icon;
	NativeMenu? _menu;
	NativeMenuItem? _toggleItem;
	bool _minimizeOnQuit;
	bool _quitting;
	bool _disposed;

	public TrayService(PlatformServices platform, Window? mainWindow = null, Action? openSettings = null,
		Action? quit = null, Action? openNewWindow = null)
	{
		_platform = platform;
		_openSettings = openSettings;
		_openNewWindow = openNewWindow ?? (() => AppInstance.OpenMainWindow(createSession: true));
		_quit = quit ?? (() =>
		{
			if (Application.Current?.Lifetime is { } lifetime) lifetime.Shutdown(0);
			else _platform.Backend?.Exit();
		});

		if (mainWindow is not null) Register(mainWindow, openSettings);
		LanguageService.Changed += OnLanguageChanged;
		if (Application.Current?.Lifetime is { } appLifetime)
			appLifetime.Exit += OnLifetimeExit;
	}

	/// <summary>The single tray service for this process (null until the first window mounts).</summary>
	public static TrayService? Current
	{
		get { lock (Sync) return _current is { _disposed: false } ? _current : null; }
	}

	/// <summary>Get (or create) the process-wide tray service and register <paramref name="mainWindow"/>.</summary>
	public static TrayService GetOrCreate(PlatformServices platform, Window? mainWindow = null, Action? openSettings = null)
	{
		lock (Sync)
		{
			// A different platform object means the previous service came from a discarded host
			// (e.g. headless tests); release it so the tray icon never belongs to a stale backend.
			if (_current is { _disposed: false } && !ReferenceEquals(_current._platform, platform))
				_current.Dispose();

			if (_current is { _disposed: false })
			{
				if (openSettings is not null) _current._openSettings = openSettings;
				if (mainWindow is not null) _current.Register(mainWindow, openSettings);
				return _current;
			}
			return _current = new TrayService(platform, mainWindow, openSettings);
		}
	}

	/// <summary>Whether the active platform backend implements a tray icon provider.</summary>
	public bool IsSupported => _platform.Tray.IsSupported;

	/// <summary>True while a native tray icon is installed.</summary>
	public bool IsActive => _icon is not null;

	/// <summary>True when closing a window should hide it to the tray instead of quitting.</summary>
	public bool ShouldMinimizeToTrayOnClose =>
		_icon is not null &&
		_windows.Exists(w => !w.Window.IsClosed) &&
		_minimizeOnQuit;

	/// <summary>True when at least one registered window is visible (not hidden to tray).</summary>
	public bool HasVisibleWindows => _windows.Exists(w => !w.Hidden && !w.Window.IsClosed && w.Window.IsVisible);

	/// <summary>Register a window with the shared tray lifecycle (idempotent).</summary>
	public void Register(Window window, Action? openSettings = null)
	{
		if (_disposed || _windows.Exists(w => ReferenceEquals(w.Window, window))) return;
		var entry = new WindowEntry(window, openSettings);
		entry.Closing = e => OnWindowClosingRequested(window, e);
		window.ClosingRequested += entry.Closing;
		window.Activated += OnWindowActivated;
		window.Closed += OnWindowClosed;
		_windows.Add(entry);
		Refresh();
	}

	public void Unregister(Window window)
	{
		int index = _windows.FindIndex(w => ReferenceEquals(w.Window, window));
		if (index < 0) return;
		var entry = _windows[index];
		_windows.RemoveAt(index);
		_forceClose.Remove(window);
		window.ClosingRequested -= entry.Closing;
		window.Activated -= OnWindowActivated;
		window.Closed -= OnWindowClosed;
		Refresh();
	}

	/// <summary>Release a window on unmount; without an application lifetime, also release the unused singleton.</summary>
	public void Release(Window? window)
	{
		if (window is not null) Unregister(window);
		if (_windows.Count == 0 && Application.Current?.Lifetime is null) Dispose();
	}

	/// <summary>
	/// Reconcile the native tray icon and shutdown mode with the current settings.
	/// Safe to call repeatedly (startup, settings changes, language changes).
	/// </summary>
	public void Refresh()
	{
		if (_disposed) return;

		bool showTray = SettingsStore.GetBool(ShowTrayIconKey, true);
		_minimizeOnQuit = SettingsStore.GetBool(MinimizeToTrayOnQuitKey, true);

		if (showTray && IsSupported && _icon is null)
			CreateIcon();
		else if ((!showTray || !IsSupported) && _icon is not null)
			DestroyIcon();

		// Never leave the user with unreachable hidden windows after disabling the tray icon.
		if (_icon is null) RestoreAllWindows();

		if (Application.Current?.Lifetime is DesktopApplicationLifetime desktop)
			desktop.ShutdownMode = _icon is not null && _minimizeOnQuit
				? ShutdownMode.OnExplicitShutdown
				: ShutdownMode.OnLastWindowClose;

		UpdateMenu();
	}

	/// <summary>Hide all windows to the shared tray.</summary>
	public void HideAllWindows()
	{
		foreach (var entry in _windows.ToArray()) HideEntry(entry);
	}

	/// <summary>Show and activate all windows hidden in the tray.</summary>
	public void RestoreAllWindows()
	{
		// Restore one by one; BringToFront activates each window in turn.
		foreach (var entry in _windows.ToArray()) RestoreEntry(entry);
	}

	public void ToggleAllWindows()
	{
		if (HasVisibleWindows) HideAllWindows();
		else if (_windows.Count == 0) _openNewWindow();
		else RestoreAllWindows();
	}

	/// <summary>Close one window even when "Minimize to Tray on Quit" is enabled.</summary>
	public void CloseNow(Window window)
	{
		_forceClose.Add(window);
		try { window.Close(); }
		finally { _forceClose.Remove(window); }
	}

	public void Dispose()
	{
		if (_disposed) return;
		_disposed = true;
		foreach (var entry in _windows)
		{
			entry.Window.ClosingRequested -= entry.Closing;
			entry.Window.Activated -= OnWindowActivated;
			entry.Window.Closed -= OnWindowClosed;
		}
		_windows.Clear();
		_forceClose.Clear();
		LanguageService.Changed -= OnLanguageChanged;
		if (Application.Current?.Lifetime is { } lifetime)
			lifetime.Exit -= OnLifetimeExit;
		DestroyIcon();
		lock (Sync)
		{
			if (ReferenceEquals(_current, this)) _current = null;
		}
		if (Application.Current?.Lifetime is DesktopApplicationLifetime desktop)
			desktop.ShutdownMode = ShutdownMode.OnLastWindowClose;
	}

	void CreateIcon()
	{
		try
		{
			_toggleItem = new NativeMenuItem(LanguageService.T("tray.hide"), ToggleAllWindows);
			var settingsItem = new NativeMenuItem(LanguageService.T("tray.settings"), () =>
			{
				OpenSettingsForActiveWindow();
			});
			var quitItem = new NativeMenuItem(LanguageService.T("tray.quit"), QuitAll)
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
			icon.ToolTip = "awaex";
			icon.Title = "awaex";
			icon.IsTemplateIcon = true;
			icon.ClickBehavior = TrayIconClickBehavior.ClickOpensActionRightClickOpensMenu;
			icon.Menu = _menu;
			icon.Clicked += ToggleAllWindows;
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
			_toggleItem.Text = LanguageService.T(HasVisibleWindows ? "tray.hide" : "tray.show");
		try { _menu.NotifyChanged(); }
		catch { /* Platform may have no native menu watcher. */ }
	}

	void HideEntry(WindowEntry entry)
	{
		if (entry.Window.IsClosed) return;
		entry.Window.Hide();
		entry.Hidden = true;
		UpdateMenu();
	}

	void RestoreEntry(WindowEntry entry)
	{
		if (entry.Window.IsClosed) return;
		entry.Window.BringToFront();
		entry.Hidden = false;
		UpdateMenu();
	}

	void OpenSettingsForActiveWindow()
	{
		WindowEntry? entry = null;
		foreach (var candidate in _windows)
			if (!candidate.Window.IsClosed && (candidate.OpenSettings is not null || entry is null))
			{
				entry = candidate;
				if (candidate.OpenSettings is not null) break;
			}
		if (entry is null) return;
		RestoreEntry(entry);
		(entry.OpenSettings ?? _openSettings)?.Invoke();
	}

	void QuitAll()
	{
		_quitting = true;
		_quit();
	}

	void OnWindowClosingRequested(Window window, WindowClosingEventArgs e)
	{
		// ApplicationShutdown is the tray Quit path; all other close requests
		// (native WM_CLOSE and the custom caption X button) minimize to tray.
		if (_quitting || e.Reason == WindowCloseReason.ApplicationShutdown || _forceClose.Contains(window)) return;
		if (!ShouldMinimizeToTrayOnClose) return;
		e.Cancel = true;
		if (_windows.Find(w => ReferenceEquals(w.Window, window)) is { } entry)
			HideEntry(entry);
	}

	void OnWindowActivated(Window window)
	{
		if (_windows.Find(w => ReferenceEquals(w.Window, window)) is not { Hidden: true } entry) return;
		entry.Hidden = false;
		UpdateMenu();
	}

	void OnWindowClosed(Window window) => Unregister(window);

	void OnLanguageChanged(string _) => UpdateMenu();
	void OnLifetimeExit(ExitEventArgs _) => Dispose();

	sealed class WindowEntry
	{
		public readonly Window Window;
		public readonly Action? OpenSettings;
		public Action<WindowClosingEventArgs>? Closing;
		public bool Hidden;

		public WindowEntry(Window window, Action? openSettings)
		{
			Window = window;
			OpenSettings = openSettings;
		}
	}
}
