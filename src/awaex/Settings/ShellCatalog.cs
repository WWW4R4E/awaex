using System;
using System.Collections.Generic;
using System.IO;
using AwAUI.Svg;

namespace awaex.Settings;

/// <summary>One shell entry shown in the main menu's "Open New Tab" submenu.</summary>
public sealed record ShellOption(
	string Id,
	string Label,
	string Command,
	bool IsAdmin = false,
	string? Shortcut = null,
	SvgDocument? Icon = null);

/// <summary>
/// Detects shells installed on the current machine so "Open New Tab" lists only what this
/// environment actually has (Command Prompt / PowerShell / WSL and their Admin variants on
/// Windows, installed POSIX shells elsewhere).
/// </summary>
public static class ShellCatalog
{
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

	public static IReadOnlyList<ShellOption> Available()
	{
		if (OperatingSystem.IsWindows()) return WindowsShells();
		return UnixShells();
	}

	/// <summary>Resolve a menu shell id (such as <c>cmd</c> or <c>wsl-admin</c>) to its option.</summary>
	public static ShellOption? Find(string id)
	{
		foreach (var shell in Available())
			if (string.Equals(shell.Id, id, StringComparison.OrdinalIgnoreCase))
				return shell;
		return null;
	}

	static IReadOnlyList<ShellOption> WindowsShells()
	{
		string system32 = Environment.GetFolderPath(Environment.SpecialFolder.System);
		var list = new List<ShellOption>();
		string cmd = Path.Combine(system32, "cmd.exe");
		string powershell = Path.Combine(system32, "WindowsPowerShell", "v1.0", "powershell.exe");
		string wsl = Path.Combine(system32, "wsl.exe");

		if (File.Exists(cmd))
		{
			list.Add(new ShellOption("cmd", "Command Prompt", cmd, Icon: CommandPromptIcon));
		}
		string? pwsh = File.Exists(powershell) ? powershell : FindOnPath("pwsh.exe");
		if (pwsh is not null)
		{
			list.Add(new ShellOption("powershell", "PowerShell", pwsh, Icon: PowerShellIcon));
		}
		if (File.Exists(wsl))
		{
			list.Add(new ShellOption("wsl", "WSL", wsl, Shortcut: "Ctrl+Alt+W", Icon: WslIcon));
		}

		int regularCount = list.Count;
		for (int i = 0; i < regularCount; i++)
		{
			var s = list[i];
			list.Add(s with { Id = s.Id + "-admin", IsAdmin = true, Label = s.Label + " (Admin)", Shortcut = null });
		}
		return list;
	}

	static IReadOnlyList<ShellOption> UnixShells()
	{
		(string Path, string Label, string IconKey)[] candidates =
		[
			("/bin/zsh", "Zsh", "zsh"),
			("/bin/bash", "Bash", "bash"),
			("/usr/bin/fish", "Fish", "fish"),
			("/bin/sh", "Shell", "sh"),
			("/usr/bin/pwsh", "PowerShell", "pwsh"),
			("/usr/local/bin/pwsh", "PowerShell", "pwsh"),
			("/usr/bin/nu", "Nushell", "nu"),
		];
		var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		var list = new List<ShellOption>();
		foreach (var (path, label, key) in candidates)
		{
			if (!File.Exists(path) || !seen.Add(key)) continue;
			list.Add(new ShellOption(key, label, path, Icon: TerminalIcon));
		}
		if (list.Count == 0)
			list.Add(new ShellOption("sh", "Shell", "/bin/sh", Icon: TerminalIcon));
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
}
