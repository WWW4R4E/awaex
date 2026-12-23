using System;
using System.Collections.Generic;
using System.Linq;

namespace awaex.Settings;

/// <summary>One theme option exposed to the UI (palette details are supplied by the theme pack).</summary>
public sealed record AppThemeOption(
	string Id,
	string Label,
	bool IsDark,
	string PreviewClass = "",
	IReadOnlyList<string>? Swatches = null);

/// <summary>
/// Theme switching seam: catalog registration, persistence and live application hook.
/// Concrete theme palettes are not shipped yet — the UI reads <see cref="Available"/>, so
/// adding real themes later requires only registering <see cref="AppThemeOption"/> entries.
/// </summary>
public static class RexThemeCatalog
{
	static readonly List<AppThemeOption> Options = [];

	public static IReadOnlyList<AppThemeOption> Available => Options;

	/// <summary>Raised after a theme is applied (id of the newly selected theme).</summary>
	public static event Action<string>? Changed;

	public static string Selected => SettingsStore.GetString("themes.selected", "default-dark");

	/// <summary>Register or replace the available theme catalog.</summary>
	public static void Register(IEnumerable<AppThemeOption> options)
	{
		Options.Clear();
		if (options is not null) Options.AddRange(options);
	}

	/// <summary>Applies a registered theme: persists the choice, updates dark mode and notifies listeners.</summary>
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
