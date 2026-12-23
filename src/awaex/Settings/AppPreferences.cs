using System;
using AwAUI.Platform;

namespace awaex.Settings;

/// <summary>
/// Legacy-friendly typed view over terminal preferences stored in the unified
/// <see cref="SettingsStore"/> file. All reads and writes go through SettingsStore; there is no
/// second preferences file.
/// </summary>
public sealed class AppPreferences
{
	/// <summary>Platform-resolved local Rex endpoint (REX_SERVER / --endpoint wins).</summary>
	public static string DefaultEndpoint => RexLocalEndpoint.Resolve();
	public const double MinFontSizePx = 10;
	public const double MaxFontSizePx = 24;
	public const double MinLineHeight = 1.0;
	public const double MaxLineHeight = 1.6;

	public const string KeyFontFamily = "terminal.font_family";
	public const string KeyFontSize = "terminal.font_size_px";
	public const string KeyLineHeight = "terminal.line_height";
	public const string KeyDark = "themes.dark";
	public const string KeyEndpoint = "server.endpoint";

	/// <summary>Built-in system monospace stack (no font files are bundled).</summary>
	public static readonly string[] MonospaceFonts =
	[
		"JetBrains Mono",
		"Cascadia Code",
		"Fira Code",
		"SF Mono",
		"Menlo",
		"Consolas",
		"DejaVu Sans Mono",
		"monospace",
	];

	public string FontFamily { get; set; } = "monospace";
	public double FontSizePx { get; set; } = 14;
	public double LineHeight { get; set; } = 1.2;
	public bool Dark { get; set; } = true;
	public string Endpoint { get; set; } = FromEnvironmentOrDefault();

	/// <summary>Explicit REX_SERVER / --endpoint, or the platform's local Rex listener.</summary>
	public static string FromEnvironmentOrDefault() => RexLocalEndpoint.Resolve();

	/// <summary>Loads preferences from the unified settings store.</summary>
	public static AppPreferences Load(PlatformServices? platform = null)
	{
		var prefs = new AppPreferences
		{
			FontFamily = SettingsStore.GetString(KeyFontFamily, "monospace"),
			FontSizePx = SettingsStore.GetDouble(KeyFontSize, 14),
			LineHeight = SettingsStore.GetDouble(KeyLineHeight, 1.2),
			Dark = SettingsStore.GetBool(KeyDark, true),
			Endpoint = SettingsStore.GetString(KeyEndpoint, string.Empty),
		};
		if (string.IsNullOrWhiteSpace(prefs.Endpoint)) prefs.Endpoint = FromEnvironmentOrDefault();
		prefs.Clamp();
		return prefs;
	}

	/// <summary>Persists preferences into the unified settings store.</summary>
	public void Save(PlatformServices? platform = null)
	{
		Clamp();
		SettingsStore.SetString(KeyFontFamily, FontFamily);
		SettingsStore.SetDouble(KeyFontSize, FontSizePx);
		SettingsStore.SetDouble(KeyLineHeight, LineHeight);
		SettingsStore.SetBool(KeyDark, Dark);
		SettingsStore.SetString(KeyEndpoint, Endpoint);
	}

	public void Clamp()
	{
		if (string.IsNullOrWhiteSpace(FontFamily)) FontFamily = "monospace";
		else FontFamily = FontFamily.Trim();

		if (double.IsNaN(FontSizePx) || double.IsInfinity(FontSizePx)) FontSizePx = 14;
		FontSizePx = Math.Clamp(FontSizePx, MinFontSizePx, MaxFontSizePx);

		if (double.IsNaN(LineHeight) || double.IsInfinity(LineHeight)) LineHeight = 1.2;
		LineHeight = Math.Clamp(LineHeight, MinLineHeight, MaxLineHeight);

		if (string.IsNullOrWhiteSpace(Endpoint)) Endpoint = FromEnvironmentOrDefault();
		else Endpoint = Endpoint.Trim();
	}
}
