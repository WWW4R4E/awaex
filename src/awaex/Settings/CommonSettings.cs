using System;
using System.Collections.Generic;
using System.Globalization;
using AwAUI.Platform;
using AwAUI.Shadcn;
using AwAUI.UI;
using awaex.Settings.Catalogs;

namespace awaex.Settings;

// 只处理各平台行为一致的纯 UI / 终端设置；窗口外观、背景材质、托盘、登录项与 GPU 驱动由宿主适配层负责。
public static class CommonSettings
{
  const string RootAttr = "data-awaex-settings";

  static readonly HashSet<UIRoot> LiveRoots = new();

  // 注册 UI 根，使设置变更实时同步到所有已挂载窗口（主窗口与设置窗口）。
  public static void Register(UIRoot? root)
  {
    if (root is null) return;
    lock (LiveRoots) LiveRoots.Add(root);
    Apply(root);
  }

  // 卸载时注销，避免持有已失效的窗口引用。
  public static void Unregister(UIRoot? root)
  {
    if (root is null) return;
    lock (LiveRoots) LiveRoots.Remove(root);
  }

  public static void ApplyAll()
  {
    UIRoot[] snapshot;
    lock (LiveRoots) snapshot = [.. LiveRoots];
    foreach (var root in snapshot) Apply(root);
  }

  // ── CSS 自定义属性（由根元素继承到全树）──
  public const string VarUiScale = "--awaex-ui-scale";
  public const string TerminalFontStack = "var(--awaex-terminal-font-family, ui-monospace, SFMono-Regular, Menlo, Consolas, monospace)";
  public const string VarUiFontFamily = "--awaex-ui-font-family";
  public const string VarUiFontWeight = "--awaex-ui-font-weight";
  public const string VarHexInputFontFamily = "--awaex-hex-input-font-family";
  public const string VarSidebarTextSize = "--awaex-sidebar-text-size";
  public const string VarBlockPaddingX = "--awaex-block-padding-x";
  public const string VarBlockPaddingY = "--awaex-block-padding-y";
  public const string VarBlockDim = "--awaex-block-dim";
  public const string VarBlockHighlightColor = "--awaex-block-highlight-color";
  public const string VarBlockHighlightOpacity = "--awaex-block-highlight-opacity";
  public const string VarAnimationDuration = "--awaex-animation-duration";
  public const string VarBackgroundOpacity = "--awaex-background-opacity";
  public const string VarRootBackground = "--awaex-root-bg";
  public const string VarMenuBackground = "--awaex-menu-bg";
  public const string VarPopoverBackground = "--awaex-popover-bg";
  public const string VarSurfaceBackgroundLight = "--awaex-surface-bg-light";
  public const string VarSurfaceBackgroundDark = "--awaex-surface-bg-dark";
  public const string VarTabShortcutDelay = "--awaex-tab-shortcut-delay";

  static string F(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
  static string F3(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);

  // ── 表面配色 ──
  // 每种表面一条曲线：alpha = 夹紧(基数 + 背景不透明度 × 系数, 下限, 上限)。
  // 下限保证不会完全透明（会破坏 DWM / 截图捕获）；越靠上的表面越不透明，保证内容可读。
  public enum SurfaceLayer { Workspace, Menu, Popover }

  readonly record struct AlphaCurve(double Base, double Slope, double Min, double Max);

  // 四个数依次是：基数, 系数, 下限, 上限。
  // 以菜单为例：不透明度 0 → 0.25 + 0 × 0.65 = 0.25，被下限抬到 0.33；不透明度 1 → 0.90；中间线性。
  // 下限必须 ≤ 上限，否则 Math.Clamp 会抛异常；两者相等则 alpha 恒定，不再随设置变化。
  static AlphaCurve SurfaceCurve(SurfaceLayer layer) => layer switch
  {
    SurfaceLayer.Menu => new(0.25, 0.15, 0.15, 0.75),
    SurfaceLayer.Popover => new(0.50, 0.20, 0.20, 0.85),
    _ => new(0.00, 0.20, 0.10, 0.85),
  };

  // 深色模式的两种底色：工作区用基色，菜单 / 浮层用略亮一层；浅色模式下都是纯白。
  const int WorkspaceDarkRgb = 0x0A0A10;
  const int ElevatedDarkRgb = 0x121218;
  const int LightRgb = 0xFFFFFF;

  public static double LayerAlpha(SurfaceLayer layer, double opacity)
  {
    var c = SurfaceCurve(layer);
    return Math.Clamp(c.Base + opacity * c.Slope, c.Min, c.Max);
  }

  public static string SurfaceColor(SurfaceLayer layer, bool dark, double opacity)
    => Rgba(!dark ? LightRgb : layer == SurfaceLayer.Workspace ? WorkspaceDarkRgb : ElevatedDarkRgb,
      LayerAlpha(layer, opacity));

  static string Rgba(int rgb, double alpha)
    => string.Create(CultureInfo.InvariantCulture,
      $"rgba({(rgb >> 16) & 0xFF}, {(rgb >> 8) & 0xFF}, {rgb & 0xFF}, {alpha:0.###})");
  static string Bool(bool value) => value ? "true" : "false";

  static string TerminalFontStackCss()
  {
    const string fallback = "ui-monospace, SFMono-Regular, Menlo, Consolas, monospace";
    string family = AppPreferences.Load().FontFamily;
    if (string.Equals(family, SystemFontCatalog.DefaultFamily, StringComparison.OrdinalIgnoreCase))
      return fallback;
    return "\"" + family.Replace("\"", string.Empty) + "\", " + fallback;
  }

  // 优先取界面自定义的 Client Info 标签，未设置则用系统用户名。
  public static string ClientLabel
  {
    get
    {
      var configured = SettingsStore.GetString("interface.client_label");
      return string.IsNullOrEmpty(configured) ? DefaultClientLabel : configured;
    }
  }

  // 取当前系统用户名，不可用时回退为 "awaex"。
  public static string DefaultClientLabel
  {
    get
    {
      try
      {
        var name = Environment.UserName?.Trim();
        if (!string.IsNullOrEmpty(name)) return name;
      }
      catch { }
      return "awaex";
    }
  }

  // 解析 #RGB / #RRGGBB 选择色为 8 位分量，设置预览与终端选区渲染共用。
  public static bool TryParseHexRgb(string? value, out (byte R, byte G, byte B) rgb)
  {
    rgb = default;
    if (string.IsNullOrWhiteSpace(value)) return false;
    string hex = value.Trim();
    if (hex[0] == '#') hex = hex[1..];
    if (hex.Length == 3)
      hex = string.Concat(hex[0], hex[0], hex[1], hex[1], hex[2], hex[2]);
    if (hex.Length != 6) return false;
    byte r = 0, g = 0, b = 0;
    for (int i = 0; i < 6; i++)
    {
      int digit = HexDigit(hex[i]);
      if (digit < 0) return false;
      switch (i)
      {
        case 0: r = (byte)(digit << 4); break;
        case 1: r |= (byte)digit; break;
        case 2: g = (byte)(digit << 4); break;
        case 3: g |= (byte)digit; break;
        case 4: b = (byte)(digit << 4); break;
        case 5: b |= (byte)digit; break;
      }
    }
    rgb = (r, g, b);
    return true;
  }

  static int HexDigit(char c) => c switch
  {
    >= '0' and <= '9' => c - '0',
    >= 'a' and <= 'f' => c - 'a' + 10,
    >= 'A' and <= 'F' => c - 'A' + 10,
    _ => -1,
  };

  // 合法颜色规范化为 #RRGGBB，其余统一返回 "Theme" 表示跟随主题。
  public static string NormalizeHexRgb(string? value)
    => TryParseHexRgb(value, out var rgb)
      ? string.Create(CultureInfo.InvariantCulture, $"#{rgb.R:X2}{rgb.G:X2}{rgb.B:X2}")
      : "Theme";

  public static string SelectionColorCss(string? choice, bool foreground)
  {
    if (TryParseHexRgb(choice, out var rgb))
      return string.Create(CultureInfo.InvariantCulture, $"#{rgb.R:X2}{rgb.G:X2}{rgb.B:X2}");
    return foreground ? "var(--foreground)" : "rgba(96, 165, 250, 0.35)";
  }

  // Auto 模式读取系统外观偏好；无系统信号时沿用上次显式选择。
  public static bool ResolveDark()
  {
    string appearance = SettingsStore.GetString("themes.appearance");
    if (appearance == "Dark") return true;
    if (appearance == "Light") return false;
    try
    {
      var platform = SettingsStore.Platform;
      if (platform is not null && platform.Get<IAppearancePreference>() is { } pref)
        return pref.PrefersDark;
    }
    catch { }
    // Auto 没有系统信号时，沿用上次在通用设置里的显式选择。
    return AppPreferences.Load(SettingsStore.Platform).Dark;
  }

  // 可重复调用（每次设置变更后重施），root 为 null 时直接跳过以支持无头测试。
  public static void Apply(UIRoot? root)
  {
    if (root is null) return;
    var el = root.RootElement;

    // 主题与减少动效；Shadcn 令牌由 data-aw-theme 驱动。
    bool dark = ResolveDark();
    ShadcnTheme.SetDark(root, dark);
    bool reduced = SettingsStore.GetBool("interface.disable_animations");
    try
    {
      if (!reduced && SettingsStore.Platform?.Get<IReducedMotionPreference>() is { } pref)
        reduced = pref.PrefersReducedMotion;
    }
    catch { }
    ShadcnTheme.SetReducedMotion(root, reduced);

    // 数值 / 颜色类 CSS 变量。--awaex-ui-scale 是唯一缩放来源：下方根字号把 rem 基准的 Tailwind
    // 间距与排版整体缩放，各处 calc(... * var(--awaex-ui-scale)) 规则按同一系数叠加；
    // Boomer 模式在此基础上再放大 25%。
    double scale = Math.Clamp(SettingsStore.GetDouble("interface.ui_scale_factor"), 0.5, 2.0);
    bool boomerMode = SettingsStore.GetBool("interface.boomer_mode");
    double effectiveScale = scale * (boomerMode ? 1.25 : 1.0);
    double speed = Math.Clamp(SettingsStore.GetDouble("interface.animation_speed_multiplier"), 0, 3);
    double durationMs = speed <= 0.01 ? 0 : Math.Round(140 / speed);
    el.SetStyleOverride(VarUiScale, F3(effectiveScale));
    // AwAUI 的 Tailwind v4 基础层把 :root 字号设为 16px；行内样式优先级更高，整棵树的 rem 随之缩放。
    el.SetStyleOverride("font-size", "calc(16px * var(--awaex-ui-scale, 1))");
    el.SetStyleOverride(VarUiFontFamily, SystemFontCatalog.ResolveUiFontStack(
      SettingsStore.GetString("interface.ui_font_family")));
    el.SetStyleOverride("--awaex-terminal-font-family", TerminalFontStackCss());
    el.SetStyleOverride(VarHexInputFontFamily, SystemFontCatalog.HexInputFontStack);
    el.SetStyleOverride(VarUiFontWeight, F(Math.Clamp(SettingsStore.GetDouble("interface.ui_font_weight"), 100, 900)));
    el.SetStyleOverride(VarSidebarTextSize, F(Math.Clamp(SettingsStore.GetDouble("interface.sidebar_text_size"), 8, 20)) + "px");
    el.SetStyleOverride(VarBlockPaddingX, F(Math.Clamp(SettingsStore.GetDouble("interface.padding_x"), 0, 40)) + "px");
    el.SetStyleOverride(VarBlockPaddingY, F(Math.Clamp(SettingsStore.GetDouble("interface.padding_y"), 0, 40)) + "px");
    el.SetStyleOverride(VarBlockDim, F(Math.Clamp(SettingsStore.GetDouble("interface.inactive_block_dim_amount"), 0, 1)));
    el.SetStyleOverride(VarBlockHighlightOpacity, F(Math.Clamp(SettingsStore.GetDouble("interface.highlight_opacity"), 0, 1)));
    el.SetStyleOverride(VarBlockHighlightColor, HighlightColor(
      SettingsStore.GetString("interface.highlight_color")));
    el.SetStyleOverride(VarAnimationDuration, F(durationMs) + "ms");
    double backgroundOpacity = Math.Clamp(SettingsStore.GetDouble("themes.background_opacity"), 0, 1);
    el.SetStyleOverride(VarBackgroundOpacity, F(backgroundOpacity));
    el.SetStyleOverride(VarRootBackground, SurfaceColor(SurfaceLayer.Workspace, dark, backgroundOpacity));
    el.SetStyleOverride(VarMenuBackground, SurfaceColor(SurfaceLayer.Menu, dark, backgroundOpacity));
    el.SetStyleOverride(VarPopoverBackground, SurfaceColor(SurfaceLayer.Popover, dark, backgroundOpacity));
    el.SetStyleOverride(VarSurfaceBackgroundLight, SurfaceColor(SurfaceLayer.Workspace, false, backgroundOpacity));
    el.SetStyleOverride(VarSurfaceBackgroundDark, SurfaceColor(SurfaceLayer.Workspace, true, backgroundOpacity));
    el.SetStyleOverride(VarTabShortcutDelay, F(Math.Clamp(SettingsStore.GetDouble("interface.tab_shortcut_delay"), 0, 2000)) + "ms");

    // 离散的布局模式写成根属性，由 CSS 分支判断，不必逐个元素写行内样式。
    el.SetAttributeOverride(RootAttr, "true");
    el.SetAttributeOverride("data-awaex-block-style", SettingsStore.GetString("interface.block_style"));
    el.SetAttributeOverride("data-awaex-block-headers", SettingsStore.GetString("interface.block_headers"));
    el.SetAttributeOverride("data-awaex-toolbar-behavior", SettingsStore.GetString("interface.toolbar_behavior"));
    el.SetAttributeOverride("data-awaex-tab-placement", SettingsStore.GetString("interface.tab_placement"));
    el.SetAttributeOverride("data-awaex-hide-tab-bar-single",
      Bool(SettingsStore.GetBool("interface.hide_tab_bar_when_single")));
    el.SetAttributeOverride("data-awaex-show-tab-close-on-hover",
      Bool(SettingsStore.GetBool("interface.show_tab_close_on_hover")));
    el.SetAttributeOverride("data-awaex-show-tab-icons",
      F(Math.Clamp(SettingsStore.GetDouble("interface.show_tab_icons"), 0, 8)));
    el.SetAttributeOverride("data-awaex-tab-icon-color", SettingsStore.GetString("interface.use_color_for_tab_icons"));
    el.SetAttributeOverride("data-awaex-boomer-mode", Bool(boomerMode));
    el.SetAttributeOverride("data-awaex-animate-block-highlight",
      SettingsStore.GetString("interface.animate_active_block_highlight"));
    el.SetAttributeOverride("data-awaex-fill-program-colors",
      SettingsStore.GetString("interface.fill_with_program_colors"));
    el.SetAttributeOverride("data-awaex-include-block-header",
      Bool(SettingsStore.GetBool("interface.include_block_header")));
    el.SetAttributeOverride("data-awaex-highlight-active-block-edges",
      Bool(SettingsStore.GetBool("interface.highlight_active_block_edges")));
    el.SetAttributeOverride("data-awaex-show-tab-shortcuts-modifiers",
      Bool(SettingsStore.GetBool("interface.show_tab_shortcuts_modifiers")));
    el.SetAttributeOverride("data-awaex-layer-taskbar-corner",
      SettingsStore.GetString("interface.layer_taskbar_corner"));
    el.SetAttributeOverride("data-awaex-selected-theme", ThemePalette.Effective());
    el.SetAttributeOverride("data-awaex-adaptive-palette", Bool(SettingsStore.GetBool("themes.adaptive_color_palette")));
    el.SetAttributeOverride("data-awaex-tint-with-theme", Bool(SettingsStore.GetBool("themes.tint_with_theme")));

    // 内置主题卡驱动 Shadcn 基础色 / 强调色令牌、系统强调色与主题染色。
    ThemePalette.Apply(root);
  }

  static string HighlightColor(string choice) => choice switch
  {
    "Blue" => "#3b82f6",
    "Green" => "#22c55e",
    "Orange" => "#f97316",
    _ => "var(--ring)",
  };

  // 终端选项快照。所有字段都由 ReadTerminalOptions 从设置读出，默认值以 default_config.ini 为准。
  public sealed class TerminalOptions
  {
    public string FontStyle { get; init; } = string.Empty;
    public double FontWeight { get; init; }
    public string RenderBoldItalic { get; init; } = string.Empty;
    public bool ForceBoldItalicStyles { get; init; }
    public string CursorStyle { get; init; } = string.Empty;
    public bool BlinkCursor { get; init; }
    public string BlinkSpeed { get; init; } = string.Empty;
    public double BlinkInterval { get; init; }
    public double CursorThickness { get; init; }
    public bool RoundedCorners { get; init; }
    public string CursorShader { get; init; } = string.Empty;
    public double ScrollSpeedMultiplier { get; init; }
    public bool CtrlScrollFontSize { get; init; }
    public bool CopyOnSelection { get; init; }
    public bool PlayAnimationOnCopy { get; init; }
    public string SelectionForeground { get; init; } = string.Empty;
    public string SelectionBackground { get; init; } = string.Empty;
    public bool WarnBeforePasting { get; init; }
    public bool UseComposeInputOnUnsafePaste { get; init; }
    public bool TrimTrailingWhitespaceWhenPasting { get; init; }
    public double FilesToUploadAtOnce { get; init; }
    public string SendWith { get; init; } = string.Empty;
    public bool UseTerminalFont { get; init; }
    public double CharacterSpacing { get; init; }
    public bool Ligatures { get; init; }
    public string FontFeatures { get; init; } = string.Empty;
    public string FallbackFonts { get; init; } = string.Empty;
    public bool PreferGeneratedTitles { get; init; }
    public string IconFallbackFont { get; init; } = string.Empty;
    public bool UseClearType { get; init; }
    public double ClearTypeGamma { get; init; }
    public double ClearTypeContrast { get; init; }
    public string BoldTextBrightColors { get; init; } = string.Empty;
    public bool ForceCursorStyle { get; init; }
    public bool HideMouseWhileTyping { get; init; }
    public bool SmoothScrolling { get; init; }
    public bool ScrollWithWheelClick { get; init; }
    public bool UseTransparentTerminalBackground { get; init; }
    public bool DisableAnimations { get; init; }
    public bool ShowCopyPasteToasts { get; init; }
    public bool ShowKeySequenceHints { get; init; }
  }

  // 默认 "~" 返回空串，交由服务端按家目录处理；"~/" 开头则展开为当前用户家目录。
  public static string ResolveDefaultFolder()
  {
    var folder = SettingsStore.GetString("terminal.default_folder").Trim();
    if (folder.Length == 0 || folder == "~") return string.Empty;
    if (folder.StartsWith("~/", StringComparison.Ordinal) || folder.StartsWith("~\\", StringComparison.Ordinal))
    {
      var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
      if (home.Length > 0) folder = Path.Combine(home, folder[2..]);
      else folder = folder[2..];
    }
    return folder;
  }

  // Rex 服务端为 client.undo_close 保留已关闭窗口/分块/会话的秒数。
  public static int ResolveUndoCloseSeconds() => SettingsStore.GetString("interface.undo_close_time_limit") switch
  {
    "Never" => 0,
    "5m" => 300,
    "30m" => 1800,
    _ => 60,
  };

  // 把设置里的终端相关项汇总成一份快照，供终端控制器与各设置页应用。
  public static TerminalOptions ReadTerminalOptions() => new()
  {
    // 字体
    FontStyle = SettingsStore.GetString("terminal.font_style"),
    FontWeight = SettingsStore.GetDouble("terminal.font_weight"),
    RenderBoldItalic = SettingsStore.GetString("terminal.render_bold_italic"),
    ForceBoldItalicStyles = SettingsStore.GetBool("terminal.force_bold_italic_styles"),
    Ligatures = SettingsStore.GetBool("terminal.ligatures"),
    FontFeatures = SettingsStore.GetString("terminal.font_features"),
    FallbackFonts = SettingsStore.GetString("terminal.fallback_fonts"),
    CharacterSpacing = SettingsStore.GetDouble("terminal.character_spacing"),
    PreferGeneratedTitles = SettingsStore.GetBool("terminal.prefer_generated_titles"),
    IconFallbackFont = SettingsStore.GetString("terminal.icon_fallback_font"),
    UseClearType = SettingsStore.GetBool("terminal.use_cleartype"),
    ClearTypeGamma = SettingsStore.GetDouble("terminal.cleartype_gamma"),
    ClearTypeContrast = SettingsStore.GetDouble("terminal.cleartype_contrast"),
    BoldTextBrightColors = SettingsStore.GetString("terminal.bold_text_bright_colors"),
    ForceCursorStyle = SettingsStore.GetBool("terminal.cursor_force_style"),
    HideMouseWhileTyping = SettingsStore.GetBool("terminal.hide_mouse_while_typing"),
    SmoothScrolling = SettingsStore.GetBool("terminal.smooth_scrolling"),
    ScrollWithWheelClick = SettingsStore.GetBool("terminal.scroll_with_wheel_click"),

    // 光标
    CursorStyle = SettingsStore.GetString("terminal.cursor_style"),
    CursorThickness = SettingsStore.GetDouble("terminal.adjust_thickness"),
    RoundedCorners = SettingsStore.GetBool("terminal.rounded_corners"),
    CursorShader = SettingsStore.GetString("terminal.cursor_shader"),
    BlinkCursor = SettingsStore.GetBool("terminal.blink_cursor"),
    BlinkSpeed = SettingsStore.GetString("terminal.blink_speed"),
    BlinkInterval = SettingsStore.GetDouble("terminal.blink_interval"),

    // 滚动与选区
    ScrollSpeedMultiplier = SettingsStore.GetDouble("terminal.scroll_speed_multiplier"),
    CtrlScrollFontSize = SettingsStore.GetBool("terminal.ctrl_scroll_font_size"),
    CopyOnSelection = SettingsStore.GetBool("terminal.copy_on_selection"),
    PlayAnimationOnCopy = SettingsStore.GetBool("terminal.play_animation_on_copy"),
    SelectionForeground = SettingsStore.GetString("terminal.selection_foreground"),
    SelectionBackground = SettingsStore.GetString("terminal.selection_background"),

    // 粘贴与 Compose Input
    WarnBeforePasting = SettingsStore.GetBool("terminal.warn_before_pasting"),
    UseComposeInputOnUnsafePaste = SettingsStore.GetBool("terminal.use_compose_input_on_unsafe_paste"),
    TrimTrailingWhitespaceWhenPasting = SettingsStore.GetBool("terminal.trim_trailing_whitespace_when_pasting"),
    FilesToUploadAtOnce = SettingsStore.GetDouble("terminal.files_to_upload_at_once"),
    SendWith = SettingsStore.GetString("terminal.send_with"),
    UseTerminalFont = SettingsStore.GetBool("terminal.use_terminal_font"),

    // 外观与提示
    UseTransparentTerminalBackground = SettingsStore.GetBool("terminal.use_transparent_terminal_background"),
    DisableAnimations = SettingsStore.GetBool("interface.disable_animations"),
    ShowCopyPasteToasts = SettingsStore.GetBool("interface.show_copy_paste_toasts"),
    ShowKeySequenceHints = SettingsStore.GetBool("interface.show_key_sequence_hints"),
  };
}
