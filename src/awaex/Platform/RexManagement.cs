using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Awaex;
using Awaex.Protocol;
using awaex.Settings;

namespace awaex.Platform;

// 官方 Server API 的主机相关方法只有 hosts.list / hosts.put / hosts.remove：
// 它是按标签排序的共享主机目录，不含连接状态、顺序，也没有 host.connect。
// 真正连接远端主机的是前端客户端自己：官方客户端声明 client.host.connect / disconnect /
// switch 等动作并自行维护 rex __internal ssh-tunnel 与 SSH_ASKPASS；其它客户端可通过
// client.perform 请求这些动作（需官方开启 Client: Remote Control）。
// 因此本机服务只用于同步主机目录，awaex 的 SSH 隧道属于客户端侧 shim，待服务端统一接管后移除。
// 与当前会话的 RexSessionClient 分开，避免切到远端后把本机目录弄丢。
public static class RexManagement
{
  public static Task<IReadOnlyList<RexHostInfo>> ListHostsAsync(
    string hubEndpoint, CancellationToken ct = default)
    => RexApi.WithConnectionAsync(hubEndpoint, async api =>
      ParseHosts(await api.ListHostsAsync(ct).ConfigureAwait(false)), ct: ct);

  public static Task<bool> PutHostAsync(
    string hubEndpoint, string label, string endpoint, CancellationToken ct = default)
  {
    if (string.IsNullOrWhiteSpace(label) || string.IsNullOrWhiteSpace(endpoint)) return Task.FromResult(false);
    return RexApi.WithConnectionAsync(hubEndpoint, async api =>
    {
      var hosts = ParseHosts(await api.ListHostsAsync(ct).ConfigureAwait(false));
      // 同一个地址只登记一次；再次连接只更新标签，避免设备列表里堆重复节点。
      var match = hosts.FirstOrDefault(h => h.Endpoints.Any(e =>
        string.Equals(e, endpoint, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(e, NormalizeVariant(e), StringComparison.OrdinalIgnoreCase) ||
        string.Equals(NormalizeVariant(e), endpoint, StringComparison.OrdinalIgnoreCase)));
      var host = new JsonObject
      {
        ["label"] = label.Trim(),
        ["endpoints"] = new JsonArray(endpoint),
      };
      if (match is not null) host["id"] = match.Id;
      await api.PutHostAsync(host, ct).ConfigureAwait(false);
      return true;
    }, ct: ct);
  }

  public static Task<bool> RemoveHostAsync(
    string hubEndpoint, string id, CancellationToken ct = default)
  {
    if (string.IsNullOrWhiteSpace(id)) return Task.FromResult(false);
    return RexApi.WithConnectionAsync(hubEndpoint, async api =>
    {
      await api.RemoveHostAsync(id, ct).ConfigureAwait(false);
      return true;
    }, ct: ct);
  }

  // 编辑沿用 hosts.put：带上原 id 才是更新，缺 id 会按端点新增一条。
  public static Task<bool> EditHostAsync(
    string hubEndpoint, string id, string label, IReadOnlyList<string> endpoints, CancellationToken ct = default)
  {
    if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(label)) return Task.FromResult(false);
    var list = endpoints.Where(e => !string.IsNullOrWhiteSpace(e)).ToArray();
    if (list.Length == 0) return Task.FromResult(false);
    return RexApi.WithConnectionAsync(hubEndpoint, async api =>
    {
      var host = new JsonObject
      {
        ["id"] = id,
        ["label"] = label.Trim(),
        ["endpoints"] = new JsonArray(list.Select(e => (JsonNode?)JsonValue.Create(e)).ToArray()),
      };
      await api.PutHostAsync(host, ct).ConfigureAwait(false);
      return true;
    }, ct: ct);
  }

  public static bool SameEndpoint(string? left, string? right)
  {
    if (string.IsNullOrWhiteSpace(left) || string.IsNullOrWhiteSpace(right)) return false;
    return string.Equals(left, right, StringComparison.OrdinalIgnoreCase) ||
      string.Equals(NormalizeVariant(left!), NormalizeVariant(right!), StringComparison.OrdinalIgnoreCase);
  }

  public static bool IsLocalEndpoint(string? endpoint)
    => !string.IsNullOrWhiteSpace(endpoint) &&
      (endpoint.StartsWith("npipe://", StringComparison.OrdinalIgnoreCase) ||
       endpoint.StartsWith("unix://", StringComparison.OrdinalIgnoreCase) ||
       string.Equals(endpoint, AppPreferences.DefaultEndpoint, StringComparison.OrdinalIgnoreCase));

  // ws(s) 与 http(s) 是同一台 Rex 服务的两种写法，统一归一到 ws(s) 再比较。
  static string NormalizeVariant(string endpoint)
  {
    if (endpoint.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
      return "ws://" + endpoint[7..];
    if (endpoint.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
      return "wss://" + endpoint[8..];
    return endpoint;
  }

  static IReadOnlyList<RexHostInfo> ParseHosts(JsonElement? result)
  {
    var list = new List<RexHostInfo>();
    if (result is not JsonElement el || el.ValueKind != JsonValueKind.Object) return list;
    if (!el.TryGetProperty("hosts", out var arr) || arr.ValueKind != JsonValueKind.Array) return list;
    foreach (var item in arr.EnumerateArray())
    {
      if (item.ValueKind != JsonValueKind.Object) continue;
      var id = GetString(item, "id");
      var label = GetString(item, "label");
      var endpoints = new List<string>();
      if (item.TryGetProperty("endpoints", out var eps) && eps.ValueKind == JsonValueKind.Array)
        foreach (var ep in eps.EnumerateArray())
          if (ep.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(ep.GetString()))
            endpoints.Add(ep.GetString()!);
      if (!string.IsNullOrEmpty(id))
        list.Add(new RexHostInfo(id!, string.IsNullOrEmpty(label) ? id! : label!, endpoints,
          GetString(item, "host_id"), GetString(item, "icon"), GetString(item, "source")));
    }
    return list;
  }

  internal static string? GetString(JsonElement obj, string name)
    => obj.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
      ? value.GetString() : null;
}
