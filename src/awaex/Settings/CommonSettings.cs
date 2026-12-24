using System;
using System.Collections.Generic;
using System.Globalization;
using AwAUI.Platform;
using AwAUI.Shadcn;
using AwAUI.UI;

namespace awaex.Settings;

/// <summary>
/// Applies the platform-independent settings to a UI root.
///
/// All values are pure-UI / terminal semantics that behave identically on Desktop,
/// Browser and Mobile: theme, animation, UI scale, pane chrome, tab layout and
/// terminal appearance. Platform-specific settings (window chrome, backdrop, tray,
/// login item, GPU driver) are intentionally excluded and handled by host adapters.
/// </summary>
public static class CommonSettings
{
	const string RootAttr = "data-awaex-settings";

	static readonly HashSet<UIRoot> LiveRoots = new();

	/// <summary>Register a root so live settings changes reach every mounted window (main + settings).</summary>
	public static void Register(UIRoot? root)
	{
		if (root is null) return;
		lock (LiveRoots) LiveRoots.Add(root);
		Apply(root);
	}

	/// <summary>Unregister a root on unmount (prevents stale window references).</summary>
	public static void Unregister(UIRoot? root)
	{
		if (root is null) return;
		lock (LiveRoots) LiveRoots.Remove(root);
	}

	/// <summary>Re-apply shared settings to all currently mounted roots.</summary>
	public static void ApplyAll()
	{
		UIRoot[] snapshot;
		lock (LiveRoots) snapshot = [.. LiveRoots];
		foreach (var root in snapshot) Apply(root);
	}

	// ── CSS custom properties (inherited from the root element) ──
	public const string VarUiScale = "--awaex-ui-scale";
	public const string VarUiFontFamily = "--awaex-ui-font-family";
	public const string VarUiFontWeight = "--awaex-ui-font-weight";
	public const string VarSidebarTextSize = "--awaex-sidebar-text-size";
	public const string VarPanePaddingX = "--awaex-pane-padding-x";
	public const string VarPanePaddingY = "--awaex-pane-padding-y";
	public const string VarPaneDim = "--awaex-pane-dim";
	public const string VarPaneHighlightColor = "--awaex-pane-highlight-color";
	public const string VarPaneHighlightOpacity = "--awaex-pane-highlight-opacity";
	public const string VarAnimationDuration = "--awaex-animation-duration";
	public const string VarBackgroundOpacity = "--awaex-background-opacity";
	public const string VarRootBackground = "--awaex-root-bg";
	public const string VarMenuBackground = "--awaex-menu-bg";
	public const string VarPopoverBackground = "--awaex-popover-bg";
	public const string VarSurfaceBackgroundLight = "--awaex-surface-bg-light";
	public const string VarSurfaceBackgroundDark = "--awaex-surface-bg-dark";
	public const string VarTabShortcutDelay = "--awaex-tab-shortcut-delay";

	static string F(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
	static string F3(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);

	/// <summary>
	/// Translucent surface alpha derived from the Background Opacity slider.
	/// Never returns 0: fully transparent surfaces can break DWM / screenshot capture.
	/// </summary>
	public static double SurfaceAlpha(double opacity) => Math.Clamp(opacity * 0.65, 0.08, 0.85);

	/// <summary>Menus are slightly more opaque than the workspace so items stay readable.</summary>
	public static double MenuAlpha(double opacity) => Math.Clamp(0.25 + opacity * 0.65, 0.33, 0.92);

	/// <summary>Floating popovers are a little translucent, slightly more opaque than menus.</summary>
	public static double PopoverAlpha(double opacity) => Math.Clamp(0.5 + opacity * 0.45, 0.55, 0.94);

	/// <summary>Turn the Background Opacity slider into a ready-to-use translucent color.</summary>
	public static string SurfaceColor(int r, int g, int b, double opacity)
		=> Rgba(r, g, b, SurfaceAlpha(opacity));

	public static string MenuColor(int r, int g, int b, double opacity)
		=> Rgba(r, g, b, MenuAlpha(opacity));

	public static string PopoverColor(int r, int g, int b, double opacity)
		=> Rgba(r, g, b, PopoverAlpha(opacity));

	static string Rgba(int r, int g, int b, double alpha)
		=> string.Create(CultureInfo.InvariantCulture, $"rgba({r}, {g}, {b}, {alpha:0.###})");
	static string Bool(bool value) => value ? "true" : "false";

	/// <summary>Default Client Info label: the current OS user name (fallback when unavailable).</summary>
	public static string DefaultClientLabel
	{
		get
		{
			try
			{
				var name = Environment.UserName?.Trim();
				if (!string.IsNullOrEmpty(name)) return name;
			}
			catch { }
			return "awaex";
		}
	}

	/// <summary>
	/// Parse an #RGB or #RRGGBB selection color into its 8-bit components.
	/// Used by both the settings preview and the terminal selection renderer.
	/// </summary>
	public static bool TryParseHexRgb(string? value, out (byte R, byte G, byte B) rgb)
	{
		rgb = default;
		if (string.IsNullOrWhiteSpace(value)) return false;
		string hex = value.Trim();
		if (hex[0] == '#') hex = hex[1..];
		if (hex.Length == 3)
			hex = string.Concat(hex[0], hex[0], hex[1], hex[1], hex[2], hex[2]);
		if (hex.Length != 6) return false;
		byte r = 0, g = 0, b = 0;
		for (int i = 0; i < 6; i++)
		{
			int digit = HexDigit(hex[i]);
			if (digit < 0) return false;
			switch (i)
			{
				case 0: r = (byte)(digit << 4); break;
				case 1: r |= (byte)digit; break;
				case 2: g = (byte)(digit << 4); break;
				case 3: g |= (byte)digit; break;
				case 4: b = (byte)(digit << 4); break;
				case 5: b |= (byte)digit; break;
			}
		}
		rgb = (r, g, b);
		return true;
	}

	static int HexDigit(char c) => c switch
	{
		>= '0' and <= '9' => c - '0',
		>= 'a' and <= 'f' => c - 'a' + 10,
		>= 'A' and <= 'F' => c - 'A' + 10,
		_ => -1,
	};

	/// <summary>Canonicalize a valid hex color, or return "Theme" for the default.</summary>
	public static string NormalizeHexRgb(string? value)
		=> TryParseHexRgb(value, out var rgb)
			? string.Create(CultureInfo.InvariantCulture, $"#{rgb.R:X2}{rgb.G:X2}{rgb.B:X2}")
			: "Theme";

	/// <summary>CSS color used by the Selection Colors preview in Settings.</summary>
	public static string SelectionColorCss(string? choice, bool foreground)
	{
		if (TryParseHexRgb(choice, out var rgb))
			return string.Create(CultureInfo.InvariantCulture, $"#{rgb.R:X2}{rgb.G:X2}{rgb.B:X2}");
		return foreground ? "var(--foreground)" : "rgba(96, 165, 250, 0.35)";
	}

	/// <summary>Resolve the effective dark mode: Auto consults the OS appearance preference.</summary>
	public static bool ResolveDark()
	{
		string appearance = SettingsStore.GetString("themes.appearance", "Auto");
		if (appearance == "Dark") return true;
		if (appearance == "Light") return false;
		try
		{
			var platform = SettingsStore.Platform;
			if (platform is not null && platform.Get<IAppearancePreference>() is { } pref)
				return pref.PrefersDark;
		}
		catch { }
		// Prefer the last explicit choice from GeneralSettings when Auto has no OS signal.
		return AppPreferences.Load(SettingsStore.Platform).Dark;
	}

	/// <summary>
	/// Apply every shared UI setting to the given root. Safe to call repeatedly (e.g. after
	/// any settings change) and safe with a null root (headless tests).
	/// </summary>
	public static void Apply(UIRoot? root)
	{
		if (root is null) return;
		var el = root.RootElement;

		// Theme + reduced motion (Shadcn tokens are driven by data-aw-theme).
		bool dark = ResolveDark();
		ShadcnTheme.SetDark(root, dark);
		bool reduced = SettingsStore.GetBool("interface.disable_animations", false);
		try
		{
			if (!reduced && SettingsStore.Platform?.Get<IReducedMotionPreference>() is { } pref)
				reduced = pref.PrefersReducedMotion;
		}
		catch { }
		ShadcnTheme.SetReducedMotion(root, reduced);

		// Shared numeric / color CSS variables.
		// Boomer Mode enlarges the entire UI by 25% on top of the UI Scale Factor.
		// --awaex-ui-scale is authoritative: the root font-size below turns rem-based
		// Tailwind spacing/typography into whole-UI scaling, while the existing
		// calc(... * var(--awaex-ui-scale)) rules compound at the same single factor.
		double scale = Math.Clamp(SettingsStore.GetDouble("interface.ui_scale_factor", 1.00), 0.5, 2.0);
		bool boomerMode = SettingsStore.GetBool("interface.boomer_mode", false);
		double effectiveScale = scale * (boomerMode ? 1.25 : 1.0);
		double speed = Math.Clamp(SettingsStore.GetDouble("interface.animation_speed_multiplier", 1), 0, 3);
		double durationMs = speed <= 0.01 ? 0 : Math.Round(140 / speed);
		el.SetStyleOverride(VarUiScale, F3(effectiveScale));
		// AwAUI's Tailwind v4 base layer sets :root { font-size: 16px }; inline style
		// overrides win over it, so rem units across the whole tree follow the scale.
		el.SetStyleOverride("font-size", "calc(16px * var(--awaex-ui-scale, 1))");
		string uiFont = SettingsStore.GetString("interface.ui_font_family", "Maple Mono NF CN");
		el.SetStyleOverride(VarUiFontFamily, string.IsNullOrWhiteSpace(uiFont) ? "System UI" :
			uiFont == "System UI" ? "system-ui, sans-serif" : "\"" + uiFont.Replace("\"", "") + "\", system-ui, sans-serif");
		el.SetStyleOverride(VarUiFontWeight, F(Math.Clamp(SettingsStore.GetDouble("interface.ui_font_weight", 400), 100, 900)));
		el.SetStyleOverride(VarSidebarTextSize, F(Math.Clamp(SettingsStore.GetDouble("interface.sidebar_text_size", 14), 8, 20)) + "px");
		el.SetStyleOverride(VarPanePaddingX, F(Math.Clamp(SettingsStore.GetDouble("interface.padding_x", 10), 0, 40)) + "px");
		el.SetStyleOverride(VarPanePaddingY, F(Math.Clamp(SettingsStore.GetDouble("interface.padding_y", 6), 0, 40)) + "px");
		el.SetStyleOverride(VarPaneDim, F(Math.Clamp(SettingsStore.GetDouble("interface.inactive_pane_dim_amount", 0.35), 0, 1)));
		el.SetStyleOverride(VarPaneHighlightOpacity, F(Math.Clamp(SettingsStore.GetDouble("interface.highlight_opacity", 1.00), 0, 1)));
		el.SetStyleOverride(VarPaneHighlightColor, HighlightColor(
			SettingsStore.GetString("interface.highlight_color", "System Accent")));
		el.SetStyleOverride(VarAnimationDuration, F(durationMs) + "ms");
		double backgroundOpacity = Math.Clamp(SettingsStore.GetDouble("themes.background_opacity", 0.70), 0, 1);
		el.SetStyleOverride(VarBackgroundOpacity, F(backgroundOpacity));
		el.SetStyleOverride(VarRootBackground, dark
			? SurfaceColor(10, 10, 16, backgroundOpacity)
			: SurfaceColor(255, 255, 255, backgroundOpacity));
		el.SetStyleOverride(VarMenuBackground, dark
			? MenuColor(18, 18, 24, backgroundOpacity)
			: MenuColor(255, 255, 255, backgroundOpacity));
		el.SetStyleOverride(VarPopoverBackground, dark
			? PopoverColor(18, 18, 24, backgroundOpacity)
			: PopoverColor(255, 255, 255, backgroundOpacity));
		el.SetStyleOverride(VarSurfaceBackgroundLight, SurfaceColor(255, 255, 255, backgroundOpacity));
		el.SetStyleOverride(VarSurfaceBackgroundDark, SurfaceColor(10, 10, 16, backgroundOpacity));
		el.SetStyleOverride(VarTabShortcutDelay, F(Math.Clamp(SettingsStore.GetDouble("interface.tab_shortcut_delay", 700), 0, 2000)) + "ms");

		// Discrete layout modes as root attributes so CSS can branch without inline styles.
		el.SetAttributeOverride(RootAttr, "true");
		el.SetAttributeOverride("data-awaex-pane-style", SettingsStore.GetString("interface.pane_style", "Compact"));
		el.SetAttributeOverride("data-awaex-pane-headers", SettingsStore.GetString("interface.pane_headers", "Always Show"));
		el.SetAttributeOverride("data-awaex-toolbar-behavior", SettingsStore.GetString("interface.toolbar_behavior", "Always Show"));
		el.SetAttributeOverride("data-awaex-tab-placement", SettingsStore.GetString("interface.tab_placement", "Right"));
		el.SetAttributeOverride("data-awaex-hide-tab-bar-single",
			Bool(SettingsStore.GetBool("interface.hide_tab_bar_when_single", false)));
		el.SetAttributeOverride("data-awaex-show-tab-close-on-hover",
			Bool(SettingsStore.GetBool("interface.show_tab_close_on_hover", false)));
		el.SetAttributeOverride("data-awaex-show-tab-icons",
			F(Math.Clamp(SettingsStore.GetDouble("interface.show_tab_icons", 3), 0, 8)));
		el.SetAttributeOverride("data-awaex-tab-icon-color", SettingsStore.GetString("interface.use_color_for_tab_icons", "Always"));
		el.SetAttributeOverride("data-awaex-shell-icon-theme", SettingsStore.GetString("interface.shell_icon_theme", "Default"));
		el.SetAttributeOverride("data-awaex-boomer-mode", Bool(boomerMode));
		el.SetAttributeOverride("data-awaex-animate-pane-highlight",
			SettingsStore.GetString("interface.animate_active_pane_highlight", "Fade"));
		el.SetAttributeOverride("data-awaex-fill-program-colors",
			SettingsStore.GetString("interface.fill_with_program_colors", "Automatic"));
		el.SetAttributeOverride("data-awaex-include-pane-header",
			Bool(SettingsStore.GetBool("interface.include_pane_header", true)));
		el.SetAttributeOverride("data-awaex-highlight-active-pane-edges",
			Bool(SettingsStore.GetBool("interface.highlight_active_pane_edges", true)));
		el.SetAttributeOverride("data-awaex-show-tab-shortcuts-modifiers",
			Bool(SettingsStore.GetBool("interface.show_tab_shortcuts_modifiers", true)));
		el.SetAttributeOverride("data-awaex-floating-taskbar-corner",
			SettingsStore.GetString("interface.floating_taskbar_corner", "Bottom Right"));
		el.SetAttributeOverride("data-awaex-cursor-trail",
			Bool(SettingsStore.GetBool("interface.show_cursor_trail_in_inputs", true)));
		el.SetAttributeOverride("data-awaex-selected-theme", ThemePalette.Effective());
		el.SetAttributeOverride("data-awaex-adaptive-palette", Bool(SettingsStore.GetBool("themes.adaptive_color_palette", true)));
		el.SetAttributeOverride("data-awaex-tint-with-theme", Bool(SettingsStore.GetBool("themes.tint_with_theme", true)));

		// Built-in theme cards drive Shadcn base/accent tokens, system accent and theme tint.
		ThemePalette.Apply(root);
	}

	static string HighlightColor(string choice) => choice switch
	{
		"Blue" => "#3b82f6",
		"Green" => "#22c55e",
		"Orange" => "#f97316",
		_ => "var(--ring)",
	};

	/// <summary>Shared JSON font fallback list from terminal.advanced.fallback_fonts.</summary>
	public const string DefaultFallbackFonts = "[\"Segoe UI Emoji\", \"Segoe UI Symbol\"]";

	/// <summary>Snapshot of the shared terminal options actually consumed by the terminal hosts.</summary>
	public sealed class TerminalOptions
	{
		public string FontStyle { get; init; } = "ExtraBold";
		public double FontWeight { get; init; } = 900;
		public string RenderBoldItalic { get; init; } = "Both";
		public bool ForceBoldItalicStyles { get; init; } = true;
		public string CursorStyle { get; init; } = "Block";
		public bool BlinkCursor { get; init; } = true;
		public string BlinkSpeed { get; init; } = "System";
		public double BlinkInterval { get; init; } = 500;
		public double CursorThickness { get; init; } = 1.0;
		public bool RoundedCorners { get; init; }
		public string CursorShader { get; init; } = "Off";
		public double ScrollSpeedMultiplier { get; init; } = 1.0;
		public bool CtrlScrollFontSize { get; init; } = true;
		public bool CopyOnSelection { get; init; } = true;
		public bool PlayAnimationOnCopy { get; init; } = true;
		public string SelectionForeground { get; init; } = "Theme";
		public string SelectionBackground { get; init; } = "Theme";
		public bool WarnBeforePasting { get; init; } = true;
		public bool TrimTrailingWhitespaceWhenPasting { get; init; } = true;
		public double CharacterSpacing { get; init; }
		public bool Ligatures { get; init; } = true;
		public string FontFeatures { get; init; } = "[]";
		public string FallbackFonts { get; init; } = DefaultFallbackFonts;
		public bool UseTransparentTerminalBackground { get; init; } = true;
		public bool DisableAnimations { get; init; }
		public bool ShowCopyPasteToasts { get; init; } = true;
		public bool ShowKeySequenceHints { get; init; } = true;
	}

	/// <summary>
	/// Resolves the configured default folder for newly created shells. Returns an empty string
	/// for the default ("~") so the server keeps its own home-directory behavior; expands a
	/// leading ~ or ~/ to the current user's home directory.
	/// </summary>
	public static string ResolveDefaultFolder()
	{
		var folder = SettingsStore.GetString("terminal.default_folder", "~").Trim();
		if (folder.Length == 0 || folder == "~") return string.Empty;
		if (folder.StartsWith("~/", StringComparison.Ordinal) || folder.StartsWith("~\\", StringComparison.Ordinal))
		{
			var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
			if (home.Length > 0) folder = Path.Combine(home, folder[2..]);
			else folder = folder[2..];
		}
		return folder;
	}

	/// <summary>Seconds the Rex server holds a closed window/block/session for client.undo_close.</summary>
	public static int ResolveUndoCloseSeconds() => SettingsStore.GetString("interface.undo_close_time_limit", "1m") switch
	{
		"Never" => 0,
		"5m" => 300,
		"30m" => 1800,
		_ => 60,
	};

	/// <summary>Read a consistent snapshot of the shared terminal options from SettingsStore.</summary>
	public static TerminalOptions ReadTerminalOptions() => new()
	{
		FontStyle = SettingsStore.GetString("terminal.font_style", "ExtraBold"),
		FontWeight = SettingsStore.GetDouble("terminal.font_weight", 900),
		RenderBoldItalic = SettingsStore.GetString("terminal.render_bold_italic", "Both"),
		ForceBoldItalicStyles = SettingsStore.GetBool("terminal.force_bold_italic_styles", true),
		CursorStyle = SettingsStore.GetString("terminal.cursor_style", "Block"),
		BlinkCursor = SettingsStore.GetBool("terminal.blink_cursor", true),
		BlinkSpeed = SettingsStore.GetString("terminal.blink_speed", "System"),
		BlinkInterval = SettingsStore.GetDouble("terminal.blink_interval", 500),
		CursorThickness = SettingsStore.GetDouble("terminal.adjust_thickness", 1.0),
		RoundedCorners = SettingsStore.GetBool("terminal.rounded_corners", false),
		CursorShader = SettingsStore.GetString("terminal.cursor_shader", "Off"),
		ScrollSpeedMultiplier = SettingsStore.GetDouble("terminal.scroll_speed_multiplier", 1.0),
		CtrlScrollFontSize = SettingsStore.GetBool("terminal.ctrl_scroll_font_size", true),
		CopyOnSelection = SettingsStore.GetBool("terminal.copy_on_selection", true),
		PlayAnimationOnCopy = SettingsStore.GetBool("terminal.play_animation_on_copy", true),
		SelectionForeground = SettingsStore.GetString("terminal.selection_foreground", "Theme"),
		SelectionBackground = SettingsStore.GetString("terminal.selection_background", "Theme"),
		WarnBeforePasting = SettingsStore.GetBool("terminal.warn_before_pasting", true),
		TrimTrailingWhitespaceWhenPasting = SettingsStore.GetBool("terminal.trim_trailing_whitespace_when_pasting", true),
		CharacterSpacing = SettingsStore.GetDouble("terminal.character_spacing", 0),
		Ligatures = SettingsStore.GetBool("terminal.ligatures", true),
		FontFeatures = SettingsStore.GetString("terminal.font_features", "[]"),
		FallbackFonts = SettingsStore.GetString("terminal.fallback_fonts", DefaultFallbackFonts),
		UseTransparentTerminalBackground = SettingsStore.GetBool("terminal.use_transparent_terminal_background", true),
		DisableAnimations = SettingsStore.GetBool("interface.disable_animations", false),
		ShowCopyPasteToasts = SettingsStore.GetBool("interface.show_copy_paste_toasts", true),
		ShowKeySequenceHints = SettingsStore.GetBool("interface.show_key_sequence_hints", true),
	};
}
