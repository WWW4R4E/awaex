using System;
using System.Collections.Generic;
using AwAUI.Icons.Lucide;
using AwAUI.Svg;
using Awaex;
using awaex;
using awaex.UI;

namespace awaex.Settings;

public sealed record SettingCategory(string Id, string Label, string Description, SvgDocument Icon, string? Status = null);

// 导航图标仅用 path 描述；Lucide 0.3.14 内置图标集较小。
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

  // 分类显隐由内嵌 settings-visibility.json 清单决定。
  public static bool IsCategoryVisible(string id) => SettingsVisibility.IsVisible(id);

  // 顺序对齐 Rex 参考版侧栏；未实现的分类保留在目录中，由 settings-visibility.json 关闭。
  public static readonly IReadOnlyList<SettingCategory> Categories =
  [
    new("server", "Server",
      "Connect Rex to the internet so you can reach this computer from other hosts.",
      Server),
    new("general", "General",
      "Check for updates, choose how awaex starts, and how this computer appears to Rex servers.",
      LucideIcons.Settings),
    new("remote-hosts", "Remote Hosts",
      "Manage the Rex servers on other computers you're connected to.",
      LucideIcons.Folder),
    new("interface", "Interface",
      "Change how windows, tabs and blocks look and how awaex works.",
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
      "The working window, block, clipboard and terminal key bindings.",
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

// 将设置窗口广播到本进程所有已打开的主窗口；各 MainPage 在 OnMount/OnUnmount 注册与注销回调。
public static class SettingsBridge
{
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
  // 界面 ▸ 标签位置 → 主窗口侧栏 / 工具栏布局。
  public static Action<string>? ApplyTabPlacement { get; set; }
  // 界面 ▸ 窗口 / 主题 ▸ 外观 → 实时窗口外观。
  public static Action? ApplyWindowAppearance { get; set; }
  // 通用 UI 设置 → 当前 UI 根的 CSS 变量与主题。
  public static Action? ApplyCommon { get; set; }
  // 通用终端 / 应用选项 → 活动终端会话与画布。
  public static Action<CommonSettings.TerminalOptions>? ApplyTerminalOptions { get; set; }
  // 重读终端相关设置并广播给所有主窗口；设置页改动可能影响终端的项之后调用。
  public static void ApplyTerminalOptionsFromSettings()
    => ApplyTerminalOptions?.Invoke(CommonSettings.ReadTerminalOptions());
  // 程序图标主题变更 → 清理图标缓存并刷新标签与侧栏图标。
  public static Action? ApplyProgramIcons { get; set; }
  // 界面 ▸ 应用托盘开关 → 实时托盘图标与关闭行为。
  public static Action? ApplyTray { get; set; }
  public static Func<string>? GetStatusText { get; set; }
  // 搜索跳转的目标设置行 ID，供折叠页面自动展开定位。
  public static string PendingSettingFocusId { get; set; } = string.Empty;
  // 打开设置窗口时指定的分类（如从应用菜单进入）。
  public static string PendingCategory { get; set; } = string.Empty;
  // 设置页「添加主机…」→ 主窗口关闭设置、回到主窗口并打开远程连接浮层。
  public static Action? RequestRemoteConnect { get; set; }
  // 由设置页注册：关掉自己那个窗口，让主窗口拿回焦点。
  public static Action? CloseSettingsWindow { get; set; }

  private static Action<string>? _settingFocusRequested;
  public static event Action<string>? SettingFocusRequested
  {
    add => _settingFocusRequested += value;
    remove => _settingFocusRequested -= value;
  }
  public static void RequestSettingFocus(string settingId) => _settingFocusRequested?.Invoke(settingId);
}
