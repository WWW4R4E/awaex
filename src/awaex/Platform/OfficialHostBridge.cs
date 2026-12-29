using System;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Awaex.Protocol;

namespace awaex.Platform;

// 官方 Rex.app 把主机连接与 tab 选择作为客户端动作，awaex 通过 client.perform 转发；
// 需官方设置开启 Client: Remote Control（否则 client.inspect 无动作或 client.perform 返回 refused）。
public static class OfficialHostBridge
{
  public static Task<(bool Ok, string? Error)> ConnectHostAsync(string hubEndpoint, string host,
    CancellationToken ct = default)
    => PerformAsync(hubEndpoint, "client.host.connect", new JsonObject { ["host"] = host }, ct);

  public static Task<(bool Ok, string? Error)> DisconnectHostAsync(string hubEndpoint, string host,
    CancellationToken ct = default)
    => PerformAsync(hubEndpoint, "client.host.disconnect", new JsonObject { ["host"] = host }, ct);

  // 让官方客户端自己切换选中 tab：优先用 session.select（按 window_id，无序号歧义），
  // 老版本回退 client.tab.goto（1-based 序号）。
  public static Task<(bool Ok, string? Error)> FocusTabAsync(string hubEndpoint, string sessionId,
    string windowId, int tabIndex, CancellationToken ct = default)
  {
    if (string.IsNullOrEmpty(sessionId) || string.IsNullOrEmpty(windowId)) return Task.FromResult((false, (string?)null));
    return RexApi.WithConnectionAsync(hubEndpoint, async api =>
    {
      var official = await api.FindOfficialClientAsync(ct).ConfigureAwait(false);
      if (official is null) return (false, (string?)null);
      if (official.Supports("session.select"))
        return await PerformAsync(api, official.ClientId, "session.select",
          new JsonObject { ["session_id"] = sessionId, ["window_id"] = windowId }, ct).ConfigureAwait(false);
      if (official.Supports("client.tab.goto"))
        return await PerformAsync(api, official.ClientId, "client.tab.goto",
          new JsonObject { ["index"] = Math.Max(1, tabIndex) }, ct).ConfigureAwait(false);
      return (false, (string?)null);
    }, timeoutSeconds: 12, ct: ct);
  }

  static Task<(bool Ok, string? Error)> PerformAsync(string hubEndpoint, string action, JsonObject args,
    CancellationToken ct)
    => RexApi.WithConnectionAsync(hubEndpoint, async api =>
    {
      var official = await api.FindOfficialClientAsync(ct).ConfigureAwait(false);
      if (official is null || !official.Supports(action)) return (false, (string?)null);
      return await PerformAsync(api, official.ClientId, action, args, ct).ConfigureAwait(false);
    }, timeoutSeconds: 12, ct: ct);

  static async Task<(bool Ok, string? Error)> PerformAsync(RexApi api, string clientId, string action,
    JsonObject args, CancellationToken ct)
  {
    try
    {
      Diag.Write($"OFFICIAL_PERFORM client={clientId} action={action}");
      await api.PerformClientActionAsync(clientId, action, args, timeoutMs: 10000, ct: ct).ConfigureAwait(false);
      return (true, null);
    }
    catch (Exception ex)
    {
      // 官方未开启远程控制时会返回 refused，这里不阻断 awaex 自己的连接。
      Diag.Write($"OFFICIAL_PERFORM_FAIL action={action} err={ex.Message}");
      return (false, ex.Message);
    }
  }
}
