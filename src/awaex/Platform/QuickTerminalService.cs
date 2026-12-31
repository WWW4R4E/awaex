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
  static bool _geometryDirty;

  public static void Start(PlatformServices platform, Window? mainWindow)
  {
    if (_started) return;
    _started = true;
    _platform = platform;
    _mainWindow = mainWindow;
    SettingsStore.Changed += OnSettingsChanged;
    RegisterShortcuts();
  }

  // 热键与命令共用入口：可见则收起，否则在目标显示器唤出。
  public static void Toggle()
  {
    if (_visible) Hide();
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
    _visible = true;
    _window.BringToFront();
  }

  public static void Hide()
  {
    if (_window is null || !_visible) return;
    _visible = false;
    _window.Hide();
    // 显示器/边缘设置只在建窗时生效：隐藏期间关掉旧窗口，下次唤出按新设置重建。
    if (_geometryDirty) _window.Close();
  }

  static Window CreateWindow()
  {
    const float width = 760;
    const float height = 380;
    var screen = SelectScreen();
    var area = screen?.WorkingArea ?? new Rect(0, 0, width, height);
    string pin = SettingsStore.GetString("interface.quick_terminal_pin_to");
    _geometryDirty = false;
    Size size = pin switch
    {
      "Top" or "Bottom" => new Size(area.Width, Math.Min(420f, area.Height)),
      "Left" or "Right" => new Size(Math.Min(620f, area.Width), area.Height),
      _ => new Size(width, height),
    };
    Point position = pin switch
    {
      "Top" => new Point(area.X, area.Y),
      "Bottom" => new Point(area.X, area.Y + area.Height - size.Height),
      "Left" => new Point(area.X, area.Y),
      "Right" => new Point(area.X + area.Width - size.Width, area.Y),
      _ => new Point(area.X + (area.Width - size.Width) / 2,
        area.Y + (area.Height - size.Height) / 2),
    };

    var options = new WindowOptions { Title = LanguageService.Translate("Quick Terminal", LanguageService.Current) };
    // 材质 / 透明 / 圆角 / 主题与主窗口同一套，几何与边框在这里覆盖成浮窗。
    WindowAppearance.Configure(options);
    options.Decorations = WindowDecorations.None;
    options.Size = size;
    options.Position = position;
    options.MinWidth = 360;
    options.MinHeight = 200;
    options.Topmost = pin != "Off";
    // Wayland 不允许客户端定位窗口：固定到边缘时改用 layer-shell 面板（与 Quickshell 的 PanelWindow 同一协议），
    // 由合成器负责贴边与层级。AwAUI 只有 on-demand 一种键盘模式，唤出后需点一下才有键盘焦点。
    if (pin is "Top" or "Bottom" or "Left" or "Right" && IsWayland())
      options.DesktopLayer = new DesktopLayerOptions
      {
        Layer = DesktopLayer.Top,
        Anchor = pin switch
        {
          "Top" => DesktopAnchor.Top,
          "Bottom" => DesktopAnchor.Bottom,
          "Left" => DesktopAnchor.Left,
          _ => DesktopAnchor.Right,
        },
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
    return window;
  }

  static bool IsWayland() =>
    OperatingSystem.IsLinux() &&
    string.Equals(Environment.GetEnvironmentVariable("XDG_SESSION_TYPE"), "wayland", StringComparison.OrdinalIgnoreCase);

  static Screen? SelectScreen()
  {
    var screens = _platform?.Screens;
    if (screens is null || !screens.IsSupported) return null;
    string openOn = SettingsStore.GetString("interface.quick_terminal_open_on");
    if (openOn == "Primary display") return screens.Primary;
    // AwAUI 没有全局鼠标坐标接口："Display containing mouse" 以活动窗口所在显示器代替。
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
    else if (key is "interface.quick_terminal_pin_to" or "interface.quick_terminal_open_on")
    {
      _geometryDirty = true;
      if (_window is not null && !_visible) _window.Close();
    }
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
