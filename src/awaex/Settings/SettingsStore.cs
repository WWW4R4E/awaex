using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using AwAUI.Platform;

namespace awaex.Settings;

/// <summary>
/// Single-source-of-truth settings store for awaex: an in-memory cache backed by ONE JSON file
/// (<c>settings.json</c> under the platform config directory).
///
/// All settings pages, language selection, shortcuts, server options and terminal preferences go
/// through this store. Legacy <c>preferences.json</c> files are imported once on first load;
/// nothing is ever written back to them.
/// </summary>
public static class SettingsStore
{
	const string FileName = "settings.json";
	const string FilePathEnvVar = "AWAEX_SETTINGS_PATH";
	static readonly Dictionary<string, object> Values = new(StringComparer.Ordinal);
	static bool _loaded;
	static string? _filePath;

	/// <summary>Raised after a value changes, so already-mounted UI can stay in sync with
	/// changes made from menus, other windows or other settings pages.</summary>
	public static event Action<string>? Changed;

	/// <summary>Set by SettingsPage.OnMount / MainPage.OnMount from the non-null Component.Platform.</summary>
	public static PlatformServices? Platform { get; set; }

	/// <summary>Path of the single unified settings file.</summary>
	public static string FilePath => GetFilePath();

	public static bool GetBool(string key, bool fallback = false)
	{
		EnsureLoaded();
		return Values.TryGetValue(key, out var cached) && cached is bool b ? b : fallback;
	}

	public static double GetDouble(string key, double fallback = 0)
	{
		EnsureLoaded();
		return Values.TryGetValue(key, out var cached) && cached is double d ? d : fallback;
	}

	public static string GetString(string key, string fallback = "")
	{
		EnsureLoaded();
		return Values.TryGetValue(key, out var cached) && cached is string s ? s : fallback;
	}

	public static void SetBool(string key, bool value) => Set(key, value);

	public static void SetDouble(string key, double value) => Set(key, value);

	public static void SetString(string key, string value) => Set(key, value);

	/// <summary>Convenience formatter for slider value labels.</summary>
	public static string Format(double value, string format = "0.00") => value.ToString(format);

	static void Set(string key, object value)
	{
		EnsureLoaded();
		Values[key] = value;
		WriteFile();
		Changed?.Invoke(key);
	}

	static void EnsureLoaded()
	{
		if (_loaded) return;
		_loaded = true;
		var path = GetFilePath();
		bool existed = false;
		try
		{
			if (File.Exists(path))
			{
				existed = true;
				using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
				foreach (var prop in doc.RootElement.EnumerateObject())
				{
					switch (prop.Value.ValueKind)
					{
						case JsonValueKind.True:
						case JsonValueKind.False:
							Values[prop.Name] = prop.Value.GetBoolean();
							break;
						case JsonValueKind.Number:
							if (prop.Value.TryGetDouble(out var d)) Values[prop.Name] = d;
							break;
						case JsonValueKind.String:
							Values[prop.Name] = prop.Value.GetString() ?? string.Empty;
							break;
					}
				}
			}
		}
		catch { }

		// One-time migration from legacy platform preference stores. Values already present in the
		// unified file always win; the merged result is written back so migration runs only once.
		bool imported = ImportLegacyPreferences();
		if (!existed || imported) WriteFile();
	}

	static bool ImportLegacyPreferences()
	{
		string? appName = null;
		try { appName = Path.GetFileNameWithoutExtension(Environment.ProcessPath); }
		catch { }
		if (string.IsNullOrWhiteSpace(appName)) appName = "awaex.Desktop";
		var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
		if (string.IsNullOrWhiteSpace(local)) return false;

		bool imported = ImportLegacyFile(Path.Combine(local, appName, "preferences.json"));
		imported |= ImportLegacyFile(Path.Combine(local, appName, "awaex", "preferences.json"));
		return imported;
	}

	static bool ImportLegacyFile(string path)
	{
		if (!File.Exists(path)) return false;
		bool imported = false;
		try
		{
			using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
			foreach (var prop in doc.RootElement.EnumerateObject())
			{
				if (prop.Value.ValueKind != JsonValueKind.String) continue;
				var raw = prop.Value.GetString();
				if (string.IsNullOrEmpty(raw)) continue;
				var key = MapLegacyKey(prop.Name);
				if (key is null || Values.ContainsKey(key)) continue;
				Values[key] = ParseLegacyValue(raw);
				imported = true;
			}
		}
		catch { }
		return imported;
	}

	static string? MapLegacyKey(string key) => key switch
	{
		"awaex.font_family" or "font_family" => "terminal.font_family",
		"awaex.font_size" or "font_size" => "terminal.font_size_px",
		"awaex.line_height" or "line_height" => "terminal.line_height",
		"awaex.dark" or "dark" => "themes.dark",
		"awaex.endpoint" or "endpoint" => "server.endpoint",
		_ when key.StartsWith("awaex.setting.", StringComparison.Ordinal) =>
			key["awaex.setting.".Length..],
		_ => null,
	};

	static object ParseLegacyValue(string raw)
	{
		if (raw.Equals("true", StringComparison.OrdinalIgnoreCase)) return true;
		if (raw.Equals("false", StringComparison.OrdinalIgnoreCase)) return false;
		if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) return d;
		return raw;
	}

	static void WriteFile()
	{
		try
		{
			var path = GetFilePath();
			var dir = Path.GetDirectoryName(path);
			if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
			using var stream = new MemoryStream();
			using (var writer = new Utf8JsonWriter(stream))
			{
				writer.WriteStartObject();
				foreach (var pair in Values)
				{
					switch (pair.Value)
					{
						case bool b: writer.WriteBoolean(pair.Key, b); break;
						case double d: writer.WriteNumber(pair.Key, d); break;
						case string s: writer.WriteString(pair.Key, s); break;
					}
				}
				writer.WriteEndObject();
			}
			File.WriteAllBytes(path, stream.ToArray());
		}
		catch { }
	}

	static string GetFilePath()
	{
		if (_filePath is not null) return _filePath;
		// Test runs point this at a temporary file so they never overwrite the user's real settings.
		string? overridePath = null;
		try { overridePath = Environment.GetEnvironmentVariable(FilePathEnvVar); } catch { }
		if (!string.IsNullOrWhiteSpace(overridePath))
		{
			_filePath = overridePath!;
			return _filePath;
		}
		string? baseDir = null;
		try { baseDir = Platform?.Paths.Config; } catch { }
		if (string.IsNullOrWhiteSpace(baseDir))
		{
			try { baseDir = Platform?.Paths.AppData; } catch { }
		}
		if (string.IsNullOrWhiteSpace(baseDir))
		{
			try { baseDir = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData); } catch { }
		}
		if (string.IsNullOrWhiteSpace(baseDir)) baseDir = Path.GetTempPath();
		_filePath = Path.Combine(baseDir, "awaex", FileName);
		return _filePath;
	}
}
