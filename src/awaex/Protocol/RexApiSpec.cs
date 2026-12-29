using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Awaex.Protocol;

// 内嵌 Rex API 规范，由 scripts/fetch-rex-api.py 从官网文档与本机 rex api list --json 生成。
// 调用前统一校验方法名和必填字段，让 Rex 版本变化在编译/运行边界显式暴露，而不是散落在各处的 JSON 拼装。
public static class RexApiSpec
{
  public const string ResourceName = "awaex.Protocol.rex-api.json";

  sealed record SpecMethod(IReadOnlyList<string> Required, bool Snapshot, bool OnServer);

  static readonly Dictionary<string, SpecMethod> Methods = new(StringComparer.Ordinal);
  static readonly HashSet<string> Events = new(StringComparer.Ordinal);

  static RexApiSpec() => LoadEmbedded();

  public static IReadOnlyCollection<string> MethodNames => Methods.Keys;
  public static bool HasMethod(string name) => Methods.ContainsKey(name);
  public static bool IsSnapshot(string name) => Methods.TryGetValue(name, out var m) && m.Snapshot;
  public static bool IsAvailableOnServer(string name) => Methods.TryGetValue(name, out var m) && m.OnServer;
  public static bool HasEvent(string name) => Events.Contains(name);
  public static IReadOnlyList<string> RequiredFields(string name) =>
    Methods.TryGetValue(name, out var m) ? m.Required : [];

  public static string? Validate(string method, JsonObject? args)
  {
    if (!Methods.TryGetValue(method, out var spec)) return "Unknown Rex API method: " + method;
    foreach (var field in spec.Required)
    {
      if (args is null || !args.TryGetPropertyValue(field, out var value) || value is null)
        return $"{method}: missing required field '{field}'.";
    }
    return null;
  }

  public static void LoadEmbedded()
  {
    Methods.Clear();
    Events.Clear();
    using var stream = typeof(RexApiSpec).Assembly.GetManifestResourceStream(ResourceName);
    if (stream is null) return;
    using var doc = JsonDocument.Parse(stream);
    var root = doc.RootElement;
    if (root.TryGetProperty("events", out var events) && events.ValueKind == JsonValueKind.Array)
      foreach (var item in events.EnumerateArray())
        if (item.ValueKind == JsonValueKind.String && item.GetString() is { } name) Events.Add(name);
    if (!root.TryGetProperty("methods", out var methods) || methods.ValueKind != JsonValueKind.Object) return;
    foreach (var item in methods.EnumerateObject())
    {
      var required = new List<string>();
      bool snapshot = false;
      bool onServer = false;
      if (item.Value.TryGetProperty("required", out var req) && req.ValueKind == JsonValueKind.Array)
        foreach (var f in req.EnumerateArray())
          if (f.ValueKind == JsonValueKind.String && f.GetString() is { } field) required.Add(field);
      if (item.Value.TryGetProperty("channel", out var ch) && ch.ValueKind == JsonValueKind.String)
        snapshot = string.Equals(ch.GetString(), "snapshot", StringComparison.OrdinalIgnoreCase);
      if (item.Value.TryGetProperty("cli", out var cli) && cli.ValueKind == JsonValueKind.True) onServer = true;
      Methods[item.Name] = new SpecMethod(required, snapshot, onServer);
    }
  }
}
