using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Awaex;

namespace Awaex.Protocol;

public sealed class RexProtocolException : Exception
{
  public string? Code { get; }
  public int Status { get; }

  public RexProtocolException(string? code, string message, int status = 0) : base(message)
  {
    Code = code;
    Status = status;
  }
}

public sealed class RexBootstrapResult
{
  public RexBootstrapPayload Payload { get; }
  public string? ClientId => Payload.ClientId;
  public RexSessionView? View => Payload.SelectedSession?.View ?? Payload.AttachedSessions?[0]?.View;
  public string? SessionId => View?.SessionId ?? Payload.SelectedSession?.Session?.SessionId;
  public string? BlockId { get; }
  public string? ActiveWindowId => View?.ActiveWindowId;
  public string? Title { get; }

  public RexBootstrapResult(RexBootstrapPayload payload)
  {
    Payload = payload;
    var view = View;
    var window = SelectActiveWindow(view);
    BlockId = window is null ? null : (window.FocusedBlockId ?? FindFirstBlockId(window));
    Title = !string.IsNullOrEmpty(window?.Label) ? window!.Label
      : !string.IsNullOrEmpty(view?.Label) ? view!.Label
      : Payload.SelectedSession?.Session?.Label;
  }

  public static RexWindowView? SelectActiveWindow(RexSessionView? view)
  {
    if (view?.Windows is null || view.Windows.Count == 0) return null;
    if (!string.IsNullOrEmpty(view.ActiveWindowId))
    {
      foreach (var w in view.Windows)
      {
        if (w.WindowId == view.ActiveWindowId) return w;
      }
    }
    return view.Windows[0];
  }

  private static string? FindFirstBlockId(RexWindowView window)
  {
    if (window.Layers is not null)
    {
      foreach (var layer in window.Layers)
      {
        if (layer.Blocks is not null)
        {
          foreach (var block in layer.Blocks)
          {
            if (!string.IsNullOrEmpty(block.BlockId)) return block.BlockId;
          }
        }
        if (layer.Layout.HasValue)
        {
          var fromLayout = FindFirstBlockInLayout(layer.Layout.Value);
          if (!string.IsNullOrEmpty(fromLayout)) return fromLayout;
        }
      }
    }
    return null;
  }

  private static string? FindFirstBlockInLayout(JsonElement node)
  {
    if (node.ValueKind != JsonValueKind.Object) return null;
    if (node.TryGetProperty("block_id", out var bid) && bid.ValueKind == JsonValueKind.String &&
      !string.IsNullOrEmpty(bid.GetString()))
    {
      return bid.GetString();
    }
    if (node.TryGetProperty("split", out var split) && split.ValueKind == JsonValueKind.Object)
    {
      if (split.TryGetProperty("before", out var before))
      {
        var result = FindFirstBlockInLayout(before);
        if (!string.IsNullOrEmpty(result)) return result;
      }
      if (split.TryGetProperty("after", out var after))
      {
        var result = FindFirstBlockInLayout(after);
        if (!string.IsNullOrEmpty(result)) return result;
      }
    }
    return null;
  }

  public string? FindTicket(string? sessionId, string? blockId, string? dataRefId = null, string? subprotocol = null)
  {
    if (Payload.DataTickets is null) return null;
    foreach (var t in Payload.DataTickets)
    {
      if (string.IsNullOrEmpty(t.Ticket)) continue;
      if (sessionId is not null && t.SessionId != sessionId) continue;
      if (blockId is not null && t.BlockId != blockId) continue;
      if (dataRefId is not null && t.DataRefId != dataRefId) continue;
      if (subprotocol is not null && t.Subprotocol is not null && t.Subprotocol != subprotocol) continue;
      return t.Ticket;
    }
    return null;
  }
}

// 控制通道：hello/welcome 握手、按 seq 缓冲重放事件、有序方法串行化；
// 重连令牌仅存内存，绝不写日志。
public sealed class RexControlClient : IAsyncDisposable
{
  private const int EventBufferLimit = 4096;
  private static readonly TimeSpan InitialRetryDelay = TimeSpan.FromSeconds(1);
  private static readonly TimeSpan MaxRetryDelay = TimeSpan.FromSeconds(60);

  private readonly string _clientName;
  private readonly string _clientVersion;
  private readonly string _platform;
  private readonly SemaphoreSlim _connectGate = new(1, 1);
  private readonly SemaphoreSlim _orderedGate = new(1, 1);
  private readonly ConcurrentDictionary<string, PendingRequest> _pending = new(StringComparer.Ordinal);
  private readonly object _eventLock = new();
  private readonly List<BufferedEvent> _eventBuffer = new();
  private readonly CancellationTokenSource _shutdown = new();

  private RexTransport? _transport;
  private CancellationTokenSource? _readerCts;
  private Task? _readerTask;
  private Task? _reconnectTask;
  private string? _endpoint;
  private string? _reconnectToken; // NEVER log or expose
  private int _maxMessageBytes = 65536;
  private long _nextId;
  private long _maxSeqProcessed;
  private RexConnectionState _state = RexConnectionState.Disconnected;
  private int _disposed;

  public event Action<RexConnectionState, string>? StateChanged;
  public event Action<RexControlEvent>? EventReceived;
  /// <summary>自动重连成功后触发，订阅方应在此重新拉取 bootstrap 状态。</summary>
  public event Func<CancellationToken, Task>? Reconnected;

  public RexConnectionState State => _state;
  public int MaxMessageBytes => Volatile.Read(ref _maxMessageBytes);

  public RexControlClient(string clientName = "awaex", string clientVersion = awaex.AppVersion.Current, string? platform = null)
  {
    _clientName = clientName;
    _clientVersion = clientVersion;
    _platform = platform ?? (OperatingSystem.IsLinux() ? "linux" :
      OperatingSystem.IsWindows() ? "windows" :
      OperatingSystem.IsMacOS() ? "macos" : "other");
  }

  public async Task ConnectAsync(string endpoint, CancellationToken ct = default)
  {
    ThrowIfDisposed();
    await _connectGate.WaitAsync(ct).ConfigureAwait(false);
    try
    {
      _endpoint = endpoint;
      await ConnectOnceAsync(ct).ConfigureAwait(false);
    }
    finally
    {
      _connectGate.Release();
    }
  }

  private async Task ConnectOnceAsync(CancellationToken ct)
  {
    using var handshakeCts = CancellationTokenSource.CreateLinkedTokenSource(ct, _shutdown.Token);
    // 远程 SSH 隧道要经历认证、端口转发与 WebSocket 握手，10 秒容易误报超时。
    handshakeCts.CancelAfter(TimeSpan.FromSeconds(30));

    var transport = new RexTransport();
    await transport.ConnectAsync(_endpoint!, "/api/control", RexJson.ControlProtocol, handshakeCts.Token)
      .ConfigureAwait(false);
    try
    {
      var hello = new RexHello
      {
        ReconnectToken = _reconnectToken,
        Client = new RexClientInfo
        {
          Kind = "app",
          Platform = _platform,
          Name = _clientName,
          Version = _clientVersion,
        },
        ApiRevision = RexJson.ApiRevision,
        ApiMinRevision = 0,
      };
      var helloJson = RexJson.SerializeHello(hello);
      if (Encoding.UTF8.GetByteCount(helloJson) >= 512)
        throw new RexProtocolException("bad_request", "Hello message must stay under 512 bytes.", 400);
      await transport.SendTextAsync(helloJson, handshakeCts.Token).ConfigureAwait(false);

      var welcomeMessage = await transport.ReceiveAsync(handshakeCts.Token).ConfigureAwait(false);
      if (!welcomeMessage.IsText)
        throw new RexProtocolException("protocol_error", "Expected a text welcome message.", 1002);
      var welcome = RexJson.ParseWelcome(welcomeMessage.Text)
        ?? throw new RexProtocolException("protocol_error", "Invalid welcome JSON.", 1002);
      if (welcome.Type != "welcome" || welcome.Protocol != RexJson.ControlProtocol)
        throw new RexProtocolException("protocol_error", "Unexpected welcome type or protocol.", 1002);
      if (welcome.Limits is null || welcome.Limits.MaxMessageBytes < 65536)
        throw new RexProtocolException("protocol_error", "Server message limit is too small.", 1002);
      if (welcome.ApiRevision is > RexJson.ApiRevision)
        throw new RexProtocolException("revision_too_low", awaex.I18n.LanguageService.T("error.protocol.revision"), 400);

      // Keep newest reconnect token in memory only; never write it to logs/events.
      _reconnectToken = welcome.Client?.ReconnectToken ?? _reconnectToken;
      Volatile.Write(ref _maxMessageBytes, welcome.Limits.MaxMessageBytes);

      var readerCts = CancellationTokenSource.CreateLinkedTokenSource(_shutdown.Token);
      var previousTransport = _transport;
      _transport = transport;
      _readerCts?.Cancel();
      _readerCts?.Dispose();
      _readerCts = readerCts;
      _readerTask = ReaderLoopAsync(transport, readerCts.Token);
      if (previousTransport is not null) await previousTransport.DisposeAsync().ConfigureAwait(false);
      SetState(RexConnectionState.Connected, "已连接");
    }
    catch
    {
      await transport.DisposeAsync().ConfigureAwait(false);
      throw;
    }
  }

  private async Task ReaderLoopAsync(RexTransport transport, CancellationToken ct)
  {
    try
    {
      while (!ct.IsCancellationRequested)
      {
        var message = await transport.ReceiveAsync(ct).ConfigureAwait(false);
        if (message.IsText) HandleTextMessage(message.Text);
      }
    }
    catch (OperationCanceledException) when (ct.IsCancellationRequested)
    {
      // Clean shutdown of this connection.
    }
    catch (RexTransportClosedException ex)
    {
      HandleDisconnect(transport, ex.Status, ex.Reason);
    }
    catch (Exception ex)
    {
      HandleDisconnect(transport, 1006, ex.Message);
    }
  }

  private void HandleDisconnect(RexTransport transport, int status, string reason)
  {
    if (!ReferenceEquals(_transport, transport) || Volatile.Read(ref _disposed) != 0) return;
    _transport = null;
    _readerCts?.Cancel();
    _readerCts?.Dispose();
    _readerCts = null;

    lock (_eventLock) _eventBuffer.Clear();
    Interlocked.Exchange(ref _maxSeqProcessed, 0);
    FailAllPending(new RexProtocolException("connection_lost", "Control connection lost.", status));

    SetState(RexConnectionState.Reconnecting,
      status == 1000 && string.IsNullOrEmpty(reason) ? "control connection closed" : reason);
    if (_reconnectTask is null || _reconnectTask.IsCompleted)
      _reconnectTask = ReconnectLoopAsync();
  }

  private async Task ReconnectLoopAsync()
  {
    var delay = InitialRetryDelay;
    while (Volatile.Read(ref _disposed) == 0 && _transport is null)
    {
      try
      {
        await Task.Delay(delay, _shutdown.Token).ConfigureAwait(false);
      }
      catch (OperationCanceledException)
      {
        return;
      }
      try
      {
        await _connectGate.WaitAsync(_shutdown.Token).ConfigureAwait(false);
        try
        {
          if (_transport is not null) return;
          await ConnectOnceAsync(_shutdown.Token).ConfigureAwait(false);
        }
        finally
        {
          _connectGate.Release();
        }
        delay = InitialRetryDelay;
        var handler = Reconnected;
        if (handler is not null)
        {
          try
          {
            await handler(_shutdown.Token).ConfigureAwait(false);
          }
          catch
          {
            // Reconnection succeeded; state re-read errors are reported via callers.
          }
        }
        return;
      }
      catch (OperationCanceledException) when (_shutdown.IsCancellationRequested)
      {
        return;
      }
      catch
      {
        delay = TimeSpan.FromMilliseconds(Math.Min(delay.TotalMilliseconds * 2, MaxRetryDelay.TotalMilliseconds));
      }
    }
  }

  private void HandleTextMessage(string json)
  {
    var envelope = RexJson.ParseEnvelope(json);
    if (envelope is null || string.IsNullOrEmpty(envelope.Type)) return;
    switch (envelope.Type)
    {
      case "response":
        HandleResponse(envelope);
        break;
      case "event":
        var ev = RexJson.ParseEvent(json);
        if (ev is not null) BufferEvent(ev);
        break;
      default:
        // Unknown message types from newer servers are ignored.
        break;
    }
  }

  private void HandleResponse(RexControlEnvelope envelope)
  {
    if (envelope.Id is not null && _pending.TryRemove(envelope.Id, out PendingRequest? pending) && pending is not null)
    {
      // Events with seq <= response.seq are already baked into the result;
      // events with a higher seq happened after the request started and are replayed on top.
      long responseSeq = envelope.Seq ?? 0;
      var replay = FlushEventsForResult(responseSeq);
      foreach (var ev in replay) DispatchEvent(ev);
      if (envelope.Error is not null)
      {
        pending.Tcs.TrySetException(new RexProtocolException(
          envelope.Error.Code, envelope.Error.Message ?? "Rex request failed.", envelope.Error.Status));
      }
      else
      {
        pending.Tcs.TrySetResult(new RexControlResponse(envelope.Payload?.Clone(), responseSeq));
      }
    }
    else
    {
      // Orphan response (already timed out / disconnected); still respect seq ordering.
      var replay = FlushEventsForResult(envelope.Seq ?? 0);
      foreach (var ev in replay) DispatchEvent(ev);
    }
  }

  private void BufferEvent(RexControlEvent ev)
  {
    List<RexControlEvent>? toDispatch = null;
    lock (_eventLock)
    {
      if (ev.Seq <= _maxSeqProcessed) return;
      _eventBuffer.Add(new BufferedEvent(ev.Seq, ev));
      if (_eventBuffer.Count > 1) _eventBuffer.Sort((a, b) => a.Seq.CompareTo(b.Seq));

      // When no request is awaiting a seq, no response can retroactively cover these events.
      bool flushNow = _pending.Count == 0 || _eventBuffer.Count > EventBufferLimit;
      if (flushNow)
      {
        toDispatch = new List<RexControlEvent>(_eventBuffer.Count);
        foreach (var item in _eventBuffer)
        {
          if (item.Seq <= _maxSeqProcessed) continue;
          _maxSeqProcessed = item.Seq;
          toDispatch.Add(item.Event);
        }
        _eventBuffer.Clear();
      }
    }
    if (toDispatch is not null)
    {
      foreach (var e in toDispatch) DispatchEvent(e);
    }
  }

  private List<RexControlEvent> FlushEventsForResult(long responseSeq)
  {
    var replay = new List<RexControlEvent>();
    lock (_eventLock)
    {
      if (responseSeq > _maxSeqProcessed) _maxSeqProcessed = responseSeq;
      foreach (var item in _eventBuffer)
      {
        if (item.Seq <= responseSeq || item.Seq <= _maxSeqProcessed) continue;
        _maxSeqProcessed = item.Seq;
        replay.Add(item.Event);
      }
      _eventBuffer.Clear();
    }
    return replay;
  }

  private void DispatchEvent(RexControlEvent ev)
  {
    var handler = EventReceived;
    if (handler is null) return;
    try
    {
      handler(ev);
    }
    catch
    {
      // A subscriber failure must not stop the control reader loop.
    }
  }

  private void FailAllPending(Exception error)
  {
    PendingRequest[] snapshot;
    lock (_pending) snapshot = new List<PendingRequest>(_pending.Values).ToArray();
    foreach (var pending in snapshot) pending.Tcs.TrySetException(error);
    _pending.Clear();
  }

  public Task<JsonElement?> CallAsync(string method, JsonObject? payload, CancellationToken ct = default)
    => CallCoreAsync(method, payload, ordered: false, ct);

  // Rex 的有序方法（client.key、block.event、session.own_block 等）须串行发送。
  public Task<JsonElement?> CallOrderedAsync(string method, JsonObject? payload, CancellationToken ct = default)
    => CallCoreAsync(method, payload, ordered: true, ct);

  private async Task<JsonElement?> CallCoreAsync(string method, JsonObject? payload, bool ordered, CancellationToken ct)
  {
    ThrowIfDisposed();
    if (string.IsNullOrEmpty(method)) throw new ArgumentException("Method is required.", nameof(method));
    if (ordered) await _orderedGate.WaitAsync(ct).ConfigureAwait(false);
    try
    {
      var transport = _transport
        ?? throw new RexProtocolException("not_connected", "Control connection is not open.", 0);
      var id = Interlocked.Increment(ref _nextId).ToString(CultureInfo.InvariantCulture);
      var tcs = new TaskCompletionSource<RexControlResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
      _pending[id] = new PendingRequest(tcs);
      try
      {
        var json = RexJson.CreateRequest(id, method, payload);
        int limit = Volatile.Read(ref _maxMessageBytes);
        if (Encoding.UTF8.GetByteCount(json) > limit)
          throw new RexProtocolException("too_large", "Request exceeds the server's message limit.", 413);
        await transport.SendTextAsync(json, ct).ConfigureAwait(false);
        var response = await tcs.Task.WaitAsync(ct).ConfigureAwait(false);
        return response.Payload;
      }
      catch
      {
        _pending.TryRemove(id, out _);
        throw;
      }
    }
    finally
    {
      if (ordered) _orderedGate.Release();
    }
  }

  // 新连接的首个请求：订阅事件并返回服务端状态和数据票据。
  public async Task<RexBootstrapResult> BootstrapAsync(CancellationToken ct = default)
  {
    var payload = new JsonObject
    {
      ["event_scope"] = "session",
      ["data_tickets"] = new JsonArray(new JsonObject
      {
        ["creator_name"] = RexJson.TerminalCreator,
        ["data_ref_id"] = RexJson.TerminalDataRef,
        ["subprotocol"] = RexJson.DataProtocol,
      })
    };
    var result = await CallAsync("session.bootstrap", payload, ct).ConfigureAwait(false);
    var bootstrap = RexJson.Deserialize(result, RexJsonContext.Default.RexBootstrapPayload)
      ?? throw new RexProtocolException("internal", "Empty session.bootstrap result.", 500);
    return new RexBootstrapResult(bootstrap);
  }

  public async Task<string> GetDataTicketAsync(string sessionId, string blockId, CancellationToken ct = default)
  {
    var payload = new JsonObject
    {
      ["session_id"] = sessionId,
      ["block_id"] = blockId,
      ["data_ref_id"] = RexJson.TerminalDataRef,
      ["subprotocol"] = RexJson.DataProtocol,
    };
    var result = await CallAsync("data.connect", payload, ct).ConfigureAwait(false);
    var ticket = RexJson.Deserialize(result, RexJsonContext.Default.RexDataConnectResult)?.Ticket;
    if (string.IsNullOrEmpty(ticket))
      throw new RexProtocolException("not_found", "Server did not return a data ticket.", 404);
    return ticket;
  }

  private void SetState(RexConnectionState state, string detail)
  {
    _state = state;
    try
    {
      StateChanged?.Invoke(state, detail);
    }
    catch
    {
      // Ignore subscriber failures.
    }
  }

  private void ThrowIfDisposed()
  {
    if (Volatile.Read(ref _disposed) != 0) throw new ObjectDisposedException(nameof(RexControlClient));
  }

  public async ValueTask DisposeAsync()
  {
    if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
    _shutdown.Cancel();
    _readerCts?.Cancel();
    _readerCts?.Dispose();
    FailAllPending(new ObjectDisposedException(nameof(RexControlClient)));
    if (_transport is not null) await _transport.DisposeAsync().ConfigureAwait(false);
    _transport = null;
    _shutdown.Dispose();
    _connectGate.Dispose();
    _orderedGate.Dispose();
  }

  private sealed class PendingRequest
  {
    public TaskCompletionSource<RexControlResponse> Tcs { get; }
    public PendingRequest(TaskCompletionSource<RexControlResponse> tcs) => Tcs = tcs;
  }

  private readonly struct RexControlResponse
  {
    public JsonElement? Payload { get; }
    public long Seq { get; }
    public RexControlResponse(JsonElement? payload, long seq)
    {
      Payload = payload;
      Seq = seq;
    }
  }

  private readonly struct BufferedEvent
  {
    public long Seq { get; }
    public RexControlEvent Event { get; }
    public BufferedEvent(long seq, RexControlEvent ev)
    {
      Seq = seq;
      Event = ev;
    }
  }
}
