using System;
using AwAUI;
using AwAUI.Platform;
using AwAUI.UI;
using awaex.Settings;

namespace awaex.Pages;

/// <summary>
/// Maps the persisted window-appearance settings onto AwAUI's native window chrome:
/// extended client area, system backdrop (Mica / Acrylic / Glass), corner rounding and
/// per-window light/dark theme. Shared by the application bootstrap and the desktop windows.
/// </summary>
public static class WindowAppearance
{
	public const string DefaultBackdrop = "Acrylic";
	public const string PositionKey = "interface.window_position";
	public const string SizeKey = "interface.window_size";

	public static bool UseBackdropBlur =>
		SettingsStore.GetBool("interface.use_backdrop_blur", true);

	public static bool RestorePositionEnabled =>
		SettingsStore.GetBool("interface.restore_window_position", true);

	/// <summary>
	/// Settings value → AwAUI system backdrop enum ("None"/"Solid" → no backdrop).
	/// The distinction between "None" and "Solid" is handled by <see cref="IsSolidBackdrop"/>
	/// and the window's TransparentBackground / UI root fill.
	/// </summary>
	public static WindowBackdrop BackdropFromSetting(string? value) => value switch
	{
		"Mica" => WindowBackdrop.Mica,
		"MicaAlt" => WindowBackdrop.MicaAlt,
		"Acrylic" => WindowBackdrop.Acrylic,
		"Vibrancy" => WindowBackdrop.Vibrancy,
		"Glass" => WindowBackdrop.Glass,
		"Auto" => WindowBackdrop.Auto,
		_ => WindowBackdrop.None,
	};

	/// <summary>
	/// Whether "Solid" is selected: no system backdrop, but an opaque window and UI root
	/// background (as opposed to "None", which leaves the window transparent).
	/// </summary>
	public static bool IsSolidBackdrop =>
		string.Equals(SettingsStore.GetString("themes.window_backdrop", DefaultBackdrop), "Solid", StringComparison.Ordinal);

	/// <summary>Whether a native system backdrop (Mica / Acrylic / Glass) is active.</summary>
	public static bool HasSystemBackdrop =>
		BackdropFromSetting(SettingsStore.GetString("themes.window_backdrop", DefaultBackdrop)) != WindowBackdrop.None;

	/// <summary>
	/// Whether the UI root should stay transparent so the system backdrop (or a
	/// transparent window background) shows through instead of an opaque fill.
	/// "Solid" always paints an opaque UI root, regardless of use_transparent_background.
	/// </summary>
	public static bool TransparentRoot =>
		!IsSolidBackdrop && (SettingsStore.GetBool("themes.use_transparent_background", true) || HasSystemBackdrop);

	/// <summary>Configure a window before Show(); creation-time options matter on X11.</summary>
	public static void Configure(WindowOptions options)
	{
		options.AppId = "awaex";
		options.Icon = AppIcon.Bitmap;
		options.Decorations = WindowDecorations.ExtendClientArea;
		options.Backdrop = UseBackdropBlur
			? BackdropFromSetting(SettingsStore.GetString("themes.window_backdrop", DefaultBackdrop))
			: WindowBackdrop.None;
		options.TransparentBackground = !IsSolidBackdrop &&
			SettingsStore.GetBool("themes.use_transparent_background", true);
		options.CornerPreference = WindowCornerPreference.Round;
		if (RestorePositionEnabled && TryLoadBounds(out var position, out var size))
		{
			options.Position = position;
			options.Size = size;
		}
		// Microsoft recommends <= 330 epx so Win11 Snap Layouts narrow zones stay available.
		options.MinWidth = 330;
		options.MinHeight = 280;
		options.Theme = CommonSettings.ResolveDark() ? WindowTheme.Dark : WindowTheme.Light;
	}

	/// <summary>
	/// Apply live settings changes to an already shown window.
	/// Decorations and TransparentBackground are creation-time only (set in <see cref="Configure"/>);
	/// assigning them after Show() throws InvalidOperationException on Win32. Live "Solid" vs
	/// "None" switching is reflected by each page's TransparentRoot (opaque bg-background fill).
	/// </summary>
	public static void Apply(Window window)
	{
		window.Backdrop = !UseBackdropBlur || IsSolidBackdrop
			? WindowBackdrop.None
			: BackdropFromSetting(SettingsStore.GetString("themes.window_backdrop", DefaultBackdrop));
		window.CornerPreference = WindowCornerPreference.Round;
		window.Theme = CommonSettings.ResolveDark() ? WindowTheme.Dark : WindowTheme.Light;
	}

	/// <summary>Keep the native chrome's light/dark tint in sync with the UI theme.</summary>
	public static void ApplyTheme(Window window, bool dark) =>
		window.Theme = dark ? WindowTheme.Dark : WindowTheme.Light;

	/// <summary>Persist the main window's position/size when "Restore Window Position" is on.</summary>
	public static void PersistBounds(Window window)
	{
		if (!RestorePositionEnabled || window.WindowState == WindowState.Maximized) return;
		var p = window.Position;
		var s = window.ClientSize;
		if (s.Width <= 0 || s.Height <= 0) return;
		SettingsStore.SetString(PositionKey, FormattableString.Invariant($"{p.X},{p.Y}"));
		SettingsStore.SetString(SizeKey, FormattableString.Invariant($"{s.Width},{s.Height}"));
	}

	static bool TryLoadBounds(out Point position, out Size size)
	{
		position = default;
		size = default;
		var p = SettingsStore.GetString(PositionKey, string.Empty);
		var s = SettingsStore.GetString(SizeKey, string.Empty);
		if (p.Length == 0 || s.Length == 0) return false;
		var pv = p.Split(',');
		var sv = s.Split(',');
		if (pv.Length != 2 || sv.Length != 2) return false;
		if (!float.TryParse(pv[0], System.Globalization.NumberStyles.Float,
				System.Globalization.CultureInfo.InvariantCulture, out float x) ||
			!float.TryParse(pv[1], System.Globalization.NumberStyles.Float,
				System.Globalization.CultureInfo.InvariantCulture, out float y) ||
			!float.TryParse(sv[0], System.Globalization.NumberStyles.Float,
				System.Globalization.CultureInfo.InvariantCulture, out float w) ||
			!float.TryParse(sv[1], System.Globalization.NumberStyles.Float,
				System.Globalization.CultureInfo.InvariantCulture, out float h))
			return false;
		if (w < 330 || h < 280) return false;
		position = new Point(x, y);
		size = new Size(w, h);
		return true;
	}
}
