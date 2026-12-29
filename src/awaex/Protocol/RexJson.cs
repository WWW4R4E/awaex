using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Awaex.Protocol;

// 源生成的序列化类型（NativeAOT 安全、零反射）。
[JsonSourceGenerationOptions(
  DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
  AllowTrailingCommas = true,
  ReadCommentHandling = JsonCommentHandling.Skip,
  GenerationMode = JsonSourceGenerationMode.Default)]
[JsonSerializable(typeof(RexHello))]
[JsonSerializable(typeof(RexClientInfo))]
[JsonSerializable(typeof(RexWelcome))]
[JsonSerializable(typeof(RexLimits))]
[JsonSerializable(typeof(RexWelcomeClient))]
[JsonSerializable(typeof(RexCarrier))]
[JsonSerializable(typeof(RexControlEnvelope))]
[JsonSerializable(typeof(RexError))]
[JsonSerializable(typeof(RexBootstrapPayload))]
[JsonSerializable(typeof(RexAttachAll))]
[JsonSerializable(typeof(RexSessionEntry))]
[JsonSerializable(typeof(RexSelectedSession))]
[JsonSerializable(typeof(RexSessionView))]
[JsonSerializable(typeof(RexWindowView))]
[JsonSerializable(typeof(RexLayerView))]
[JsonSerializable(typeof(RexBlockView))]
[JsonSerializable(typeof(RexDataTicket))]
[JsonSerializable(typeof(RexDataConnectResult))]
[JsonSerializable(typeof(RexEventPayload))]
[JsonSerializable(typeof(RexSessionEventPayload))]
[JsonSerializable(typeof(RexInnerEvent))]
[JsonSerializable(typeof(RexDataApc))]
[JsonSerializable(typeof(JsonNode))]
public partial class RexJsonContext : JsonSerializerContext
{
}

public sealed class RexHello
{
  [JsonPropertyName("type")] public string Type { get; set; } = "hello";
  [JsonPropertyName("reconnect_token")] public string? ReconnectToken { get; set; }
  [JsonPropertyName("client")] public RexClientInfo? Client { get; set; }
  [JsonPropertyName("api_revision")] public int ApiRevision { get; set; } = RexJson.ApiRevision;
  [JsonPropertyName("api_min_revision")] public int? ApiMinRevision { get; set; }
}

public sealed class RexClientInfo
{
  [JsonPropertyName("kind")] public string? Kind { get; set; }
  [JsonPropertyName("platform")] public string? Platform { get; set; }
  [JsonPropertyName("name")] public string? Name { get; set; }
  [JsonPropertyName("version")] public string? Version { get; set; }
  [JsonPropertyName("label")] public string? Label { get; set; }
}

public sealed class RexWelcome
{
  [JsonPropertyName("type")] public string? Type { get; set; }
  [JsonPropertyName("protocol")] public string? Protocol { get; set; }
  [JsonPropertyName("limits")] public RexLimits? Limits { get; set; }
  [JsonPropertyName("carriers")] public List<RexCarrier>? Carriers { get; set; }
  [JsonPropertyName("client")] public RexWelcomeClient? Client { get; set; }
  [JsonPropertyName("features")] public List<string>? Features { get; set; }
  [JsonPropertyName("api_revision")] public int? ApiRevision { get; set; }
  [JsonPropertyName("api_server_revision")] public int? ApiServerRevision { get; set; }
  [JsonPropertyName("api_min_revision")] public int? ApiMinRevision { get; set; }
}

public sealed class RexLimits
{
  [JsonPropertyName("max_message_bytes")] public int MaxMessageBytes { get; set; }
}

public sealed class RexWelcomeClient
{
  [JsonPropertyName("id")] public string? Id { get; set; }
  [JsonPropertyName("reconnect_token")] public string? ReconnectToken { get; set; }
  [JsonPropertyName("resumed")] public bool? Resumed { get; set; }
}

public sealed class RexCarrier
{
  [JsonPropertyName("carrier")] public string? Carrier { get; set; }
  [JsonPropertyName("port")] public int Port { get; set; }
  [JsonPropertyName("alpn")] public List<string>? Alpn { get; set; }
}

// 服务端消息通用信封；未知字段由 STJ 忽略，兼容新版本服务端。
public sealed class RexControlEnvelope
{
  [JsonPropertyName("type")] public string? Type { get; set; }
  [JsonPropertyName("id")] public string? Id { get; set; }
  [JsonPropertyName("seq")] public long? Seq { get; set; }
  [JsonPropertyName("payload")] public JsonElement? Payload { get; set; }
  [JsonPropertyName("error")] public RexError? Error { get; set; }
}

public sealed class RexError
{
  [JsonPropertyName("code")] public string? Code { get; set; }
  [JsonPropertyName("message")] public string? Message { get; set; }
  [JsonPropertyName("status")] public int Status { get; set; }
}

public sealed class RexBootstrapPayload
{
  [JsonPropertyName("client_id")] public string? ClientId { get; set; }
  [JsonPropertyName("server_status")] public JsonElement? ServerStatus { get; set; }
  [JsonPropertyName("attach_all")] public RexAttachAll? AttachAll { get; set; }
  [JsonPropertyName("selected_session")] public RexSelectedSession? SelectedSession { get; set; }
  [JsonPropertyName("attached_sessions")] public List<RexSelectedSession>? AttachedSessions { get; set; }
  [JsonPropertyName("data_tickets")] public List<RexDataTicket>? DataTickets { get; set; }
}

public sealed class RexAttachAll
{
  [JsonPropertyName("sessions")] public List<RexSessionEntry>? Sessions { get; set; }
}

public sealed class RexSessionEntry
{
  [JsonPropertyName("session_id")] public string? SessionId { get; set; }
  [JsonPropertyName("label")] public string? Label { get; set; }
}

public sealed class RexSelectedSession
{
  [JsonPropertyName("session")] public RexSessionEntry? Session { get; set; }
  [JsonPropertyName("view")] public RexSessionView? View { get; set; }
}

public sealed class RexSessionView
{
  [JsonPropertyName("revision")] public long? Revision { get; set; }
  [JsonPropertyName("session_id")] public string? SessionId { get; set; }
  [JsonPropertyName("label")] public string? Label { get; set; }
  [JsonPropertyName("active_window_id")] public string? ActiveWindowId { get; set; }
  [JsonPropertyName("windows")] public List<RexWindowView>? Windows { get; set; }
}

public sealed class RexWindowView
{
  [JsonPropertyName("window_id")] public string? WindowId { get; set; }
  [JsonPropertyName("label")] public string? Label { get; set; }
  [JsonPropertyName("focused_block_id")] public string? FocusedBlockId { get; set; }
  [JsonPropertyName("zoomed_block_id")] public string? ZoomedBlockId { get; set; }
  [JsonPropertyName("tiled_zoomed_block_id")] public string? TiledZoomedBlockId { get; set; }
  [JsonPropertyName("layers")] public List<RexLayerView>? Layers { get; set; }
}

public sealed class RexLayerView
{
  [JsonPropertyName("layer_id")] public string? LayerId { get; set; }
  [JsonPropertyName("kind")] public string? Kind { get; set; }
  [JsonPropertyName("bounds")] public JsonElement? Bounds { get; set; }
  [JsonPropertyName("state")] public string? State { get; set; }
  [JsonPropertyName("blocks")] public List<RexBlockView>? Blocks { get; set; }
  [JsonPropertyName("layout")] public JsonElement? Layout { get; set; }
}

public sealed class RexBlockView
{
  [JsonPropertyName("block_id")] public string? BlockId { get; set; }
  [JsonPropertyName("label")] public string? Label { get; set; }
  // creator_name 是创建 block 的组件，flavor 是该组件提供的具体品种；数据连接按 creator_name 申请。
  [JsonPropertyName("creator_name")] public string? CreatorName { get; set; }
  [JsonPropertyName("flavor")] public string? Flavor { get; set; }
  [JsonPropertyName("host_id")] public string? HostId { get; set; }
  [JsonPropertyName("owner")] public string? Owner { get; set; }
}

public sealed class RexDataTicket
{
  [JsonPropertyName("session_id")] public string? SessionId { get; set; }
  [JsonPropertyName("block_id")] public string? BlockId { get; set; }
  [JsonPropertyName("data_ref_id")] public string? DataRefId { get; set; }
  [JsonPropertyName("subprotocol")] public string? Subprotocol { get; set; }
  [JsonPropertyName("ticket")] public string? Ticket { get; set; }
  [JsonPropertyName("expires_in_ms")] public int? ExpiresInMs { get; set; }
}

public sealed class RexDataConnectResult
{
  [JsonPropertyName("ticket")] public string? Ticket { get; set; }
  [JsonPropertyName("expires_in_ms")] public int? ExpiresInMs { get; set; }
}

public sealed class RexEventPayload
{
  [JsonPropertyName("type")] public string? Type { get; set; }
  [JsonPropertyName("payload")] public JsonElement? Payload { get; set; }
}

public sealed class RexSessionEventPayload
{
  [JsonPropertyName("session_id")] public string? SessionId { get; set; }
  [JsonPropertyName("event")] public RexInnerEvent? Event { get; set; }
}

public sealed class RexInnerEvent
{
  [JsonPropertyName("type")] public string? Type { get; set; }
  [JsonPropertyName("payload")] public JsonElement? Payload { get; set; }
}

// 终端流 APC 内嵌的 JSON（resize / theme / child_exited）。
public sealed class RexDataApc
{
  [JsonPropertyName("type")] public string? Type { get; set; }
  [JsonPropertyName("cols")] public int? Cols { get; set; }
  [JsonPropertyName("rows")] public int? Rows { get; set; }
  [JsonPropertyName("cell_width_px")] public int? CellWidthPx { get; set; }
  [JsonPropertyName("cell_height_px")] public int? CellHeightPx { get; set; }
  [JsonPropertyName("owner")] public string? Owner { get; set; }
  [JsonPropertyName("foreground")] public string? Foreground { get; set; }
  [JsonPropertyName("background")] public string? Background { get; set; }
  [JsonPropertyName("cursor")] public string? Cursor { get; set; }
  [JsonPropertyName("scheme")] public string? Scheme { get; set; }
  [JsonPropertyName("palette")] public List<string>? Palette { get; set; }
  [JsonPropertyName("exit_code")] public int? ExitCode { get; set; }
}

public sealed class RexControlEvent
{
  public long Seq { get; init; }
  public string Type { get; init; } = string.Empty;
  public JsonElement Payload { get; init; }
  public string? SessionId { get; init; }
  public string InnerType { get; init; } = string.Empty;
  public JsonElement InnerPayload { get; init; }

  public bool TryGetProperty(string name, out JsonElement value)
  {
    if (InnerPayload.ValueKind == JsonValueKind.Object)
      return InnerPayload.TryGetProperty(name, out value);
    value = default;
    return false;
  }
}

public static class RexJson
{
  public const int ApiRevision = 31;
  public const string ControlProtocol = "rex.control.v1";
  public const string DataProtocol = "rex.data.terminal.v1";
  // creator 与 flavor 分属两层：creator 提供数据连接与 block 方法，flavor 决定创建时的品种与 options_schema。
  public const string TerminalCreator = "com.superlogical.terminal";
  public const string TerminalShellFlavor = "com.superlogical.terminal.shell";
  public const string TerminalDataRef = "terminal";

  public static string SerializeHello(RexHello hello)
    => JsonSerializer.Serialize(hello, RexJsonContext.Default.RexHello);

  public static string CreateRequest(string id, string method, JsonObject? payload)
  {
    var obj = new JsonObject
    {
      ["type"] = "request",
      ["id"] = id,
      ["method"] = method,
    };
    if (payload is not null) obj["payload"] = payload;
    return SerializeNode(obj);
  }

  public static string SerializeNode(JsonNode node)
    => JsonSerializer.Serialize(node, RexJsonContext.Default.JsonNode);

  public static RexControlEnvelope? ParseEnvelope(string json)
  {
    try
    {
      using var doc = JsonDocument.Parse(json);
      var root = doc.RootElement;
      if (root.ValueKind != JsonValueKind.Object) return null;
      var result = new RexControlEnvelope();
      if (root.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.String)
        result.Type = type.GetString();
      if (root.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String)
        result.Id = id.GetString();
      if (root.TryGetProperty("seq", out var seq) && seq.ValueKind == JsonValueKind.Number && seq.TryGetInt64(out var seqValue))
        result.Seq = seqValue;
      if (root.TryGetProperty("payload", out var payload))
        result.Payload = payload.Clone();
      if (root.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.Object)
        result.Error = error.Deserialize(RexJsonContext.Default.RexError);
      return result;
    }
    catch (JsonException)
    {
      return null;
    }
  }

  public static RexWelcome? ParseWelcome(string json)
  {
    try
    {
      return JsonSerializer.Deserialize(json, RexJsonContext.Default.RexWelcome);
    }
    catch (JsonException)
    {
      return null;
    }
  }

  public static RexControlEvent? ParseEvent(string json)
  {
    var envelope = ParseEnvelope(json);
    if (envelope is null || envelope.Type != "event" || envelope.Seq is null || envelope.Payload is null)
      return null;

    var outer = envelope.Payload.Value;
    if (outer.ValueKind != JsonValueKind.Object) return null;
    string outerType = outer.TryGetProperty("type", out var t) && t.ValueKind == JsonValueKind.String
      ? t.GetString() ?? string.Empty
      : string.Empty;
    JsonElement outerPayload = outer.TryGetProperty("payload", out var p) ? p : default;

    string? sessionId = null;
    string innerType = outerType;
    JsonElement innerPayload = outerPayload;

    if (outerType == "session_event" && outerPayload.ValueKind == JsonValueKind.Object)
    {
      if (outerPayload.TryGetProperty("session_id", out var sid) && sid.ValueKind == JsonValueKind.String)
        sessionId = sid.GetString();
      if (outerPayload.TryGetProperty("event", out var inner) && inner.ValueKind == JsonValueKind.Object)
      {
        innerType = inner.TryGetProperty("type", out var it) && it.ValueKind == JsonValueKind.String
          ? it.GetString() ?? string.Empty
          : string.Empty;
        innerPayload = inner.TryGetProperty("payload", out var ip) ? ip : default;
      }
    }

    return new RexControlEvent
    {
      Seq = envelope.Seq.Value,
      Type = outerType,
      Payload = outer.Clone(),
      SessionId = sessionId,
      InnerType = innerType,
      InnerPayload = innerPayload.ValueKind == JsonValueKind.Undefined ? default : innerPayload.Clone(),
    };
  }

  public static RexDataApc? ParseDataApc(ReadOnlySpan<byte> utf8Json)
  {
    try
    {
      return JsonSerializer.Deserialize(utf8Json, RexJsonContext.Default.RexDataApc);
    }
    catch (JsonException)
    {
      return null;
    }
  }

  public static T? Deserialize<T>(JsonElement? element, JsonTypeInfo<T> info) where T : class
  {
    if (element is null || element.Value.ValueKind != JsonValueKind.Object) return null;
    try
    {
      return element.Value.Deserialize(info);
    }
    catch (JsonException)
    {
      return null;
    }
  }
}
