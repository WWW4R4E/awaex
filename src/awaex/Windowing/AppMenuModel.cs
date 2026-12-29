using System;
using System.Collections.Generic;
using AwAUI.Icons.Lucide;
using AwAUI.Svg;
using awaex.Settings;
using awaex.UI;

namespace awaex.Windowing;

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

// 仅供菜单使用的动作，刻意不放入 CommandCatalog，避免出现在命令面板和快捷键设置里。
// 由 MainPage 处理。
public static class AppMenuActions
{
  public const string ThemeDark = "menu.theme.dark";
  public const string ThemeLight = "menu.theme.light";
  public const string ThemeAuto = "menu.theme.auto";
  public const string ServerRestart = "menu.server.restart";
  public const string ServerStop = "menu.server.stop";
  public const string ServerStart = "menu.server.start";
  public const string ConfigEdit = "menu.config.edit";
  public const string ConfigOpenFolder = "menu.config.openFolder";
  public const string ZoomIn = "menu.view.zoomIn";
  public const string ZoomOut = "menu.view.zoomOut";
  public const string ResetZoom = "menu.view.resetZoom";
  public const string CloseOtherSessions = "menu.session.closeOthers";
  public const string AddRemoteHost = "menu.session.addRemoteHost";
  public const string MenuShellPrefix = "menu.shell.";

  public static string TabPlacement(string value) => "menu.tabPlacement." + value;
  public static string Shell(string id) => MenuShellPrefix + id;
}

// 仿 Rex for Windows 主菜单的静态结构；Windows 用 Segoe Fluent Icons 字形，其他平台回退到 Lucide SVG。
public static class AppMenuCatalog
{
  // Segoe Fluent Icons (Windows 11; also present in Segoe MDL2 Assets on Windows 10).
  public const string Add = "\uE710";
  public const string NewWindow = "\uE78B";
  public const string Settings = "\uE713";
  public const string Download = "\uE896";
  public const string Info = "\uE946";
  public const string CloseWindow = "\uE8BB";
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

  // Path-only SVGs for glyphs missing from the curated Lucide 0.3.13 set.
  static readonly SvgDocument DocumentIcon = SettingsIcons.Glyph(
    "<path d=\"M14 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V8z\"/><path d=\"M14 2v6h6\"/>");
  static readonly SvgDocument StopIcon = SettingsIcons.Glyph(
    "<rect x=\"5\" y=\"5\" width=\"14\" height=\"14\" rx=\"2\"/>");
  static readonly SvgDocument PlayIcon = SettingsIcons.Glyph(
    "<path d=\"M6 4l14 8-14 8V4z\"/>");

  public static readonly MenuRow Divider = new(string.Empty, Divider: true);

  public static readonly IReadOnlyList<string> GroupKeys =
    ["Tab", "Block", "Edit", "View", "Session", "Favorites", "Preferences", "Server"];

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
      new("Go To Anything…", CmdPalette, Glyph: Folder, Icon: LucideIcons.Folder),
      new("Go to Tab…", CmdPalette, Glyph: List, Icon: LucideIcons.Ellipsis),
      Divider,
      new("Rename Tab…", "tab.rename", Glyph: Edit),
      new("Restore Tab Name", Disabled: true),
      Divider,
      new(string.Empty, Dynamic: "tabs"),
    ],
    "Block" =>
    [
      new("Split Right", "block.splitRight", Glyph: TaskView, Icon: LucideIcons.LayoutDashboard),
      new("Split Down", "block.splitDown", Glyph: List, Icon: LucideIcons.GripVertical),
      Divider,
      new("Focus Next Block", "block.focusNext", Glyph: ChevronRight, Icon: LucideIcons.ChevronRight),
      new("Focus Previous Block", "block.focusPrevious", Glyph: ChevronLeft, Icon: LucideIcons.ChevronLeft),
      new("Maximize Block", "block.zoom", Glyph: Maximize, Icon: LucideIcons.LayoutDashboard),
      new("Mark Unread", Disabled: true),
      Divider,
      new("Close Block", "block.close", Glyph: Close, Icon: LucideIcons.X),
      new("Close Other Blocks", "block.closeOthers", Glyph: Close, Icon: LucideIcons.X),
    ],
    "Edit" =>
    [
      new("Copy", "block.copy", Glyph: Copy, Icon: LucideIcons.Copy),
      new("Paste", "block.paste", Glyph: Paste, Icon: LucideIcons.Folder),
      new("Select All", "block.selectAll", Glyph: Check, Icon: LucideIcons.Check),
      new("Insert File…", Glyph: Insert, Disabled: true),
      new("Insert Path…", Glyph: Insert, Disabled: true),
      new("Compose Input…", Glyph: Edit, Disabled: true),
      Divider,
      new("Find…", "find.find", Glyph: Search, Icon: LucideIcons.Search),
      new("Clear Terminal", "block.clear", Glyph: List, Icon: LucideIcons.Ellipsis),
      new("Reset Terminal", "block.reset", Glyph: Refresh, Icon: LucideIcons.RefreshCw),
    ],
    "View" =>
    [
      new("Increase Font Size", "view.fontBigger", Glyph: Font),
      new("Decrease Font Size", "view.fontSmaller", Glyph: Font),
      new("Reset Font Size", "view.fontReset", Glyph: Font),
      Divider,
      new("Zoom In", AppMenuActions.ZoomIn, Glyph: Font),
      new("Zoom Out", AppMenuActions.ZoomOut, Glyph: Font),
      new("Reset Zoom", AppMenuActions.ResetZoom, Glyph: Font),
      Divider,
      new("Toggle Theme", "view.switchAppearance", Glyph: Contrast, Icon: LucideIcons.Moon),
      new("Adaptive Color Palette", Glyph: Check, Icon: LucideIcons.Check, Disabled: true),
      Divider,
      new("Toggle Sidebar", "view.toggleSidebar", Glyph: ViewAll, Icon: LucideIcons.LayoutDashboard),
      new("Toggle Tab Style", "view.toggleToolbarLayout", Glyph: TaskView, Icon: LucideIcons.LayoutDashboard),
      new("Toggle Fullscreen", "window.toggleFullScreen", Glyph: FullScreen, Icon: LucideIcons.GripVertical),
    ],
    "Session" =>
    [
      new("Switch Session…", "session.change", Glyph: List, Icon: LucideIcons.Ellipsis),
      new("New Session", "session.new", Glyph: NewWindow, Icon: LucideIcons.Copy),
      new("Rename Session…", "session.rename", Glyph: Edit),
      new("Restore Session Name", Disabled: true),
      new("Close Session", "session.close", Glyph: Delete),
      new("Close Other Sessions", AppMenuActions.CloseOtherSessions, Glyph: Delete),
      Divider,
      new("Add Remote Host…", AppMenuActions.AddRemoteHost, Glyph: Globe),
      new("Disconnect from Remote Host", Glyph: Disconnect, Disabled: true),
      new("Forward Port…", Glyph: Forward, Disabled: true),
      Divider,
      new(string.Empty, Dynamic: "sessions"),
    ],
    "Favorites" =>
    [
      new("Go to Favorite…", Glyph: Star, Disabled: true),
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
      new("Edit Config File", AppMenuActions.ConfigEdit, Glyph: Document, Icon: DocumentIcon),
      new("Open Config File Folder", AppMenuActions.ConfigOpenFolder, Glyph: Folder, Icon: LucideIcons.Folder),
    ],
    "Server" =>
    [
      new("Restart Server…", AppMenuActions.ServerRestart, Glyph: Refresh, Icon: LucideIcons.RefreshCw),
      new("Stop Server…", AppMenuActions.ServerStop, Glyph: Stop, Icon: StopIcon),
      new("Start Server", AppMenuActions.ServerStart, Glyph: Play, Icon: PlayIcon),
    ],
    "__openNewTab" =>
    [
      new(string.Empty, Dynamic: "openNewTab"),
    ],
    "theme" =>
    [
      new("Auto", AppMenuActions.ThemeAuto),
      new("Dark", AppMenuActions.ThemeDark),
      new("Light", AppMenuActions.ThemeLight),
    ],
    "tabPlacement" =>
    [
      new("Top", AppMenuActions.TabPlacement("Top")),
      new("Left", AppMenuActions.TabPlacement("Left")),
      new("Right", AppMenuActions.TabPlacement("Right")),
      new("Bottom", AppMenuActions.TabPlacement("Bottom")),
    ],
    _ => [],
  };
}
