using System;
using awaex.Shell.Services;
using System.Collections.Generic;
using AwAUI;
using AwAUI.Platform;
using AwAUI.UI;
using Awaex;
using awaex.Commands;
using awaex.Plugins;
using awaex.Settings;
using awaex.Windowing;

namespace awaex.Shell.Interaction;

// 主界面展示层计算：快捷键说明、窗口标题、窗格样式与元素 ID 命名。
public static class UiPresentation
{
  // 右键默认弹菜单；开启「右键粘贴」时普通右键改为粘贴，Shift+右键仍强制弹菜单。
  public static bool OpensContextMenu(PointerEvent e) =>
    (e.Button & PointerButtons.Right) != 0 &&
    !(SettingsStore.GetBool("terminal.paste_on_right_click") && (e.Modifiers & KeyModifiers.Shift) == 0);

  public static bool IsTerminalEvent(Element? target, Element? host)
  {
    if (host is null) return true;
    for (var cur = target; cur is not null; cur = cur.Parent)
      if (ReferenceEquals(cur, host)) return true;
    return false;
  }

  public static bool IsComposeEvent(Element? target)
  {
    for (var cur = target; cur is not null; cur = cur.Parent)
      if (string.Equals(cur.Id, "awaex-compose-root", StringComparison.Ordinal)) return true;
    return false;
  }

  public static string DescribeChord(string id)
  {
    var c = CommandCatalog.Find(id);
    if (c is null)
    {
      foreach (var a in ClientLuaStore.Actions)
        if (string.Equals(a.Name, id, StringComparison.Ordinal))
          return ClientLuaDisplay.ActionLabel(a);
      return string.Empty;
    }
    var keys = ShortcutStore.EffectiveKeys(c);
    return keys.Length == 0 ? string.Empty : CommandCatalog.Display(keys[0]);
  }

  public static string ActivityBadgeText(IReadOnlyList<RexWindowInfo> windows)
  {
    if (!NotificationSettings.BadgeTaskbarIcon) return string.Empty;
    int count = 0;
    foreach (var w in windows)
    {
      string? tone = WindowPresentation.ActivityTone(w);
      if (tone is "blocked" or "error" or "working") count++;
    }
    return count > 0 ? $"({count}) " : string.Empty;
  }

  public static string WindowTitleText(IReadOnlyList<RexWindowInfo> windows, string activeWindowId)
  {
    string badge = ActivityBadgeText(windows);
    foreach (var w in windows)
    {
      if (w.Id != activeWindowId) continue;
      string process = (w.Process ?? string.Empty).Trim();
      string label = process.Length > 0 ? process : WindowPresentation.TitleParts(w).Main;
      string cwd = WindowPresentation.ShortPath(w.Cwd ?? string.Empty);
      if (cwd.Length > 0) label += " " + cwd;
      return badge + label;
    }
    return badge + "awaex";
  }

  public static string ShortBlockId(string? id)
  {
    if (string.IsNullOrEmpty(id)) return "block";
    int i = id!.LastIndexOf(':');
    var tail = i >= 0 && i + 1 < id.Length ? id.Substring(i + 1) : id;
    return tail.Length > 6 ? tail.Substring(tail.Length - 6) : tail;
  }

  public static string LayerTitle(TerminalBlock p) => "浮动 · " + ShortBlockId(p.BlockId);
  public static string LayerLabel(RexLayerInfo f) => "浮动 · " + ShortBlockId(f.BlockId);

  public static int TiledCount(IReadOnlyList<TerminalBlock> blocks)
  {
    int n = 0;
    foreach (var p in blocks)
      if (p.Layer is null) n++;
    return n;
  }

  public static string BlockClass(TerminalBlock p, string composeBlockId, int blockCount)
  {
    string compose = string.Equals(composeBlockId, p.BlockId, StringComparison.Ordinal)
      ? " awaex-block-compose-open" : string.Empty;
    const string baseBlock = "awaex-terminal-block absolute overflow-hidden";
    const string focused = "awaex-terminal-block-focused shadow-[inset_0_0_0_1px_var(--ring)]";
    if (blockCount <= 1)
      return "awaex-terminal-block awaex-terminal-block-solo";
    return p.IsFocused
      ? $"{baseBlock} {focused}{compose}"
      : baseBlock + compose;
  }

  public static string BlockStyle(TerminalBlock p)
  {
    var r = p.Rect;
    var inv = System.Globalization.CultureInfo.InvariantCulture;
    int z = p.Layer is { } f ? 100 + f.ZIndex : 1;
    return string.Create(inv,
      $"left:{r.X:0.##}px;top:{r.Y:0.##}px;width:{r.W:0.##}px;height:{r.H:0.##}px;z-index:{z};display:{(p.Visible ? "block" : "none")};");
  }

  public static string DividerKey(DividerRect d) =>
    string.Join(".", d.Path) + ":" + d.Index.ToString(System.Globalization.CultureInfo.InvariantCulture);

  public static string DividerClass(DividerRect d) => d.Axis == RexLayoutAxis.Horizontal
    ? "awaex-block-divider absolute z-[10] touch-none hover:bg-[#7f7f7f]/35 cursor-col-resize"
    : "awaex-block-divider absolute z-[10] touch-none hover:bg-[#7f7f7f]/35 cursor-row-resize";

  public static string DividerStyle(DividerRect d)
  {
    var inv = System.Globalization.CultureInfo.InvariantCulture;
    return string.Create(inv,
      $"left:{d.X:0.##}px;top:{d.Y:0.##}px;width:{d.W:0.##}px;height:{d.H:0.##}px;");
  }
}
