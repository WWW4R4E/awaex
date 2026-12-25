using System;
using System.Collections.Generic;
using System.Linq;
using awaex.Settings;

namespace awaex.Settings.Catalogs;

public sealed record AppThemeOption(
  string Id,
  string Label,
  bool IsDark,
  string PreviewClass = "",
  IReadOnlyList<string>? Swatches = null);

// 主题切换接缝：目录注册、持久化与实时应用钩子。具体配色尚未内置，
// UI 只读 Available，后续只需注册 AppThemeOption 即可加入主题。
public static class RexThemeCatalog
{
  static readonly List<AppThemeOption> Options = [];

  public static IReadOnlyList<AppThemeOption> Available => Options;

  // 主题应用后触发，参数为新主题 id。
  public static event Action<string>? Changed;

  public static string Selected => SettingsStore.GetString("themes.selected");

  public static void Register(IEnumerable<AppThemeOption> options)
  {
    Options.Clear();
    if (options is not null) Options.AddRange(options);
  }

  public static bool Apply(string id)
  {
    var option = Options.FirstOrDefault(o => string.Equals(o.Id, id, StringComparison.Ordinal));
    if (option is null) return false;
    SettingsStore.SetString(option.IsDark ? ThemePalette.KeyDarkTheme : ThemePalette.KeyLightTheme, option.Id);
    SettingsStore.SetString("themes.selected", option.Id);
    ThemePalette.ApplyLive();
    Changed?.Invoke(option.Id);
    return true;
  }
}
