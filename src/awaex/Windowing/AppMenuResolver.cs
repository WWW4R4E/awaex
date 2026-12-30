using System;
using System.Collections.Generic;
using awaex.Settings;
using awaex.Settings.Catalogs;

namespace awaex.Windowing;

// 原生菜单与自绘菜单共用动态展开、三级选中值和点击分发，避免两套实现各自漂移。
public static class AppMenuResolver
{
  public static IReadOnlyList<MenuRow> Rows(string group, NativeMenuState state, Func<string, string> T)
  {
    var rows = new List<MenuRow>();
    foreach (var row in AppMenuCatalog.Rows(group))
    {
      if (row.Dynamic is { Length: > 0 })
        rows.AddRange(DynamicRows(row.Dynamic, state, T));
      else
        rows.Add(row with { Shortcut = ShortcutFor(row, state) });
    }
    return rows;
  }

  public static IReadOnlyList<MenuRow> DynamicRows(string key, NativeMenuState state, Func<string, string> T)
  {
    var rows = new List<MenuRow>();
    switch (key)
    {
      case "tabs":
      {
        var windows = state.Windows ?? [];
        for (int i = 0; i < windows.Count && i < 9; i++)
        {
          var w = windows[i];
          string goTo = "tab.goTo" + (i + 1);
          rows.Add(new MenuRow(
            w.Title ?? w.Label,
            goTo,
            Dot: string.Equals(w.Id, state.ActiveWindowId, StringComparison.Ordinal),
            Dynamic: "tab:" + w.Id));
        }
        break;
      }
      case "openNewTab":
        foreach (var shell in ShellCatalog.Available())
        {
          rows.Add(new MenuRow(shell.Label,
            AppMenuCatalog.CmdNewTab,
            Dynamic: "shell:" + shell.Id,
            ShellIcon: shell.Icon));
        }
        break;
      case "sessions":
      {
        var sessions = state.Sessions ?? [];
        if (sessions.Count == 0)
          rows.Add(new MenuRow(T("No Sessions"), Disabled: true));
        else
          foreach (var s in sessions)
            rows.Add(new MenuRow(s.Label,
              Dot: string.Equals(s.Id, state.CurrentSessionId, StringComparison.Ordinal),
              Dynamic: "session:" + s.Id));
        break;
      }
    }
    return rows;
  }

  public static string ShortcutFor(MenuRow row, NativeMenuState state)
  {
    if (row.Shortcut is { Length: > 0 }) return row.Shortcut;
    return row.CommandId is null ? string.Empty : state.DescribeChord(row.CommandId);
  }

  // 主题与标签位置的选中值由设置持久化，两份菜单据此标记当前项。
  public static string SelectedValue(string group) => group switch
  {
    "theme" => SettingsStore.GetString(ThemePalette.KeyAppearance),
    "tabPlacement" => SettingsStore.GetString("interface.tab_placement"),
    _ => string.Empty,
  };

  public static IReadOnlyList<MenuRow> ThirdLevelRows(string group, string? selected = null)
  {
    selected ??= SelectedValue(group);
    var rows = new List<MenuRow>();
    foreach (var row in AppMenuCatalog.Rows(group))
      rows.Add(row with { Dot = row.Dot || (selected.Length > 0 && row.Label == selected) });
    return rows;
  }

  public static string DynamicId(MenuRow row) => row.Dynamic is { Length: > 0 } dynamic
    ? dynamic[(dynamic.IndexOf(':') + 1)..]
    : string.Empty;

  // 动态行只编码目标 id，按前缀分发到窗口、会话或 shell 命令。
  public static bool TryResolveDynamic(MenuRow row, Action<string> selectWindow, Action<string> selectSession, Action<string> runCommand)
  {
    if (row.Dynamic is not { Length: > 0 } dynamic) return false;
    if (dynamic.StartsWith("tab:", StringComparison.Ordinal))
    {
      selectWindow(dynamic[4..]);
      return true;
    }
    if (dynamic.StartsWith("session:", StringComparison.Ordinal))
    {
      selectSession(dynamic[8..]);
      return true;
    }
    if (dynamic.StartsWith("shell:", StringComparison.Ordinal))
    {
      runCommand(AppMenuActions.Shell(dynamic[6..]));
      return true;
    }
    return false;
  }

  public static void RunRow(MenuRow row, Action<string> runCommand)
  {
    if (row.Disabled || row.CommandId is null) return;
    runCommand(row.CommandId);
  }
}
