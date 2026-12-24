using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using AwAUI.Svg;

namespace awaex.Settings;

/// <summary>One shell entry shown in the main menu's "Open New Tab" submenu and the Shells settings page.</summary>
public sealed record ShellOption(
	string Id,
	string Label,
	string Command,
	bool IsAdmin = false,
	string? Shortcut = null,
	SvgDocument? Icon = null,
	string IconKey = "terminal",
	bool IsCustom = false);

/// <summary>
/// Detects shells installed on the current machine and persists the user's shell list and startup
/// command so "Open New Tab" and the Shells settings page share one source of truth.
///
/// On Windows both Windows PowerShell (<c>powershell.exe</c>) and PowerShell 7 (<c>pwsh.exe</c>)
/// are detected independently, together with Command Prompt, WSL and their Admin variants.
/// </summary>
public static class ShellCatalog
{
	public const string EntriesKey = "shells.entries";
	public const string StartupCommandKey = "shells.startup_command";
	public const string DefaultStartupId = "Default";

	static readonly SvgDocument CommandPromptIcon = SettingsIcons.Glyph(
		"<rect x=\"2\" y=\"3\" width=\"20\" height=\"18\" rx=\"2\" fill=\"#181818\" stroke=\"none\"/>" +
		"<path d=\"M6 9l3 3-3 3\" stroke=\"#f5f5f5\"/><path d=\"M12 15h5\" stroke=\"#f5f5f5\"/>");

	static readonly SvgDocument PowerShellIcon = SettingsIcons.Glyph(
		"<rect x=\"2\" y=\"3\" width=\"20\" height=\"18\" rx=\"2\" fill=\"#012456\" stroke=\"none\"/>" +
		"<path d=\"M6 9l3 3-3 3\" stroke=\"#f5f5f5\"/><path d=\"M12 15h5\" stroke=\"#f5f5f5\"/>");

	static readonly SvgDocument WslIcon = SvgDocument.Parse(
		"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"24\" height=\"24\" viewBox=\"0 0 24 24\">" +
		"<ellipse cx=\"12\" cy=\"14\" rx=\"6\" ry=\"7.5\" fill=\"#f5f5f5\"/>" +
		"<ellipse cx=\"12\" cy=\"15.5\" rx=\"4\" ry=\"5.5\" fill=\"#111111\"/>" +
		"<circle cx=\"9.5\" cy=\"11\" r=\"1\" fill=\"#111111\"/><circle cx=\"14.5\" cy=\"11\" r=\"1\" fill=\"#111111\"/>" +
		"<path d=\"M12 13l-2 3h4z\" fill=\"#f59e0b\"/>" +
		"<path d=\"M7 16l-2 2 3 .5M17 16l2 2-3 .5\" fill=\"#f5f5f5\" stroke=\"#f5f5f5\" stroke-width=\"0.8\"/>" +
		"</svg>", null);

	static readonly SvgDocument TerminalIcon = SettingsIcons.Glyph(
		"<rect x=\"2\" y=\"3\" width=\"20\" height=\"18\" rx=\"2\"/>" +
		"<path d=\"M6 9l3 3-3 3\"/><path d=\"M12 15h5\"/>");

	static readonly Dictionary<string, SvgDocument> Icons = new(StringComparer.OrdinalIgnoreCase)
	{
		["cmd"] = CommandPromptIcon,
		["powershell"] = PowerShellIcon,
		["pwsh"] = PowerShellIcon,
		["wsl"] = WslIcon,
		["terminal"] = TerminalIcon,
	};

	static string _cachedRaw = "\u0000";
	static IReadOnlyList<ShellOption> _cached = [];

	/// <summary>Raised when the shell list or startup command changes so open menus can refresh.</summary>
	public static event Action? Changed;

	/// <summary>The effective shell list: user customization if saved, otherwise detected defaults.</summary>
	public static IReadOnlyList<ShellOption> Available()
	{
		string raw = SettingsStore.GetString(EntriesKey, string.Empty);
		if (string.Equals(raw, _cachedRaw, StringComparison.Ordinal)) return _cached;
		var parsed = raw.Length > 0 ? Parse(raw) : null;
		var result = parsed ?? DetectDefaults();
		_cachedRaw = raw;
		_cached = result;
		return result;
	}

	/// <summary>Resolve a shell id (such as <c>cmd</c> or <c>pwsh-admin</c>) to its option.</summary>
	public static ShellOption? Find(string id)
	{
		foreach (var shell in Available())
			if (string.Equals(shell.Id, id, StringComparison.OrdinalIgnoreCase))
				return shell;
		return null;
	}

	/// <summary>Configured shell id for new tabs, or <see cref="DefaultStartupId"/> for the server default.</summary>
	public static string StartupCommand => SettingsStore.GetString(StartupCommandKey, DefaultStartupId);

	public static void SetStartupCommand(string id)
	{
		SettingsStore.SetString(StartupCommandKey,
			string.IsNullOrWhiteSpace(id) ? DefaultStartupId : id);
		Changed?.Invoke();
	}

	/// <summary>Resolve the configured startup shell executable, or null to keep the server default.</summary>
	public static string? ResolveStartupShellPath()
	{
		string id = StartupCommand;
		if (string.IsNullOrWhiteSpace(id) ||
			id.Equals(DefaultStartupId, StringComparison.OrdinalIgnoreCase)) return null;
		var shell = Find(id);
		return shell is { IsAdmin: false } ? shell.Command : null;
	}

	/// <summary>Persist the edited shell list (an empty list intentionally hides all shells).</summary>
	public static void Save(IReadOnlyList<ShellOption> shells)
	{
		_cachedRaw = "\u0000";
		SettingsStore.SetString(EntriesKey, Serialize(shells));
		Changed?.Invoke();
	}

	/// <summary>Restore the detected default shell list and the default startup command.</summary>
	public static void Reset()
	{
		_cachedRaw = "\u0000";
		SettingsStore.SetString(EntriesKey, string.Empty);
		SettingsStore.SetString(StartupCommandKey, DefaultStartupId);
		Changed?.Invoke();
	}

	public static SvgDocument IconFor(string? key) =>
		key is not null && Icons.TryGetValue(key, out var icon) ? icon : TerminalIcon;

	/// <summary>Detect the shells installed on this machine without user customization.</summary>
	public static IReadOnlyList<ShellOption> DetectDefaults() =>
		OperatingSystem.IsWindows() ? WindowsShells() : UnixShells();

	static IReadOnlyList<ShellOption> WindowsShells()
	{
		string system32 = Environment.GetFolderPath(Environment.SpecialFolder.System);
		var list = new List<ShellOption>();
		string cmd = Path.Combine(system32, "cmd.exe");
		string powershell = Path.Combine(system32, "WindowsPowerShell", "v1.0", "powershell.exe");
		string wsl = Path.Combine(system32, "wsl.exe");

		if (File.Exists(cmd))
			list.Add(new ShellOption("cmd", "Command Prompt", cmd, Icon: CommandPromptIcon, IconKey: "cmd"));
		if (File.Exists(powershell))
			list.Add(new ShellOption("powershell", "PowerShell", powershell, Icon: PowerShellIcon, IconKey: "powershell"));
		string? pwsh = FindPwsh();
		if (pwsh is not null)
			list.Add(new ShellOption("pwsh", "PowerShell 7", pwsh, Icon: PowerShellIcon, IconKey: "pwsh"));
		if (File.Exists(wsl))
			list.Add(new ShellOption("wsl", "WSL", wsl, Shortcut: "Ctrl+Alt+W", Icon: WslIcon, IconKey: "wsl"));

		int regularCount = list.Count;
		for (int i = 0; i < regularCount; i++)
		{
			var s = list[i];
			list.Add(s with { Id = s.Id + "-admin", IsAdmin = true, Label = s.Label + " (Admin)", Shortcut = null });
		}
		return list;
	}

	static string? FindPwsh()
	{
		string? onPath = FindOnPath("pwsh.exe");
		if (onPath is not null) return onPath;
		string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
		string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
		string[] candidates =
		[
			Path.Combine(programFiles, "PowerShell", "7", "pwsh.exe"),
			Path.Combine(localAppData, "Programs", "PowerShell", "7", "pwsh.exe"),
		];
		foreach (var candidate in candidates)
			if (File.Exists(candidate)) return candidate;
		return null;
	}

	static IReadOnlyList<ShellOption> UnixShells()
	{
		(string Path, string Label, string Key, string Executable)[] candidates =
		[
			("/bin/zsh", "Zsh", "zsh", "zsh"),
			("/bin/bash", "Bash", "bash", "bash"),
			("/usr/bin/fish", "Fish", "fish", "fish"),
			("/bin/sh", "Shell", "sh", "sh"),
			("/usr/bin/pwsh", "PowerShell 7", "pwsh", "pwsh"),
			("/usr/local/bin/pwsh", "PowerShell 7", "pwsh", "pwsh"),
			("/opt/homebrew/bin/pwsh", "PowerShell 7", "pwsh", "pwsh"),
			("/snap/bin/pwsh", "PowerShell 7", "pwsh", "pwsh"),
			("/usr/bin/nu", "Nushell", "nu", "nu"),
		];
		var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		var list = new List<ShellOption>();
		foreach (var (path, label, key, executable) in candidates)
		{
			string? resolved = File.Exists(path) ? path : FindOnPath(executable);
			if (resolved is null || !seen.Add(key)) continue;
			list.Add(new ShellOption(key, label, resolved, Icon: IconFor(key), IconKey: key));
		}
		if (list.Count == 0)
			list.Add(new ShellOption("sh", "Shell", "/bin/sh", Icon: TerminalIcon, IconKey: "terminal"));
		return list;
	}

	static string? FindOnPath(string fileName)
	{
		string? path = Environment.GetEnvironmentVariable("PATH");
		if (string.IsNullOrEmpty(path)) return null;
		foreach (var dir in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
		{
			try
			{
				string candidate = Path.Combine(dir, fileName);
				if (File.Exists(candidate)) return candidate;
			}
			catch { }
		}
		return null;
	}

	static IReadOnlyList<ShellOption>? Parse(string json)
	{
		try
		{
			using var doc = JsonDocument.Parse(json);
			if (doc.RootElement.ValueKind != JsonValueKind.Array) return null;
			var list = new List<ShellOption>();
			foreach (var item in doc.RootElement.EnumerateArray())
			{
				if (item.ValueKind != JsonValueKind.Object) continue;
				string id = JsonString(item, "id");
				string label = JsonString(item, "label");
				string command = JsonString(item, "command");
				if (id.Length == 0 || command.Length == 0) continue;
				string iconKey = JsonString(item, "icon");
				if (iconKey.Length == 0) iconKey = "terminal";
				bool isAdmin = JsonBool(item, "admin");
				bool isCustom = JsonBool(item, "custom");
				string? shortcut = item.TryGetProperty("shortcut", out var sc) &&
					sc.ValueKind == JsonValueKind.String ? sc.GetString() : null;
				list.Add(new ShellOption(id, label.Length > 0 ? label : id, command,
					isAdmin, shortcut, IconFor(iconKey), iconKey, isCustom));
			}
			return list;
		}
		catch { return null; }
	}

	static string JsonString(JsonElement obj, string name) =>
		obj.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
			? value.GetString() ?? string.Empty : string.Empty;

	static bool JsonBool(JsonElement obj, string name) =>
		obj.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;

	static string Serialize(IReadOnlyList<ShellOption> shells)
	{
		using var stream = new MemoryStream();
		using (var writer = new Utf8JsonWriter(stream))
		{
			writer.WriteStartArray();
			foreach (var shell in shells)
			{
				writer.WriteStartObject();
				writer.WriteString("id", shell.Id);
				writer.WriteString("label", shell.Label);
				writer.WriteString("command", shell.Command);
				writer.WriteBoolean("admin", shell.IsAdmin);
				writer.WriteBoolean("custom", shell.IsCustom);
				if (!string.IsNullOrEmpty(shell.Shortcut))
					writer.WriteString("shortcut", shell.Shortcut);
				writer.WriteString("icon", shell.IconKey);
				writer.WriteEndObject();
			}
			writer.WriteEndArray();
		}
		return Encoding.UTF8.GetString(stream.ToArray());
	}
}
