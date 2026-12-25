using System;
using System.Collections.Generic;
using System.Text.Json;

namespace awaex.Plugins;

public sealed record ClientScript(string Name, string Source);

public sealed record ClientBinding(
  IReadOnlyList<string> Keys,
  string Action,
  string? Mode = null,
  string? Source = null);

public sealed record ClientAction(
  string Name,
  string? Title = null,
  string? Description = null,
  string? Category = null,
  IReadOnlyList<string>? Keywords = null,
  string? Kind = null,
  bool Repeats = false,
  string? Source = null);

public sealed record ClientDiagnostic(
  string Severity,
  string Message,
  string? Source = null,
  string? Action = null,
  string? Key = null,
  string? Mode = null);

public sealed record ClientScriptResult(
  IReadOnlyList<string> Bindings,
  IReadOnlyList<ClientDiagnostic> Diagnostics,
  bool AllKeys)
{
  public static ClientScriptResult Empty { get; } = new(
    Array.Empty<string>(),
    Array.Empty<ClientDiagnostic>(),
    false);
}

public sealed record ClientKeymapInfo(
  IReadOnlyList<ClientBinding> Bindings,
  IReadOnlyList<ClientAction> Actions,
  IReadOnlyList<ClientDiagnostic> Diagnostics,
  bool AllKeys)
{
  public static ClientKeymapInfo Empty { get; } = new(
    Array.Empty<ClientBinding>(),
    Array.Empty<ClientAction>(),
    Array.Empty<ClientDiagnostic>(),
    false);
}

// 容错纯解析 client.keymap / client.set_script 响应，缺字段或类型不对不抛异常；
// 只用 JsonDocument，不用反射，NativeAOT 安全。
public static class ClientKeymapParser
{
  public static ClientKeymapInfo Parse(string json)
  {
    if (string.IsNullOrWhiteSpace(json)) return ClientKeymapInfo.Empty;
    try
    {
      using var doc = JsonDocument.Parse(json);
      return Parse(doc.RootElement);
    }
    catch
    {
      return ClientKeymapInfo.Empty;
    }
  }

  public static ClientKeymapInfo Parse(JsonElement root)
  {
    if (root.ValueKind != JsonValueKind.Object) return ClientKeymapInfo.Empty;

    var bindings = ParseBindings(root);
    var actions = ParseActions(root);
    var diagnostics = ParseDiagnostics(root);
    bool allKeys = root.TryGetProperty("all_keys", out var allKeysElement)
      && ReadBool(allKeysElement);

    return new ClientKeymapInfo(bindings, actions, diagnostics, allKeys);
  }

  public static ClientScriptResult ParseScriptResult(string json)
  {
    if (string.IsNullOrWhiteSpace(json)) return ClientScriptResult.Empty;
    try
    {
      using var doc = JsonDocument.Parse(json);
      return ParseScriptResult(doc.RootElement);
    }
    catch
    {
      return ClientScriptResult.Empty;
    }
  }

  public static ClientScriptResult ParseScriptResult(JsonElement root)
  {
    if (root.ValueKind != JsonValueKind.Object) return ClientScriptResult.Empty;
    var bindings = new List<string>();
    if (root.TryGetProperty("bindings", out var array) && array.ValueKind == JsonValueKind.Array)
    {
      foreach (var entry in array.EnumerateArray())
      {
        if (entry.ValueKind != JsonValueKind.String) continue;
        var key = entry.GetString();
        if (!string.IsNullOrWhiteSpace(key)) bindings.Add(key!);
      }
    }
    bool allKeys = root.TryGetProperty("all_keys", out var allKeysElement)
      && ReadBool(allKeysElement);
    return new ClientScriptResult(bindings, ParseDiagnostics(root), allKeys);
  }

  public static IReadOnlyList<ClientDiagnostic> ParseDiagnostics(JsonElement root)
  {
    if (root.ValueKind != JsonValueKind.Object) return Array.Empty<ClientDiagnostic>();
    if (!root.TryGetProperty("diagnostics", out var diagnostics)) return Array.Empty<ClientDiagnostic>();

    var list = new List<ClientDiagnostic>();
    switch (diagnostics.ValueKind)
    {
      case JsonValueKind.Array:
        foreach (var item in diagnostics.EnumerateArray())
          AddDiagnostic(list, item);
        break;
      case JsonValueKind.Object:
        // Tolerate either a single diagnostic object or a map of diagnostics.
        if (diagnostics.TryGetProperty("severity", out _) || diagnostics.TryGetProperty("message", out _))
        {
          AddDiagnostic(list, diagnostics);
        }
        else
        {
          foreach (var prop in diagnostics.EnumerateObject())
            AddDiagnostic(list, prop.Value);
        }
        break;
      case JsonValueKind.String:
        var text = diagnostics.GetString();
        if (!string.IsNullOrWhiteSpace(text))
          list.Add(new ClientDiagnostic("warning", text!));
        break;
    }
    return list;
  }

  static IReadOnlyList<ClientBinding> ParseBindings(JsonElement root)
  {
    if (!root.TryGetProperty("bindings", out var array) || array.ValueKind != JsonValueKind.Array)
      return Array.Empty<ClientBinding>();

    var list = new List<ClientBinding>();
    foreach (var item in array.EnumerateArray())
    {
      if (item.ValueKind != JsonValueKind.Object) continue;
      var keys = ReadKeys(item, "keys");
      if (keys.Count == 0) continue;
      var action = ReadString(item, "action");
      if (string.IsNullOrWhiteSpace(action)) continue;
      list.Add(new ClientBinding(
        keys,
        action!,
        ReadString(item, "mode"),
        ReadString(item, "source")));
    }
    return list;
  }

  static IReadOnlyList<ClientAction> ParseActions(JsonElement root)
  {
    if (!root.TryGetProperty("actions", out var array) || array.ValueKind != JsonValueKind.Array)
      return Array.Empty<ClientAction>();

    var list = new List<ClientAction>();
    foreach (var item in array.EnumerateArray())
    {
      if (item.ValueKind != JsonValueKind.Object) continue;
      var name = ReadString(item, "name");
      if (string.IsNullOrWhiteSpace(name)) continue;
      var keywords = ReadKeywords(item);
      list.Add(new ClientAction(
        name!,
        ReadString(item, "title"),
        ReadString(item, "description"),
        ReadString(item, "category"),
        keywords,
        ReadString(item, "kind"),
        item.TryGetProperty("repeats", out var repeats) && ReadBool(repeats),
        ReadString(item, "source")));
    }
    return list;
  }

  static void AddDiagnostic(List<ClientDiagnostic> list, JsonElement item)
  {
    if (item.ValueKind == JsonValueKind.String)
    {
      var text = item.GetString();
      if (!string.IsNullOrWhiteSpace(text))
        list.Add(new ClientDiagnostic("warning", text!));
      return;
    }
    if (item.ValueKind != JsonValueKind.Object) return;

    var severity = ReadString(item, "severity");
    var message = ReadString(item, "message");
    if (string.IsNullOrWhiteSpace(severity) && string.IsNullOrWhiteSpace(message)) return;
    list.Add(new ClientDiagnostic(
      string.IsNullOrWhiteSpace(severity) ? "warning" : severity!,
      message ?? string.Empty,
      ReadString(item, "source"),
      ReadString(item, "action"),
      ReadString(item, "key"),
      ReadString(item, "mode")));
  }

  static IReadOnlyList<string> ReadKeys(JsonElement item, string name)
  {
    if (!item.TryGetProperty(name, out var value)) return Array.Empty<string>();
    if (value.ValueKind == JsonValueKind.String)
    {
      var single = value.GetString();
      return string.IsNullOrWhiteSpace(single) ? Array.Empty<string>() : new[] { single! };
    }
    if (value.ValueKind != JsonValueKind.Array) return Array.Empty<string>();
    var keys = new List<string>();
    foreach (var entry in value.EnumerateArray())
    {
      if (entry.ValueKind != JsonValueKind.String) continue;
      var key = entry.GetString();
      if (!string.IsNullOrWhiteSpace(key)) keys.Add(key!);
    }
    return keys.Count == 0 ? Array.Empty<string>() : keys.ToArray();
  }

  static IReadOnlyList<string>? ReadKeywords(JsonElement item)
  {
    if (!item.TryGetProperty("keywords", out var value)) return null;
    if (value.ValueKind == JsonValueKind.String)
    {
      var raw = value.GetString();
      if (string.IsNullOrWhiteSpace(raw)) return null;
      var parts = raw!.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
      return parts.Length == 0 ? null : parts;
    }
    if (value.ValueKind != JsonValueKind.Array) return null;
    var list = new List<string>();
    foreach (var entry in value.EnumerateArray())
    {
      if (entry.ValueKind != JsonValueKind.String) continue;
      var word = entry.GetString();
      if (!string.IsNullOrWhiteSpace(word)) list.Add(word!);
    }
    return list.Count == 0 ? null : list.ToArray();
  }

  static string? ReadString(JsonElement item, string name)
  {
    if (!item.TryGetProperty(name, out var value)) return null;
    if (value.ValueKind != JsonValueKind.String) return null;
    var text = value.GetString();
    return string.IsNullOrWhiteSpace(text) ? null : text;
  }

  static bool ReadBool(JsonElement value)
  {
    if (value.ValueKind == JsonValueKind.True) return true;
    if (value.ValueKind == JsonValueKind.False) return false;
    if (value.ValueKind == JsonValueKind.String)
    {
      var text = value.GetString();
      return string.Equals(text, "true", StringComparison.OrdinalIgnoreCase);
    }
    return false;
  }
}
