using System;
using System.Collections.Generic;
using System.Text;
using AwAUI.Platform;
using awaex.I18n;
using awaex.Settings;

namespace awaex.Windowing;

// macOS 顶部应用菜单栏：把 AppMenuCatalog 映射到 PlatformServices.MenuBar，点击路由到当前激活的主窗口。
public static class NativeMenuBuilder
{
  public static NativeMenu BuildMenu(NativeMenuState state, StringBuilder? sig = null)
  {
    sig ??= new StringBuilder();
    var lang = LanguageService.Current;
    string T(string source) => LanguageService.Translate(source, lang);

    var menu = new NativeMenu();
    // MacMenuBuilder 把角色项提升到 Apple 应用菜单；这个包装子菜单本身不会显示为顶层菜单。
    menu.Items.Add(Top("awaex",
    [
      Role(T("About awaex"), NativeMenuItemRole.About, () => { }, sig),
      Role(T("Settings …"), NativeMenuItemRole.Preferences, () => NativeAppMenuBar.Dispatch(t => t.RunMenuCommand(AppMenuCatalog.CmdSettings)), sig, "Meta+,"),
      Role(T("Quit awaex"), NativeMenuItemRole.Quit, () => { }, sig),
    ], sig));

    menu.Items.Add(Top(T("File"), new List<MenuRow>
    {
      new("New Tab", AppMenuCatalog.CmdNewTab),
      new("New Window", AppMenuCatalog.CmdNewWindow),
      new(string.Empty, Dynamic: "openNewTab"),
      AppMenuCatalog.Divider,
      new("Close Tab", "tab.close"),
      new("Close Window", AppMenuCatalog.CmdCloseWindow),
    }, state, T, sig));

    foreach (var group in AppMenuCatalog.GroupKeys)
      menu.Items.Add(Top(T(group), AppMenuCatalog.Rows(group), state, T, sig));

    var helpMenu = new NativeMenu();
    var palette = T("Command Palette …");
    helpMenu.Items.Add(new NativeMenuItem(palette, () => NativeAppMenuBar.Dispatch(t => t.RunMenuCommand(AppMenuCatalog.CmdPalette)))
    {
      Gesture = MacGesture(state.DescribeChord(AppMenuCatalog.CmdPalette)),
    });
    sig.Append('|').Append(palette);
    if (SettingsVisibility.IsVisible("app-menu.check_for_updates"))
    {
      helpMenu.Items.Add(NativeMenuItem.Separator());
      string check = T("Check for Updates …");
      helpMenu.Items.Add(new NativeMenuItem(check, () => NativeAppMenuBar.Dispatch(t => t.CheckForUpdates())));
      sig.Append('|').Append(check);
      if (state.UpdateAvailable && SettingsVisibility.IsVisible("general.installation.check_for_updates_button"))
      {
        string download = T("Download Update …");
        helpMenu.Items.Add(new NativeMenuItem(download, () => NativeAppMenuBar.Dispatch(t => t.DownloadUpdate())));
        sig.Append('|').Append(download);
      }
    }
    menu.Items.Add(Sub(T("Help"), helpMenu, sig));
    return menu;
  }

  static NativeMenuItem Top(string title, IReadOnlyList<MenuRow> rows, NativeMenuState state, Func<string, string> T, StringBuilder sig)
  {
    sig.Append('[').Append(title);
    var submenu = new NativeMenu();
    foreach (var row in rows)
      submenu.Items.Add(Item(row, state, T, sig));
    return Sub(title, submenu, sig);
  }

  static NativeMenuItem Top(string title, IReadOnlyList<NativeMenuItem> items, StringBuilder sig)
  {
    sig.Append('[').Append(title);
    var submenu = new NativeMenu();
    foreach (var item in items)
      submenu.Items.Add(item);
    return Sub(title, submenu, sig);
  }

  static NativeMenuItem Sub(string title, NativeMenu submenu, StringBuilder sig)
  {
    sig.Append('{').Append(title).Append(':').Append(submenu.Items.Count);
    return new NativeMenuItem(title) { Submenu = submenu };
  }

  static NativeMenuItem Role(string title, NativeMenuItemRole role, Action click, StringBuilder sig, string? gesture = null)
  {
    sig.Append('(').Append(title).Append('|').Append(role).Append('|').Append(gesture);
    return new NativeMenuItem(title, click) { Role = role, Gesture = gesture };
  }

  static NativeMenuItem Item(MenuRow row, NativeMenuState state, Func<string, string> T, StringBuilder sig)
  {
    if (row.Divider)
    {
      sig.Append('-');
      return NativeMenuItem.Separator();
    }
    if (row.Dynamic is { Length: > 0 })
    {
      sig.Append('~').Append(row.Dynamic);
      return row.Dynamic switch
      {
        "tabs" => DynamicWindows(state, T, sig),
        "openNewTab" => DynamicShells(state, T, sig),
        "sessions" => DynamicSessions(state, T, sig),
        _ => NativeMenuItem.Separator(),
      };
    }
    string label = T(row.Label);
    string? gesture = MacGesture(AppMenuResolver.ShortcutFor(row, state));
    NativeMenuItem item = row.Submenu is { Length: > 0 }
      ? ThirdLevel(label, row.Submenu, T, sig)
      : new NativeMenuItem(label, () => NativeAppMenuBar.Dispatch(t => AppMenuResolver.RunRow(row, t.RunMenuCommand)));
    if (row.Submenu is null)
    {
      item.IsEnabled = !row.Disabled;
      item.Gesture = gesture;
      sig.Append('|').Append(label).Append('|').Append(gesture).Append('|').Append(row.Disabled ? '0' : '1');
    }
    return item;
  }

  static Action Click(MenuRow row) => () => NativeAppMenuBar.Dispatch(t =>
    AppMenuResolver.TryResolveDynamic(row, t.SelectWindow, t.SelectSession, id => t.RunMenuCommand(id)));

  static NativeMenuItem ThirdLevel(string label, string group, Func<string, string> T, StringBuilder sig)
  {
    string selected = AppMenuResolver.SelectedValue(group);
    var submenu = new NativeMenu();
    sig.Append('|').Append(label).Append('|').Append(selected);
    foreach (var row in AppMenuResolver.ThirdLevelRows(group, selected))
    {
      string title = T(row.Label);
      bool check = row.Dot;
      submenu.Items.Add(new NativeMenuItem(title, () => NativeAppMenuBar.Dispatch(t => AppMenuResolver.RunRow(row, t.RunMenuCommand)))
      {
        IsEnabled = !row.Disabled,
        IsChecked = check ? true : null,
      });
      sig.Append('|').Append(title).Append(check ? '1' : '0');
    }
    return new NativeMenuItem(label) { Submenu = submenu };
  }

  static NativeMenuItem DynamicWindows(NativeMenuState state, Func<string, string> T, StringBuilder sig)
  {
    var submenu = new NativeMenu();
    foreach (var row in AppMenuResolver.DynamicRows("tabs", state, T))
    {
      submenu.Items.Add(new NativeMenuItem(row.Label, Click(row))
      {
        IsChecked = row.Dot ? true : null,
        Gesture = MacGesture(row.CommandId is null ? null : state.DescribeChord(row.CommandId)),
      });
      sig.Append('|').Append(row.Label).Append('|').Append(AppMenuResolver.DynamicId(row)).Append(row.Dot ? '1' : '0');
    }
    // 原生菜单在窗口列表为空时需要一个占位项，自绘菜单则直接留空。
    if (submenu.Items.Count == 0)
      submenu.Items.Add(new NativeMenuItem(T("No Windows")) { IsEnabled = false });
    return new NativeMenuItem(T("Windows")) { Submenu = submenu };
  }

  static NativeMenuItem DynamicShells(NativeMenuState state, Func<string, string> T, StringBuilder sig)
  {
    var submenu = new NativeMenu();
    foreach (var row in AppMenuResolver.DynamicRows("openNewTab", state, T))
    {
      string title = T(row.Label);
      submenu.Items.Add(new NativeMenuItem(title, Click(row)));
      sig.Append('|').Append(title).Append('|').Append(AppMenuResolver.DynamicId(row));
    }
    return new NativeMenuItem(T("Open New Tab")) { Submenu = submenu };
  }

  static NativeMenuItem DynamicSessions(NativeMenuState state, Func<string, string> T, StringBuilder sig)
  {
    var submenu = new NativeMenu();
    foreach (var row in AppMenuResolver.DynamicRows("sessions", state, T))
    {
      if (row.Disabled)
      {
        submenu.Items.Add(new NativeMenuItem(row.Label) { IsEnabled = false });
        continue;
      }
      submenu.Items.Add(new NativeMenuItem(row.Label, Click(row)) { IsChecked = row.Dot ? true : null });
      sig.Append('|').Append(row.Label).Append('|').Append(AppMenuResolver.DynamicId(row)).Append(row.Dot ? '1' : '0');
    }
    return new NativeMenuItem(T("Sessions")) { Submenu = submenu };
  }

  // 将规范化的展示快捷键（如 Cmd+Shift+N）转成 AppKit 的 gesture 语法。
  public static string? MacGesture(string? chord)
  {
    if (string.IsNullOrWhiteSpace(chord)) return null;
    var parts = chord.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    if (parts.Length == 0) return null;
    var tokens = new List<string>(parts.Length);
    for (int i = 0; i < parts.Length - 1; i++)
    {
      string mod = parts[i] switch
      {
        "Cmd" or "Meta" or "Command" => "Meta",
        "Alt" or "Option" => "Alt",
        "Ctrl" or "Control" => "Ctrl",
        "Shift" => "Shift",
        _ => string.Empty,
      };
      if (mod.Length == 0) return null;
      tokens.Add(mod);
    }
    // MacGestures.Parse lowercases single letters when creating the NSMenu key equivalent.
    tokens.Add(parts[^1]);
    return string.Join("+", tokens);
  }
}
