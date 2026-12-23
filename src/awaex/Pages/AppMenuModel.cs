using System;
using System.Collections.Generic;
using AwAUI.Icons.Lucide;
using AwAUI.Svg;
using awaex.Settings;

namespace awaex.Pages;

/// <summary>One row in the cascading Rex-style application menu.</summary>
public sealed record MenuRow(
	string Label,
	string? CommandId = null,
	string? Shortcut = null,
	string Glyph = "",
	SvgDocument? Icon = null,
	bool Disabled = false,
	bool Divider = false,
	bool Dot = false,
	bool Arrow = false,
	string? Submenu = null,
	string? Dynamic = null,
	SvgDocument? ShellIcon = null);

/// <summary>
/// Static structure of the Rex for Windows main menu (inspect the reference screenshots).
/// Windows rows carry Segoe Fluent Icons glyphs; other platforms fall back to Lucide SVGs.
/// </summary>
public static class AppMenuCatalog
{
	// Segoe Fluent Icons (Windows 11; also present in Segoe MDL2 Assets on Windows 10).
	public const string Add = "\uE710";
	public const string NewWindow = "\uE78B";
	public const string Settings = "\uE713";
	public const string Download = "\uE896";
	public const string Info = "\uE946";
	public const string CloseWindow = "\uE89F";
	public const string Close = "\uE8BB";
	public const string ChevronRight = "\uE76C";
	public const string ChevronLeft = "\uE76B";
	public const string Folder = "\uE8B7";
	public const string List = "\uE8FD";
	public const string Edit = "\uE70F";
	public const string Copy = "\uE8C8";
	public const string Paste = "\uE77F";
	public const string Insert = "\uE8B5";
	public const string Search = "\uE721";
	public const string Refresh = "\uE72C";
	public const string Maximize = "\uE71E";
	public const string FullScreen = "\uE740";
	public const string Contrast = "\uE7A1";
	public const string Check = "\uE73E";
	public const string Star = "\uE734";
	public const string Moon = "\uE708";
	public const string Document = "\uE8A5";
	public const string Delete = "\uE74D";
	public const string Remote = "\uE8AF";
	public const string Disconnect = "\uE8CD";
	public const string Forward = "\uE72A";
	public const string Globe = "\uE774";
	public const string ViewAll = "\uE8A9";
	public const string Font = "\uE8D2";
	public const string Play = "\uE768";
	public const string Stop = "\uE71A";
	public const string TaskView = "\uE7C4";

	public const string CmdNewTab = "tab.new";
	public const string CmdNewWindow = "session.new";
	public const string CmdSettings = "app.settings";
	public const string CmdPalette = "app.commandPalette";
	public const string CmdCloseWindow = "window.close";

	public static readonly MenuRow Divider = new(string.Empty, Divider: true);

	public static readonly IReadOnlyList<string> GroupKeys =
		["Tab", "Pane", "Edit", "View", "Session", "Favorites", "Preferences", "Server"];

	public static IReadOnlyList<MenuRow> Rows(string group) => group switch
	{
		"Tab" =>
		[
			new("New Tab", CmdNewTab, Glyph: Add, Icon: LucideIcons.Plus),
			new("Close Tab", "tab.close", Glyph: Close, Icon: LucideIcons.X),
			new("Close Other Tabs", "tab.closeOthers", Glyph: Close, Icon: LucideIcons.X),
			Divider,
			new("Next Tab", "tab.next", Glyph: ChevronRight, Icon: LucideIcons.ChevronRight),
			new("Previous Tab", "tab.previous", Glyph: ChevronLeft, Icon: LucideIcons.ChevronLeft),
			new("Last Tab", "tab.goTo9"),
			new("Go To Anything…", CmdPalette, "Alt+P", Glyph: Folder, Icon: LucideIcons.Folder),
			new("Go to Tab…", CmdPalette, Glyph: List, Icon: LucideIcons.Ellipsis),
			Divider,
			new("Rename Tab…", "tab.rename", Glyph: Edit),
			new("Restore Tab Name", Disabled: true),
			Divider,
			new(string.Empty, Dynamic: "tabs"),
		],
		"Pane" =>
		[
			new("Split Right", "pane.splitRight", "Alt+D", Glyph: TaskView, Icon: LucideIcons.LayoutDashboard),
			new("Split Down", "pane.splitDown", Glyph: List, Icon: LucideIcons.GripVertical),
			Divider,
			new("Focus Next Pane", "pane.focusNext", "Alt+]", Glyph: ChevronRight, Icon: LucideIcons.ChevronRight),
			new("Focus Previous Pane", "pane.focusPrevious", "Alt+[", Glyph: ChevronLeft, Icon: LucideIcons.ChevronLeft),
			new("Maximize Pane", "pane.zoom", "Ctrl+Shift+Enter", Glyph: Maximize, Icon: LucideIcons.LayoutDashboard),
			new("Mark Unread", Disabled: true),
			Divider,
			new("Close Pane", "pane.close", "Ctrl+Shift+W", Glyph: Close, Icon: LucideIcons.X),
			new("Close Other Panes", "pane.closeOthers", Glyph: Close, Icon: LucideIcons.X),
		],
		"Edit" =>
		[
			new("Copy", "pane.copy", Glyph: Copy, Icon: LucideIcons.Copy),
			new("Paste", "pane.paste", Glyph: Paste, Icon: LucideIcons.Folder),
			new("Select All", "pane.selectAll", Glyph: Check, Icon: LucideIcons.Check),
			new("Insert File…", Glyph: Insert, Disabled: true),
			new("Insert Path…", "Ctrl+Shift+I", Glyph: Insert, Disabled: true),
			new("Compose Input…", "Ctrl+Shift+E", Glyph: Edit, Disabled: true),
			Divider,
			new("Find…", "find.find", Glyph: Search, Icon: LucideIcons.Search),
			new("Clear Terminal", "pane.clear", Glyph: List, Icon: LucideIcons.Ellipsis),
			new("Reset Terminal", "pane.reset", Glyph: Refresh, Icon: LucideIcons.RefreshCw),
		],
		"View" =>
		[
			new("Increase Font Size", "view.fontBigger", Glyph: Font),
			new("Decrease Font Size", "view.fontSmaller", Glyph: Font),
			new("Reset Font Size", "view.fontReset", Glyph: Font),
			Divider,
			new("Zoom In", Glyph: Font, Disabled: true),
			new("Zoom Out", Glyph: Font, Disabled: true),
			new("Reset Zoom", Glyph: Font, Disabled: true),
			Divider,
			new("Toggle Theme", "view.switchAppearance", Glyph: Contrast, Icon: LucideIcons.Moon),
			new("Adaptive Color Palette", "Ctrl+Shift+0", Glyph: Check, Icon: LucideIcons.Check, Disabled: true),
			Divider,
			new("Toggle Sidebar", "view.toggleSidebar", "Alt+/", Glyph: ViewAll, Icon: LucideIcons.LayoutDashboard),
			new("Toggle Tab Style", "view.toggleToolbarLayout", "Ctrl+Shift+S", Glyph: TaskView, Icon: LucideIcons.LayoutDashboard),
			new("Toggle Fullscreen", "window.toggleFullScreen", "F11", Glyph: FullScreen, Icon: LucideIcons.GripVertical),
		],
		"Session" =>
		[
			new("Switch Session…", "session.change", "Alt+K", Glyph: List, Icon: LucideIcons.Ellipsis),
			new("New Session", "session.new", "Ctrl+Shift+N", Glyph: NewWindow, Icon: LucideIcons.Copy),
			new("Rename Session…", "session.rename", Glyph: Edit),
			new("Restore Session Name", Disabled: true),
			new("Close Session", "session.close", Glyph: Delete),
			new("Close Other Sessions", Glyph: Delete, Disabled: true),
			Divider,
			new("Add Remote Host…", Glyph: Globe, Disabled: true),
			new("Disconnect from Remote Host", Glyph: Disconnect, Disabled: true),
			new("Forward Port…", Glyph: Forward, Disabled: true),
			Divider,
			new(string.Empty, Dynamic: "sessions"),
		],
		"Favorites" =>
		[
			new("Go to Favorite…", "Alt+G", Glyph: Star, Disabled: true),
			new("Favorite Current Folder", Glyph: Star, Disabled: true),
			Divider,
			new("No Favorites", Disabled: true),
		],
		"Preferences" =>
		[
			new("Theme", Arrow: true, Submenu: "theme"),
			new("Tab Placement", Arrow: true, Submenu: "tabPlacement"),
			Divider,
			new("Change Theme…", "view.changeTheme", Glyph: Moon, Icon: LucideIcons.Moon),
			new("Edit Config File", Glyph: Document, Disabled: true),
			new("Open Config File Folder", "Alt+Shift+F", Glyph: Folder, Icon: LucideIcons.Folder, Disabled: true),
		],
		"Server" =>
		[
			new("Restart Server…", Glyph: Refresh, Icon: LucideIcons.RefreshCw, Disabled: true),
			new("Stop Server…", Glyph: Stop, Disabled: true),
			new("Start Server", Glyph: Play, Disabled: true),
		],
		"__openNewTab" =>
		[
			new(string.Empty, Dynamic: "openNewTab"),
		],
		"theme" =>
		[
			new("Dark Mode", "view.switchAppearance", Glyph: Moon, Icon: LucideIcons.Moon),
			new("Light Mode", "view.switchAppearance", Glyph: Contrast, Icon: LucideIcons.Sun),
			new("Follow System", "view.switchAppearance", Glyph: Settings, Icon: LucideIcons.Settings),
		],
		"tabPlacement" =>
		[
			new("Top", "view.toggleToolbarLayout"),
			new("Left", "view.toggleToolbarLayout"),
			new("Right", "view.toggleToolbarLayout"),
			new("Bottom", "view.toggleToolbarLayout"),
		],
		_ => [],
	};
}
