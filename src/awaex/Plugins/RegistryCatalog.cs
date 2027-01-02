using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using awaex.Settings;

namespace awaex.Plugins;

// rex-plugin-registry 的一条插件记录（registry.json），只读展示字段。
public sealed record RegistryPlugin(
  string Id,
  string Name,
  string Description,
  string Type,
  IReadOnlyList<string> Tags,
  IReadOnlyList<string> Platforms,
  string Repository,
  int Stars,
  string? AddedAt,
  bool Rexpkg)
{
  public bool SupportsLinux => Platforms.Count == 0 || Contains(Platforms, "linux");
  public bool SupportsCurrentPlatform => Platforms.Count == 0 || Contains(Platforms, CurrentPlatform);
  public string InstallCommand => $"git clone {Repository} ~/.config/rex/plugins/{Id}";

  public static string CurrentPlatform =>
    OperatingSystem.IsMacOS() ? "macos"
    : OperatingSystem.IsWindows() ? "windows"
    : "linux";

  static bool Contains(IReadOnlyList<string> list, string value)
  {
    for (int i = 0; i < list.Count; i++)
      if (string.Equals(list[i], value, StringComparison.OrdinalIgnoreCase)) return true;
    return false;
  }
}

public sealed record RegistryIndex(
  IReadOnlyList<RegistryPlugin> Plugins,
  DateTimeOffset? GeneratedAt,
  string? SourceError);

// 拉取并解析社区 rex-plugin-registry 的 registry.json；结果缓存到磁盘，
// 网络失败时回退缓存。只用 JsonDocument，不用反射，NativeAOT 安全。
public static class RegistryCatalog
{
  public const string RegistryUrl = "https://bedirhangull.github.io/rex-plugin-registry/registry.json";
  static readonly TimeSpan FetchTimeout = TimeSpan.FromSeconds(12);

  static IReadOnlyList<RegistryPlugin>? _plugins;
  static DateTimeOffset? _generatedAt;
  static string? _lastError;

  public static IReadOnlyList<RegistryPlugin> Plugins => _plugins ?? Array.Empty<RegistryPlugin>();
  public static DateTimeOffset? GeneratedAt => _generatedAt;
  public static string? LastError => _lastError;

  public static event Action? Changed;

  // 先回内存，再试网络（成功则写缓存），最后回退磁盘缓存。
  public static async Task<IReadOnlyList<RegistryPlugin>> LoadAsync(CancellationToken ct = default)
  {
    if (_plugins is { Count: > 0 } && string.IsNullOrEmpty(_lastError))
      return _plugins;

    string cachePath = CachePath();
    try
    {
      string json = await FetchAsync(ct).ConfigureAwait(false);
      var plugins = Parse(json, out var generatedAt);
      if (plugins.Count > 0)
      {
        Publish(plugins, generatedAt, null);
        TryWriteCache(cachePath, json);
        return plugins;
      }
      _lastError = "Registry index was empty or unreadable.";
    }
    catch (OperationCanceledException)
    {
      throw;
    }
    catch (Exception ex)
    {
      _lastError = ex.Message;
    }

    // 网络失败时用缓存兜底。
    var cached = TryReadCache(cachePath);
    if (cached is not null)
    {
      var plugins = Parse(cached, out var generatedAt);
      if (plugins.Count > 0)
      {
        Publish(plugins, generatedAt, _lastError);
        return plugins;
      }
    }
    Publish(Array.Empty<RegistryPlugin>(), null, _lastError);
    return Array.Empty<RegistryPlugin>();
  }

  public static IReadOnlyList<RegistryPlugin> Parse(string json, out DateTimeOffset? generatedAt)
  {
    generatedAt = null;
    var list = new List<RegistryPlugin>();
    if (string.IsNullOrWhiteSpace(json)) return list;
    try
    {
      using var doc = JsonDocument.Parse(json);
      var root = doc.RootElement;
      if (root.ValueKind != JsonValueKind.Object) return list;
      if (root.TryGetProperty("generatedAt", out var gen) && gen.ValueKind == JsonValueKind.String
        && DateTimeOffset.TryParse(gen.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var when))
        generatedAt = when;

      if (!root.TryGetProperty("plugins", out var arr) || arr.ValueKind != JsonValueKind.Array)
        return list;

      foreach (var item in arr.EnumerateArray())
      {
        if (item.ValueKind != JsonValueKind.Object) continue;
        var id = ReadString(item, "id");
        if (string.IsNullOrWhiteSpace(id)) continue;
        var tags = ReadArray(item, "tags");
        var platforms = ReadArray(item, "platforms");
        list.Add(new RegistryPlugin(
          id!,
          ReadString(item, "name") ?? id!,
          ReadString(item, "description") ?? string.Empty,
          ReadString(item, "type") ?? string.Empty,
          tags,
          platforms,
          ReadString(item, "repository") ?? string.Empty,
          ReadInt(item, "stars"),
          ReadString(item, "addedAt"),
          item.TryGetProperty("rexpkg", out var rexpkg) && rexpkg.ValueKind == JsonValueKind.True));
      }
    }
    catch
    {
      return Array.Empty<RegistryPlugin>();
    }
    return list;
  }

  static async Task<string> FetchAsync(CancellationToken ct)
  {
    using var client = new HttpClient { Timeout = FetchTimeout };
    using var request = new HttpRequestMessage(HttpMethod.Get, RegistryUrl);
    request.Headers.UserAgent.ParseAdd("awaex/" + AppVersion.Current);
    using var response = await client.SendAsync(request, HttpCompletionOption.ResponseContentRead, ct)
      .ConfigureAwait(false);
    response.EnsureSuccessStatusCode();
    return await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
  }

  public static string CachePath()
  {
    string? cache = null;
    try { cache = SettingsStore.Platform?.Paths.Cache; } catch { }
    if (string.IsNullOrWhiteSpace(cache)) cache = Path.GetTempPath();
    return Path.Combine(cache, "awaex-rex-registry.json");
  }

  static string? TryReadCache(string path)
  {
    try { return File.Exists(path) ? File.ReadAllText(path) : null; }
    catch { return null; }
  }

  static void TryWriteCache(string path, string json)
  {
    try
    {
      File.WriteAllText(path, json);
    }
    catch { }
  }

  static void Publish(IReadOnlyList<RegistryPlugin> plugins, DateTimeOffset? generatedAt, string? error)
  {
    _plugins = plugins;
    _generatedAt = generatedAt;
    _lastError = error;
    try { Changed?.Invoke(); } catch { }
  }

  static string? ReadString(JsonElement item, string name)
  {
    if (!item.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String) return null;
    var text = value.GetString();
    return string.IsNullOrWhiteSpace(text) ? null : text;
  }

  static IReadOnlyList<string> ReadArray(JsonElement item, string name)
  {
    if (!item.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Array)
      return Array.Empty<string>();
    var list = new List<string>();
    foreach (var entry in value.EnumerateArray())
    {
      if (entry.ValueKind != JsonValueKind.String) continue;
      var text = entry.GetString();
      if (!string.IsNullOrWhiteSpace(text)) list.Add(text!);
    }
    return list.ToArray();
  }

  static int ReadInt(JsonElement item, string name)
  {
    if (!item.TryGetProperty(name, out var value)) return 0;
    if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number)) return number;
    if (value.ValueKind == JsonValueKind.String && int.TryParse(value.GetString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var parsed)) return parsed;
    return 0;
  }
}
