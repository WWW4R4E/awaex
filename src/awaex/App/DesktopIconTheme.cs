using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using AwAUI.Svg;
using AwAUI.UI;
using awaex.Settings;
using awaex.Windowing;

namespace awaex;

public sealed record ResolvedProgramIcon(SvgDocument? Vector, ImageSource? Image);

public sealed record IconThemeInfo(string Id, string Name, bool IsBuiltIn, string? Directory);

// 从内置 MacTahoe 图标集、应用自带图标目录、freedesktop .desktop 条目及已安装主题
// 解析应用图标（如 La Capitaine、McMojave Circle、Papirus、Adwaita、hicolor）。
public static class DesktopIconTheme
{
  public const string DefaultThemeId = "Default";
  public const string NoneThemeId = "None";
  public const string SettingKey = "interface.tabs.program_icon_theme";

  static readonly Dictionary<string, ResolvedProgramIcon?> Cache = new(StringComparer.Ordinal);
  static readonly Dictionary<string, Dictionary<string, string>> ThemeIndexes = new(StringComparer.OrdinalIgnoreCase);
  static readonly object Gate = new();

  static Dictionary<string, string>? _bundledIndex;
  static Dictionary<string, string>? _allThemeIndex;
  static Dictionary<string, string>? _appIconIndex;
  static Dictionary<string, string>? _desktopIcons;

  const string BundledIndexResource = "awaex.Assets.icons.MacTahoe.apps.index.tsv";
  const string BundledResourcePrefix = "awaex.Assets.icons.MacTahoe.apps.";

  static readonly Dictionary<string, string[]> Names = new(StringComparer.Ordinal)
  {
    ["claude"] = ["claude", "claude-acp", "claude-code", "claude-desktop", "anthropic-claude", "anthropic"],
    ["codex"] = ["codex", "codex-acp", "openai", "chatgpt", "openai-chatgpt", "codex-cli"],
    ["opencode"] = ["opencode", "opencode-v2", "opencode-desktop"],
    ["gemini"] = ["gemini", "gemini-acp", "google-gemini", "gemini-cli"],
    ["cursor"] = ["cursor", "cursor-acp", "cursor-ai", "cursor-editor"],
    ["git"] = ["git", "git-gui", "org.gnome.gitg", "lazygit"],
    ["docker"] = ["docker", "docker-desktop", "docker-ce", "podman"],
    ["editor"] = ["nvim", "neovim", "org.neovim.nvim", "io.neovim.nvim", "code", "code-oss",
      "com.visualstudio.code.oss", "vscode", "vscodium", "zed", "dev.zed.Zed", "text-editor",
      "org.gnome.TextEditor"],
    ["shell"] = ["utilities-terminal", "terminal", "org.gnome.Terminal", "com.mitchellh.ghostty",
      "kitty", "alacritty", "com.alacritty.Alacritty"],
  };

  // 设置项中的主题 id；空值或 Auto/MacTahoe 均回落到默认自动扫描主题。
  public static string SelectedThemeId
  {
    get
    {
      string selected = SettingsStore.GetString(SettingKey);
      if (string.IsNullOrWhiteSpace(selected)) return DefaultThemeId;
      selected = selected.Trim();
      if (string.Equals(selected, "Auto", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(selected, "MacTahoe", StringComparison.OrdinalIgnoreCase))
        return DefaultThemeId;
      return selected;
    }
  }

  // 切换主题或重新扫描图标库后需调用，清空全部查找缓存。
  public static void InvalidateCache()
  {
    lock (Gate)
    {
      Cache.Clear();
      ThemeIndexes.Clear();
      _bundledIndex = null;
      _allThemeIndex = null;
      _appIconIndex = null;
      _desktopIcons = null;
    }
  }

  public static IReadOnlyList<IconThemeInfo> ScanThemes()
  {
    var result = new List<IconThemeInfo>
    {
      new(DefaultThemeId, DefaultThemeId, true, null),
      new(NoneThemeId, NoneThemeId, true, null),
    };
    var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { DefaultThemeId, NoneThemeId };

    foreach (var root in IconRoots())
    {
      if (!Directory.Exists(root)) continue;
      IEnumerable<string> dirs;
      try { dirs = Directory.EnumerateDirectories(root); }
      catch { continue; }
      foreach (var dir in dirs)
      {
        string id = Path.GetFileName(dir);
        if (string.IsNullOrWhiteSpace(id)) continue;
        string index = Path.Combine(dir, "index.theme");
        if (!IsIconTheme(index) || !seen.Add(id)) continue;
        string name = ReadIniValue(index, "Icon Theme", "Name") ?? id;
        result.Add(new IconThemeInfo(id, name, false, dir));
      }
    }

    return result
      .OrderBy(t => t.Id == DefaultThemeId ? 0 : t.Id == NoneThemeId ? 1 : 2)
      .ThenBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
      .ToArray();
  }

  public static ResolvedProgramIcon? Resolve(string kind, params string?[] appNames) =>
    ResolveCore(kind, null, appNames);

  // ancestors 是 Rex 报告的父进程链（最近优先）；前台无专属图标时沿链回退。
  public static ResolvedProgramIcon? ResolveForWindow(string kind, IReadOnlyList<string>? ancestors, params string?[] appNames) =>
    ResolveCore(kind, ancestors, appNames);

  static readonly string[] GenericTerminalNames = ["utilities-terminal", "terminal"];

  static ResolvedProgramIcon? ResolveCore(string kind, IReadOnlyList<string>? ancestors, string?[] appNames)
  {
    string selected = SelectedThemeId;
    string joinedNames = string.Join("\u001e", appNames);
    string joinedAncestors = ancestors is null ? string.Empty : string.Join("\u001e", ancestors);
    string cacheKey = selected + "\u001f" + kind + "\u001f" + joinedAncestors + "\u001f" + joinedNames;
    lock (Gate)
    {
      if (Cache.TryGetValue(cacheKey, out var cached)) return cached;
    }

    ResolvedProgramIcon? resolved = null;
    if (string.Equals(selected, NoneThemeId, StringComparison.OrdinalIgnoreCase))
    {
      lock (Gate) Cache[cacheKey] = null;
      return null;
    }

    var (foreground, identity) = ResolveFromSources(selected, BuildCandidates(kind, appNames));
    resolved = foreground;

    // 只在前台没图标、或解析到的正是主题通用终端图标时，才沿父进程链找更贴切的图标。
    if (ancestors is { Count: > 0 } && IsGenericTerminal(selected, identity))
    {
      foreach (var ancestor in ancestors)
      {
        var (parentIcon, parentIdentity) = ResolveFromSources(selected, BuildVariants(ancestor));
        if (parentIcon is not null && !IsGenericTerminal(selected, parentIdentity))
        {
          resolved = parentIcon;
          break;
        }
      }
    }

    resolved ??= ResolveTerminalIcon(selected);

    lock (Gate) Cache[cacheKey] = resolved;
    return resolved;
  }

  // 用「图标自身身份」判断是否通用终端图标
  static bool IsGenericTerminal(string selected, string? identity)
  {
    if (identity is null) return true;
    var (_, genericIdentity) = ResolveFromSources(selected, GenericTerminalNames.SelectMany(BuildVariants).ToArray());
    return genericIdentity is not null &&
      string.Equals(identity, genericIdentity, StringComparison.OrdinalIgnoreCase);
  }

  static ResolvedProgramIcon? ResolveTerminalIcon(string selected) =>
    ResolveFromSources(selected, GenericTerminalNames.SelectMany(BuildVariants).ToArray()).Icon;

  static (ResolvedProgramIcon? Icon, string? Identity) ResolveFromSources(string selected, IReadOnlyList<string> candidates)
  {
    if (string.Equals(selected, DefaultThemeId, StringComparison.OrdinalIgnoreCase))
    {
      var bundled = ResolveBundled(candidates);
      if (bundled.Icon is not null) return bundled;
    }
    else
    {
      string? themeDir = FindThemeDirectory(selected);
      if (themeDir is not null)
      {
        var fromTheme = ResolveFromThemeIndex(GetThemeIndex(themeDir), candidates);
        if (fromTheme.Icon is not null) return fromTheme;
      }
    }

    // Application-provided icons and .desktop entries are preferred over generic
    // theme aliases (for example, a theme's unrelated "gemini" icon).
    var fromApp = ResolveFromAppIcons(candidates);
    if (fromApp.Icon is not null) return fromApp;
    var fromDesktop = ResolveFromDesktopEntries(candidates);
    return fromDesktop.Icon is not null ? fromDesktop : ResolveFromThemeIndex(GetAllThemesIndex(), candidates);
  }

  static IReadOnlyList<string> BuildCandidates(string kind, string?[] appNames)
  {
    var list = new List<string>();
    var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    void Add(string? raw)
    {
      if (string.IsNullOrWhiteSpace(raw)) return;
      string value = raw!.Trim().ToLowerInvariant();
      if (value.Length > 0 && seen.Add(value)) list.Add(value);
    }
    void AddVariants(string? raw)
    {
      foreach (var variant in BuildVariants(raw)) Add(variant);
    }

    foreach (var name in appNames) AddVariants(name);
    if (Names.TryGetValue(kind, out var kindNames))
      foreach (var name in kindNames) AddVariants(name);
    if (kind != "other") Add(kind);
    return list;
  }

  // 同一名字的多形态展开：完整路径、文件名、去扩展名、标题前缀。
  static IReadOnlyList<string> BuildVariants(string? raw)
  {
    var list = new List<string>();
    if (string.IsNullOrWhiteSpace(raw)) return list;
    string value = raw!.Trim();
    int cut = value.LastIndexOfAny(['/', '\\']);
    if (cut >= 0) value = value[(cut + 1)..];
    foreach (var suffix in new[] { ".exe", ".desktop", ".appimage" })
    {
      if (value.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
      {
        value = value[..^suffix.Length];
        break;
      }
    }
    if (value.Length == 0) return list;
    list.Add(value);
    int dot = value.LastIndexOf('.');
    if (dot > 0 && dot < value.Length - 1) list.Add(value[(dot + 1)..]);
    foreach (var separator in new[] { " - ", " — ", " · " })
    {
      int sep = value.IndexOf(separator, StringComparison.Ordinal);
      if (sep > 0) list.Add(value[..sep]);
    }
    return list;
  }

  static Dictionary<string, string> GetBundledIndex()
  {
    lock (Gate)
    {
      if (_bundledIndex is not null) return _bundledIndex;
    }

    var index = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    try
    {
      using var stream = typeof(DesktopIconTheme).Assembly.GetManifestResourceStream(BundledIndexResource);
      if (stream is not null)
      {
        using var reader = new StreamReader(stream);
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
          if (line.Length == 0) continue;
          int tab = line.IndexOf('\t');
          if (tab <= 0 || tab >= line.Length - 1) continue;
          index[line[..tab]] = line[(tab + 1)..];
        }
      }
    }
    catch { }

    lock (Gate)
    {
      _bundledIndex ??= index;
      return _bundledIndex;
    }
  }

  static (ResolvedProgramIcon? Icon, string? Identity) ResolveBundled(IReadOnlyList<string> candidates)
  {
    var index = GetBundledIndex();
    foreach (var candidate in candidates)
    {
      if (!index.TryGetValue(candidate, out string? file)) continue;
      var icon = LoadBundled(file);
      if (icon is not null) return (icon, file);
    }
    return (null, null);
  }

  static ResolvedProgramIcon? LoadBundled(string fileName)
  {
    try
    {
      using var stream = typeof(DesktopIconTheme).Assembly.GetManifestResourceStream(BundledResourcePrefix + fileName);
      if (stream is null) return null;
      using var reader = new StreamReader(stream);
      var document = SvgDocument.Parse(reader.ReadToEnd(), null);
      return new ResolvedProgramIcon(document, null);
    }
    catch { return null; }
  }

  static (ResolvedProgramIcon? Icon, string? Identity) ResolveFromThemeIndex(Dictionary<string, string> index, IReadOnlyList<string> candidates)
  {
    foreach (var name in candidates)
    {
      if (!index.TryGetValue(name, out string? path)) continue;
      var icon = Load(path);
      if (icon is not null) return (icon, name);
    }
    return (null, null);
  }

  static (ResolvedProgramIcon? Icon, string? Identity) ResolveFromAppIcons(IReadOnlyList<string> candidates)
  {
    var index = GetAppIconIndex();
    foreach (var name in candidates)
    {
      if (!index.TryGetValue(name, out string? path)) continue;
      var icon = Load(path);
      if (icon is not null) return (icon, name);
    }
    return (null, null);
  }

  static (ResolvedProgramIcon? Icon, string? Identity) ResolveFromDesktopEntries(IReadOnlyList<string> candidates)
  {
    var entries = GetDesktopIcons();
    foreach (var name in candidates)
    {
      if (!entries.TryGetValue(name, out string? spec)) continue;
      if (Path.IsPathRooted(spec))
      {
        var icon = Load(spec);
        if (icon is not null) return (icon, spec);
      }
      var fromTheme = ResolveFromThemeIndex(GetAllThemesIndex(), name, spec);
      if (fromTheme.Icon is not null) return fromTheme;
    }
    return (null, null);
  }

  static (ResolvedProgramIcon? Icon, string? Identity) ResolveFromThemeIndex(Dictionary<string, string> index, string kind, string explicitName)
  {
    if (!index.TryGetValue(explicitName, out string? path)) return (null, null);
    var icon = Load(path);
    return icon is not null ? (icon, explicitName) : (null, null);
  }

  static Dictionary<string, string> GetAllThemesIndex()
  {
    lock (Gate)
    {
      if (_allThemeIndex is not null) return _allThemeIndex;
    }

    var index = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    foreach (var themeDir in OrderedThemeDirs())
    {
      var themeIndex = GetThemeIndex(themeDir);
      foreach (var pair in themeIndex) index.TryAdd(pair.Key, pair.Value);
    }
    lock (Gate)
    {
      _allThemeIndex ??= index;
      return _allThemeIndex;
    }
  }

  static Dictionary<string, string> GetThemeIndex(string themeDir)
  {
    lock (Gate)
    {
      if (ThemeIndexes.TryGetValue(themeDir, out var cached)) return cached;
    }

    var best = new Dictionary<string, (string Path, int Score)>(StringComparer.OrdinalIgnoreCase);
    try
    {
      foreach (var file in Directory.EnumerateFiles(themeDir, "*", SearchOption.AllDirectories))
      {
        string ext = Path.GetExtension(file);
        if (!ext.Equals(".png", StringComparison.OrdinalIgnoreCase) &&
          !ext.Equals(".svg", StringComparison.OrdinalIgnoreCase)) continue;
        string normalized = file.Replace('\\', '/');
        if (normalized.Contains("/cursors/", StringComparison.OrdinalIgnoreCase)) continue;
        string stem = Path.GetFileNameWithoutExtension(file);
        int score = Score(normalized, ext);
        if (!best.TryGetValue(stem, out var current) || score > current.Score)
          best[stem] = (file, score);
      }
    }
    catch { }

    var index = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    foreach (var pair in best) index[pair.Key] = pair.Value.Path;
    lock (Gate) ThemeIndexes[themeDir] = index;
    return index;
  }

  static Dictionary<string, string> GetAppIconIndex()
  {
    lock (Gate)
    {
      if (_appIconIndex is not null) return _appIconIndex;
    }

    var best = new Dictionary<string, (string Path, int Score)>(StringComparer.OrdinalIgnoreCase);
    foreach (var dir in AppIconDirs())
    {
      try
      {
        foreach (var file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
        {
          string ext = Path.GetExtension(file);
          if (!ext.Equals(".png", StringComparison.OrdinalIgnoreCase) &&
            !ext.Equals(".svg", StringComparison.OrdinalIgnoreCase) &&
            !ext.Equals(".ico", StringComparison.OrdinalIgnoreCase)) continue;
          string stem = Path.GetFileNameWithoutExtension(file);
          int score = ext.Equals(".svg", StringComparison.OrdinalIgnoreCase) ? 10000 : 0;
          var match = Regex.Match(file, @"(\d+)x\d+");
          if (match.Success && int.TryParse(match.Groups[1].Value, out int size)) score += size;
          if (!best.TryGetValue(stem, out var current) || score > current.Score)
            best[stem] = (file, score);
        }
      }
      catch { }
    }

    var index = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    foreach (var pair in best) index[pair.Key] = pair.Value.Path;
    lock (Gate)
    {
      _appIconIndex ??= index;
      return _appIconIndex;
    }
  }

  static Dictionary<string, string> GetDesktopIcons()
  {
    lock (Gate)
    {
      if (_desktopIcons is not null) return _desktopIcons;
    }

    var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    foreach (var root in DesktopEntryRoots())
    {
      if (!Directory.Exists(root)) continue;
      IEnumerable<string> files;
      try { files = Directory.EnumerateFiles(root, "*.desktop"); }
      catch { continue; }
      foreach (var file in files)
      {
        string? icon = ReadIniValue(file, "Desktop Entry", "Icon");
        if (string.IsNullOrWhiteSpace(icon)) continue;
        icon = icon!.Trim();
        string stem = Path.GetFileNameWithoutExtension(file);
        AddDesktopKey(map, stem, icon);

        string? exec = ReadIniValue(file, "Desktop Entry", "Exec");
        string? command = FirstCommand(exec);
        if (!string.IsNullOrEmpty(command)) AddDesktopKey(map, command!, icon);

        string? name = ReadIniValue(file, "Desktop Entry", "Name");
        if (!string.IsNullOrEmpty(name)) AddDesktopKey(map, name!, icon);

        if (!Path.IsPathRooted(icon))
          AddDesktopKey(map, icon, icon);
        else
          AddDesktopKey(map, Path.GetFileNameWithoutExtension(icon), icon);
      }
    }

    lock (Gate)
    {
      _desktopIcons ??= map;
      return _desktopIcons;
    }
  }

  static void AddDesktopKey(Dictionary<string, string> map, string? key, string icon)
  {
    if (string.IsNullOrWhiteSpace(key)) return;
    key = key!.Trim().ToLowerInvariant();
    if (key.Length == 0) return;
    map.TryAdd(key, icon);
  }

  static string? FirstCommand(string? exec)
  {
    if (string.IsNullOrWhiteSpace(exec)) return null;
    string s = exec!.Trim();
    if (s.StartsWith('"'))
    {
      int end = s.IndexOf('"', 1);
      if (end > 1) s = s[1..end];
    }
    else
    {
      int space = s.IndexOf(' ');
      if (space > 0) s = s[..space];
    }
    int slash = s.LastIndexOfAny(['/', '\\']);
    if (slash >= 0) s = s[(slash + 1)..];
    if (s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) s = s[..^4];
    return s.Length > 0 ? s : null;
  }

  static int Score(string path, string ext)
  {
    int score = ext.Equals(".svg", StringComparison.OrdinalIgnoreCase) ? 10000 : 0;
    if (path.Contains("/scalable/", StringComparison.OrdinalIgnoreCase)) score += 5000;
    if (path.Contains("/apps/", StringComparison.OrdinalIgnoreCase)) score += 1000;
    if (path.Contains("symbolic", StringComparison.OrdinalIgnoreCase)) score -= 3000;
    var match = Regex.Match(path, @"/(\d+)x\d+(?:@\d+)?/");
    if (match.Success && int.TryParse(match.Groups[1].Value, out int size)) score += size;
    return score;
  }

  static string? FindThemeDirectory(string id)
  {
    foreach (var root in IconRoots())
    {
      string dir = Path.Combine(root, id);
      if (Directory.Exists(dir) && IsIconTheme(Path.Combine(dir, "index.theme"))) return dir;
    }
    return null;
  }

  // 光标主题同样带 index.theme，但没有 Directories= 项，据此排除。
  static bool IsIconTheme(string indexPath)
  {
    if (!File.Exists(indexPath)) return false;
    try
    {
      foreach (var raw in File.ReadLines(indexPath))
      {
        string line = raw.Trim();
        if (line.StartsWith("Directories=", StringComparison.OrdinalIgnoreCase) && line.Length > "Directories=".Length)
          return true;
      }
    }
    catch { }
    return false;
  }

  static IEnumerable<string> OrderedThemeDirs()
  {
    var roots = IconRoots().Where(Directory.Exists).ToList();
    var seen = new HashSet<string>(StringComparer.Ordinal);

    foreach (var name in PreferredThemes())
    {
      foreach (var root in roots)
      {
        string dir = Path.Combine(root, name);
        if (Directory.Exists(dir) && IsIconTheme(Path.Combine(dir, "index.theme")) && seen.Add(dir))
          yield return dir;
      }
    }

    foreach (var root in roots)
    {
      IEnumerable<string> dirs;
      try { dirs = Directory.EnumerateDirectories(root).OrderBy(d => d, StringComparer.Ordinal); }
      catch { continue; }
      foreach (var dir in dirs)
        if (IsIconTheme(Path.Combine(dir, "index.theme")) && seen.Add(dir)) yield return dir;
    }
  }

  static IEnumerable<string> PreferredThemes()
  {
    var names = new List<string>();
    void Add(string? name)
    {
      if (string.IsNullOrWhiteSpace(name)) return;
      name = name!.Trim();
      if (name.Length == 0 || names.Contains(name, StringComparer.OrdinalIgnoreCase)) return;
      names.Add(name);
    }

    foreach (var configured in ConfiguredThemes()) Add(configured);
    foreach (var known in new[]
    {
      "La-Capitaine", "la-capitaine-icon-theme", "capitaine-icon-theme",
      "McMojave-circle", "McMojave-circle-dark", "McMojave-circle-light", "McMojave",
      "Papirus", "Papirus-Dark", "Papirus-Light", "Adwaita", "hicolor",
    }) Add(known);
    return names;
  }

  static IEnumerable<string> ConfiguredThemes()
  {
    string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    foreach (var file in new[]
    {
      Path.Combine(home, ".config", "gtk-4.0", "settings.ini"),
      Path.Combine(home, ".config", "gtk-3.0", "settings.ini"),
      Path.Combine(home, ".gtkrc-2.0"),
    })
    {
      string? theme = ReadIniValue(file, "Settings", "gtk-icon-theme-name") ?? ReadIniValue(file, null, "gtk-icon-theme-name");
      if (!string.IsNullOrWhiteSpace(theme)) yield return theme!;
    }

    string? kde = ReadIniValue(Path.Combine(home, ".config", "kdeglobals"), "Icons", "Theme");
    if (!string.IsNullOrWhiteSpace(kde)) yield return kde!;
  }

  static IEnumerable<string> IconRoots()
  {
    var roots = new List<string>();
    void Add(string? root)
    {
      if (string.IsNullOrWhiteSpace(root)) return;
      string full;
      try { full = Path.GetFullPath(root!); } catch { return; }
      if (!roots.Contains(full, StringComparer.Ordinal)) roots.Add(full);
    }

    string dataHome = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    string? xdgHome = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
    Add(Path.Combine(string.IsNullOrWhiteSpace(xdgHome) ? dataHome : xdgHome!, "icons"));
    Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".icons"));

    if (OperatingSystem.IsWindows())
    {
      // Freedesktop icon themes installed on Windows (GTK/MSYS2) live in these roots.
      Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "icons"));
      Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "icons"));
      string NormalizeDrive(string? value) =>
        (value?.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) ?? "C") + Path.DirectorySeparatorChar;
      foreach (var drive in new[] { NormalizeDrive(Environment.GetEnvironmentVariable("SystemDrive")), "C:\\" })
      {
        Add(Path.Combine(drive, "msys64", "usr", "share", "icons"));
        Add(Path.Combine(drive, "msys64", "mingw64", "share", "icons"));
        Add(Path.Combine(drive, "Program Files", "GTK3-Runtime Win64", "share", "icons"));
      }
    }

    string? xdgDirs = Environment.GetEnvironmentVariable("XDG_DATA_DIRS");
    if (string.IsNullOrWhiteSpace(xdgDirs)) xdgDirs = "/usr/local/share:/usr/share";
    // On Windows XDG paths contain drive letters ("C:\...") and are separated by ';',
    // so splitting on ':' would corrupt every entry.
    char[] separators = OperatingSystem.IsWindows() ? [Path.PathSeparator] : [':'];
    foreach (var part in xdgDirs.Split(separators, StringSplitOptions.RemoveEmptyEntries))
      Add(Path.Combine(part, "icons"));
    return roots;
  }

  static IEnumerable<string> DesktopEntryRoots()
  {
    var roots = new List<string>();
    void Add(string? root)
    {
      if (string.IsNullOrWhiteSpace(root)) return;
      string full;
      try { full = Path.GetFullPath(root!); } catch { return; }
      if (!roots.Contains(full, StringComparer.Ordinal)) roots.Add(full);
    }

    string dataHome = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    string? xdgHome = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
    Add(Path.Combine(string.IsNullOrWhiteSpace(xdgHome) ? dataHome : xdgHome!, "applications"));

    string? xdgDirs = Environment.GetEnvironmentVariable("XDG_DATA_DIRS");
    if (string.IsNullOrWhiteSpace(xdgDirs)) xdgDirs = "/usr/local/share:/usr/share";
    foreach (var part in xdgDirs.Split(':', StringSplitOptions.RemoveEmptyEntries))
      Add(Path.Combine(part, "applications"));
    return roots;
  }

  // 应用自带图标的扫描目录：主要是 Zed 的 external-agent registry（claude-acp、codex-acp 等），
  // 其余应用数据目录下浅层名为 "icons" 的文件夹也会被纳入。
  static IEnumerable<string> AppIconDirs()
  {
    var dirs = new List<string>();
    void Add(string? dir)
    {
      if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) return;
      string full;
      try { full = Path.GetFullPath(dir!); } catch { return; }
      if (!dirs.Contains(full, StringComparer.Ordinal)) dirs.Add(full);
    }

    string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    Add(Path.Combine(home, ".local", "share", "zed", "external_agents", "registry", "icons"));

    var skip = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
      "vcpkg", "Trash", "containers", "node_modules", "flatpak", "Steam", "pip", "npm", "cargo", "go",
    };
    foreach (var root in new[]
    {
      Path.Combine(home, ".local", "share"),
      Path.Combine(home, ".config"),
      "/opt",
    })
    {
      if (!Directory.Exists(root)) continue;
      ScanIconDirs(root, 4, skip, dirs, 0);
    }
    return dirs;
  }

  static void ScanIconDirs(string root, int maxDepth, HashSet<string> skip, List<string> found, int depth)
  {
    if (depth > maxDepth) return;
    IEnumerable<string> subdirs;
    try { subdirs = Directory.EnumerateDirectories(root); }
    catch { return; }
    foreach (var dir in subdirs)
    {
      string name = Path.GetFileName(dir);
      if (skip.Contains(name)) continue;
      if (string.Equals(name, "icons", StringComparison.OrdinalIgnoreCase))
      {
        found.Add(dir);
        continue;
      }
      if (depth < maxDepth) ScanIconDirs(dir, maxDepth, skip, found, depth + 1);
    }
  }

  static string? ReadIniValue(string path, string? section, string key)
  {
    try
    {
      if (!File.Exists(path)) return null;
      string? currentSection = null;
      foreach (var raw in File.ReadLines(path))
      {
        string line = raw.Trim();
        if (line.Length == 0 || line.StartsWith('#') || line.StartsWith(';')) continue;
        if (line.StartsWith('[') && line.EndsWith(']'))
        {
          currentSection = line[1..^1].Trim();
          continue;
        }
        if (section is not null && !string.Equals(currentSection, section, StringComparison.OrdinalIgnoreCase))
          continue;
        int eq = line.IndexOf('=');
        if (eq <= 0) continue;
        if (!line[..eq].Trim().Equals(key, StringComparison.OrdinalIgnoreCase)) continue;
        return line[(eq + 1)..].Trim().Trim('"');
      }
    }
    catch { }
    return null;
  }

  static ResolvedProgramIcon? Load(string path)
  {
    try
    {
      if (!File.Exists(path)) return null;
      if (Path.GetExtension(path).Equals(".svg", StringComparison.OrdinalIgnoreCase))
      {
        var document = SvgDocument.Parse(File.ReadAllText(path), null);
        return new ResolvedProgramIcon(document, null);
      }
      var source = ImageSource.FromBytes(File.ReadAllBytes(path), "awaex-theme-icon:" + path);
      return new ResolvedProgramIcon(null, source);
    }
    catch { return null; }
  }
}
