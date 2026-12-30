using System.Collections.Generic;
using AwAUI.Icons.Lucide;
using AwAUI.Svg;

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
