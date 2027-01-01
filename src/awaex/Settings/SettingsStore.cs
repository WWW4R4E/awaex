using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using AwAUI.Platform;

namespace awaex.Settings;

// 唯一配置源：内存缓存 + 平台配置目录下的 config.ini；默认值来自内嵌 default_config.ini，用户文件只存覆盖项。
// 旧 settings.json 与 preferences.json 仅一次性导入，不会回写。
public static class SettingsStore
{
  const string FileName = "config.ini";
  const string LegacyFileName = "settings.json";
  const string DefaultsResourceName = "awaex.Settings.default_config.ini";
  const string FilePathEnvVar = "AWAEX_SETTINGS_PATH";
  static readonly Dictionary<string, object> Values = new(StringComparer.Ordinal);
  static readonly Lazy<Dictionary<string, object>> Defaults = new(LoadDefaults);
  static bool _loaded;
  static string? _filePath;
  // 上次写出的内容快照，用于识别外部改过的键。
  static Dictionary<string, object>? _lastWritten;

  // 值变更后触发，供菜单、其它窗口或设置页同步已挂载 UI。
  public static event Action<string>? Changed;

  // 由 SettingsPage.OnMount / MainPage.OnMount 从 Component.Platform 注入。
  public static PlatformServices? Platform { get; set; }

  public static string FilePath => GetFilePath();

  public static bool GetBool(string key)
  {
    EnsureLoaded();
    if (Values.TryGetValue(key, out var cached)) return cached is bool b && b;
    if (Defaults.Value.TryGetValue(key, out var fallback)) return fallback is bool d && d;
    return false;
  }

  public static double GetDouble(string key)
  {
    EnsureLoaded();
    if (Values.TryGetValue(key, out var cached)) return cached is double d ? d : 0;
    if (Defaults.Value.TryGetValue(key, out var fallback)) return fallback is double d ? d : 0;
    return 0;
  }

  public static string GetString(string key)
  {
    EnsureLoaded();
    if (Values.TryGetValue(key, out var cached)) return Stringify(cached);
    if (Defaults.Value.TryGetValue(key, out var fallback)) return Stringify(fallback);
    return string.Empty;
  }

  // 判断用户配置文件是否显式覆盖了该键（不含内嵌默认值）。
  public static bool HasOverride(string key)
  {
    EnsureLoaded();
    return Values.ContainsKey(key);
  }

  public static void SetBool(string key, bool value) => Set(key, value);

  public static void SetDouble(string key, double value) => Set(key, value);

  public static void SetString(string key, string value) => Set(key, value);

  // 重新读取配置文件（外部钩子改写后由 ConfigWatcher 调用）；有变化的键逐一声明。
  public static void Reload()
  {
    EnsureLoaded();
    var fresh = new Dictionary<string, object>(StringComparer.Ordinal);
    try
    {
      if (File.Exists(GetFilePath()))
        ParseIni(File.ReadAllText(GetFilePath(), Encoding.UTF8), fresh);
    }
    catch { return; }

    var changed = new List<string>();
    foreach (var key in Values.Keys)
      if (!fresh.ContainsKey(key)) changed.Add(key);
    foreach (var (key, value) in fresh)
      if (!Values.TryGetValue(key, out var old) || !Equals(old, value) || old.GetType() != value.GetType())
        changed.Add(key);

    Values.Clear();
    foreach (var (key, value) in fresh) Values[key] = value;
    // Reload 后内存已与磁盘一致，快照更新为外部内容，避免下次 WriteFile 把这次外部改动当成本地值。
    _lastWritten = new Dictionary<string, object>(Values);
    foreach (var key in changed) Changed?.Invoke(key);
  }

  // 删除用户覆盖项，让设置回落到内嵌默认值，避免把空覆盖写进 config.ini。
  public static bool ClearOverride(string key)
  {
    EnsureLoaded();
    if (!Values.Remove(key)) return false;
    WriteFile();
    Changed?.Invoke(key);
    return true;
  }

  public static string Format(double value, string format = "0.00") => value.ToString(format);

  static string Stringify(object value) => value switch
  {
    string s => s,
    bool b => b ? "true" : "false",
    double d => d.ToString("R", CultureInfo.InvariantCulture),
    _ => string.Empty,
  };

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
    bool existed = File.Exists(path);
    if (existed)
    {
      try
      {
        ParseIni(File.ReadAllText(path, Encoding.UTF8), Values);
      }
      catch { }
    }
    else
    {
      ImportLegacySettingsJson(path);
    }

    // One-time migration from legacy platform preference stores. Values already present in the
    // unified file always win; the merged result is written back so migration runs only once.
    bool imported = ImportLegacyPreferences();
    if (!existed || imported) WriteFile();
    // 启动时磁盘内容即视为已同步状态，这样第一次 Reload 只报外部改动。
    _lastWritten ??= new Dictionary<string, object>(Values);
  }

  static void ImportLegacySettingsJson(string configPath)
  {
    try
    {
      var dir = Path.GetDirectoryName(configPath);
      if (string.IsNullOrEmpty(dir)) return;
      var legacyPath = Path.Combine(dir, LegacyFileName);
      if (!File.Exists(legacyPath)) return;
      using var doc = JsonDocument.Parse(File.ReadAllBytes(legacyPath));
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
    catch { }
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
      // 写前先读磁盘：外部钩子可能改过文件，磁盘与上次写出结果不同时以磁盘值为准，
      // 避免应用内改一个设置把钩子的修改覆盖掉。
      MergeExternalEdits(path);
      var keys = new List<string>(Values.Keys);
      keys.Sort(StringComparer.Ordinal);
      var text = new StringBuilder();
      text.Append("# awaex user settings (overrides default_config.ini)\n");
      string section = string.Empty;
      bool first = true;
      foreach (var key in keys)
      {
        int dot = key.IndexOf('.');
        var keySection = dot > 0 ? key[..dot] : string.Empty;
        var keyName = dot > 0 ? key[(dot + 1)..] : key;
        if (first || keySection != section)
        {
          if (!first) text.Append('\n');
          text.Append('[').Append(keySection).Append("]\n");
          section = keySection;
          first = false;
        }
        text.Append(keyName).Append(" = ").Append(FormatValue(Values[key])).Append('\n');
      }
      File.WriteAllText(path, text.ToString(), new UTF8Encoding(false));
      _lastWritten = new Dictionary<string, object>(Values);
    }
    catch { }
  }

  // 磁盘上的用户键若与内存里不同（外部改过），把磁盘值并回内存；
  // 仅当磁盘内容与上次写出的一致（即只是我们自己写的）才什么都不做。
  static void MergeExternalEdits(string path)
  {
    if (!File.Exists(path)) return;
    try
    {
      var disk = new Dictionary<string, object>(StringComparer.Ordinal);
      ParseIni(File.ReadAllText(path, Encoding.UTF8), disk);
      if (_lastWritten is null)
      {
        // 首次写入（如迁移后写回）不做覆盖，直接用当前内存值。
        return;
      }
      foreach (var (key, value) in disk)
      {
        if (_lastWritten.TryGetValue(key, out var written) && Equals(written, value)) continue;
        Values[key] = value;
      }
      // 外部删除的键也从内存移除，否则下次写出又把旧值补回去。
      foreach (var key in _lastWritten.Keys)
        if (!disk.ContainsKey(key)) Values.Remove(key);
    }
    catch { }
  }

  static string FormatValue(object value) => value switch
  {
    bool b => b ? "true" : "false",
    double d => d.ToString("R", CultureInfo.InvariantCulture),
    string s => FormatString(s),
    _ => string.Empty,
  };

  static string FormatString(string value)
  {
    if (value.Length == 0) return "\"\"";
    bool needsQuotes =
      value.Trim().Length != value.Length ||
      value[0] == '"' ||
      value.IndexOf('#') >= 0 ||
      value.IndexOf('\n') >= 0 ||
      value.IndexOf('\r') >= 0 ||
      value.Equals("true", StringComparison.OrdinalIgnoreCase) ||
      value.Equals("false", StringComparison.OrdinalIgnoreCase) ||
      double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out _);
    if (!needsQuotes) return value;
    var sb = new StringBuilder(value.Length + 2);
    sb.Append('"');
    foreach (var c in value)
    {
      switch (c)
      {
        case '\\': sb.Append("\\\\"); break;
        case '"': sb.Append("\\\""); break;
        case '\n': sb.Append("\\n"); break;
        case '\r': sb.Append("\\r"); break;
        case '\t': sb.Append("\\t"); break;
        default: sb.Append(c); break;
      }
    }
    sb.Append('"');
    return sb.ToString();
  }

  static Dictionary<string, object> LoadDefaults()
  {
    var defaults = new Dictionary<string, object>(StringComparer.Ordinal);
    try
    {
      using var stream = typeof(SettingsStore).Assembly.GetManifestResourceStream(DefaultsResourceName)
        ?? throw new InvalidOperationException($"Missing embedded settings defaults: {DefaultsResourceName}");
      using var reader = new StreamReader(stream, Encoding.UTF8);
      ParseIni(reader.ReadToEnd(), defaults);
    }
    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException)
    {
      throw new InvalidOperationException($"Failed to load embedded settings defaults: {DefaultsResourceName}", ex);
    }
    return defaults;
  }

  static void ParseIni(string text, Dictionary<string, object> target)
  {
    string section = string.Empty;
    if (text.Length > 0 && text[0] == '\uFEFF') text = text[1..];
    using var reader = new StringReader(text);
    string? line;
    while ((line = reader.ReadLine()) is not null)
    {
      var trimmed = line.Trim();
      if (trimmed.Length == 0 || trimmed[0] == '#' || trimmed[0] == ';') continue;
      if (trimmed[0] == '[')
      {
        int close = trimmed.IndexOf(']');
        if (close > 0)
        {
          var name = trimmed[1..close].Trim();
          section = name.Length == 0 || name == "*" ? string.Empty : name + ".";
          continue;
        }
      }
      int eq = trimmed.IndexOf('=');
      if (eq <= 0) continue;
      var key = trimmed[..eq].Trim();
      if (key.Length == 0) continue;
      var raw = trimmed[(eq + 1)..].Trim();
      target[section + key] = ParseValue(raw);
    }
  }

  static object ParseValue(string raw)
  {
    if (raw.Length > 0 && raw[0] == '"')
    {
      var (quoted, closed) = ParseQuoted(raw);
      return closed ? quoted : quoted.TrimEnd();
    }
    if (raw.Length >= 2 && raw[0] == '\'' && raw[^1] == '\'') return raw[1..^1];

    // Strip an inline comment: '#' at the start followed by whitespace, or preceded by whitespace.
    // This keeps hex colors such as #60A5FA intact.
    int comment = -1;
    for (int i = 0; i < raw.Length; i++)
    {
      if (raw[i] != '#') continue;
      bool atStart = i == 0 && (raw.Length == 1 || char.IsWhiteSpace(raw[1]));
      bool afterSpace = i > 0 && char.IsWhiteSpace(raw[i - 1]);
      if (atStart || afterSpace) { comment = i; break; }
    }
    if (comment >= 0) raw = raw[..comment].TrimEnd();
    if (raw.Length == 0) return string.Empty;
    if (raw.Equals("true", StringComparison.OrdinalIgnoreCase)) return true;
    if (raw.Equals("false", StringComparison.OrdinalIgnoreCase)) return false;
    if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) return d;
    return raw;
  }

  static (string Value, bool Closed) ParseQuoted(string raw)
  {
    var sb = new StringBuilder(raw.Length);
    for (int i = 1; i < raw.Length; i++)
    {
      char c = raw[i];
      if (c == '\\' && i + 1 < raw.Length)
      {
        char next = raw[i + 1];
        sb.Append(next switch
        {
          'n' => '\n',
          'r' => '\r',
          't' => '\t',
          '"' => '"',
          '\\' => '\\',
          _ => next,
        });
        i++;
        continue;
      }
      if (c == '"') return (sb.ToString(), true);
      sb.Append(c);
    }
    return (sb.ToString(), false);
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
