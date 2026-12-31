using System;
using System.Collections.Generic;
using System.Linq;
using AwAUI.Platform;
using awaex.I18n;
using awaex.Settings;
using awaex.Settings.Catalogs;
using awaex.Windowing;

namespace awaex.Commands;

public sealed record CommandDef(
  string Id,
  string Title,
  string Group,
  string? MacKeys,
  string? OtherKeys,
  string? WindowsKeys = null,
  string[]? Keywords = null,
  string? Note = null);

public static class CommandCatalog
{
  public static IReadOnlyList<string> Groups { get; } =
  ["Window", "App", "Session", "Tab", "Block", "Edit", "Find", "View", "Preferences", "Server"];

  public static IReadOnlyList<CommandDef> All { get; } =
  [
    new("window.toggleFullScreen", "Toggle Full Screen", "Window", "ctrl+cmd+f", "f11"),
    new("window.close", "Close Window", "Window", "cmd+w", "ctrl+shift+w"),
    new("app.commandPalette", "Command Palette…", "App", "cmd+shift+p", "ctrl+shift+p"),
    new("app.settings", "Settings…", "App", "cmd+,", "ctrl+,"),
    new("app.quickTerminal", "Open Quick Terminal", "App", "ctrl+`", "ctrl+`", "win+`",
      Keywords: ["quick terminal", "quick shell", "dropdown terminal"]),
    new("app.refreshView", "Refresh Live State", "App", "cmd+shift+r", "ctrl+shift+r",
      Note: "awaex only: reloads session.view and live state."),
    new("app.undoClose", "Undo Close", "App", "cmd+shift+z", "ctrl+shift+z",
      Note: "awaex only (client.undo_close): undo the most recently closed window."),
    new("app.diagnostics", "Diagnostics", "App", "cmd+shift+,", "ctrl+shift+,",
      Keywords: ["diagnostics", "developer", "logs"]),
    new("app.reloadPlugins", "Reload Plugins", "App", null, null,
      Keywords: ["reload", "plugins", "init.lua", "lua"]),
    new("session.new", "New Session", "Session", "cmd+shift+n", "ctrl+shift+n",
      Keywords: ["new session", "new workspace"],
      Note: "Create a session on the connected Rex / remote server."),
    new("session.change", "Change Session…", "Session", "cmd+k", "ctrl+shift+k",
      Keywords: ["switch session", "session switcher"]),
    new("session.next", "Next Session", "Session", null, "ctrl+alt+pagedown",
      Keywords: ["next session", "switch session"]),
    new("session.previous", "Previous Session", "Session", null, "ctrl+alt+pageup",
      Keywords: ["previous session", "switch session"]),
    new("session.rename", "Rename Session…", "Session", null, null,
      Keywords: ["rename session"]),
    new("session.close", "Close Session", "Session", null, null,
      Keywords: ["close session"]),
    new("tab.new", "New Window", "Tab", "cmd+t", "ctrl+shift+t",
      Keywords: ["new tab", "new window"]),
    new("tab.rename", "Rename Window…", "Tab", null, "ctrl+alt+r",
      Keywords: ["rename tab", "rename window", "tab editor"]),
    new("tab.closeOthers", "Close Other Windows", "Tab", null, null,
      Keywords: ["close other tabs"]),
    new("tab.close", "Close Window", "Tab", "cmd+alt+w", "ctrl+alt+shift+w"),
    new("tab.next", "Next Window", "Tab", "cmd+shift+];ctrl+tab", "ctrl+tab;ctrl+shift+]"),
    new("tab.previous", "Previous Window", "Tab", "cmd+shift+[;ctrl+shift+tab", "ctrl+shift+tab;ctrl+shift+["),
    new("tab.moveBackward", "Move Window Backward", "Tab", "ctrl+shift+pageup", "ctrl+shift+pageup",
      Keywords: ["move tab", "reorder tab"]),
    new("tab.moveForward", "Move Window Forward", "Tab", "ctrl+shift+pagedown", "ctrl+shift+pagedown",
      Keywords: ["move tab", "reorder tab"]),
    new("tab.goTo1", "Go to Window 1", "Tab", "cmd+1", "ctrl+alt+1"),
    new("tab.goTo2", "Go to Window 2", "Tab", "cmd+2", "ctrl+alt+2"),
    new("tab.goTo3", "Go to Window 3", "Tab", "cmd+3", "ctrl+alt+3"),
    new("tab.goTo4", "Go to Window 4", "Tab", "cmd+4", "ctrl+alt+4"),
    new("tab.goTo5", "Go to Window 5", "Tab", "cmd+5", "ctrl+alt+5"),
    new("tab.goTo6", "Go to Window 6", "Tab", "cmd+6", "ctrl+alt+6"),
    new("tab.goTo7", "Go to Window 7", "Tab", "cmd+7", "ctrl+alt+7"),
    new("tab.goTo8", "Go to Window 8", "Tab", "cmd+8", "ctrl+alt+8"),
    new("tab.goTo9", "Go to Last Window", "Tab", "cmd+9", "ctrl+alt+9"),
    new("block.splitRight", "Split Right", "Block", "cmd+d", "ctrl+shift+d"),
    new("block.splitDown", "Split Down", "Block", "cmd+shift+d", "ctrl+shift+e"),
    new("block.splitLeft", "Split Left", "Block", "cmd+shift+left", "ctrl+shift+left",
      Keywords: ["split left"]),
    new("block.splitUp", "Split Up", "Block", "cmd+shift+up", "ctrl+shift+up",
      Keywords: ["split up"]),
    new("block.splitBestFit", "Split Best Fit", "Block", "cmd+enter", "ctrl+shift+enter",
      Keywords: ["split best fit", "split auto"]),
    new("block.focusLeft", "Focus Block Left", "Block", "cmd+alt+left", "ctrl+alt+left;alt+left"),
    new("block.focusRight", "Focus Block Right", "Block", "cmd+alt+right", "ctrl+alt+right;alt+right"),
    new("block.focusUp", "Focus Block Up", "Block", "cmd+alt+up", "ctrl+alt+up;alt+up"),
    new("block.focusDown", "Focus Block Down", "Block", "cmd+alt+down", "ctrl+alt+down;alt+down"),
    new("block.focusNext", "Focus Next Block", "Block", "cmd+]", "ctrl+alt+]",
      Keywords: ["next block", "cycle block"]),
    new("block.focusPrevious", "Focus Previous Block", "Block", "cmd+[", "ctrl+alt+[",
      Keywords: ["previous block", "cycle block"]),
    new("block.zoom", "Zoom Block", "Block", "cmd+alt+z", "ctrl+alt+z",
      Keywords: ["zoom block", "maximize block", "fullscreen block"]),
    new("block.swapNext", "Swap with Next Block", "Block", null, null,
      Keywords: ["swap block", "exchange block"]),
    new("block.moveLeft", "Move Block Left", "Block", "cmd+alt+shift+left", "ctrl+alt+shift+left",
      Keywords: ["move block", "swap block"]),
    new("block.moveRight", "Move Block Right", "Block", "cmd+alt+shift+right", "ctrl+alt+shift+right",
      Keywords: ["move block", "swap block"]),
    new("block.moveUp", "Move Block Up", "Block", "cmd+alt+shift+up", "ctrl+alt+shift+up",
      Keywords: ["move block", "swap block"]),
    new("block.moveDown", "Move Block Down", "Block", "cmd+alt+shift+down", "ctrl+alt+shift+down",
      Keywords: ["move block", "swap block"]),
    new("block.closeOthers", "Close Other Blocks", "Block", null, null,
      Keywords: ["close other blocks"]),
    new("block.shrinkWidth", "Shrink Block Width", "Block", null, null),
    new("block.growWidth", "Grow Block Width", "Block", null, null),
    new("block.shrinkHeight", "Shrink Block Height", "Block", null, null),
    new("block.growHeight", "Grow Block Height", "Block", null, null),
    new("block.balance", "Balance Splits", "Block", null, null,
      Keywords: ["balance", "equalize"]),
    new("block.float", "Layer Block", "Block", null, null,
      Keywords: ["float", "floating block", "detach block"]),
    new("block.close", "Close Block", "Block", null, null,
      Keywords: ["close block", "close block"]),
    new("block.clear", "Clear Terminal", "Block", null, null,
      Keywords: ["clear", "scrollback"]),
    new("block.reset", "Reset Terminal", "Block", null, null,
      Keywords: ["reset terminal"]),
    new("block.copyId", "Copy Block ID", "Block", null, null),
    new("block.scrollTop", "Scroll to Top", "Block", "cmd+home", "ctrl+shift+home",
      Keywords: ["scroll top", "history"]),
    new("block.scrollBottom", "Scroll to Bottom", "Block", "cmd+end", "ctrl+shift+end",
      Keywords: ["scroll bottom"]),
    new("block.pageUp", "Scroll Page Up", "Block", "shift+pageup", "shift+pageup"),
    new("block.pageDown", "Scroll Page Down", "Block", "shift+pagedown", "shift+pagedown"),
    new("block.copy", "Copy", "Edit", "cmd+c", "ctrl+shift+c"),
    new("block.paste", "Paste", "Edit", "cmd+v", "ctrl+shift+v;shift+insert", "ctrl+v;ctrl+shift+v;shift+insert"),
    new("block.toggleCompose", "Toggle Paste Buffer", "Edit", "cmd+alt+v", "ctrl+alt+v",
      Keywords: ["compose", "paste buffer", "multi-line paste"]),
    new("block.selectAll", "Select All in Block", "Edit", "cmd+a", "ctrl+shift+a",
      Keywords: ["select all"]),
    new("find.find", "Find…", "Find", "cmd+f", "ctrl+shift+f",
      Keywords: ["find", "search", "scrollback"]),
    new("find.next", "Find Next", "Find", "cmd+g", "f3",
      Keywords: ["find next", "search next"]),
    new("find.previous", "Find Previous", "Find", "cmd+shift+g", "shift+f3",
      Keywords: ["find previous", "search previous"]),
    new("view.fontBigger", "Increase Font Size", "View", "cmd+=;cmd+shift+=", "ctrl+=;ctrl+shift+="),
    new("view.fontSmaller", "Decrease Font Size", "View", "cmd+-", "ctrl+-"),
    new("view.fontReset", "Reset Font Size", "View", "cmd+0", "ctrl+0"),
    new("view.toggleSidebar", "Toggle Sidebar", "View", "cmd+/", "ctrl+shift+/"),
    new("view.toggleActivity", "Toggle Activity", "View", "cmd+.", "ctrl+shift+."),
    new("view.toggleToolbarLayout", "Toggle Toolbar Layout", "View", "cmd+shift+s", null,
      Keywords: ["sidebar", "toolbar", "layout"]),
    new("view.switchAppearance", "Switch Appearance Mode", "View", null, null,
      Keywords: ["dark", "light", "theme"]),
    new("view.changeTheme", "Change Theme…", "View", null, null,
      Keywords: ["theme", "colors"]),
    // 菜单专属动作也进目录：菜单与命令面板共用一份 id，RunCommand 统一派发。
    new("menu.theme.dark", "Theme: Dark", "Preferences", null, null,
      Keywords: ["theme", "appearance", "dark"]),
    new("menu.theme.light", "Theme: Light", "Preferences", null, null,
      Keywords: ["theme", "appearance", "light"]),
    new("menu.theme.auto", "Theme: Auto", "Preferences", null, null,
      Keywords: ["theme", "appearance", "auto"]),
    new("menu.view.zoomIn", "Zoom In", "View", null, null,
      Keywords: ["ui scale", "zoom", "bigger"]),
    new("menu.view.zoomOut", "Zoom Out", "View", null, null,
      Keywords: ["ui scale", "zoom", "smaller"]),
    new("menu.view.resetZoom", "Reset Zoom", "View", null, null,
      Keywords: ["ui scale", "zoom", "reset"]),
    new("menu.config.edit", "Edit Config File", "Preferences", null, null,
      Keywords: ["config", "config.ini", "settings file"]),
    new("menu.config.openFolder", "Open Config File Folder", "Preferences", null, null,
      Keywords: ["config", "folder", "reveal"]),
    new("menu.session.closeOthers", "Close Other Sessions", "Session", null, null,
      Keywords: ["sessions", "close"]),
    new("menu.session.addRemoteHost", "Add Remote Host…", "Session", null, null,
      Keywords: ["remote", "host", "ssh"]),
    new("menu.server.restart", "Restart Server…", "Server", null, null,
      Keywords: ["rex server", "restart"]),
    new("menu.server.stop", "Stop Server…", "Server", null, null,
      Keywords: ["rex server", "stop"]),
    new("menu.server.start", "Start Server", "Server", null, null,
      Keywords: ["rex server", "start"]),
  ];

  public static CommandDef? Find(string id) => All.FirstOrDefault(c => c.Id == id);

  public static string[] KeysFor(CommandDef c)
  {
    string? raw = OperatingSystem.IsMacOS() ? c.MacKeys
      : OperatingSystem.IsWindows() && c.WindowsKeys is not null ? c.WindowsKeys
      : c.OtherKeys;
    if (string.IsNullOrWhiteSpace(raw)) return [];
    return raw.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
      .Select(Normalize).Where(k => k.Length > 0).ToArray();
  }

  // 规范按键串：ctrl,alt,shift,cmd 顺序，合并别名。
  public static string Normalize(string chord)
  {
    if (string.IsNullOrWhiteSpace(chord)) return string.Empty;
    var parts = chord.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    bool ctrl = false, alt = false, shift = false, cmd = false;
    var rest = new List<string>();
    foreach (var part in parts)
    {
      switch (part.ToLowerInvariant())
      {
        case "ctrl": case "control": ctrl = true; break;
        case "alt": case "option": alt = true; break;
        case "shift": shift = true; break;
        case "cmd": case "command": case "meta": case "super": case "win": cmd = true; break;
        default: rest.Add(part.ToLowerInvariant()); break;
      }
    }
    if (rest.Count == 0) return string.Empty; // a bare modifier never records
    var sb = new System.Text.StringBuilder();
    if (ctrl) sb.Append("ctrl+");
    if (alt) sb.Append("alt+");
    if (shift) sb.Append("shift+");
    if (cmd) sb.Append("cmd+");
    sb.Append(string.Join("+", rest));
    return sb.ToString();
  }

  public static string ChordOf(PhysicalKey physical, string? logical, KeyModifiers mods)
  {
    var key = KeyName(physical, logical);
    if (key is null) return string.Empty;
    var sb = new System.Text.StringBuilder();
    if ((mods & KeyModifiers.Control) != 0) sb.Append("ctrl+");
    if ((mods & KeyModifiers.Alt) != 0) sb.Append("alt+");
    if ((mods & KeyModifiers.Shift) != 0) sb.Append("shift+");
    if ((mods & KeyModifiers.Meta) != 0) sb.Append("cmd+");
    sb.Append(key);
    return sb.ToString();
  }

  static string? KeyName(PhysicalKey p, string? logical)
  {
    if (p is >= PhysicalKey.KeyA and <= PhysicalKey.KeyZ)
      return ((char)('a' + (p - PhysicalKey.KeyA))).ToString();
    if (p is >= PhysicalKey.Digit0 and <= PhysicalKey.Digit9)
      return ((char)('0' + (p - PhysicalKey.Digit0))).ToString();
    if (p is >= PhysicalKey.F1 and <= PhysicalKey.F12)
      return "f" + (1 + (p - PhysicalKey.F1));
    if (p is >= PhysicalKey.F13 and <= PhysicalKey.F24)
      return "f" + (13 + (p - PhysicalKey.F13));
    string? named = p switch
    {
      PhysicalKey.Comma => ",",
      PhysicalKey.Period => ".",
      PhysicalKey.Slash => "/",
      PhysicalKey.Semicolon => ";",
      PhysicalKey.Quote => "'",
      PhysicalKey.BracketLeft => "[",
      PhysicalKey.BracketRight => "]",
      PhysicalKey.Backslash => "\\",
      PhysicalKey.Minus => "-",
      PhysicalKey.Equal => "=",
      PhysicalKey.Backquote => "`",
      PhysicalKey.Enter or PhysicalKey.NumpadEnter => "enter",
      PhysicalKey.Escape => "escape",
      PhysicalKey.Backspace => "backspace",
      PhysicalKey.Tab => "tab",
      PhysicalKey.Space => "space",
      PhysicalKey.Delete => "delete",
      PhysicalKey.Insert => "insert",
      PhysicalKey.Home => "home",
      PhysicalKey.End => "end",
      PhysicalKey.PageUp => "pageup",
      PhysicalKey.PageDown => "pagedown",
      PhysicalKey.ArrowLeft => "left",
      PhysicalKey.ArrowRight => "right",
      PhysicalKey.ArrowUp => "up",
      PhysicalKey.ArrowDown => "down",
      _ => null,
    };
    if (named is not null) return named;
    if (!string.IsNullOrWhiteSpace(logical) && logical!.Length <= 16)
      return logical.ToLowerInvariant();
    return null;
  }

  public static string Display(string chord)
  {
    var n = Normalize(chord);
    if (n.Length == 0) return "—";
    return string.Join("+", n.Split('+').Select(p => p switch
    {
      "ctrl" => "Ctrl",
      "alt" => "Alt",
      "shift" => "Shift",
      "cmd" => "Cmd",
      _ => p.Length == 1 ? p.ToUpperInvariant() : char.ToUpperInvariant(p[0]) + p[1..],
    }));
  }

  // 命令面板 / 会话切换 / 标签浮窗共用的候选匹配：按空格拆词，每个词都要命中标题、分组、备注、关键字、id 或快捷键之一。
  // 支持本地化文案与按顺序子序列（"tp" → "Type", "gt" → "Go to"），返回 0 表示不命中。
  public static double SearchScore(CommandDef? def, string id, string? query, string language)
  {
    var q = (query ?? string.Empty).Trim();
    if (q.Length == 0) return 1;
    if (def is null) return id.Contains(q, StringComparison.OrdinalIgnoreCase) ? 1 : 0;

    string title = LanguageService.Translate(def.Title, language);
    string group = LanguageService.Translate(def.Group, language);
    string note = def.Note is null ? string.Empty : LanguageService.Translate(def.Note, language);
    var chords = new List<string>();
    foreach (var key in ShortcutStore.EffectiveKeys(def))
    {
      chords.Add(key);
      chords.Add(Display(key));
    }

    double total = 0;
    foreach (var token in q.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
    {
      double score = TokenScore(token, id, def.Title, title, def.Group, group,
        def.Note ?? string.Empty, note, def.Keywords, chords);
      if (score <= 0) return 0;
      total += score;
    }
    return total;
  }

  static double TokenScore(string token, string id, string titleSrc, string title, string groupSrc, string group,
    string noteSrc, string note, string[]? keywords, IReadOnlyList<string> chords)
  {
    if (id.Equals(token, StringComparison.OrdinalIgnoreCase) ||
        titleSrc.Equals(token, StringComparison.OrdinalIgnoreCase) ||
        title.Equals(token, StringComparison.OrdinalIgnoreCase)) return 100;
    double best = Contains(id, token, 80, titleSrc, title, groupSrc, group, noteSrc, note);

    // 快捷键反查：输入 "ctrl+shift+p" 或 "cmd" 能定位到对应命令。
    string normalized = Normalize(token);
    foreach (var chord in chords)
    {
      if (normalized.Length > 0 && chord.Equals(normalized, StringComparison.OrdinalIgnoreCase)) return Math.Max(best, 90);
      if (chord.Contains(token, StringComparison.OrdinalIgnoreCase)) best = Math.Max(best, 75);
    }

    if (keywords is not null)
      foreach (var keyword in keywords)
        if (keyword.Contains(token, StringComparison.OrdinalIgnoreCase)) { best = Math.Max(best, 70); break; }

    if (best > 0) return best;
    return Fuzzy(token, id) ? 50 : 0;
  }

  // 单个词出现在多处时取最相关的得分：精确子串（越靠前越高）> 子序列。
  static double Contains(string id, string token, double baseScore, string titleSrc, string title,
    string groupSrc, string group, string noteSrc, string note)
  {
    double score = 0;
    if (title.Equals(token, StringComparison.OrdinalIgnoreCase)) score = baseScore + 20;
    else if (titleSrc.Equals(token, StringComparison.OrdinalIgnoreCase)) score = baseScore + 20;
    else if (title.StartsWith(token, StringComparison.OrdinalIgnoreCase) ||
             titleSrc.StartsWith(token, StringComparison.OrdinalIgnoreCase))
      score = baseScore + 10;
    else if (title.Contains(token, StringComparison.OrdinalIgnoreCase) ||
             titleSrc.Contains(token, StringComparison.OrdinalIgnoreCase)) score = baseScore;
    else if (group.Contains(token, StringComparison.OrdinalIgnoreCase) ||
             groupSrc.Contains(token, StringComparison.OrdinalIgnoreCase)) score = 40;
    else if (id.Contains(token, StringComparison.OrdinalIgnoreCase)) score = 35;
    else if (note.Contains(token, StringComparison.OrdinalIgnoreCase) ||
             noteSrc.Contains(token, StringComparison.OrdinalIgnoreCase)) score = 20;
    return score;
  }

  // 子序列匹配仍要求足够贴合：优先按词边界起步，避免 "e" 这种短词命中几乎全部命令。
  static bool Fuzzy(string token, string id)
  {
    if (token.Length == 0) return false;
    int at = 0;
    foreach (var ch in id)
    {
      if (at >= token.Length) break;
      if (char.ToLowerInvariant(ch) == char.ToLowerInvariant(token[at])) at++;
    }
    return at >= token.Length;
  }
}

// 用户自定义快捷键：空=默认，"none"=解绑，其余为单条录制按键；
// 先声明的命令优先占用同一按键。
public static class ShortcutStore
{
  public const string Unbound = "none";

  // 设置页录制期间暂停应用快捷键，避免与录制冲突。
  public static bool IsRecording { get; set; }

  public static string Raw(string id) => SettingsStore.GetString("shortcuts." + id);

  public static bool IsUnbound(string id) => Raw(id) == Unbound;

  public static bool IsCustomized(string id) => Raw(id).Length > 0;

  // 动态 shell 命令按当前识别到的 shell 生成，默认按键沿用 ShellOption.Shortcut。
  public static IReadOnlyList<CommandDef> ShellCommands()
  {
    var list = new List<CommandDef>();
    foreach (var shell in ShellCatalog.Available())
      if (!string.IsNullOrEmpty(shell.Id))
        list.Add(new CommandDef(AppMenuActions.Shell(shell.Id),
          "Open New Tab: " + shell.Label, "Shells",
          shell.Shortcut, shell.Shortcut, shell.Shortcut,
          Keywords: ["shell", shell.Label]));
    return list;
  }

  public static CommandDef? FindShellCommand(string id)
  {
    if (!id.StartsWith(AppMenuActions.MenuShellPrefix, StringComparison.Ordinal)) return null;
    foreach (var shell in ShellCommands())
      if (string.Equals(shell.Id, id, StringComparison.Ordinal)) return shell;
    return null;
  }

  public static string TitleOf(string id) => (CommandCatalog.Find(id) ?? FindShellCommand(id))?.Title ?? id;

  public static string[] EffectiveKeys(CommandDef c)
    => IsUnbound(c.Id) ? [] : Raw(c.Id) is { Length: > 0 } s && s != Unbound
      ? [CommandCatalog.Normalize(s)] : CommandCatalog.KeysFor(c);

  public static string[] EffectiveKeys(string id)
  {
    var def = CommandCatalog.Find(id) ?? FindShellCommand(id);
    return def is null ? [] : EffectiveKeys(def);
  }

  public static void Record(string id, string chord)
    => SettingsStore.SetString("shortcuts." + id, CommandCatalog.Normalize(chord));

  public static void Unbind(string id) => SettingsStore.SetString("shortcuts." + id, Unbound);

  public static void Reset(string id) => SettingsStore.ClearOverride("shortcuts." + id);

  public static void ResetAll()
  {
    foreach (var c in CommandCatalog.All)
      SettingsStore.ClearOverride("shortcuts." + c.Id);
    foreach (var c in ShellCommands())
      SettingsStore.ClearOverride("shortcuts." + c.Id);
  }

  // 用户录制优先于默认，即使另一命令的默认项在目录中更靠前；
  // 同一轮遍历中先声明者胜出。
  public static Dictionary<string, string> BuildTable()
  {
    var commands = new List<CommandDef>(CommandCatalog.All.Count + 8);
    commands.AddRange(CommandCatalog.All);
    commands.AddRange(ShellCommands());
    var table = new Dictionary<string, string>(StringComparer.Ordinal);
    foreach (var c in commands)
    {
      if (IsCustomized(c.Id)) continue;
      foreach (var key in CommandCatalog.KeysFor(c))
        if (key.Length > 0 && !table.ContainsKey(key)) table[key] = c.Id;
    }
    var claimed = new HashSet<string>(StringComparer.Ordinal);
    foreach (var c in commands)
    {
      var raw = Raw(c.Id);
      if (raw.Length == 0 || raw == Unbound) continue;
      var key = CommandCatalog.Normalize(raw);
      if (key.Length > 0 && claimed.Add(key)) table[key] = c.Id;
    }
    return table;
  }

  public static string? Resolve(string chord)
  {
    if (IsRecording || string.IsNullOrEmpty(chord)) return null;
    var n = CommandCatalog.Normalize(chord);
    return n.Length == 0 ? null : BuildTable().TryGetValue(n, out var id) ? id : null;
  }

  public static string? FindConflict(string chord, string? exceptId = null)
  {
    var n = CommandCatalog.Normalize(chord);
    if (n.Length == 0) return null;
    foreach (var pair in BuildTable())
      if (pair.Key == n && pair.Value != exceptId) return pair.Value;
    return null;
  }
}
