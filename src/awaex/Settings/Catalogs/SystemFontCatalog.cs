using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AwAUI.Graphics.Text;
using AwAUI.Text;
using AwAUI.UI;
using awaex.Settings;

namespace awaex.Settings.Catalogs;

// 统一字体策略：本机字体枚举、通用族/回退栈与配置值解析都集中在这里。
// AwAUI 0.3.14 的 TextEngine.Fonts.FamilyNames 只含显式注册字体（桌面端为空），故同时直接扫描字体文件。
public static class SystemFontCatalog
{
  // 默认字体族与 UI 系统字体栈。
  public const string DefaultFamily = "monospace";
  public const string SystemUiChoice = "System UI";
  public const string SystemUiStack = "system-ui, sans-serif";
  // 自定义等宽字体不含汉字时系统常回退到宋体类衬线体，这里显式指定黑体类回退。
  public const string CjkSansStack =
    "\"Microsoft YaHei\", \"PingFang SC\", \"Noto Sans CJK SC\", \"Source Han Sans SC\", \"WenQuanYi Micro Hei\"";
  public const string HexInputFontStack = "ui-monospace, monospace";
  public const string DefaultFallbackFonts = "[]";
  public const string EmptyFontFeatures = "[]";

  // 各平台系统自带等宽字体（与 AwAUI 将 monospace 解析到的字体一致）。
  public static string PlatformMonospaceFamily =>
    OperatingSystem.IsWindows() ? "Consolas" :
    OperatingSystem.IsMacOS() || OperatingSystem.IsIOS() ? "Menlo" :
    OperatingSystem.IsAndroid() ? "Droid Sans Mono" :
    "DejaVu Sans Mono";

  // 系统字体枚举失败时用于下拉框的跨平台回退栈（不是配置值）。
  static readonly string[] CuratedMonospaceFallbacks =
  [
    PlatformMonospaceFamily,
    DefaultFamily,
  ];

  // 解析终端字体族：空白一律回落到默认通用族。
  public static string ResolveTerminalFamily(string? family)
    => string.IsNullOrWhiteSpace(family) ? DefaultFamily : family.Trim();

  // 解析 UI 字体 CSS 栈：系统 UI 选项使用通用栈，其余字体附加系统 UI 作为最终回退。
  public static string ResolveUiFontStack(string? family)
  {
    var trimmed = family?.Trim();
    if (string.IsNullOrEmpty(trimmed) || trimmed.Equals(SystemUiChoice, StringComparison.Ordinal))
      return SystemUiStack;
    return "\"" + trimmed.Replace("\"", "") + "\", " + CjkSansStack + ", " + SystemUiStack;
  }

  static readonly object Sync = new();
  static readonly IReadOnlyList<string> FallbackFamilies = CuratedMonospaceFallbacks;
  static readonly string[] SystemFontDirectories = BuildSystemFontDirectories();

  static IReadOnlyList<string> _families = Array.Empty<string>();
  static IReadOnlyList<string> _monospace = Array.Empty<string>();
  static object? _lastManager;
  static int _lastManagerFamilyCount = -1;
  static bool _loaded;

  // 已安装字体族：去重排序，通用默认族置顶。
  public static IReadOnlyList<string> Families => _loaded ? _families : FallbackFamilies;

  // 匹配字面的 IsFixedPitch 为 true 的字体族。
  public static IReadOnlyList<string> MonospaceFamilies =>
    _loaded && _monospace.Count > 0 ? _monospace : FallbackFamilies;

  // 仅当真实系统字体枚举成功后置为 true。
  public static bool IsLoaded => _loaded;

  // 从主窗口或设置窗口的 UIRoot 刷新；未加载成功或字体管理器注册集变化时重试，
  // 不把内置的回退字体栈当作加载成功缓存。
  public static void Refresh(UIRoot? root)
  {
    lock (Sync)
    {
      FontManager? manager = null;
      try { manager = root?.TextEngine?.Fonts; } catch { /* best effort */ }

      var registered = TryGetRegisteredFamilies(manager);
      var managerCount = registered.Count;
      if (_loaded && ReferenceEquals(manager, _lastManager) && managerCount == _lastManagerFamilyCount)
        return;

      var all = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
      var mono = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

      // 1. Fonts registered with the running TextEngine (headless / custom hosts).
      foreach (var name in registered)
      {
        var family = name.Trim();
        if (family.Length == 0 || IsGenericName(family)) continue;
        all.Add(family);
        if (IsRegisteredFixedPitch(manager, family)) mono.Add(family);
      }

      // 2. Installed system font files via AwAUI's own directory/registry font provider.
      try
      {
        var provider = new DirectorySystemFontProvider(SystemFontDirectories);
        var files = provider.FontFiles;
        if (files is not null && files.Count > 0)
        {
          var probe = new FontCollection();
          foreach (var file in files)
          {
            FontRegistration? registration;
            try { registration = probe.RegisterFile(file, null); }
            catch { continue; } // Single unreadable font file must not break enumeration.
            if (registration?.Faces is null) continue;

            foreach (var face in registration.Faces)
            {
              string? family;
              bool fixedPitch;
              try
              {
                family = face.Descriptor.FamilyName;
                fixedPitch = face.Metrics.IsFixedPitch;
              }
              catch { continue; }

              if (string.IsNullOrWhiteSpace(family) || IsGenericName(family)) continue;
              family = family.Trim();
              all.Add(family);
              if (fixedPitch) mono.Add(family);
            }
          }
        }
      }
      catch
      {
        // Font enumeration is best-effort; the curated fallback stack stays available.
      }

      if (all.Count == 0) return; // Genuine failure: leave _loaded false so the next Refresh retries.

      // If no face reported IsFixedPitch, prefer curated monospace families that are installed.
      if (mono.Count == 0)
        foreach (var name in CuratedMonospaceFallbacks)
          if (all.Contains(name)) mono.Add(name);

      _families = OrderWithDefaultFirst(all);
      _monospace = OrderWithDefaultFirst(mono);
      _lastManager = manager;
      _lastManagerFamilyCount = managerCount;
      _loaded = true;
    }
  }

  // 关闭「显示全部字体」时仅返回实测等宽族，开启时返回全部字体族。
  public static IReadOnlyList<string> FamiliesFor(bool showAll)
    => showAll ? Families : MonospaceFamilies;

  // 字体族是否存在于本机（忽略大小写）。
  public static bool Contains(string family)
  {
    if (string.IsNullOrWhiteSpace(family)) return false;
    if (string.Equals(family.Trim(), DefaultFamily, StringComparison.OrdinalIgnoreCase)) return true;
    foreach (var f in Families)
      if (string.Equals(f, family, StringComparison.OrdinalIgnoreCase)) return true;
    return false;
  }

  static string[] OrderWithDefaultFirst(IEnumerable<string> families)
  {
    var rest = families
      .Where(f => !string.Equals(f, DefaultFamily, StringComparison.OrdinalIgnoreCase))
      .OrderBy(f => f, StringComparer.OrdinalIgnoreCase);
    return [DefaultFamily, .. rest];
  }

  static bool IsGenericName(string name)
    => string.Equals(name, DefaultFamily, StringComparison.OrdinalIgnoreCase)
       || string.Equals(name, "sans-serif", StringComparison.OrdinalIgnoreCase)
       || string.Equals(name, "serif", StringComparison.OrdinalIgnoreCase);

  static IReadOnlyList<string> TryGetRegisteredFamilies(FontManager? manager)
  {
    try { return manager?.FamilyNames ?? Array.Empty<string>(); }
    catch { return Array.Empty<string>(); }
  }

  static bool IsRegisteredFixedPitch(FontManager? manager, string family)
  {
    if (manager is null) return false;
    try
    {
      var query = new FontQuery(new[] { family },
        FontWeight.Normal, FontStyle.Normal, FontStretch.Normal);
      var face = manager.Match(in query);
      return face is not null && face.Metrics.IsFixedPitch;
    }
    catch
    {
      return false;
    }
  }

  static string[] BuildSystemFontDirectories()
  {
    var dirs = new List<string>();
    var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    void Add(params string[] paths)
    {
      foreach (var path in paths)
        if (!string.IsNullOrWhiteSpace(path)) dirs.Add(path);
    }

    if (OperatingSystem.IsWindows())
    {
      Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Fonts"));
      Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Microsoft", "Windows", "Fonts"));
    }
    else if (OperatingSystem.IsMacOS())
    {
      Add("/System/Library/Fonts", "/System/Library/Fonts/Supplemental", "/Library/Fonts",
        Path.Combine(home, "Library", "Fonts"));
    }
    else if (OperatingSystem.IsAndroid())
    {
      Add("/system/fonts", "/system/product/fonts", "/vendor/fonts", "/data/fonts/files");
    }
    else if (OperatingSystem.IsIOS())
    {
      Add("/System/Library/Fonts", "/System/Library/Fonts/Core");
    }
    else
    {
      Add("/usr/share/fonts", "/usr/local/share/fonts",
        Path.Combine(home, ".local", "share", "fonts"), Path.Combine(home, ".fonts"));
    }

    return dirs.ToArray();
  }
}
