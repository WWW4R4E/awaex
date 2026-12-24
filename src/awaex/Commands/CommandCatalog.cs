using System;
using System.Collections.Generic;
using System.Linq;
using AwAUI.Platform;
using awaex.Settings;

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
	/// <summary>Group order used by the settings page and the palette.</summary>
	public static IReadOnlyList<string> Groups { get; } =
		["Window", "App", "Session", "Tab", "Pane", "Edit", "Find", "View"];

	public static IReadOnlyList<CommandDef> All { get; } =
	[
		new("window.toggleFullScreen", "Toggle Full Screen", "Window", "ctrl+cmd+f", "f11"),
		new("window.close", "Close Window", "Window", "cmd+w", "ctrl+shift+w"),
		new("app.commandPalette", "Command Palette…", "App", "cmd+shift+p", "ctrl+shift+p"),
		new("app.settings", "Settings…", "App", "cmd+,", "ctrl+,"),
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
		new("pane.splitRight", "Split Right", "Pane", "cmd+d", "ctrl+shift+d"),
		new("pane.splitDown", "Split Down", "Pane", "cmd+shift+d", "ctrl+shift+e"),
		new("pane.splitLeft", "Split Left", "Pane", "cmd+shift+left", "ctrl+shift+left",
			Keywords: ["split left"]),
		new("pane.splitUp", "Split Up", "Pane", "cmd+shift+up", "ctrl+shift+up",
			Keywords: ["split up"]),
		new("pane.splitBestFit", "Split Best Fit", "Pane", "cmd+enter", "ctrl+shift+enter",
			Keywords: ["split best fit", "split auto"]),
		new("pane.focusLeft", "Focus Pane Left", "Pane", "cmd+alt+left", "ctrl+alt+left;alt+left"),
		new("pane.focusRight", "Focus Pane Right", "Pane", "cmd+alt+right", "ctrl+alt+right;alt+right"),
		new("pane.focusUp", "Focus Pane Up", "Pane", "cmd+alt+up", "ctrl+alt+up;alt+up"),
		new("pane.focusDown", "Focus Pane Down", "Pane", "cmd+alt+down", "ctrl+alt+down;alt+down"),
		new("pane.focusNext", "Focus Next Pane", "Pane", "cmd+]", "ctrl+alt+]",
			Keywords: ["next pane", "cycle pane"]),
		new("pane.focusPrevious", "Focus Previous Pane", "Pane", "cmd+[", "ctrl+alt+[",
			Keywords: ["previous pane", "cycle pane"]),
		new("pane.zoom", "Zoom Pane", "Pane", "cmd+alt+z", "ctrl+alt+z",
			Keywords: ["zoom pane", "maximize pane", "fullscreen pane"]),
		new("pane.swapNext", "Swap with Next Pane", "Pane", null, null,
			Keywords: ["swap pane", "exchange pane"]),
		new("pane.moveLeft", "Move Pane Left", "Pane", "cmd+alt+shift+left", "ctrl+alt+shift+left",
			Keywords: ["move pane", "swap pane"]),
		new("pane.moveRight", "Move Pane Right", "Pane", "cmd+alt+shift+right", "ctrl+alt+shift+right",
			Keywords: ["move pane", "swap pane"]),
		new("pane.moveUp", "Move Pane Up", "Pane", "cmd+alt+shift+up", "ctrl+alt+shift+up",
			Keywords: ["move pane", "swap pane"]),
		new("pane.moveDown", "Move Pane Down", "Pane", "cmd+alt+shift+down", "ctrl+alt+shift+down",
			Keywords: ["move pane", "swap pane"]),
		new("pane.closeOthers", "Close Other Panes", "Pane", null, null,
			Keywords: ["close other panes"]),
		new("pane.shrinkWidth", "Shrink Pane Width", "Pane", null, null),
		new("pane.growWidth", "Grow Pane Width", "Pane", null, null),
		new("pane.shrinkHeight", "Shrink Pane Height", "Pane", null, null),
		new("pane.growHeight", "Grow Pane Height", "Pane", null, null),
		new("pane.balance", "Balance Splits", "Pane", null, null,
			Keywords: ["balance", "equalize"]),
		new("pane.float", "Float Pane", "Pane", null, null,
			Keywords: ["float", "floating pane", "detach pane"]),
		new("pane.close", "Close Pane", "Pane", null, null,
			Keywords: ["close pane", "close block"]),
		new("pane.clear", "Clear Terminal", "Pane", null, null,
			Keywords: ["clear", "scrollback"]),
		new("pane.reset", "Reset Terminal", "Pane", null, null,
			Keywords: ["reset terminal"]),
		new("pane.copyId", "Copy Pane ID", "Pane", null, null),
		new("pane.scrollTop", "Scroll to Top", "Pane", "cmd+home", "ctrl+shift+home",
			Keywords: ["scroll top", "history"]),
		new("pane.scrollBottom", "Scroll to Bottom", "Pane", "cmd+end", "ctrl+shift+end",
			Keywords: ["scroll bottom"]),
		new("pane.pageUp", "Scroll Page Up", "Pane", "shift+pageup", "shift+pageup"),
		new("pane.pageDown", "Scroll Page Down", "Pane", "shift+pagedown", "shift+pagedown"),
		new("pane.copy", "Copy", "Edit", "cmd+c", "ctrl+shift+c"),
		new("pane.paste", "Paste", "Edit", "cmd+v", "ctrl+shift+v;shift+insert", "ctrl+v;ctrl+shift+v;shift+insert"),
		new("pane.toggleCompose", "Toggle Paste Buffer", "Edit", "cmd+alt+v", "ctrl+alt+v",
			Keywords: ["compose", "paste buffer", "multi-line paste"]),
		new("pane.selectAll", "Select All in Pane", "Edit", "cmd+a", "ctrl+shift+a",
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
	];

	public static CommandDef? Find(string id) => All.FirstOrDefault(c => c.Id == id);

	/// <summary>Current platform's default chords, split on ';' and normalized.</summary>
	public static string[] KeysFor(CommandDef c)
	{
		string? raw = OperatingSystem.IsMacOS() ? c.MacKeys
			: OperatingSystem.IsWindows() && c.WindowsKeys is not null ? c.WindowsKeys
			: c.OtherKeys;
		if (string.IsNullOrWhiteSpace(raw)) return [];
		return raw.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
			.Select(Normalize).Where(k => k.Length > 0).ToArray();
	}

	/// <summary>Canonical chord: ctrl,alt,shift,cmd then the key; aliases merged.</summary>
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

	/// <summary>Turn an AwAUI key event into the same canonical chord used by the table.</summary>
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

	/// <summary>Human readable chord for the settings page / palette rows.</summary>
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
}

/// <summary>
/// User overrides for the command table: empty = default, "none" = unbound, anything else = a
/// single recorded chord. First command to claim a chord wins.
/// </summary>
public static class ShortcutStore
{
	public const string Unbound = "none";

	/// <summary>True while the shortcuts settings page is recording; app shortcuts stand down.</summary>
	public static bool IsRecording { get; set; }

	public static string Raw(string id) => SettingsStore.GetString("shortcuts." + id, "");

	public static bool IsUnbound(string id) => Raw(id) == Unbound;

	/// <summary>True when the user has recorded or unbound a command (i.e. it is not at its default).</summary>
	public static bool IsCustomized(string id) => Raw(id).Length > 0;

	public static string[] EffectiveKeys(CommandDef c)
		=> IsUnbound(c.Id) ? [] : Raw(c.Id) is { Length: > 0 } s && s != Unbound
			? [CommandCatalog.Normalize(s)] : CommandCatalog.KeysFor(c);

	public static void Record(string id, string chord)
		=> SettingsStore.SetString("shortcuts." + id, CommandCatalog.Normalize(chord));

	public static void Unbind(string id) => SettingsStore.SetString("shortcuts." + id, Unbound);

	public static void Reset(string id) => SettingsStore.SetString("shortcuts." + id, "");

	public static void ResetAll()
	{
		foreach (var c in CommandCatalog.All) Reset(c.Id);
	}

	/// <summary>
	/// chord -> command id. Recorded chords claim their key before defaults, so a user override
	/// always wins even when another command's default appears earlier in the catalog; within
	/// each pass the first command to claim a chord wins.
	/// </summary>
	public static Dictionary<string, string> BuildTable()
	{
		var table = new Dictionary<string, string>(StringComparer.Ordinal);
		foreach (var c in CommandCatalog.All)
		{
			if (IsCustomized(c.Id)) continue;
			foreach (var key in CommandCatalog.KeysFor(c))
				if (key.Length > 0 && !table.ContainsKey(key)) table[key] = c.Id;
		}
		var claimed = new HashSet<string>(StringComparer.Ordinal);
		foreach (var c in CommandCatalog.All)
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

	/// <summary>Which command already owns a chord (for conflict hints during recording).</summary>
	public static string? FindConflict(string chord, string? exceptId = null)
	{
		var n = CommandCatalog.Normalize(chord);
		if (n.Length == 0) return null;
		foreach (var pair in BuildTable())
			if (pair.Key == n && pair.Value != exceptId) return pair.Value;
		return null;
	}
}
