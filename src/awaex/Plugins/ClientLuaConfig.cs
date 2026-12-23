using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using awaex.Settings;

namespace awaex.Plugins;

/// <summary>
/// Resolves the config directory and reads the user's <c>init.lua</c> (plus optional
/// <c>plugins/*.lua</c> files) so the main window can send them to Rex via
/// <c>client.set_script</c>.
/// </summary>
public static class ClientLuaConfig
{
	public const string AppDirectoryName = "awaex";
	public const string InitFileName = "init.lua";
	public const string PluginsDirectoryName = "plugins";

	/// <summary>
	/// Settings ▸ Plugins ▸ Plugin directory overrides the config directory when non-empty;
	/// otherwise use the platform config folder (already including the app folder) with a
	/// <c>~/.config/awaex</c> fallback.
	/// </summary>
	public static string ResolveConfigDirectory()
	{
		string configured = string.Empty;
		try { configured = SettingsStore.GetString("plugins.dir", string.Empty) ?? string.Empty; }
		catch { }

		if (!string.IsNullOrWhiteSpace(configured))
			return ExpandHome(configured.Trim());

		string? config = null;
		try { config = SettingsStore.Platform?.Paths.Config; }
		catch { }

		if (string.IsNullOrWhiteSpace(config))
			return Path.Combine(DefaultConfigRoot(), AppDirectoryName);

		config = config!.Trim();
		try
		{
			var trimmed = config.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
			var leaf = Path.GetFileName(trimmed);
			if (string.Equals(leaf, AppDirectoryName, StringComparison.OrdinalIgnoreCase))
				return config;

			// The desktop entry assembly is "awaex.Desktop", which makes AppPaths.Config point
			// at ~/.config/awaex.Desktop; the documented config directory is ~/.config/awaex.
			if (leaf.StartsWith(AppDirectoryName + ".", StringComparison.OrdinalIgnoreCase)
				|| leaf.StartsWith(AppDirectoryName + "-", StringComparison.OrdinalIgnoreCase))
			{
				var parent = Path.GetDirectoryName(trimmed);
				if (!string.IsNullOrEmpty(parent))
					return Path.Combine(parent, AppDirectoryName);
			}
		}
		catch { }
		return config;
	}

	/// <summary>Platform-specific default plugins directory for the settings UI.</summary>
	public static string DefaultPluginsDirectory() => Path.Combine(ResolveConfigDirectory(), PluginsDirectoryName);

	/// <summary>Absolute path of the init.lua file (or the explicit .lua override path).</summary>
	public static string ResolveInitLuaPath()
	{
		var directory = ResolveConfigDirectory();
		if (LooksLikeLuaFile(directory)) return directory;
		return Path.Combine(directory, InitFileName);
	}

	/// <summary>
	/// Read all scripts to send to Rex. Disabled plugins or a missing init.lua produce an
	/// empty list. Errors are reported through <paramref name="error"/> and never thrown.
	/// </summary>
	public static IReadOnlyList<ClientScript> LoadScripts() => LoadScripts(out _);

	public static IReadOnlyList<ClientScript> LoadScripts(out string? error)
	{
		error = null;
		var scripts = new List<ClientScript>();
		try
		{
			bool enabled = true;
			try { enabled = SettingsStore.GetBool("plugins.enabled", true); }
			catch { }
			if (!enabled) return scripts;

			var directory = ResolveConfigDirectory();
			if (string.IsNullOrWhiteSpace(directory)) return scripts;

			string initPath;
			string? pluginsDirectory = null;
			if (LooksLikeLuaFile(directory))
			{
				initPath = directory;
			}
			else
			{
				initPath = Path.Combine(directory, InitFileName);
				pluginsDirectory = Path.Combine(directory, PluginsDirectoryName);
			}

			if (File.Exists(initPath))
			{
				var source = ReadText(initPath, ref error);
				if (source is not null)
					scripts.Add(new ClientScript(InitFileName, source));
			}

			if (pluginsDirectory is not null && Directory.Exists(pluginsDirectory))
			{
				string[] files;
				try { files = Directory.GetFiles(pluginsDirectory, "*.lua", SearchOption.TopDirectoryOnly); }
				catch (Exception ex)
				{
					error = AppendError(error, ex.Message);
					files = Array.Empty<string>();
				}
				Array.Sort(files, StringComparer.Ordinal);
				foreach (var file in files)
				{
					var source = ReadText(file, ref error);
					if (source is null) continue;
					var name = PluginsDirectoryName + "/" + Path.GetFileName(file);
					scripts.Add(new ClientScript(name, source));
				}
			}
		}
		catch (Exception ex)
		{
			error = AppendError(error, ex.Message);
		}
		return scripts;
	}

	public static string ExpandHome(string path)
	{
		if (string.IsNullOrWhiteSpace(path)) return path;
		var trimmed = path.Trim();
		if (trimmed == "~") return HomeDirectory();
		if (trimmed.StartsWith("~/", StringComparison.Ordinal)
			|| trimmed.StartsWith("~\\", StringComparison.Ordinal))
		{
			var home = HomeDirectory();
			if (home.Length > 0)
				return Path.Combine(home, trimmed.Substring(2));
		}
		return trimmed;
	}

	static bool LooksLikeLuaFile(string path) =>
		path.EndsWith(".lua", StringComparison.OrdinalIgnoreCase) && File.Exists(path);

	static string? ReadText(string path, ref string? error)
	{
		try
		{
			return File.ReadAllText(path);
		}
		catch (Exception ex)
		{
			error = AppendError(error, ex.Message);
			return null;
		}
	}

	static string AppendError(string? current, string message) =>
		string.IsNullOrWhiteSpace(current) ? message : current + "; " + message;

	static string HomeDirectory()
	{
		try
		{
			var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
			if (!string.IsNullOrWhiteSpace(home)) return home;
		}
		catch { }
		var env = Environment.GetEnvironmentVariable("HOME");
		if (!string.IsNullOrWhiteSpace(env)) return env!;
		try { return Environment.GetFolderPath(Environment.SpecialFolder.Personal) ?? string.Empty; }
		catch { return string.Empty; }
	}

	static string DefaultConfigRoot()
	{
		try
		{
			if (OperatingSystem.IsWindows())
			{
				var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
				if (!string.IsNullOrWhiteSpace(appData)) return appData;
			}
			else if (OperatingSystem.IsMacOS())
			{
				var home = HomeDirectory();
				if (home.Length > 0) return Path.Combine(home, "Library", "Application Support");
			}
			else
			{
				var xdg = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
				if (!string.IsNullOrWhiteSpace(xdg)) return xdg!;
				var home = HomeDirectory();
				if (home.Length > 0) return Path.Combine(home, ".config");
			}
			var fallback = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
			if (!string.IsNullOrWhiteSpace(fallback)) return fallback;
		}
		catch { }
		return Path.GetTempPath();
	}
}
