using System;
using System.Collections.Generic;
using System.Globalization;
using AwAUI;
using AwAUI.Shadcn;
using AwAUI.UI;
using awaex.Settings;

namespace awaex.Settings.Catalogs;

// 设置页、首次启动欢迎页与主题菜单共用的主题卡片；
// 预览色与实际 CSS 变量同源自 Base16Schemes，避免两者不一致。
public sealed record ThemeCard(
  string Id,
  string Name,
  bool IsDark,
  string Background,
  string Foreground,
  string Card,
  string MutedForeground,
  string Border,
  string Primary,
  string PrimaryForeground,
  IReadOnlyList<string> Swatches)
{
  public string CardStyle => $"background-color: {Background}; color: {Foreground};";
  public string PreviewStyle => CardStyle;
  public string ChipStyle => $"background-color: {Card}; color: {Foreground};";
  public string AccentStyle => $"background-color: {Primary};";
}

// 将 Base16Schemes 的主题应用到所有已挂载 UIRoot；明暗主题各自独立配置，
// themes.appearance 只决定当前启用哪一个。
public static class ThemePalette
{
  public const string AttrThemeId = "data-awaex-theme-id";
  public const string AttrTint = "data-awaex-theme-tint";
  public const string AttrAdaptive = "data-awaex-theme-adaptive";
  public const string AttrSystemAccent = "data-awaex-theme-system-accent";
  public const string VarBackgroundOpacity = "--awaex-theme-background-opacity";
  public const string VarTintRgb = "--awaex-theme-tint-rgb";
  // 主题卡片自身的强调色，不受自定义/系统强调色覆盖影响。
  public const string VarThemeDefaultAccent = "--awaex-theme-default-accent";
  // 连接 / 程序状态色：app.css 的 --color-status-* 读它们，没写时由那边的 var() 回落默认色。
  public const string VarStatusError = "--status-error";
  public const string VarStatusWorking = "--status-working";
  public const string VarStatusDone = "--status-done";
  public const string VarStatusIdle = "--status-idle";

  // 状态色的目标色相：error 红、working 琥珀、done 绿。
  public const double HueStatusError = 0;
  public const double HueStatusWorking = 40;
  public const double HueStatusDone = 130;
  const double MaxStatusHueDistance = 40;
  // HSV 饱和度下限；不用 HSL 是因为它会把偏白的暖灰也算成高饱和。
  const double MinStatusSaturation = 0.25;
  const double MinStatusContrast = 3.0;

  public const string KeyAppearance = "themes.appearance";
  public const string KeyLightTheme = "themes.light_theme";
  public const string KeyDarkTheme = "themes.dark_theme";
  public const string KeyAccentDark = "themes.accent_color_dark";
  public const string KeyAccentLight = "themes.accent_color_light";
  public const string AccentAutoValue = "Auto";
  const string LegacyKeySelected = "themes.selected";
  const string DefaultLight = "default-light";
  const string DefaultDark = "default-dark";

  // 旧内置主题 id 到开源 base16 主题的映射。
  static readonly Dictionary<string, string> LegacyAliases = new(StringComparer.OrdinalIgnoreCase)
  {
    ["midnight"] = "tokyo-night-dark",
    ["nord"] = "nord",
    ["solarized"] = "solarized-dark",
    ["dracula"] = "dracula",
    ["gruvbox"] = "gruvbox-dark",
    ["alpine-milk"] = "default-light",
    ["buttercream-diner"] = "flexoki-light",
    ["coastal-linen"] = "nord-light",
    ["glacier-mint"] = "everforest-light-medium",
    ["ivory"] = "one-light",
  };

  public static IReadOnlyList<ThemeCard> Cards { get; } = BuildCards();
  public static IReadOnlyList<ThemeCard> LightCards { get; } = Filter(Cards, false);
  public static IReadOnlyList<ThemeCard> DarkCards { get; } = Filter(Cards, true);

  static readonly Dictionary<string, ThemeCard> ById = BuildIndex();

  static IReadOnlyList<ThemeCard> BuildCards()
  {
    var cards = new List<ThemeCard>();
    foreach (var scheme in Base16Schemes.All)
    {
      string primary = scheme.Primary;
      cards.Add(new ThemeCard(
        scheme.Id,
        scheme.Name,
        scheme.IsDark,
        scheme.Base00,
        scheme.Base05,
        scheme.IsDark ? scheme.Base02 : scheme.Base01,
        scheme.Base04,
        scheme.Base02,
        primary,
        ForegroundForHex(primary),
        scheme.Swatches));
    }
    return cards;
  }

  static Dictionary<string, ThemeCard> BuildIndex()
  {
    var index = new Dictionary<string, ThemeCard>(StringComparer.OrdinalIgnoreCase);
    foreach (var card in Cards) index[card.Id] = card;
    return index;
  }

  static IReadOnlyList<ThemeCard> Filter(IReadOnlyList<ThemeCard> cards, bool dark)
  {
    var result = new List<ThemeCard>();
    foreach (var card in cards)
      if (card.IsDark == dark) result.Add(card);
    return result;
  }

  public static ThemeCard? Card(string? id)
  {
    string key = Normalize(id);
    if (key.Length == 0) return null;
    if (LegacyAliases.TryGetValue(key, out var canonical)) key = canonical;
    return ById.TryGetValue(key, out var card) ? card : null;
  }

  // 仅深色主题返回 true；浅色和未知 id 返回 false。
  public static bool IsDarkTheme(string? id) => Card(id)?.IsDark ?? false;

  public static bool IsKnown(string? id) => Card(id) is not null;

  // 内置主题卡片的 --primary 值；Auto 强调色跟随此值，未知 id 回退默认蓝。
  public static string ThemeAccentCss(string? id) => Card(id)?.Primary ?? "#3b82f6";

  // 读取指定模式的主题；找不到时回退旧的单键 themes.selected（须与该模式匹配），
  // 以保留老用户的主题选择。
  public static string ForMode(bool dark)
  {
    string key = dark ? KeyDarkTheme : KeyLightTheme;
    string stored = SettingsStore.GetString(key);
    if (Card(stored) is { } selected)
      return selected.IsDark == dark ? selected.Id : (dark ? DefaultDark : DefaultLight);

    string legacy = SettingsStore.GetString(LegacyKeySelected);
    if (Card(legacy) is { } migrated && migrated.IsDark == dark)
      return migrated.Id;

    return dark ? DefaultDark : DefaultLight;
  }

  // 按当前解析出的外观（Auto/Light/Dark）取得生效主题。
  public static string Effective() => ForMode(CommonSettings.ResolveDark());

  // 只更新该主题所属模式的配置，不改动 themes.appearance。
  public static bool Select(string? id)
  {
    if (Card(id) is not { } card) return false;
    SettingsStore.SetString(card.IsDark ? KeyDarkTheme : KeyLightTheme, card.Id);
    ApplyLive();
    return true;
  }

  // 仅切换 Auto/Light/Dark，保留两套已配置的主题。
  public static void SetAppearance(string? appearance)
  {
    string value = appearance is "Light" or "Dark" ? appearance : "Auto";
    SettingsStore.SetString(KeyAppearance, value);
    ApplyLive();
  }

  // 指定模式的自定义强调色；未设置或非法时返回 Auto。
  public static string CustomAccent(bool dark)
  {
    string stored = SettingsStore.GetString(dark ? KeyAccentDark : KeyAccentLight);
    return IsHexColor(stored) ? stored!.Trim().ToUpperInvariant() : AccentAutoValue;
  }

  // 持久化自定义强调色；Auto 或非法值会清除覆盖。
  public static void SetCustomAccent(bool dark, string? value)
  {
    string normalized = IsHexColor(value) ? value!.Trim().ToUpperInvariant() : AccentAutoValue;
    SettingsStore.SetString(dark ? KeyAccentDark : KeyAccentLight, normalized);
    ApplyLive();
  }

  public static bool IsHexColor(string? value)
  {
    if (string.IsNullOrWhiteSpace(value)) return false;
    var text = value.Trim();
    if (text.Length != 7 || text[0] != '#') return false;
    for (int i = 1; i < 7; i++)
    {
      char c = text[i];
      if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F')))
        return false;
    }
    return true;
  }

  public static string AccentSwatchCss(bool dark) =>
    CustomAccent(dark) is { } hex && IsHexColor(hex)
      ? hex
      : ThemeAccentCss(ForMode(dark));

  // 按亮度挑选对比度友好的前景色。
  public static string ForegroundForHex(string hex)
  {
    if (!IsHexColor(hex)) return "#ffffff";
    int r = Convert.ToInt32(hex.Substring(1, 2), 16);
    int g = Convert.ToInt32(hex.Substring(3, 2), 16);
    int b = Convert.ToInt32(hex.Substring(5, 2), 16);
    double luminance = (0.2126 * r + 0.7152 * g + 0.0722 * b) / 255.0;
    return luminance > 0.58 ? "#0b0f17" : "#ffffff";
  }

  // 将主题与外观变更广播到所有已挂载根节点及原生窗口边框。
  public static void ApplyLive()
  {
    bool dark = CommonSettings.ResolveDark();
    SettingsBridge.ApplyDark?.Invoke(dark);
    SettingsBridge.ApplyCommon?.Invoke();
    if (SettingsBridge.ApplyCommon is null) CommonSettings.ApplyAll();
  }

  // 对单个 UIRoot 应用当前主题；root 为 null 或平台服务缺失时安全返回。
  public static void Apply(UIRoot? root)
  {
    if (root is null) return;
    try
    {
      var el = root.RootElement;
      var card = Card(Effective()) ?? Cards[0];
      bool dark = CommonSettings.ResolveDark();
      bool preferSystemAccent = SettingsStore.GetBool("themes.use_system_accent_color");
      bool adaptive = SettingsStore.GetBool("themes.adaptive_color_palette");
      bool tint = SettingsStore.GetBool("themes.tint_with_theme");
      double opacity = Math.Clamp(SettingsStore.GetDouble("themes.background_opacity"), 0, 1);

      // All theme colors are inline overrides on the root element: they win over
      // Shadcn's layered :root[data-aw-*] tokens regardless of tint or base color.
      ShadcnTheme.SetDark(root, dark);
      ShadcnTheme.SetBaseColor(root, dark ? ShadcnBaseColor.Slate : ShadcnBaseColor.Neutral);
      ShadcnTheme.SetAccentColor(root, ShadcnAccentColor.Default);

      string accent = card.Primary;
      bool systemAccentUsed = false;
      if (preferSystemAccent && SystemAccentCss() is { } osHex)
      {
        accent = osHex;
        systemAccentUsed = true;
      }
      else if (!preferSystemAccent && IsHexColor(CustomAccent(dark)))
      {
        accent = CustomAccent(dark);
      }
      string accentForeground = ForegroundForHex(accent);

      el.SetStyleOverride("--background", card.Background);
      el.SetStyleOverride("--foreground", card.Foreground);
      el.SetStyleOverride("--card", card.Card);
      el.SetStyleOverride("--popover", card.Card);
      el.SetStyleOverride("--secondary", card.Card);
      el.SetStyleOverride("--muted", card.Card);
      el.SetStyleOverride("--muted-foreground", card.MutedForeground);
      el.SetStyleOverride("--accent", card.Border);
      el.SetStyleOverride("--border", card.Border);
      el.SetStyleOverride("--input", card.Border);
      el.SetStyleOverride("--primary", accent);
      el.SetStyleOverride("--primary-foreground", accentForeground);
      el.SetStyleOverride("--ring", accent);
      el.SetStyleOverride("--sidebar-primary", accent);
      el.SetStyleOverride("--sidebar-primary-foreground", accentForeground);
      el.SetStyleOverride("--sidebar-ring", accent);
      el.SetStyleOverride("--chart-1", accent);

      // 状态色跟随主题：idle 就是弱化前景色；其余按色相从 16 色里挑，挑不到不写、回落默认色。
      el.SetStyleOverride(VarStatusIdle, card.MutedForeground);
      var scheme = SchemeOf(card.Id);
      ApplyStatusColor(el, VarStatusError, scheme?.Colors, card.Background, HueStatusError);
      ApplyStatusColor(el, VarStatusWorking, scheme?.Colors, card.Background, HueStatusWorking);
      ApplyStatusColor(el, VarStatusDone, scheme?.Colors, card.Background, HueStatusDone);

      el.SetAttributeOverride(AttrThemeId, card.Id);
      el.SetAttributeOverride(AttrTint, Bool(tint));
      el.SetAttributeOverride(AttrAdaptive, Bool(adaptive));
      el.SetAttributeOverride(AttrSystemAccent, Bool(systemAccentUsed));
      el.SetStyleOverride(VarBackgroundOpacity, F(opacity));
      el.SetStyleOverride(VarTintRgb, Rgb(card.Background));
      el.SetStyleOverride(VarThemeDefaultAccent, card.Primary);
    }
    catch { }
  }

  // 从主题 16 色里挑与目标色相最接近、且在背景上看得清的一色，挑不到返回 null。
  // 不按 base16 槽位取：各家主题的槽位含义并不统一（Tokyo Night 的 Base08 是淡紫、红色在 Base0F；
  // Rosé Pine 的 Base08 是粉色、Base0B 是暗青），按色相挑才稳。
  public static string? PickStatusColor(IReadOnlyList<string> colors, string background, double targetHue)
  {
    if (!CommonSettings.TryParseHexRgb(background, out var bg)) return null;
    double backgroundLuminance = RelativeLuminance(bg);
    string? best = null;
    double bestHue = double.MaxValue, bestContrast = -1;
    foreach (var color in colors)
    {
      if (!CommonSettings.TryParseHexRgb(color, out var rgb)) continue;
      var (hue, saturation) = Hsv(rgb);
      double distance = HueDistance(hue, targetHue);
      if (distance > MaxStatusHueDistance || saturation < MinStatusSaturation) continue;
      double contrast = ContrastRatio(RelativeLuminance(rgb), backgroundLuminance);
      if (contrast < MinStatusContrast) continue;
      if (distance < bestHue - 1e-9 || (Math.Abs(distance - bestHue) <= 1e-9 && contrast > bestContrast))
      {
        best = string.Create(CultureInfo.InvariantCulture, $"#{rgb.R:X2}{rgb.G:X2}{rgb.B:X2}");
        bestHue = distance;
        bestContrast = contrast;
      }
    }
    return best;
  }

  // 挑不到要显式清掉内联变量，否则切主题后上一个主题的取值会残留。
  static void ApplyStatusColor(Element el, string variable, IReadOnlyList<string>? colors, string background, double targetHue)
    => el.SetStyleOverride(variable, colors is null ? null : PickStatusColor(colors, background, targetHue));

  static Base16Scheme? SchemeOf(string id)
  {
    foreach (var scheme in Base16Schemes.All)
      if (scheme.Id == id) return scheme;
    return null;
  }

  static (double Hue, double Saturation) Hsv((byte R, byte G, byte B) rgb)
  {
    double r = rgb.R / 255.0, g = rgb.G / 255.0, b = rgb.B / 255.0;
    double max = Math.Max(r, Math.Max(g, b));
    double delta = max - Math.Min(r, Math.Min(g, b));
    if (delta <= 0) return (0, 0);
    double hue = max == r ? 60 * (((g - b) / delta) % 6)
      : max == g ? 60 * ((b - r) / delta + 2)
      : 60 * ((r - g) / delta + 4);
    if (hue < 0) hue += 360;
    return (hue, delta / max);
  }

  static double HueDistance(double a, double b)
  {
    double distance = Math.Abs(a - b) % 360;
    return distance > 180 ? 360 - distance : distance;
  }

  // WCAG 相对亮度与对比度；通道先做 sRGB 线性化，不能直接拿 0..255 加权。
  static double RelativeLuminance((byte R, byte G, byte B) rgb)
    => 0.2126 * Linear(rgb.R) + 0.7152 * Linear(rgb.G) + 0.0722 * Linear(rgb.B);

  static double Linear(byte channel)
  {
    double c = channel / 255.0;
    return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
  }

  static double ContrastRatio(double a, double b) => (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);

  // 平台上报的系统强调色 CSS 值，不可用时返回 null；
  // 预览与实际应用到的 --primary 共用此处结果。
  public static string? SystemAccentCss()
  {
    try
    {
      if (SettingsStore.Platform?.Settings?.AccentColor is not { } osColor) return null;
      int r = (int)Math.Round(Math.Clamp(osColor.R, 0f, 1f) * 255);
      int g = (int)Math.Round(Math.Clamp(osColor.G, 0f, 1f) * 255);
      int b = (int)Math.Round(Math.Clamp(osColor.B, 0f, 1f) * 255);
      return $"#{r:X2}{g:X2}{b:X2}";
    }
    catch { return null; }
  }

  static string Normalize(string? id) => string.IsNullOrWhiteSpace(id)
    ? string.Empty
    : id.Trim().ToLowerInvariant();

  static string Bool(bool value) => value ? "true" : "false";

  static string F(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);

  static string Rgb(string hex)
  {
    if (!IsHexColor(hex)) return "255, 255, 255";
    int r = Convert.ToInt32(hex.Substring(1, 2), 16);
    int g = Convert.ToInt32(hex.Substring(3, 2), 16);
    int b = Convert.ToInt32(hex.Substring(5, 2), 16);
    return $"{r}, {g}, {b}";
  }
}
