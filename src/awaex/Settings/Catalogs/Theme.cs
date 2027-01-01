using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using awaex.Plugins;
using awaex.Platform;

namespace awaex.Settings.Catalogs;

// 一套终端/界面配色，一个文件一套；格式与 Ghostty 主题文件逐行兼容，
// 外部钩子可以直接生成或拷贝 ~/.config/ghostty/themes 下的文件。
public sealed record Theme(
  string Id,
  string Name,
  bool IsDark,
  IReadOnlyList<string> Ansi,
  string Background,
  string Foreground,
  string Cursor,
  string CursorText,
  string SelectionBackground,
  string SelectionForeground)
{
  public const int AnsiCount = 16;

  public static readonly IReadOnlyList<string> AnsiNames =
  [
    "Black", "Red", "Green", "Yellow", "Blue", "Magenta", "Cyan", "White",
    "Bright Black", "Bright Red", "Bright Green", "Bright Yellow",
    "Bright Blue", "Bright Magenta", "Bright Cyan", "Bright White",
  ];

  public Theme WithAnsi(int index, string hex)
  {
    var ansi = Ansi.ToArray();
    ansi[index] = hex;
    return this with { Ansi = ansi };
  }

  // 界面 chrome 颜色由配色混合派生，内置与用户主题走同一条规则。
  public ThemeCard ToCard() => new(
    Id,
    Name,
    IsDark,
    Background,
    Foreground,
    Theme.Blend(Background, Foreground, IsDark ? 0.10 : 0.05),
    Theme.Blend(Foreground, Background, 0.40),
    Theme.Blend(Foreground, Background, 0.72),
    Ansi[12],
    ThemePalette.ForegroundForHex(Ansi[12]),
    [Ansi[1], Ansi[2], Ansi[3], Ansi[4], Ansi[5], Ansi[6]]);

  // a 向 b 混合 t（0..1），返回 #RRGGBB。
  public static string Blend(string a, string b, double t)
  {
    CommonSettings.TryParseHexRgb(a, out var ca);
    CommonSettings.TryParseHexRgb(b, out var cb);
    int r = (int)Math.Round(ca.R + (cb.R - ca.R) * t);
    int g = (int)Math.Round(ca.G + (cb.G - ca.G) * t);
    int bl = (int)Math.Round(ca.B + (cb.B - ca.B) * t);
    return string.Create(CultureInfo.InvariantCulture, $"#{r:X2}{g:X2}{bl:X2}");
  }

  public static double RgbToHue(int r, int g, int b)
  {
    double max = Math.Max(r, Math.Max(g, b));
    double delta = max - Math.Min(r, Math.Min(g, b));
    if (delta <= 0) return 0;
    double hue = max == r ? 60 * (((g - b) / delta) % 6)
      : max == g ? 60 * ((b - r) / delta + 2)
      : 60 * ((r - g) / delta + 4);
    return hue < 0 ? hue + 360 : hue;
  }
}

// themes/ 主题文件的唯一读写入口：内置主题是嵌入资源，用户目录同名文件覆盖内置，
// 旧的 [dark.terminal] TOML 在首次加载时迁移为 Ghostty 格式。
public static class ThemeStore
{
  const string EmbeddedPrefix = "awaex.Themes.";
  const string EmbeddedSuffix = ".toml";

  static readonly List<Theme> Themes = [];
  static bool _loaded;

  public static IReadOnlyList<Theme> All
  {
    get { EnsureLoaded(); return Themes; }
  }

  public static event Action? Changed;

  public static string DirectoryPath()
  {
    // 测试用 AWAEX_SETTINGS_PATH 隔离配置，主题目录跟着它走，避免写到开发者真实的 ~/.config/awaex/themes。
    string? settingsPath = Environment.GetEnvironmentVariable("AWAEX_SETTINGS_PATH");
    if (!string.IsNullOrWhiteSpace(settingsPath))
    {
      string? dir = Path.GetDirectoryName(settingsPath);
      if (!string.IsNullOrEmpty(dir)) return Path.Combine(dir, "themes");
    }
    return Path.Combine(ClientLuaConfig.ResolveConfigDirectory(), "themes");
  }

  public const string CustomLightId = "custom-theme-light";
  public const string CustomDarkId = "custom-theme-dark";

  static string CustomIdFor(bool dark) => dark ? CustomDarkId : CustomLightId;

  public static bool IsCustomTheme(string? id) =>
    string.Equals(id, CustomLightId, StringComparison.OrdinalIgnoreCase) ||
    string.Equals(id, CustomDarkId, StringComparison.OrdinalIgnoreCase);

  public static Theme CustomTheme(bool dark) => Find(CustomIdFor(dark)) ?? CreateCustomDraft(dark);

  public static Theme CreateCustomDraft(bool dark) => new(
    CustomIdFor(dark), "Custom Theme", dark,
    dark
      ? ["#1a1b26", "#f7768e", "#9ece6a", "#e0af68", "#7aa2f7", "#bb9af7", "#7dcfff", "#c0caf5",
         "#565f89", "#f7768e", "#9ece6a", "#e0af68", "#7aa2f7", "#bb9af7", "#7dcfff", "#c0caf5"]
      : ["#343b58", "#8c4351", "#485e30", "#8f5e15", "#34548a", "#5a4a78", "#0f4b6e", "#343b58",
         "#9699a3", "#8c4351", "#485e30", "#8f5e15", "#34548a", "#5a4a78", "#0f4b6e", "#9699a3"],
    dark ? "#1a1b26" : "#f5f5f5", dark ? "#c0caf5" : "#343b58",
    dark ? "#c0caf5" : "#343b58", dark ? "#1a1b26" : "#f5f5f5",
    dark ? "#2a3f5f" : "#c9d6ea", dark ? "#c0caf5" : "#343b58");

  // 排序：自定义主题置顶，其余按名称。
  static int CompareThemes(Theme a, Theme b)
  {
    bool ca = IsCustomTheme(a.Id), cb = IsCustomTheme(b.Id);
    if (ca != cb) return ca ? -1 : 1;
    if (ca && a.IsDark != b.IsDark) return a.IsDark ? -1 : 1;
    return string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase);
  }

  public static IReadOnlyList<Theme> Load()
  {
    Themes.Clear();
    _loaded = true;
    var byId = new Dictionary<string, Theme>(StringComparer.OrdinalIgnoreCase);

    // 内置主题先入库；用户目录同名文件随后覆盖。
    try
    {
      var assembly = typeof(ThemeStore).Assembly;
      foreach (var resource in assembly.GetManifestResourceNames())
      {
        if (!resource.StartsWith(EmbeddedPrefix, StringComparison.Ordinal) ||
          !resource.EndsWith(EmbeddedSuffix, StringComparison.Ordinal)) continue;
        using var stream = assembly.GetManifestResourceStream(resource);
        if (stream is null) continue;
        using var reader = new StreamReader(stream);
        string slug = resource[EmbeddedPrefix.Length..^EmbeddedSuffix.Length];
        bool? forcedDark = IsCustomTheme(slug) ? slug == CustomDarkId : null;
        if (Parse(reader.ReadToEnd(), slug, forcedDark) is { } theme)
          byId[theme.Id] = theme;
      }
    }
    catch (Exception ex) { Diag.Write($"theme: embedded themes failed: {ex.Message}"); }

    string dir = DirectoryPath();
    if (Directory.Exists(dir))
    {
      foreach (var path in Directory.EnumerateFiles(dir))
      {
        if (path.EndsWith(".tmp", StringComparison.Ordinal)) continue;
        try
        {
          var slug = Path.GetFileNameWithoutExtension(path);
          if (slug.Length == 0) continue;
          // 自定义槽位的明暗由 id 决定；其余用户主题按背景亮度判定。
          bool? forcedDark = IsCustomTheme(slug) ? slug == CustomDarkId : null;
          if (Parse(File.ReadAllText(path), slug, forcedDark) is not { } theme)
          {
            continue;
          }
          byId[theme.Id] = theme;
        }
        catch (Exception ex) { Diag.Write($"theme: failed to read {path}: {ex.Message}"); }
      }
    }

    foreach (var theme in byId.Values) Themes.Add(theme);
    foreach (bool dark in new[] { true, false })
    {
      string id = dark ? CustomDarkId : CustomLightId;
      if (Themes.Any(t => t.Id.Equals(id, StringComparison.OrdinalIgnoreCase))) continue;
      var draft = CreateCustomDraft(dark);
      Themes.Add(draft);
      Directory.CreateDirectory(dir);
      string path = Path.Combine(dir, id + EmbeddedSuffix);
      if (!File.Exists(path))
      {
        try { File.WriteAllText(path, Write(draft)); }
        catch (Exception ex) { Diag.Write($"theme: custom theme init failed: {ex.Message}"); }
      }
    }
    Themes.Sort(CompareThemes);
    return Themes;
  }

  public static void Reload()
  {
    Load();
    Changed?.Invoke();
  }

  public static Theme? Find(string? id)
  {
    EnsureLoaded();
    if (string.IsNullOrWhiteSpace(id)) return null;
    foreach (var theme in Themes)
      if (string.Equals(theme.Id, id, StringComparison.OrdinalIgnoreCase)) return theme;
    return null;
  }

  // 用户目录里是否有该 id 的文件（内置主题被覆盖或纯用户主题都为 true）。
  public static bool IsUserTheme(string? id)
  {
    if (string.IsNullOrWhiteSpace(id)) return false;
    return File.Exists(Path.Combine(DirectoryPath(), id + EmbeddedSuffix));
  }

  public static Theme Save(Theme theme)
  {
    EnsureLoaded();
    if (string.IsNullOrWhiteSpace(theme.Id)) theme = theme with { Id = CustomIdFor(theme.IsDark) };
    if (IsCustomTheme(theme.Id)) theme = theme with { IsDark = theme.Id == CustomDarkId };
    theme = Normalize(theme);
    string dir = DirectoryPath();
    Directory.CreateDirectory(dir);
    string path = Path.Combine(dir, theme.Id + EmbeddedSuffix);
    string tmp = path + ".tmp";
    File.WriteAllText(tmp, Write(theme));
    File.Move(tmp, path, true);
    Themes.RemoveAll(t => t.Id.Equals(theme.Id, StringComparison.OrdinalIgnoreCase));
    Themes.Add(theme);
    Themes.Sort(CompareThemes);
    ThemePalette.ApplyLive();
    Changed?.Invoke();
    return theme;
  }

  // 删除用户目录里的覆盖文件；内置主题随之回落到嵌入版本。
  public static bool Delete(string id)
  {
    if (IsCustomTheme(id)) return false;
    EnsureLoaded();
    string path = Path.Combine(DirectoryPath(), id + EmbeddedSuffix);
    try
    {
      if (!File.Exists(path)) return false;
      File.Delete(path);
    }
    catch { return false; }
    Themes.RemoveAll(t => t.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
    ReloadEmbedded(id);

    // 当前正选着它时重新指一个仍存在的主题（内置覆盖被删则回落嵌入版本，纯用户主题则回落默认）。
    foreach (bool dark in new[] { true, false })
    {
      string key = dark ? ThemePalette.KeyDarkTheme : ThemePalette.KeyLightTheme;
      if (!Settings.SettingsStore.GetString(key).Equals(id, StringComparison.OrdinalIgnoreCase)) continue;
      var remaining = Find(id);
      ThemePalette.Select(remaining?.Id ?? (dark ? "default-dark" : "default-light"), dark);
    }
    ThemePalette.ApplyLive();
    Changed?.Invoke();
    return true;
  }

  // 删除覆盖后从嵌入资源恢复内置主题本体。
  static void ReloadEmbedded(string id)
  {
    try
    {
      var assembly = typeof(ThemeStore).Assembly;
      using var stream = assembly.GetManifestResourceStream(EmbeddedPrefix + id + EmbeddedSuffix);
      if (stream is null) return;
      using var reader = new StreamReader(stream);
      if (Parse(reader.ReadToEnd(), id) is { } theme) Themes.Add(theme);
      Themes.Sort(CompareThemes);
    }
    catch { }
  }

  public static Theme? Parse(string text, string slug) => Parse(text, slug, null);

  static Theme? Parse(string text, string slug, bool? forcedDark)
  {
    string? name = null, background = null, foreground = null,
      cursorColor = null, cursorText = null,
      selectionBackground = null, selectionForeground = null;
    var ansi = new string?[Theme.AnsiCount];
    foreach (var rawLine in text.Split('\n'))
    {
      var line = rawLine.Trim();
      if (line.Length == 0 || line.StartsWith('#'))
      {
        // Ghostty 官方主题库的头部约定：# name: Display Name
        if (name is null && line.StartsWith("# name:", StringComparison.OrdinalIgnoreCase))
          name = line["# name:".Length..].Trim();
        continue;
      }
      int eq = line.IndexOf('=');
      if (eq <= 0) continue;
      var key = line[..eq].Trim();
      var value = line[(eq + 1)..].Trim();
      if (key.Equals("palette", StringComparison.OrdinalIgnoreCase))
      {
        // palette = N=COLOR
        int sep = value.IndexOf('=');
        if (sep <= 0) continue;
        if (!int.TryParse(value[..sep].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int index) ||
          index < 0 || index >= Theme.AnsiCount) continue;
        ansi[index] = value[(sep + 1)..].Trim();
      }
      else if (key.Equals("background", StringComparison.OrdinalIgnoreCase)) background = value;
      else if (key.Equals("foreground", StringComparison.OrdinalIgnoreCase)) foreground = value;
      else if (key.Equals("cursor-color", StringComparison.OrdinalIgnoreCase) ||
        key.Equals("cursor", StringComparison.OrdinalIgnoreCase)) cursorColor = value;
      else if (key.Equals("cursor-text", StringComparison.OrdinalIgnoreCase)) cursorText = value;
      else if (key.Equals("selection-background", StringComparison.OrdinalIgnoreCase)) selectionBackground = value;
      else if (key.Equals("selection-foreground", StringComparison.OrdinalIgnoreCase)) selectionForeground = value;
    }

    // 背景与前景加 0–15 全齐才算有效；派生键缺省时按 Ghostty 语义回落。
    if (!Valid(background) || !Valid(foreground)) return null;
    for (int i = 0; i < Theme.AnsiCount; i++)
      if (!Valid(ansi[i])) return null;

    string bg = NormalizeHex(background)!;
    string fg = NormalizeHex(foreground)!;
    bool dark = forcedDark ?? IsDarkColor(bg);
    var theme = new Theme(
      slug,
      string.IsNullOrWhiteSpace(name) ? DefaultName(slug) : name!.Trim(),
      dark,
      ansi.Select(x => NormalizeHex(x)!).ToArray(),
      bg,
      fg,
      NormalizeHex(cursorColor) ?? fg,
      NormalizeHex(cursorText) ?? bg,
      // 选区背景缺省时向亮黑混 35%，深浅主题都可读。
      NormalizeHex(selectionBackground) ?? Theme.Blend(bg, NormalizeHex(ansi[8]) ?? fg, 0.35),
      NormalizeHex(selectionForeground) ?? fg);
    return Normalize(theme);
  }

  public static string Write(Theme theme)
  {
    var text = new StringBuilder();
    text.Append("# name: ").Append(theme.Name).Append('\n');
    for (int i = 0; i < Theme.AnsiCount; i++)
      text.Append("palette = ").Append(i).Append('=').Append(theme.Ansi[i]).Append('\n');
    text.Append("background = ").Append(theme.Background).Append('\n')
      .Append("foreground = ").Append(theme.Foreground).Append('\n')
      .Append("cursor-color = ").Append(theme.Cursor).Append('\n')
      .Append("cursor-text = ").Append(theme.CursorText).Append('\n')
      .Append("selection-background = ").Append(theme.SelectionBackground).Append('\n')
      .Append("selection-foreground = ").Append(theme.SelectionForeground).Append('\n');
    return text.ToString();
  }

  static Theme Normalize(Theme t) => t with
  {
    Name = t.Name.Trim(),
    Ansi = t.Ansi.Select(x => NormalizeHex(x)!).ToArray(),
    Background = NormalizeHex(t.Background)!,
    Foreground = NormalizeHex(t.Foreground)!,
    Cursor = NormalizeHex(t.Cursor)!,
    CursorText = NormalizeHex(t.CursorText)!,
    SelectionBackground = NormalizeHex(t.SelectionBackground)!,
    SelectionForeground = NormalizeHex(t.SelectionForeground)!,
  };

  // 宽松取色：接受 #RRGGBB / RRGGBB / #RGB，统一为大写 #RRGGBB；其余返回 null。
  public static string? NormalizeHex(string? value)
  {
    if (string.IsNullOrWhiteSpace(value)) return null;
    var text = value.Trim().TrimStart('#');
    if (text.Length == 3)
      text = string.Create(CultureInfo.InvariantCulture, $"{text[0]}{text[0]}{text[1]}{text[1]}{text[2]}{text[2]}");
    if (text.Length != 6) return null;
    foreach (char c in text)
      if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F'))) return null;
    return "#" + text.ToUpperInvariant();
  }

  static bool Valid(string? value) => NormalizeHex(value) is not null;

  // 名称 → 文件名；只保留 a-z0-9，其它字符折叠成连字符。
  static string Slug(string name)
  {
    var sb = new StringBuilder();
    bool dash = false;
    foreach (char c in name.Trim().ToLowerInvariant())
    {
      bool ok = (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9');
      if (ok) { if (dash && sb.Length > 0) sb.Append('-'); sb.Append(c); dash = false; }
      else dash = true;
    }
    return sb.Length == 0 ? "theme" : sb.ToString();
  }

  // 与 ThemePalette.ForegroundForHex 同一阈值：背景亮度低视为深色主题。
  static bool IsDarkColor(string hex)
  {
    CommonSettings.TryParseHexRgb(hex, out var rgb);
    double luminance = (0.2126 * rgb.R + 0.7152 * rgb.G + 0.0722 * rgb.B) / 255.0;
    return luminance <= 0.58;
  }

  static string DefaultName(string slug)
  {
    var sb = new StringBuilder(slug.Length);
    foreach (char c in slug.Replace('-', ' '))
      sb.Append(sb.Length == 0 || sb[^1] == ' ' ? char.ToUpperInvariant(c) : c);
    return sb.Length == 0 ? slug : sb.ToString();
  }

  static void EnsureLoaded()
  {
    if (!_loaded) Load();
  }
}
