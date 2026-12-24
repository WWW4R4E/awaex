using System;
using System.Collections.Generic;
using System.Globalization;
using AwAUI;
using AwAUI.Shadcn;
using AwAUI.UI;

namespace awaex.Settings;

/// <summary>
/// One theme card shown in Settings ▸ Themes, the first-run welcome page and the theme menu.
/// Every preview color and every applied CSS variable comes from the same base16 scheme
/// in <see cref="Base16Schemes"/>, so the card chip and the real UI accent cannot diverge.
/// </summary>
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

/// <summary>
/// Applies curated open-source base16 themes (<see cref="Base16Schemes"/>) to every mounted root.
/// Light and dark themes are configured independently (<see cref="KeyLightTheme"/> and
/// <see cref="KeyDarkTheme"/>); <c>themes.appearance</c> ("Auto" / "Light" / "Dark")
/// only decides which of the two is active.
/// </summary>
public static class ThemePalette
{
	public const string AttrThemeId = "data-awaex-theme-id";
	public const string AttrTint = "data-awaex-theme-tint";
	public const string AttrAdaptive = "data-awaex-theme-adaptive";
	public const string AttrSystemAccent = "data-awaex-theme-system-accent";
	public const string VarBackgroundOpacity = "--awaex-theme-background-opacity";
	public const string VarTintRgb = "--awaex-theme-tint-rgb";
	/// <summary>Theme card's own accent, independent of any custom/system accent override.</summary>
	public const string VarThemeDefaultAccent = "--awaex-theme-default-accent";

	public const string KeyAppearance = "themes.appearance";
	public const string KeyLightTheme = "themes.light_theme";
	public const string KeyDarkTheme = "themes.dark_theme";
	public const string KeyAccentDark = "themes.accent_color_dark";
	public const string KeyAccentLight = "themes.accent_color_light";
	public const string AccentAutoValue = "Auto";
	const string LegacyKeySelected = "themes.selected";
	const string DefaultLight = "default-light";
	const string DefaultDark = "default-dark";

	/// <summary>Old built-in theme ids mapped to their open-source base16 equivalents.</summary>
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

	/// <summary>Resolve a canonical (or legacy) theme id to its card.</summary>
	public static ThemeCard? Card(string? id)
	{
		string key = Normalize(id);
		if (key.Length == 0) return null;
		if (LegacyAliases.TryGetValue(key, out var canonical)) key = canonical;
		return ById.TryGetValue(key, out var card) ? card : null;
	}

	/// <summary>True for dark theme cards, false for light cards (and unknown ids).</summary>
	public static bool IsDarkTheme(string? id) => Card(id)?.IsDark ?? false;

	/// <summary>Whether an id belongs to the built-in theme catalog or its legacy aliases.</summary>
	public static bool IsKnown(string? id) => Card(id) is not null;

	/// <summary>Exact <c>--primary</c> hex of a built-in theme card (what "Auto" follows).</summary>
	public static string ThemeAccentCss(string? id) => Card(id)?.Primary ?? "#3b82f6";

	/// <summary>
	/// Theme configured for one mode. Falls back to the legacy single <c>themes.selected</c>
	/// key (when it matches the mode) so existing installations keep their choice.
	/// </summary>
	public static string ForMode(bool dark)
	{
		string key = dark ? KeyDarkTheme : KeyLightTheme;
		string stored = SettingsStore.GetString(key, string.Empty);
		if (Card(stored) is { } selected)
			return selected.IsDark == dark ? selected.Id : (dark ? DefaultDark : DefaultLight);

		string legacy = SettingsStore.GetString(LegacyKeySelected, string.Empty);
		if (Card(legacy) is { } migrated && migrated.IsDark == dark)
			return migrated.Id;

		return dark ? DefaultDark : DefaultLight;
	}

	/// <summary>The theme currently in effect for the resolved appearance (Auto / Light / Dark).</summary>
	public static string Effective() => ForMode(CommonSettings.ResolveDark());

	/// <summary>
	/// Select a theme for its own mode without touching <c>themes.appearance</c>;
	/// Auto / Light / Dark then decides which configured theme is active.
	/// </summary>
	public static bool Select(string? id)
	{
		if (Card(id) is not { } card) return false;
		SettingsStore.SetString(card.IsDark ? KeyDarkTheme : KeyLightTheme, card.Id);
		ApplyLive();
		return true;
	}

	/// <summary>Change only the Auto / Light / Dark mode, keeping both configured themes.</summary>
	public static void SetAppearance(string? appearance)
	{
		string value = appearance is "Light" or "Dark" ? appearance : "Auto";
		SettingsStore.SetString(KeyAppearance, value);
		ApplyLive();
	}

	/// <summary>Custom hex accent for one mode, or "Auto" to follow the theme card.</summary>
	public static string CustomAccent(bool dark)
	{
		string stored = SettingsStore.GetString(dark ? KeyAccentDark : KeyAccentLight, string.Empty);
		return IsHexColor(stored) ? stored!.Trim().ToUpperInvariant() : AccentAutoValue;
	}

	/// <summary>Persist a custom hex accent for one mode ("Auto" or invalid values clear it).</summary>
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

	/// <summary>Preview swatch color for one mode: custom hex, or the theme card's accent.</summary>
	public static string AccentSwatchCss(bool dark) =>
		CustomAccent(dark) is { } hex && IsHexColor(hex)
			? hex
			: ThemeAccentCss(ForMode(dark));

	/// <summary>Contrast-friendly foreground for a custom accent hex.</summary>
	public static string ForegroundForHex(string hex)
	{
		if (!IsHexColor(hex)) return "#ffffff";
		int r = Convert.ToInt32(hex.Substring(1, 2), 16);
		int g = Convert.ToInt32(hex.Substring(3, 2), 16);
		int b = Convert.ToInt32(hex.Substring(5, 2), 16);
		double luminance = (0.2126 * r + 0.7152 * g + 0.0722 * b) / 255.0;
		return luminance > 0.58 ? "#0b0f17" : "#ffffff";
	}

	/// <summary>Push theme / appearance changes to all mounted roots and native window chrome.</summary>
	public static void ApplyLive()
	{
		bool dark = CommonSettings.ResolveDark();
		SettingsBridge.ApplyDark?.Invoke(dark);
		SettingsBridge.ApplyCommon?.Invoke();
		if (SettingsBridge.ApplyCommon is null) CommonSettings.ApplyAll();
	}

	/// <summary>Apply the active theme to one UI root. Safe with a null root or missing platform services.</summary>
	public static void Apply(UIRoot? root)
	{
		if (root is null) return;
		try
		{
			var el = root.RootElement;
			var card = Card(Effective()) ?? Cards[0];
			bool dark = CommonSettings.ResolveDark();
			bool preferSystemAccent = SettingsStore.GetBool("themes.use_system_accent_color", true);
			bool adaptive = SettingsStore.GetBool("themes.adaptive_color_palette", true);
			bool tint = SettingsStore.GetBool("themes.tint_with_theme", true);
			double opacity = Math.Clamp(SettingsStore.GetDouble("themes.background_opacity", 0.70), 0, 1);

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

	/// <summary>
	/// Exact CSS color of the OS accent reported by the platform, or <c>null</c> when unavailable.
	/// Used identically by the "Use System Accent Color" preview and the applied --primary token.
	/// </summary>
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
