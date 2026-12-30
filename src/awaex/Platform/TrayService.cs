using System;
using System.Collections.Generic;
using AwAUI;
using AwAUI.Platform;
using AwAUI.UI;
using awaex.I18n;
using awaex;
using awaex.Settings;

namespace awaex.Platform;

// 单进程多窗口共用一个托盘图标，受 interface.show_tray_icon 与
// interface.minimize_to_tray_on_quit 控制；关窗最小化到托盘，退出则结束整个应用。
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

  public static TrayService? Current
  {
    get { lock (Sync) return _current is { _disposed: false } ? _current : null; }
  }

  public static TrayService GetOrCreate(PlatformServices platform, Window? mainWindow = null, Action? openSettings = null)
  {
    lock (Sync)
    {
      // A different platform object means the previous service came from a discarded host
      // (e.g. headless tests); in the desktop app each window can expose its own PlatformServices
      // wrapper, so keep the process-wide tray and register the new window instead of replacing it.
      if (_current is { _disposed: false } && !ReferenceEquals(_current._platform, platform) &&
          Application.Current?.Lifetime is null)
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

  public bool IsSupported => _platform.Tray.IsSupported;

  public bool IsActive => _icon is not null;

  public bool ShouldMinimizeToTrayOnClose =>
    _icon is not null &&
    _windows.Exists(w => !w.Window.IsClosed) &&
    _minimizeOnQuit;

  public bool HasVisibleWindows => _windows.Exists(w => !w.Hidden && !w.Window.IsClosed && w.Window.IsVisible);

  // 幂等：重复注册同一窗口直接忽略。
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

  // 无应用 lifetime 时（如测试宿主）最后一个窗口卸载后一并释放单例。
  public void Release(Window? window)
  {
    if (window is not null) Unregister(window);
    if (_windows.Count == 0 && Application.Current?.Lifetime is null) Dispose();
  }

  // 按设置同步托盘图标与 ShutdownMode；启动、设置或语言变化时可反复调用。
  public void Refresh()
  {
    if (_disposed) return;

    bool showTray = SettingsStore.GetBool(ShowTrayIconKey);
    _minimizeOnQuit = SettingsStore.GetBool(MinimizeToTrayOnQuitKey);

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

  public void HideAllWindows()
  {
    foreach (var entry in _windows.ToArray()) HideEntry(entry);
  }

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

  // 绕过「退出时最小化到托盘」，强制关闭指定窗口。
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
