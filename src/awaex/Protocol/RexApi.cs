using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Awaex;
using awaex.Platform;

namespace Awaex.Protocol;

// Rex Server API 的统一门面：上层只调用语义方法，方法名、参数校验、能力探测与版本差异集中在这里。
public sealed class RexApi : IAsyncDisposable
{
  readonly RexControlClient _control;
  readonly bool _ownsControl;

  public RexApi(string clientName = "awaex", string? clientVersion = null)
  {
    _control = new RexControlClient(clientName, clientVersion ?? awaex.AppVersion.Current);
    _ownsControl = true;
  }

  public RexApi(RexControlClient control)
  {
    _control = control;
    _ownsControl = false;
  }

  public RexControlClient Control => _control;

  // 一次性短连接的统一封装，省去每个调用方重复写超时/释放。
  public static async Task<T> WithConnectionAsync<T>(string endpoint, Func<RexApi, Task<T>> action,
    int timeoutSeconds = 8, CancellationToken ct = default)
  {
    using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
    cts.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
    await using var api = new RexApi();
    await api.ConnectAsync(endpoint, cts.Token).ConfigureAwait(false);
    return await action(api).ConfigureAwait(false);
  }

  public Task ConnectAsync(string endpoint, CancellationToken ct = default)
    => _control.ConnectAsync(endpoint, ct);

  // 所有 API 的唯一出口：按内嵌规范先校验，再按有序/并发语义发出。
  public Task<JsonElement?> CallAsync(string method, JsonObject? args = null, bool ordered = false,
    CancellationToken ct = default)
  {
    if (RexApiSpec.Validate(method, args) is { } error)
      throw new RexProtocolException(RexApiSpec.HasMethod(method) ? "bad_request" : "unsupported", error);
    return ordered
      ? _control.CallOrderedAsync(method, args, ct)
      : _control.CallAsync(method, args, ct);
  }

  public Task<RexBootstrapResult> BootstrapAsync(CancellationToken ct = default)
    => _control.BootstrapAsync(ct);

  // ── session ──
  public Task<JsonElement?> AttachAllAsync(string eventScope = "all", CancellationToken ct = default)
    => CallAsync("session.attach_all", new JsonObject { ["event_scope"] = eventScope }, ct: ct);

  public Task<JsonElement?> AttachSessionAsync(string sessionId, CancellationToken ct = default)
    => CallAsync("session.attach", new JsonObject { ["session_id"] = sessionId }, ct: ct);

  public Task<JsonElement?> ListSessionsAsync(CancellationToken ct = default)
    => CallAsync("session.list", new JsonObject(), ct: ct);

  public Task<JsonElement?> ViewAsync(string sessionId, CancellationToken ct = default)
    => CallAsync("session.view", new JsonObject { ["session_id"] = sessionId }, ct: ct);

  public Task<JsonElement?> FocusWindowAsync(string sessionId, string windowId, CancellationToken ct = default)
    => CallAsync("session.focus_window", new JsonObject
    {
      ["session_id"] = sessionId,
      ["window_id"] = windowId,
    }, ordered: true, ct: ct);

  public Task<JsonElement?> FocusBlockAsync(string sessionId, string blockId, CancellationToken ct = default)
    => CallAsync("session.focus_block", new JsonObject
    {
      ["session_id"] = sessionId,
      ["block_id"] = blockId,
    }, ordered: true, ct: ct);

  public Task<JsonElement?> MoveWindowAsync(string sessionId, string windowId, string? beforeWindowId,
    CancellationToken ct = default)
  {
    var args = new JsonObject { ["session_id"] = sessionId, ["window_id"] = windowId };
    if (beforeWindowId is not null) args["before_window_id"] = beforeWindowId;
    return CallAsync("session.move_window", args, ordered: true, ct: ct);
  }

  public Task<JsonElement?> MoveSessionAsync(string sessionId, string? beforeSessionId,
    CancellationToken ct = default)
  {
    var args = new JsonObject { ["session_id"] = sessionId };
    if (beforeSessionId is not null) args["before_session_id"] = beforeSessionId;
    return CallAsync("session.move", args, ordered: true, ct: ct);
  }

  public Task<JsonElement?> NewWindowAsync(string sessionId, JsonObject layout, string? label = null,
    bool? focus = null, string? idempotencyKey = null, CancellationToken ct = default)
  {
    var args = new JsonObject { ["session_id"] = sessionId, ["layout"] = layout };
    if (label is not null) args["window_label"] = label;
    if (focus is not null) args["focus"] = focus;
    if (idempotencyKey is not null) args["idempotency_key"] = idempotencyKey;
    return CallAsync("session.new_window", args, ordered: true, ct: ct);
  }

  public Task<JsonElement?> CloseWindowAsync(string sessionId, string windowId,
    CancellationToken ct = default)
    => CallAsync("session.close_window", new JsonObject
    {
      ["session_id"] = sessionId,
      ["window_id"] = windowId,
    }, ordered: true, ct: ct);

  public Task<JsonElement?> CreateSessionAsync(string? label = null, CancellationToken ct = default)
  {
    var args = new JsonObject();
    if (label is not null) args["label"] = label;
    return CallAsync("session.create", args, ordered: true, ct: ct);
  }

  public Task<JsonElement?> DestroySessionAsync(string sessionId, int undoableForSecs = 0,
    CancellationToken ct = default)
    => CallAsync("session.destroy", new JsonObject
    {
      ["session_id"] = sessionId,
      ["undoable_for_secs"] = undoableForSecs,
    }, ordered: true, ct: ct);

  public Task<JsonElement?> SetSessionLabelAsync(string sessionId, string label, CancellationToken ct = default)
    => CallAsync("session.set_label", new JsonObject { ["session_id"] = sessionId, ["label"] = label },
      ordered: true, ct: ct);

  public Task<JsonElement?> SetWindowLabelAsync(string sessionId, string windowId, string label,
    CancellationToken ct = default)
    => CallAsync("session.set_window_label", new JsonObject
    {
      ["session_id"] = sessionId, ["window_id"] = windowId, ["label"] = label,
    }, ordered: true, ct: ct);

  // ── client ──
  public Task<JsonElement?> ListClientsAsync(string? sessionId = null, CancellationToken ct = default)
  {
    var args = new JsonObject();
    if (sessionId is not null) args["session_id"] = sessionId;
    return CallAsync("client.list", args, ct: ct);
  }

  public Task<JsonElement?> InspectClientAsync(string clientId, CancellationToken ct = default)
    => CallAsync("client.inspect", new JsonObject { ["client_id"] = clientId }, ct: ct);

  public Task<JsonElement?> PerformClientActionAsync(string clientId, string action,
    JsonObject? args = null, string origin = "api", int? timeoutMs = null, CancellationToken ct = default)
  {
    var payload = new JsonObject
    {
      ["client_id"] = clientId,
      ["action"] = action,
      ["origin"] = origin,
    };
    if (args is not null) payload["args"] = args;
    if (timeoutMs is not null) payload["timeout_ms"] = timeoutMs;
    return CallAsync("client.perform", payload, ordered: true, ct: ct);
  }

  // 找到官方 app 客户端及其声明的动作；远程控制关闭时返回空动作集。
  public async Task<OfficialClient?> FindOfficialClientAsync(CancellationToken ct = default)
  {
    var listed = await ListClientsAsync(ct: ct).ConfigureAwait(false);
    if (listed is not JsonElement el || !el.TryGetProperty("clients", out var clients)) return null;
    foreach (var item in clients.EnumerateArray())
    {
      string id = GetString(item, "client_id") ?? string.Empty;
      if (id.Length == 0 || !item.TryGetProperty("info", out var info) ||
          info.ValueKind != JsonValueKind.Object) continue;
      string name = GetString(info, "name") ?? string.Empty;
      if (name.Equals("awaex", StringComparison.OrdinalIgnoreCase) ||
          !(GetString(info, "kind") == "app" ||
            name.Contains("Rex", StringComparison.OrdinalIgnoreCase))) continue;
      var inspected = await InspectClientAsync(id, ct).ConfigureAwait(false);
      var actions = new HashSet<string>(StringComparer.Ordinal);
      if (inspected is JsonElement detail && detail.TryGetProperty("actions", out var arr) &&
          arr.ValueKind == JsonValueKind.Array)
        foreach (var a in arr.EnumerateArray())
          if (GetString(a, "name") is { } action) actions.Add(action);
      return new OfficialClient(id, actions);
    }
    return null;
  }

  public sealed record OfficialClient(string ClientId, IReadOnlySet<string> Actions)
  {
    public bool Supports(string action) => Actions.Contains(action);
  }

  // ── hosts ──
  public Task<JsonElement?> ListHostsAsync(CancellationToken ct = default)
    => CallAsync("hosts.list", null, ct: ct);

  public Task<JsonElement?> PutHostAsync(JsonObject host, CancellationToken ct = default)
    => CallAsync("hosts.put", new JsonObject { ["host"] = host }, ordered: true, ct: ct);

  public Task<JsonElement?> RemoveHostAsync(string id, CancellationToken ct = default)
    => CallAsync("hosts.remove", new JsonObject { ["id"] = id }, ordered: true, ct: ct);

  // ── server ──
  public Task<JsonElement?> ServerStatusAsync(CancellationToken ct = default)
    => CallAsync("server.status", null, ct: ct);

  public Task<JsonElement?> ServerVersionAsync(CancellationToken ct = default)
    => CallAsync("server.version", null, ct: ct);

  public static string? GetString(JsonElement element, string name) =>
    element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) &&
    value.ValueKind == JsonValueKind.String ? value.GetString() : null;

  public async ValueTask DisposeAsync()
  {
    if (_ownsControl) await _control.DisposeAsync().ConfigureAwait(false);
  }
}
