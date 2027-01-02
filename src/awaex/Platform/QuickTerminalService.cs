using System;
using System.Collections.Generic;
using AwAUI;
using AwAUI.Platform;
using AwAUI.UI;
using Awaex;
using awaex.Commands;
using awaex.I18n;
using awaex.Settings;
using awaex.Shell.Services;
using awaex.Shell.ViewModels;
using awaex.Views.Workspace;
using awaex.Windowing;

namespace awaex.Platform;

// Quick Terminal 的顶层窗口：内容是一个精简主窗口（自己的 ViewModel / 控制器 / 会话，连同一个 Rex server），
// 收起只隐藏窗口，会话与 shell 原样保留，下次唤出直接接上。
public static class QuickTerminalService
{
  const string WindowKey = "awaex-quick-terminal";
  static readonly List<GlobalHotKeyRegistration> Registrations = [];
  static PlatformServices? _platform;
  static Window? _mainWindow;
  // 与 AppComposition.Main 平行的另一套实例；页面通过 Context.Provide 拿到它，和主窗口互不共享状态。
  static readonly RexAppService QuickServer = new();
  static readonly MainViewModel QuickViewModel = new(QuickServer);
  static Window? _window;
  static bool _started;
  static bool _visible;

  public static void Start(PlatformServices platform, Window? mainWindow)
  {
    if (_started) return;
    _started = true;
    _platform = platform;
    _mainWindow = mainWindow;
    SettingsStore.Changed += OnSettingsChanged;
    RegisterShortcuts();
  }
。
  public static void Toggle()
  {
    if (_window is { IsVisible: true }) Hide();
    else Show();
  }

  public static void Show()
  {
    var manager = Application.Current?.WindowManager;
    if (manager is null || !manager.SupportsMultipleWindows) return;
    if (_window is null)
    {
      manager.OpenOrActivate(WindowKey, CreateWindow);
      return;
    }
    if (!_window.IsVisible) _window.Show();
    _window.BringToFront();
    _visible = true;
  }

  public static void Hide()
  {
    if (_window is null || !_window.IsVisible) return;
    _visible = false;
    _window.Hide();
  }

  static Window CreateWindow()
  {
    const float height = 380;
    // AwAUI 0.4.2 的 layer 窗口总是发送固定 set_size，宽度占满需要传 0（上游缺口）；
    // 补救：宽度直接取输出逻辑宽度，配合 Anchor 左右锁定达到占满效果。
    var screen = SelectScreen();
    var bounds = screen?.Bounds ?? new Rect(0, 0, 760, height);
    Size size = new(bounds.Width, height);
    Point position = new(bounds.X, bounds.Y);

    var options = new WindowOptions { Title = LanguageService.Translate("Quick Terminal", LanguageService.Current) };
    // 材质 / 透明 / 圆角 / 主题与主窗口同一套，几何与边框在这里覆盖成浮窗。
    WindowAppearance.Configure(options);
    options.Decorations = WindowDecorations.None;
    options.Size = size;
    options.Position = position;
    options.MinWidth = 360;
    options.MinHeight = 200;
    options.DesktopLayer = new DesktopLayerOptions
    {
      Layer = DesktopLayer.Top,
      Anchor = DesktopAnchor.Top | DesktopAnchor.Left | DesktopAnchor.Right,
      ExclusiveZone = -1,
      KeyboardOnDemand = true,
    };
    // 失焦即收起时它是下拉终端，不进任务栏；常驻时保留任务栏项以便切回。
    options.ShowInTaskbar = !SettingsStore.GetBool("interface.quick_terminal_close_when_focus_lost");
    var window = new Window(options)
    {
      Content = Context.Provide<RexAppService>(QuickServer,
        Context.Provide<MainViewModel>(QuickViewModel, new QuickTerminalPage())),
    };
    _window = window;
    _visible = true;
    window.Activated += OnQuickWindowActivated;
    window.Deactivated += OnQuickWindowDeactivated;
    window.Closed += OnQuickWindowClosed;
    if (_platform?.Screens is { IsSupported: true } screens)
      screens.Changed += OnScreensChanged;
    return window;
  }

  static void OnScreensChanged()
  {
    var window = _window;
    if (window is null || window.IsClosed) return;
    var screen = SelectScreen();
    if (screen is null) return;
    window.Resize(new Size(screen.Bounds.Width, window.ClientSize.Height));
  }

  static Screen? SelectScreen()
  {
    var screens = _platform?.Screens;
    if (screens is null || !screens.IsSupported) return null;
    // AwAUI 没有全局鼠标坐标接口：以主窗口所在显示器代替“当前位置”。
    return _mainWindow is not null
      ? screens.FromPoint(_mainWindow.Position) ?? screens.Primary
      : screens.Primary;
  }

  static void OnQuickWindowActivated(Window window)
  {
    _visible = true;
  }

  static void OnQuickWindowDeactivated(Window window)
  {
    if (SettingsStore.GetBool("interface.quick_terminal_close_when_focus_lost")) Hide();
  }

  static void OnQuickWindowClosed(Window window)
  {
    window.Activated -= OnQuickWindowActivated;
    window.Deactivated -= OnQuickWindowDeactivated;
    window.Closed -= OnQuickWindowClosed;
    if (_platform?.Screens is { IsSupported: true } screens)
      screens.Changed -= OnScreensChanged;
    if (!ReferenceEquals(_window, window)) return;
    _window = null;
    if (_visible)
    {
      _visible = false;
      }
  }

  static void OnSettingsChanged(string key)
  {
    if (key == "shortcuts.app.quickTerminal") RegisterShortcuts();

  }

  static void RegisterShortcuts()
  {
    foreach (var registration in Registrations) registration.Dispose();
    Registrations.Clear();
    var service = _platform?.HotKeys;
    if (service is null || !service.IsSupported) return;
    foreach (var chord in ShortcutStore.EffectiveKeys("app.quickTerminal"))
      if (TryParseShortcut(chord, out var configuredGesture)) Register(service, chord, configuredGesture);
  }

  // Wayland 上注册走 portal，异步绑定；结果只进诊断日志，快捷键在应用内始终可用。
  static void Register(GlobalHotKeyService service, string chord, GlobalHotKeyGesture gesture)
  {
    try
    {
      var registration = service.Register(gesture, Toggle);
      Diag.Write($"QUICK hotkey {chord} registered={registration is not null}");
      if (registration is not null) Registrations.Add(registration);
    }
    catch (Exception ex)
    {
      Diag.Write($"QUICK hotkey {chord} error {ex.Message}");
    }
  }

  static bool TryParseShortcut(string value, out GlobalHotKeyGesture gesture)
  {
    gesture = default;
    if (string.IsNullOrWhiteSpace(value)) return false;
    var parts = value.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
    if (parts.Length < 2) return false;
    KeyModifiers modifiers = KeyModifiers.None;
    PhysicalKey key = PhysicalKey.Unknown;
    foreach (var part in parts)
    {
      switch (part.ToLowerInvariant())
      {
        case "ctrl": case "control": modifiers |= KeyModifiers.Control; break;
        case "alt": modifiers |= KeyModifiers.Alt; break;
        case "win": case "meta": case "cmd": modifiers |= KeyModifiers.Meta; break;
        case "shift": modifiers |= KeyModifiers.Shift; break;
        default:
          key = PartToKey(part);
          break;
      }
    }
    if (key == PhysicalKey.Unknown || modifiers == KeyModifiers.None) return false;
    gesture = new GlobalHotKeyGesture(key, modifiers);
    return true;
  }

  // 与 CommandCatalog.KeyName 的键名保持一致（反引号、F1–F24、方向键、标点等）。
  static PhysicalKey PartToKey(string part)
  {
    string name = part.ToLowerInvariant();
    if (name.Length == 1)
    {
      char c = name[0];
      if (char.IsAsciiLetter(c)) return (PhysicalKey)((ushort)PhysicalKey.KeyA + (char.ToUpperInvariant(c) - 'A'));
      if (char.IsAsciiDigit(c)) return (PhysicalKey)((ushort)PhysicalKey.Digit0 + (c - '0'));
    }
    if (name.Length > 1 && name[0] == 'f' && int.TryParse(name.AsSpan(1), out int f) && f is >= 1 and <= 24)
      return (PhysicalKey)((ushort)PhysicalKey.F1 + (f - 1));
    return name switch
    {
      "`" or "backquote" => PhysicalKey.Backquote,
      "," or "comma" => PhysicalKey.Comma,
      "." or "period" => PhysicalKey.Period,
      "/" or "slash" => PhysicalKey.Slash,
      ";" or "semicolon" => PhysicalKey.Semicolon,
      "'" or "quote" => PhysicalKey.Quote,
      "[" => PhysicalKey.BracketLeft,
      "]" => PhysicalKey.BracketRight,
      "\\" or "backslash" => PhysicalKey.Backslash,
      "-" or "minus" => PhysicalKey.Minus,
      "=" or "equal" => PhysicalKey.Equal,
      "enter" => PhysicalKey.Enter,
      "escape" => PhysicalKey.Escape,
      "backspace" => PhysicalKey.Backspace,
      "tab" => PhysicalKey.Tab,
      "space" => PhysicalKey.Space,
      "delete" => PhysicalKey.Delete,
      "insert" => PhysicalKey.Insert,
      "home" => PhysicalKey.Home,
      "end" => PhysicalKey.End,
      "pageup" => PhysicalKey.PageUp,
      "pagedown" => PhysicalKey.PageDown,
      "left" => PhysicalKey.ArrowLeft,
      "right" => PhysicalKey.ArrowRight,
      "up" => PhysicalKey.ArrowUp,
      "down" => PhysicalKey.ArrowDown,
      _ => PhysicalKey.Unknown,
    };
  }
}
