using System;
using System.Collections.Generic;
using AwAUI.Icons.Lucide;
using AwAUI.Svg;
using Awaex;

namespace awaex.Settings;

/// <summary>One entry in the settings window's left navigation.</summary>
public sealed record SettingCategory(string Id, string Label, string Description, SvgDocument Icon, string? Status = null);

/// <summary>Path-only glyphs for the settings navigation (Lucide 0.3.14 ships a small icon set).</summary>
public static class SettingsIcons
{
	public static SvgDocument Glyph(string paths) => SvgDocument.Parse(
		"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"24\" height=\"24\" viewBox=\"0 0 24 24\" " +
		"fill=\"none\" stroke=\"currentColor\" stroke-width=\"2\" stroke-linecap=\"round\" stroke-linejoin=\"round\">" +
		paths + "</svg>", null);

	public static readonly SvgDocument Terminal =
		Glyph("<path d=\"M4 17l6-6-6-6\"/><path d=\"M12 19h8\"/>");

	public static readonly SvgDocument Globe =
		Glyph("<circle cx=\"12\" cy=\"12\" r=\"10\"/><path d=\"M2 12h20\"/>" +
			"<path d=\"M12 2a15.3 15.3 0 0 1 4 10 15.3 15.3 0 0 1-4 10 15.3 15.3 0 0 1-4-10 15.3 15.3 0 0 1 4-10z\"/>");

	public static readonly SvgDocument Server =
		Glyph("<rect x=\"2\" y=\"3\" width=\"20\" height=\"7\" rx=\"2\"/><rect x=\"2\" y=\"14\" width=\"20\" height=\"7\" rx=\"2\"/>" +
			"<path d=\"M6 6.5h.01\"/><path d=\"M6 17.5h.01\"/>");

	public static readonly SvgDocument Shells =
		Glyph("<rect x=\"2\" y=\"4\" width=\"20\" height=\"16\" rx=\"2\"/><path d=\"m6 9 3 3-3 3\"/><path d=\"M12 15h5\"/>");

	public static readonly SvgDocument Integrations =
		Glyph("<path d=\"M12 2v4\"/><path d=\"M12 18v4\"/><path d=\"M4.93 4.93l2.83 2.83\"/>" +
			"<path d=\"M16.24 16.24l2.83 2.83\"/><path d=\"M2 12h4\"/><path d=\"M18 12h4\"/>" +
			"<circle cx=\"12\" cy=\"12\" r=\"4\"/>");

	/// <summary>Category visibility comes from the built-in settings-visibility.json manifest.</summary>
	public static bool IsCategoryVisible(string id) => SettingsVisibility.IsVisible(id);

	/// <summary>Category order follows the reference Rex settings sidebar; unimplemented
	/// categories stay in the catalog and are switched off by settings-visibility.json.</summary>
	public static readonly IReadOnlyList<SettingCategory> Categories =
	[
		new("server", "Server",
			"Connect Rex to the internet so you can reach this computer from other devices.",
			Server),
		new("general", "General",
			"Check for updates, choose how awaex starts, and how this computer appears to Rex servers.",
			LucideIcons.Settings),
		new("remote-hosts", "Remote Hosts",
			"Manage the Rex servers on other computers you're connected to.",
			LucideIcons.Folder),
		new("interface", "Interface",
			"Change how windows, tabs and panes look and how awaex works.",
			LucideIcons.LayoutDashboard),
		new("themes", "Themes",
			"Choose the theme and color palette used in your terminals.",
			LucideIcons.Moon),
		new("terminal", "Terminal",
			"Choose the terminal's font and cursor, and how scrolling and selection work.",
			Terminal),
		new("shells", "Shells",
			"Configure the shells available for new sessions.",
			Shells),
		new("shortcuts", "Shortcuts",
			"The working window, pane, clipboard and terminal key bindings.",
			LucideIcons.GripVertical),
		new("integrations", "Integrations",
			"Connect external tools and services.",
			Integrations),
		new("notifications", "Notifications",
			"Choose when awaex notifies you about sessions, agents and updates.",
			LucideIcons.Bell),
		new("developer", "Developer",
			"Diagnostics, logs, protocol inspection and developer tooling.",
			LucideIcons.RefreshCw),
		new("language", "Language",
			"Choose the display language used across the interface.",
			Globe),
		new("plugins", "Plugins",
			"Extend awaex with installed plugins and community extensions.",
			LucideIcons.Plus),
	];
}

/// <summary>
/// Couples the settings window (its own UIRoot/window) back to every open main window's
/// session controller. Each MainPage registers its handlers in OnMount and unregisters them in
/// OnUnmount, so unified core settings reach all windows in this single process.
/// </summary>
public static class SettingsBridge
{
	/// <summary>Live callbacks contributed by one mounted MainPage window.</summary>
	public sealed class Handlers
	{
		public Action<string, double, double>? ApplyFont { get; set; }
		public Action<bool>? ApplyDark { get; set; }
		public Action<string>? Connect { get; set; }
		public Action<string>? ApplyTabPlacement { get; set; }
		public Action? ApplyWindowAppearance { get; set; }
		public Action? ApplyCommon { get; set; }
		public Action<CommonSettings.TerminalOptions>? ApplyTerminalOptions { get; set; }
		public Action? ApplyProgramIcons { get; set; }
		public Action? ApplyTray { get; set; }
		public Func<string>? GetStatusText { get; set; }
	}

	static readonly object Sync = new();
	static readonly List<Handlers> Registered = new();

	/// <summary>Add a MainPage window's callbacks to the broadcast bridge.</summary>
	public static void Register(Handlers handlers)
	{
		if (handlers is null) return;
		lock (Sync)
		{
			if (!Registered.Contains(handlers)) Registered.Add(handlers);
			ApplyFont += handlers.ApplyFont;
			ApplyDark += handlers.ApplyDark;
			Connect += handlers.Connect;
			ApplyTabPlacement += handlers.ApplyTabPlacement;
			ApplyWindowAppearance += handlers.ApplyWindowAppearance;
			ApplyCommon += handlers.ApplyCommon;
			ApplyTerminalOptions += handlers.ApplyTerminalOptions;
			ApplyProgramIcons += handlers.ApplyProgramIcons;
			ApplyTray += handlers.ApplyTray;
			GetStatusText += handlers.GetStatusText;
		}
	}

	/// <summary>Remove a MainPage window's callbacks when it unmounts.</summary>
	public static void Unregister(Handlers handlers)
	{
		if (handlers is null) return;
		lock (Sync)
		{
			if (!Registered.Remove(handlers)) return;
			ApplyFont -= handlers.ApplyFont;
			ApplyDark -= handlers.ApplyDark;
			Connect -= handlers.Connect;
			ApplyTabPlacement -= handlers.ApplyTabPlacement;
			ApplyWindowAppearance -= handlers.ApplyWindowAppearance;
			ApplyCommon -= handlers.ApplyCommon;
			ApplyTerminalOptions -= handlers.ApplyTerminalOptions;
			ApplyProgramIcons -= handlers.ApplyProgramIcons;
			ApplyTray -= handlers.ApplyTray;
			GetStatusText -= handlers.GetStatusText;
		}
	}

	public static Action<string, double, double>? ApplyFont { get; set; }
	public static Action<bool>? ApplyDark { get; set; }
	public static Action<string>? Connect { get; set; }
	/// <summary>Settings ▸ Interface ▸ Tab Placement → main window sidebar/toolbar layout.</summary>
	public static Action<string>? ApplyTabPlacement { get; set; }
	/// <summary>Settings ▸ Interface ▸ Window / Themes ▸ Appearance → live window chrome.</summary>
	public static Action? ApplyWindowAppearance { get; set; }
	/// <summary>Shared (non-platform-specific) UI settings → CSS variables / theme on the live root.</summary>
	public static Action? ApplyCommon { get; set; }
	/// <summary>Shared terminal / app options → active terminal session & canvas.</summary>
	public static Action<CommonSettings.TerminalOptions>? ApplyTerminalOptions { get; set; }
	/// <summary>Program icon theme selection → clear icon caches and refresh tab/sidebar icons.</summary>
	public static Action? ApplyProgramIcons { get; set; }
	/// <summary>Settings ▸ Interface ▸ App tray switches → live system tray icon & close behavior.</summary>
	public static Action? ApplyTray { get; set; }
	public static Func<string>? GetStatusText { get; set; }
	/// <summary>Setting row being navigated to from search; lets collapsible pages expand their target.</summary>
	public static string PendingSettingFocusId { get; set; } = string.Empty;
	/// <summary>Category requested when opening the settings window (e.g. from the app menu).</summary>
	public static string PendingCategory { get; set; } = string.Empty;

	private static Action<string>? _settingFocusRequested;
	public static event Action<string>? SettingFocusRequested
	{
		add => _settingFocusRequested += value;
		remove => _settingFocusRequested -= value;
	}
	public static void RequestSettingFocus(string settingId) => _settingFocusRequested?.Invoke(settingId);
}
