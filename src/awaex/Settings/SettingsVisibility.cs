using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.Json;

namespace awaex.Settings;

// ID 按 分类 / 分类.区块 / 分类.区块.项 分层；隐藏前缀即隐藏其下全部条目，设置页与搜索索引共用此规则。
public static class SettingsVisibility
{
  public const string ResourceName = "awaex.Settings.settings-visibility.json";

  static readonly HashSet<string> Hidden = new(StringComparer.OrdinalIgnoreCase);
  static readonly Dictionary<string, string> Reasons = new(StringComparer.OrdinalIgnoreCase);

  static SettingsVisibility() => LoadEmbedded();

  public static bool IsVisible(string id)
  {
    if (string.IsNullOrWhiteSpace(id)) return true;
    var current = id.Trim();
    while (true)
    {
      if (Hidden.Contains(current)) return false;
      int dot = current.LastIndexOf('.');
      if (dot < 0) return true;
      current = current[..dot];
    }
  }

  // 仅返回清单中显式列出的 ID，不展开祖先。
  public static IReadOnlyCollection<string> HiddenIds => Hidden;

  public static string? Reason(string id) => Reasons.TryGetValue(id, out var reason) ? reason : null;

  public static void LoadEmbedded()
  {
    using var stream = typeof(SettingsVisibility).Assembly.GetManifestResourceStream(ResourceName);
    if (stream is null) return;
    using var reader = new StreamReader(stream);
    Load(reader.ReadToEnd());
  }

  // "hidden" 支持 ID→原因 的对象（推荐）或 ID 数组，忽略 "$comment" 等未知字段。
  // 解析失败时保留现有可见性不变。
  public static void Load(string json)
  {
    if (string.IsNullOrWhiteSpace(json)) return;
    try
    {
      using var doc = JsonDocument.Parse(json);
      var root = doc.RootElement;
      if (root.ValueKind != JsonValueKind.Object) return;
      if (!root.TryGetProperty("hidden", out var hidden)) return;

      var next = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
      var nextReasons = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
      switch (hidden.ValueKind)
      {
        case JsonValueKind.Array:
          foreach (var item in hidden.EnumerateArray())
          {
            if (item.ValueKind == JsonValueKind.String && item.GetString() is { Length: > 0 } id)
              next.Add(id.Trim());
          }
          break;
        case JsonValueKind.Object:
          foreach (var prop in hidden.EnumerateObject())
          {
            if (string.IsNullOrWhiteSpace(prop.Name)) continue;
            next.Add(prop.Name.Trim());
            if (prop.Value.ValueKind == JsonValueKind.String)
              nextReasons[prop.Name.Trim()] = prop.Value.GetString() ?? string.Empty;
          }
          break;
      }
      lock (Hidden)
      {
        Hidden.Clear();
        Reasons.Clear();
        foreach (var id in next) Hidden.Add(id);
        foreach (var pair in nextReasons) Reasons[pair.Key] = pair.Value;
      }
    }
    catch (JsonException) { }
  }
}
