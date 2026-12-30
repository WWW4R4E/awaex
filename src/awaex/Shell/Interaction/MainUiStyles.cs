using System;
using awaex.Shell.Models;
using AwAUI.Svg;
using Awaex;
using awaex.Notification;
using awaex.Settings;
using awaex.Windowing;

namespace awaex.Shell.Interaction;

// 主界面多个子组件共用的图标与 Tailwind 组合，避免各组件复制同一组常量。
public static class MainUiStyles
{
  public static readonly SvgDocument PanelRightGlyph = SettingsIcons.Glyph(
    "<rect x=\"3\" y=\"3\" width=\"18\" height=\"18\" rx=\"2\"/><path d=\"M15 3v18\"/>");
  public static readonly SvgDocument TabWindowGlyph = SettingsIcons.Glyph(
    "<path d=\"M4 6h16\"/><path d=\"M4 12h10\"/><path d=\"M4 18h6\"/>");
  public static readonly SvgDocument NewSessionGlyph = SettingsIcons.Glyph(
    "<rect x=\"9\" y=\"9\" width=\"12\" height=\"12\" rx=\"2\"/><path d=\"M5 9V4a1 1 0 0 1 1-1h10a1 1 0 0 1 1 1v4\"/><path d=\"M5 9H3a1 1 0 0 1-1-1V4a1 1 0 0 1 1-1\"/><path d=\"M15 13v4\"/><path d=\"M13 15h4\"/>");
  public static readonly SvgDocument AddRemoteGlyph = SettingsIcons.Glyph(
    "<circle cx=\"11\" cy=\"11\" r=\"9\"/><path d=\"M2 11h18\"/><path d=\"M11 2a14 14 0 0 1 0 18\"/><path d=\"M11 2a14 14 0 0 0 0 18\"/><path d=\"M2 11c0 2.6 4 4.7 9 4.7\"/><path d=\"M19 15v6\"/><path d=\"M16 18h6\"/>");
  public static readonly SvgDocument HistoryGlyph = SettingsIcons.Glyph(
    "<path d=\"M3 12a9 9 0 1 0 9-9 9.75 9.75 0 0 0-6.74 2.74L3 8\"/><path d=\"M3 3v5h5\"/><path d=\"M12 7v5l4 2\"/>");
  public static readonly SvgDocument ChevronDownGlyph = SettingsIcons.Glyph("<path d=\"m6 9 6 6 6-6\"/>");
  public static readonly SvgDocument ChevronRightGlyph = SettingsIcons.Glyph("<path d=\"m9 6 6 6-6 6\"/>");

  public const string OverlayScrimClass = "bg-[#000000]/35";
  // 浮层容器左右各留 6（24px），浮层自身只需 w-* max-w-full，不再用 calc(100% - N) 减父宽。
  public const string OverlayPanelClass = "top-0 left-0 h-full w-full max-w-none sm:max-w-none translate-x-[0]! translate-y-[0]! pointer-events-none flex items-center justify-center gap-0 border-0 bg-transparent px-6 py-0 shadow-none data-[state=open]:animate-none! data-[state=closed]:animate-none!";
  // 对话框类浮窗统一走 CommandPicker 同款宽度（w-105）与统一排版：衬线只留给品牌名，表单文字用默认字体。
  public const string OverlayDialogWidthClass = "w-105 max-w-full";
  // 命令面板要容纳标签 + 分组 + 行内控件（开关/下拉/滑块/步进器），比普通浮窗更宽。
  public const string CommandPaletteWidthClass = "w-150 max-w-full";
  public const string OverlayTitleClass = "text-2xl leading-tight font-semibold tracking-[-0.02em]";
  public const string OverlayFieldLabelClass = "text-sm font-medium";
  public const string OverlayHintClass = "text-xs leading-relaxed text-muted-foreground";
  public const string OverlayErrorClass = "text-xs leading-relaxed text-destructive wrap-anywhere";
  public const string OverlayActionsClass = "mt-2 flex items-center justify-end gap-2";

  public const string ContextRowClass = "awaex-menu-row min-h-7 gap-2 rounded-sm px-2 py-0";
  public const string ContextKeyClass = "awaex-menu-key text-[0.625rem] tracking-normal whitespace-nowrap";

  const string SessionHeaderBase = "awaex-session-header flex w-full items-center justify-start gap-2 min-h-7.5 py-1 px-2.5 mb-1 rounded-lg text-left text-sm text-muted-foreground";
  const string HostHeaderBase = "awaex-host-header flex w-full items-center justify-start gap-2 min-h-7.5 py-1 px-2.5 mb-1 rounded-lg text-left text-sm text-muted-foreground";
  const string SessionRowBase = "awaex-session-window flex w-full items-center justify-start gap-2.5 font-normal hover:text-inherit min-h-10 py-1 px-2.5 mb-0.5 border rounded-full hover:bg-accent";
  const string TopTabBase = "awaex-topbar-tab flex-1 min-w-16 max-w-60 items-center justify-start gap-2 font-normal hover:text-inherit h-7.5 py-0 px-2 border rounded-full text-muted-foreground hover:bg-accent";
  const string RowActiveClass = " bg-accent border-border text-accent-foreground!";
  const string RowInactiveClass = " border-transparent";

  public const double SidebarMinWidthRem = 14;
  public const double SidebarMaxWidthRem = 35;
  public const string SidebarWidthKey = "interface.sidebar_width";

  public static string SessionHeaderClass(SessionGroup g) => g.IsCurrent
    ? SessionHeaderBase + " text-foreground! font-semibold"
    : SessionHeaderBase;

  public static string HostHeaderClass(HostGroup d) => HostHeaderBase +
    (d.IsActive ? " text-foreground! font-semibold" : string.Empty);

  public static string WindowRowClass(bool isCurrent, string windowId, string activeWindowId) =>
    SessionRowBase + (isCurrent && windowId == activeWindowId ? " awaex-session-window-active" + RowActiveClass : RowInactiveClass);

  public static string TopTabClass(string windowId, bool welcomeSelected, string activeWindowId) =>
    TopTabBase + (!welcomeSelected && windowId == activeWindowId ? " awaex-topbar-tab-active" + RowActiveClass : RowInactiveClass);

  public static string WelcomeTabClass(bool welcomeSelected) =>
    TopTabBase + (welcomeSelected ? " awaex-topbar-tab-active" + RowActiveClass : RowInactiveClass);

  public static string WelcomeRowClass(bool welcomeSelected) =>
    SessionRowBase + (welcomeSelected ? " awaex-session-window-active" + RowActiveClass : RowInactiveClass);

  public static string TopbarClass(bool sidebarOpen, string tabPlacement) =>
    "awaex-topbar min-w-0 border-b border-border flex h-10 shrink-0 items-center gap-2 px-3" +
    (!sidebarOpen && tabPlacement == "Bottom" ? " awaex-topbar-below order-2 border-b-0 border-t border-border" : string.Empty);

  public static string SidebarHandleClass =>
    "awaex-sidebar-resize flex w-1.5 shrink-0 cursor-col-resize touch-none hover:bg-ring/40";

  public static string SidebarClass(bool sidebarOnLeft) =>
    "flex shrink-0 flex-col bg-card/30 " +
    (sidebarOnLeft ? "awaex-sidebar-left -order-1 border-r border-border" : "awaex-sidebar-right border-l border-border");

  public static string SidebarStyle(double widthRem) =>
    "width:" + Math.Clamp(widthRem, SidebarMinWidthRem, SidebarMaxWidthRem)
      .ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + "rem;";

  public static BlockChip PrimaryChip(RexWindowInfo w)
  {
    var chips = WindowPresentation.BlockChips(w);
    return chips.Count > 0 ? chips[0] : new BlockChip(w.Id + ":0", "•", "other");
  }

  public static string IconClass(RexWindowInfo w) =>
    "awaex-session-icon awaex-session-icon-" + PrimaryChip(w).Kind +
    " inline-flex items-center justify-center w-7 h-7 shrink-0";

  public static ResolvedProgramIcon? ThemeProgramIcon(RexWindowInfo w) =>
    DesktopIconTheme.ResolveForWindow(PrimaryChip(w).Kind, w.AncestorProcesses, w.Process, w.Label, w.Title);

  public static string ActivityDotClass(RexWindowInfo w, int notificationSettingsVersion)
  {
    _ = notificationSettingsVersion;
    if (!NotificationSettings.ShowActivityInTabs) return "hidden";
    string? tone = WindowPresentation.ActivityTone(w);
    if (tone is null) return "hidden";
    if (tone == "idle" && !NotificationSettings.IncludeIdleInActivity) return "hidden";
    string cls = ProgramStatusCatalog.DotClass(tone, NotificationSettings.AnimateBlockedTabs);
    if (tone == "working") cls += " animate-[awaex-pulse_1.4s_ease-in-out_infinite]";
    return cls;
  }
}
