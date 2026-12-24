using System;
using System.Collections.Generic;
using System.Globalization;
using AwAUI;
using AwAUI.Shadcn;
using AwAUI.UI;

namespace awaex.Settings;

/// <summary>
/// One built-in theme card shared by Settings ▸ Themes and the first-run welcome page.
/// <see cref="IsDark"/> determines which mode's slot (<see cref="KeyDarkTheme"/> /
/// <see cref="KeyLightTheme"/>) a selection is persisted into.
/// </summary>
public sealed record ThemeCard(
	string Id,
	string Name,
	bool IsDark,
	string CardClass,
	string ChipClass,
	string AccentClass,
	IReadOnlyList<string> Dots,
	string PreviewClass,
	IReadOnlyList<string> Swatches);

/// <summary>
/// Turns the 12 built-in theme cards into real Shadcn base/accent tokens plus
/// root attributes and CSS variables that CSS can branch on.
///
/// Light and dark themes are configured independently (<see cref="KeyLightTheme"/> and
/// <see cref="KeyDarkTheme"/>); <c>themes.appearance</c> ("Auto" / "Light" / "Dark")
/// only decides which of the two is active. <see cref="Apply"/> is called from
/// <see cref="CommonSettings.Apply"/> for every mounted root (main window + settings window).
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
	public const string KeyAccentColor = "themes.accent_color";
	public const string AccentThemeValue = "Theme";
	const string LegacyKeySelected = "themes.selected";
	const string DefaultLight = "default-light";
	const string DefaultDark = "default-dark";

	const string LightChip = "rounded-md bg-slate-200 px-2 py-1 font-mono text-xs text-slate-700";
	const string WarmChip = "rounded-md bg-amber-100 px-2 py-1 font-mono text-xs text-amber-900";
	const string MintChip = "rounded-md bg-teal-100 px-2 py-1 font-mono text-xs text-teal-900";
	const string DarkChip = "rounded-md bg-slate-700 px-2 py-1 font-mono text-xs text-slate-100";
	const string WarmDarkChip = "rounded-md bg-amber-900 px-2 py-1 font-mono text-xs text-amber-100";

	static readonly string[] NeutralDots = DotClasses(
		"bg-red-500", "bg-amber-600", "bg-green-600", "bg-blue-500", "bg-purple-500", "bg-slate-400");
	static readonly string[] CreamDots = DotClasses(
		"bg-amber-800", "bg-red-600", "bg-lime-600", "bg-purple-600", "bg-cyan-700", "bg-orange-300");
	static readonly string[] MintDots = DotClasses(
		"bg-slate-700", "bg-red-500", "bg-amber-600", "bg-yellow-500", "bg-purple-500", "bg-teal-500");
	static readonly string[] DarkDots = DotClasses(
		"bg-red-400", "bg-yellow-400", "bg-slate-400", "bg-slate-500", "bg-slate-600", "bg-teal-300");
	static readonly string[] CoolDots = DotClasses(
		"bg-red-400", "bg-green-400", "bg-cyan-400", "bg-slate-400", "bg-purple-400", "bg-sky-300");
	static readonly string[] WarmDarkDots = DotClasses(
		"bg-orange-400", "bg-amber-400", "bg-yellow-400", "bg-orange-500", "bg-amber-500", "bg-stone-400");

	static readonly string[] NeutralSwatches = ["#ef4444", "#d97706", "#16a34a", "#3b82f6", "#a855f7", "#94a3b8"];
	static readonly string[] CreamSwatches = ["#92400e", "#dc2626", "#65a30d", "#9333ea", "#0e7490", "#fdba74"];
	static readonly string[] MintSwatches = ["#334155", "#ef4444", "#d97706", "#eab308", "#a855f7", "#14b8a6"];
	static readonly string[] DarkSwatches = ["#f87171", "#facc15", "#94a3b8", "#64748b", "#475569", "#5eead4"];
	static readonly string[] CoolSwatches = ["#f87171", "#4ade80", "#22d3ee", "#94a3b8", "#c084fc", "#7dd3fc"];
	static readonly string[] WarmDarkSwatches = ["#fb923c", "#fbbf24", "#facc15", "#f97316", "#f59e0b", "#a8a29e"];

	/// <summary>The six light and six dark theme cards, in the order shown in Settings and Welcome.</summary>
	public static IReadOnlyList<ThemeCard> Cards { get; } =
	[
		new(DefaultLight, "Default Light", false, "bg-white text-slate-900", LightChip,
			"awaex-set-swatch bg-slate-800", NeutralDots, "awaex-hello-preview-default-light", NeutralSwatches),
		new("alpine-milk", "Alpine Milk", false, "bg-slate-50 text-slate-900", LightChip,
			"awaex-set-swatch bg-blue-500", NeutralDots, "awaex-hello-preview-alpine-milk", NeutralSwatches),
		new("buttercream-diner", "Buttercream Diner", false, "bg-amber-50 text-amber-950", WarmChip,
			"awaex-set-swatch bg-red-500", CreamDots, "awaex-hello-preview-buttercream-diner", CreamSwatches),
		new("coastal-linen", "Coastal Linen", false, "bg-teal-50 text-slate-900", LightChip,
			"awaex-set-swatch bg-teal-500", MintDots, "awaex-hello-preview-coastal-linen", MintSwatches),
		new("glacier-mint", "Glacier Mint", false, "bg-emerald-50 text-slate-900", MintChip,
			"awaex-set-swatch bg-emerald-500", MintDots, "awaex-hello-preview-glacier-mint", MintSwatches),
		new("ivory", "Ivory", false, "bg-orange-50 text-slate-900", WarmChip,
			"awaex-set-swatch bg-orange-500", CreamDots, "awaex-hello-preview-ivory", CreamSwatches),
		new(DefaultDark, "Default Dark", true, "bg-slate-900 text-slate-100", DarkChip,
			"awaex-set-swatch bg-slate-100", DarkDots, "awaex-hello-preview-default-dark", DarkSwatches),
		new("midnight", "Midnight", true, "bg-slate-950 text-slate-100", DarkChip,
			"awaex-set-swatch bg-teal-400", CoolDots, "awaex-hello-preview-midnight", CoolSwatches),
		new("nord", "Nord", true, "bg-sky-950 text-slate-100", DarkChip,
			"awaex-set-swatch bg-sky-400", CoolDots, "awaex-hello-preview-nord", CoolSwatches),
		new("solarized", "Solarized", true, "bg-amber-950 text-amber-100", WarmDarkChip,
			"awaex-set-swatch bg-amber-400", WarmDarkDots, "awaex-hello-preview-solarized", WarmDarkSwatches),
		new("dracula", "Dracula", true, "bg-purple-950 text-purple-100", DarkChip,
			"awaex-set-swatch bg-red-400", CoolDots, "awaex-hello-preview-dracula", CoolSwatches),
		new("gruvbox", "Gruvbox", true, "bg-stone-900 text-orange-100", WarmDarkChip,
			"awaex-set-swatch bg-orange-400", WarmDarkDots, "awaex-hello-preview-gruvbox", WarmDarkSwatches),
	];

	/// <summary>One clickable swatch in the custom accent palette.</summary>
	public sealed record AccentChoice(string Value, string Label, string SwatchClass);

	/// <summary>Accent swatches offered when "Use System Accent Color" is off.</summary>
	public static IReadOnlyList<AccentChoice> AccentChoices { get; } =
	[
		new(AccentThemeValue, "Theme", "awaex-accent-swatch-theme"),
		new("Red", "Red", "bg-red-500"),
		new("Rose", "Rose", "bg-rose-500"),
		new("Orange", "Orange", "bg-orange-500"),
		new("Yellow", "Yellow", "bg-yellow-500"),
		new("Green", "Green", "bg-green-500"),
		new("Blue", "Blue", "bg-blue-500"),
		new("Violet", "Violet", "bg-violet-500"),
	];

	public static IReadOnlyList<ThemeCard> LightCards { get; } = Filter(Cards, false);
	public static IReadOnlyList<ThemeCard> DarkCards { get; } = Filter(Cards, true);

	static string[] DotClasses(params string[] colors)
	{
		var result = new string[colors.Length];
		for (int i = 0; i < colors.Length; i++) result[i] = "awaex-set-theme-dot " + colors[i];
		return result;
	}

	static IReadOnlyList<ThemeCard> Filter(IReadOnlyList<ThemeCard> cards, bool dark)
	{
		var result = new List<ThemeCard>();
		foreach (var card in cards)
			if (card.IsDark == dark) result.Add(card);
		return result;
	}

	/// <summary>True for the six dark theme cards, false for the six light cards (and unknown ids).</summary>
	public static bool IsDarkTheme(string? id)
	{
		if (string.IsNullOrWhiteSpace(id)) return false;
		return Normalize(id) switch
		{
			"default-dark" or "midnight" or "nord" or "solarized" or "dracula" or "gruvbox" => true,
			_ => false,
		};
	}

	/// <summary>Whether an id belongs to the built-in theme catalog.</summary>
	public static bool IsKnown(string? id)
	{
		if (string.IsNullOrWhiteSpace(id)) return false;
		foreach (var card in Cards)
			if (Normalize(card.Id) == Normalize(id)) return true;
		return false;
	}

	/// <summary>Base + accent token pair assigned to a built-in theme card.</summary>
	public static (ShadcnBaseColor Base, ShadcnAccentColor Accent) PaletteFor(string? id) => Normalize(id) switch
	{
		"default-light" => (ShadcnBaseColor.Neutral, ShadcnAccentColor.Default),
		"alpine-milk" => (ShadcnBaseColor.Slate, ShadcnAccentColor.Blue),
		"buttercream-diner" => (ShadcnBaseColor.Stone, ShadcnAccentColor.Orange),
		"coastal-linen" => (ShadcnBaseColor.Slate, ShadcnAccentColor.Green),
		"glacier-mint" => (ShadcnBaseColor.Slate, ShadcnAccentColor.Green),
		"ivory" => (ShadcnBaseColor.Stone, ShadcnAccentColor.Orange),
		"default-dark" => (ShadcnBaseColor.Slate, ShadcnAccentColor.Default),
		"midnight" => (ShadcnBaseColor.Zinc, ShadcnAccentColor.Blue),
		"nord" => (ShadcnBaseColor.Slate, ShadcnAccentColor.Blue),
		"solarized" => (ShadcnBaseColor.Stone, ShadcnAccentColor.Yellow),
		"dracula" => (ShadcnBaseColor.Zinc, ShadcnAccentColor.Violet),
		"gruvbox" => (ShadcnBaseColor.Stone, ShadcnAccentColor.Orange),
		_ => IsDarkTheme(id)
			? (ShadcnBaseColor.Slate, ShadcnAccentColor.Default)
			: (ShadcnBaseColor.Neutral, ShadcnAccentColor.Default),
	};

	/// <summary>
	/// Theme configured for one mode. Falls back to the legacy single <c>themes.selected</c>
	/// key (when it matches the mode) so existing installations keep their choice.
	/// </summary>
	public static string ForMode(bool dark)
	{
		string key = dark ? KeyDarkTheme : KeyLightTheme;
		string stored = SettingsStore.GetString(key, string.Empty);
		if (!string.IsNullOrWhiteSpace(stored))
			return IsDarkTheme(stored) == dark ? stored : (dark ? DefaultDark : DefaultLight);

		string legacy = SettingsStore.GetString(LegacyKeySelected, string.Empty);
		if (!string.IsNullOrWhiteSpace(legacy) && IsDarkTheme(legacy) == dark)
			return legacy;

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
		if (!IsKnown(id)) return false;
		string normalized = Normalize(id)!;
		bool dark = IsDarkTheme(normalized);
		SettingsStore.SetString(dark ? KeyDarkTheme : KeyLightTheme, NormalizeCase(normalized));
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

	/// <summary>Normalized custom accent value: "Theme" (follow theme card) or a Shadcn accent name.</summary>
	public static string AccentColorSetting
	{
		get
		{
			string stored = SettingsStore.GetString(KeyAccentColor, AccentThemeValue);
			return TryParseAccent(stored, out var accent) ? accent.ToString() : AccentThemeValue;
		}
	}

	public static bool TryParseAccent(string? value, out ShadcnAccentColor accent)
	{
		accent = ShadcnAccentColor.Default;
		if (string.IsNullOrWhiteSpace(value)) return false;
		if (string.Equals(value, AccentThemeValue, StringComparison.OrdinalIgnoreCase)) return false;
		return Enum.TryParse(value, true, out accent) && accent != ShadcnAccentColor.Default;
	}

	/// <summary>Pick a custom accent swatch; applies live to every mounted root.</summary>
	public static void SetAccentColor(string? value)
	{
		string normalized = TryParseAccent(value, out var accent) ? accent.ToString() : AccentThemeValue;
		SettingsStore.SetString(KeyAccentColor, normalized);
		ApplyLive();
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
			string selected = Effective();
			bool preferSystemAccent = SettingsStore.GetBool("themes.use_system_accent_color", true);
			bool adaptive = SettingsStore.GetBool("themes.adaptive_color_palette", true);
			bool tint = SettingsStore.GetBool("themes.tint_with_theme", true);
			double opacity = Math.Clamp(SettingsStore.GetDouble("themes.background_opacity", 0.70), 0, 1);

			var (baseColor, accentColor) = PaletteFor(selected);
			if (TryParseAccent(SettingsStore.GetString(KeyAccentColor, AccentThemeValue), out var customAccent))
				accentColor = customAccent;
			bool systemAccentUsed = false;
			if (preferSystemAccent)
			{
				try
				{
					if (SettingsStore.Platform?.Settings?.AccentColor is { } osColor)
					{
						accentColor = MapSystemAccent(osColor);
						systemAccentUsed = true;
					}
				}
				catch { }
			}

			// themes.appearance ("Auto" / "Light" / "Dark") selects the active mode; the
			// active theme id comes from the matching light / dark slot.
			bool dark = CommonSettings.ResolveDark();
			ShadcnTheme.SetDark(root, dark);
			ShadcnTheme.SetBaseColor(root, baseColor);
			ShadcnTheme.SetAccentColor(root, accentColor);

			el.SetAttributeOverride(AttrThemeId, selected);
			el.SetAttributeOverride(AttrTint, Bool(tint));
			el.SetAttributeOverride(AttrAdaptive, Bool(adaptive));
			el.SetAttributeOverride(AttrSystemAccent, Bool(systemAccentUsed));
			el.SetStyleOverride(VarBackgroundOpacity, F(opacity));
			el.SetStyleOverride(VarTintRgb, TintRgb(selected));
			// The "Theme" swatch previews the theme card's own accent, not the active
			// custom/system override, so selecting a color cannot mutate the palette.
			el.SetStyleOverride(VarThemeDefaultAccent, DefaultAccentCss(PaletteFor(selected).Accent));
		}
		catch { }
	}

	/// <summary>
	/// CSS color of the OS accent reported by the platform, or <c>null</c> when unavailable.
	/// Used by the "Use System Accent Color" preview so it reflects the real system value
	/// instead of the in-app custom accent saved for when that switch is off.
	/// </summary>
	public static string? SystemAccentCss()
	{
		try
		{
			if (SettingsStore.Platform?.Settings?.AccentColor is not { } osColor) return null;
			int r = (int)Math.Round(Clamp01(osColor.R) * 255);
			int g = (int)Math.Round(Clamp01(osColor.G) * 255);
			int b = (int)Math.Round(Clamp01(osColor.B) * 255);
			return $"rgb({r}, {g}, {b})";
		}
		catch { return null; }
	}

	/// <summary>Fixed swatch color for a theme card's built-in accent (never affected by overrides).</summary>
	public static string DefaultAccentCss(ShadcnAccentColor accent) => accent switch
	{
		ShadcnAccentColor.Red => "#ef4444",
		ShadcnAccentColor.Rose => "#f43f5e",
		ShadcnAccentColor.Orange => "#f97316",
		ShadcnAccentColor.Yellow => "#eab308",
		ShadcnAccentColor.Green => "#22c55e",
		ShadcnAccentColor.Blue => "#3b82f6",
		ShadcnAccentColor.Violet => "#a855f7",
		_ => "#e5e7eb",
	};

	/// <summary>Nearest Shadcn accent swatch for an OS accent color (grayscale maps to Default).</summary>
	public static ShadcnAccentColor MapSystemAccent(Color color)
	{
		float r = Clamp01(color.R);
		float g = Clamp01(color.G);
		float b = Clamp01(color.B);
		float max = MathF.Max(r, MathF.Max(g, b));
		float min = MathF.Min(r, MathF.Min(g, b));
		if (max - min < 0.10f) return ShadcnAccentColor.Default;

		float hue = Hue(r, g, b, max, min);
		Span<(float Hue, ShadcnAccentColor Accent)> swatches =
		[
			(0f, ShadcnAccentColor.Red),
			(345f, ShadcnAccentColor.Rose),
			(25f, ShadcnAccentColor.Orange),
			(50f, ShadcnAccentColor.Yellow),
			(145f, ShadcnAccentColor.Green),
			(215f, ShadcnAccentColor.Blue),
			(270f, ShadcnAccentColor.Violet),
		];

		float bestDistance = float.MaxValue;
		var best = ShadcnAccentColor.Default;
		foreach (var (swatchHue, accent) in swatches)
		{
			float delta = MathF.Abs(hue - swatchHue);
			if (delta > 180f) delta = 360f - delta;
			if (delta < bestDistance)
			{
				bestDistance = delta;
				best = accent;
			}
		}
		return best;
	}

	static float Clamp01(float value) => value < 0f ? 0f : value > 1f ? 1f : value;

	static float Hue(float r, float g, float b, float max, float min)
	{
		float chroma = max - min;
		if (chroma <= 0f) return 0f;
		float hue;
		if (max == r) hue = ((g - b) / chroma) % 6f;
		else if (max == g) hue = (b - r) / chroma + 2f;
		else hue = (r - g) / chroma + 4f;
		hue *= 60f;
		return hue < 0f ? hue + 360f : hue;
	}

	static string Normalize(string? id) => string.IsNullOrWhiteSpace(id)
		? string.Empty
		: id.Trim().ToLowerInvariant();

	static string NormalizeCase(string id)
	{
		foreach (var card in Cards)
			if (string.Equals(card.Id, id, StringComparison.OrdinalIgnoreCase)) return card.Id;
		return id;
	}

	static string Bool(bool value) => value ? "true" : "false";

	static string F(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);

	/// <summary>Base surface RGB for the selected card; CSS can pair it with the opacity variable.</summary>
	static string TintRgb(string? id) => Normalize(id) switch
	{
		"alpine-milk" => "248, 250, 252",
		"buttercream-diner" => "255, 251, 235",
		"coastal-linen" => "240, 253, 250",
		"glacier-mint" => "236, 253, 245",
		"ivory" => "255, 247, 237",
		"default-dark" => "11, 15, 23",
		"midnight" => "6, 8, 15",
		"nord" => "46, 52, 64",
		"solarized" => "0, 43, 54",
		"dracula" => "40, 42, 54",
		"gruvbox" => "40, 40, 40",
		_ => "255, 255, 255",
	};
}
