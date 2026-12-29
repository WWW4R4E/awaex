using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Awaex;

namespace Awaex.Protocol;

// REJECT（0x82）拒绝原因码。
public sealed class RexDataRejectException : Exception
{
  public byte Reason { get; }
  public RexDataRejectException(byte reason, string description)
    : base($"Rex data handshake rejected (0x{reason:X2}): {description}")
  {
    Reason = reason;
  }

  public static string Describe(byte reason) => reason switch
  {
    0x01 => "ticket or token unknown, expired, already used, wrong user, or session gone",
    0x02 => "this client already has a connection to the same data source (use RESUME)",
    0x03 => "stream unavailable (block closed or RESUME counted fewer bytes than sent)",
    0x04 => "server limit reached; try again later",
    0x05 => "malformed or late handshake, or RESUME counted more bytes than sent",
    0x06 => "server failure",
    0x07 => "ticket or token issued for a different subprotocol",
    _ => "unknown reason",
  };
}

/// <summary>Rex 终端数据流：HELLO/RESUME/WELCOME/REJECT 握手、精确字节计数、APC 过滤与 60 秒内 RESUME 重连。</summary>
public sealed class RexDataClient : IAsyncDisposable
{
  private const int SnapshotMaxBytes = 32 * 1024 * 1024;
  private const int MaxApcBytes = 256 * 1024;
  private const ulong ResumeWindowSeconds = 60;
  private static readonly byte[] SnapshotMagic = Encoding.ASCII.GetBytes("GHOSTSNP");
  // ESC _ rex1;
  private static readonly byte[] ApcPrefix = { 0x1B, (byte)'_', (byte)'r', (byte)'e', (byte)'x', (byte)'1', (byte)';' };

  private readonly Func<CancellationToken, Task<string>>? _ticketProvider;
  private readonly SemaphoreSlim _connectGate = new(1, 1);
  private readonly CancellationTokenSource _shutdown = new();

  private RexTransport? _transport;
  private CancellationTokenSource? _readerCts;
  private Task? _readerTask;
  private Task? _reconnectTask;
  private string? _endpoint;
  private byte[]? _resumeToken; // 16 bytes from WELCOME; never logged
  private ulong _channelNonce;
  private uint _keepaliveMs;
  private long _consumedBytes;
  private RexConnectionState _state = RexConnectionState.Disconnected;
  private int _disposed;

  // Snapshot state: the terminal stream begins with a GHOSTSNP binary snapshot,
  // followed immediately by a Rex resize APC. Because the snapshot is opaque to the
  // core library (native decoding happens in the desktop head), we treat the FIRST
  // contiguous prefix of the stream up to that first matching resize APC as the
  // snapshot and emit it verbatim via SnapshotReceived. A 32 MiB cap protects against
  // unbounded buffering if a server ever omits the resize APC.
  private SnapshotStage _snapshotStage = SnapshotStage.WaitingForSnapshot;
  private List<byte> _snapshotBuffer = new();
  private int _snapshotScanOffset;

  // Streaming APC state machine (handles arbitrary WebSocket frame boundaries).
  private ApcStage _apcStage = ApcStage.Normal;
  private readonly List<byte> _candidate = new();

  public event Action<byte[]>? SnapshotReceived;
  public event Action<byte[]>? VtDataReceived;
  public event Action<RexTerminalGridSize>? ResizeReceived;
  public event Action<RexTerminalColors>? ThemeReceived;
  public event Action<int>? ChildExited;
  public event Action<RexConnectionState, string>? StateChanged;
  /// <summary>连接永久关闭时触发（如 status 4000 表示终端块已关闭）。</summary>
  public event Action<int, string>? PermanentClosed;

  // 宿主解码器判定 GHOSTSNP 是否完整；未注入时回退到 resize APC 边界。
  public Func<byte[], bool>? SnapshotComplete { get; set; }

  public RexConnectionState State => _state;
  public uint KeepaliveMs => _keepaliveMs;
  public ulong ChannelNonce => _channelNonce;
  internal byte[]? ResumeTokenCopy => (byte[]?)_resumeToken?.Clone();

  // 已交给消费方的流字节数（快照、VT、APC 均计入），RESUME 时须原样上报。
  public ulong ConsumedBytes => unchecked((ulong)Interlocked.Read(ref _consumedBytes));

  // ticketProvider 在 HELLO / 重连时获取新的 data.connect 票据。
  public RexDataClient(Func<CancellationToken, Task<string>>? ticketProvider = null)
  {
    _ticketProvider = ticketProvider;
  }

  public async Task StartAsync(string endpoint, string ticket, CancellationToken ct = default)
  {
    ThrowIfDisposed();
    var ticketBytes = DecodeTicket(ticket);
    await _connectGate.WaitAsync(ct).ConfigureAwait(false);
    try
    {
      _endpoint = endpoint;
      ResetStreamState(consumed: 0, expectSnapshot: true);
      var handshake = new byte[17];
      handshake[0] = 0x01;
      Buffer.BlockCopy(ticketBytes, 0, handshake, 1, 16);
      await ConnectWithHandshakeAsync(handshake, ct).ConfigureAwait(false);
    }
    finally
    {
      _connectGate.Release();
    }
  }

  public async Task StartResumeAsync(string endpoint, byte[] resumeToken, ulong consumed, CancellationToken ct = default)
  {
    ThrowIfDisposed();
    if (resumeToken is null || resumeToken.Length != 16)
      throw new ArgumentException("RESUME token must be exactly 16 bytes.", nameof(resumeToken));
    await _connectGate.WaitAsync(ct).ConfigureAwait(false);
    try
    {
      _endpoint = endpoint;
      ResetStreamState(consumed: consumed, expectSnapshot: consumed == 0);
      var handshake = new byte[25];
      handshake[0] = 0x02;
      Buffer.BlockCopy(resumeToken, 0, handshake, 1, 16);
      BinaryPrimitives.WriteUInt64LittleEndian(handshake.AsSpan(17, 8), consumed);
      await ConnectWithHandshakeAsync(handshake, ct).ConfigureAwait(false);
    }
    finally
    {
      _connectGate.Release();
    }
  }

  // 22 字符无填充 base64url 票据解码为 16 字节。
  public static byte[] DecodeTicket(string ticket)
  {
    if (string.IsNullOrWhiteSpace(ticket))
      throw new ArgumentException("Data ticket is empty.", nameof(ticket));
    var s = ticket.Replace('-', '+').Replace('_', '/');
    switch (s.Length % 4)
    {
      case 2: s += "=="; break;
      case 3: s += "="; break;
      case 1: throw new ArgumentException("Malformed base64url data ticket.", nameof(ticket));
    }
    byte[] bytes;
    try
    {
      bytes = Convert.FromBase64String(s);
    }
    catch (FormatException ex)
    {
      throw new ArgumentException("Malformed base64url data ticket.", nameof(ticket), ex);
    }
    if (bytes.Length != 16)
      throw new ArgumentException($"Data ticket must decode to 16 bytes (got {bytes.Length}).", nameof(ticket));
    return bytes;
  }

  private async Task ConnectWithHandshakeAsync(byte[] handshake, CancellationToken ct)
  {
    using var handshakeCts = CancellationTokenSource.CreateLinkedTokenSource(ct, _shutdown.Token);
    handshakeCts.CancelAfter(TimeSpan.FromSeconds(10));
    var transport = new RexTransport();
    await transport.ConnectAsync(_endpoint!, "/api/data", RexJson.DataProtocol, handshakeCts.Token)
      .ConfigureAwait(false);
    try
    {
      await transport.SendBinaryAsync(handshake, handshakeCts.Token).ConfigureAwait(false);
      var reply = await transport.ReceiveAsync(handshakeCts.Token).ConfigureAwait(false);
      if (!reply.IsBinary || reply.Binary.Length == 0)
        throw new RexProtocolException("protocol_error", "Expected a binary handshake reply.", 1002);
      ParseWelcome(reply.Binary);

      var readerCts = CancellationTokenSource.CreateLinkedTokenSource(_shutdown.Token);
      var oldTransport = _transport;
      _transport = transport;
      _readerCts?.Cancel();
      _readerCts?.Dispose();
      _readerCts = readerCts;
      _readerTask = ReaderLoopAsync(transport, readerCts.Token);
      if (oldTransport is not null) await oldTransport.DisposeAsync().ConfigureAwait(false);
      SetState(RexConnectionState.Connected, string.Empty);
    }
    catch
    {
      await transport.DisposeAsync().ConfigureAwait(false);
      throw;
    }
  }

  private void ParseWelcome(byte[] message)
  {
    if (message[0] == 0x82)
    {
      byte reason = message.Length > 1 ? message[1] : (byte)0;
      throw new RexDataRejectException(reason, RexDataRejectException.Describe(reason));
    }
    if (message[0] != 0x81 || message.Length != 32)
      throw new RexProtocolException("protocol_error", "Invalid data WELCOME message.", 1002);
    _resumeToken = new byte[16];
    Buffer.BlockCopy(message, 1, _resumeToken, 0, 16);
    // Bytes 17..19 are three zero bytes.
    _keepaliveMs = BinaryPrimitives.ReadUInt32LittleEndian(message.AsSpan(20, 4));
    _channelNonce = BinaryPrimitives.ReadUInt64LittleEndian(message.AsSpan(24, 8));
    if (_channelNonce == 0)
      throw new RexProtocolException("protocol_error", "Data WELCOME nonce must be non-zero.", 1002);
  }

  private void ResetStreamState(ulong consumed, bool expectSnapshot)
  {
    Interlocked.Exchange(ref _consumedBytes, unchecked((long)consumed));
    _snapshotStage = expectSnapshot ? SnapshotStage.WaitingForSnapshot : SnapshotStage.Streaming;
    _snapshotBuffer.Clear();
    _snapshotScanOffset = 0;
    _candidate.Clear();
    _apcStage = ApcStage.Normal;
  }

  private async Task ReaderLoopAsync(RexTransport transport, CancellationToken ct)
  {
    try
    {
      while (!ct.IsCancellationRequested)
      {
        var message = await transport.ReceiveAsync(ct).ConfigureAwait(false);
        if (message.IsBinary && message.Binary.Length > 0)
          ProcessStreamBytes(message.Binary);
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

    bool streamEnded = status == 4000 || status == 1000 ||
      reason.Equals("block closed", StringComparison.OrdinalIgnoreCase);
    if (streamEnded)
    {
      // A closed block ends its data stream normally; it is not a connection error.
      SetState(RexConnectionState.Disconnected, string.IsNullOrEmpty(reason) ? "data stream ended" : reason);
      try { PermanentClosed?.Invoke(status, reason); } catch { }
      return;
    }

    SetState(RexConnectionState.Reconnecting, reason);
    if (_reconnectTask is null || _reconnectTask.IsCompleted)
      _reconnectTask = ReconnectLoopAsync(DateTime.UtcNow, status, reason);
  }

  private async Task ReconnectLoopAsync(DateTime closedAtUtc, int closeStatus, string closeReason)
  {
    var delay = TimeSpan.FromMilliseconds(250);
    // 1013 "data reconnect required" means start a new stream with a fresh ticket.
    bool resumeAllowed = closeStatus != 1013 &&
      !closeReason.Contains("data reconnect required", StringComparison.OrdinalIgnoreCase) &&
      _resumeToken is not null;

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

      // The server keeps the stream for a RESUME for 60 seconds after the drop.
      if (resumeAllowed && DateTime.UtcNow - closedAtUtc < TimeSpan.FromSeconds(ResumeWindowSeconds))
      {
        try
        {
          await _connectGate.WaitAsync(_shutdown.Token).ConfigureAwait(false);
          try
          {
            if (_transport is not null) return;
            var token = _resumeToken;
            if (token is null) { resumeAllowed = false; continue; }
            var handshake = new byte[25];
            handshake[0] = 0x02;
            Buffer.BlockCopy(token, 0, handshake, 1, 16);
            // Keep the exact consumed counter across a successful RESUME.
            var savedConsumed = ConsumedBytes;
            BinaryPrimitives.WriteUInt64LittleEndian(handshake.AsSpan(17, 8), savedConsumed);
            ResetStreamState(savedConsumed, expectSnapshot: savedConsumed == 0);
            await ConnectWithHandshakeAsync(handshake, _shutdown.Token).ConfigureAwait(false);
            return;
          }
          finally
          {
            _connectGate.Release();
          }
        }
        catch (OperationCanceledException) when (_shutdown.IsCancellationRequested)
        {
          return;
        }
        catch (RexDataRejectException ex) when (ex.Reason == 0x02)
        {
          // An old connection to this data source still exists: retry RESUME to replace it.
          delay = TimeSpan.FromMilliseconds(Math.Min(delay.TotalMilliseconds * 2, 2000));
          continue;
        }
        catch (RexDataRejectException)
        {
          // Refused RESUME -> start over with a fresh ticket and HELLO.
          resumeAllowed = false;
          _resumeToken = null;
          delay = TimeSpan.FromMilliseconds(250);
          continue;
        }
        catch (RexProtocolException ex) when (ex.Code == "data reconnect required")
        {
          resumeAllowed = false;
          _resumeToken = null;
          delay = TimeSpan.FromMilliseconds(250);
          continue;
        }
        catch
        {
          delay = TimeSpan.FromMilliseconds(Math.Min(delay.TotalMilliseconds * 2, 2000));
          continue;
        }
      }

      // Fresh HELLO using a new data.connect ticket.
      resumeAllowed = false;
      if (_ticketProvider is null)
      {
        delay = TimeSpan.FromMilliseconds(Math.Min(delay.TotalMilliseconds * 2, 2000));
        continue;
      }
      try
      {
        var ticket = await _ticketProvider(_shutdown.Token).ConfigureAwait(false);
        var ticketBytes = DecodeTicket(ticket);
        await _connectGate.WaitAsync(_shutdown.Token).ConfigureAwait(false);
        try
        {
          if (_transport is not null) return;
          ResetStreamState(consumed: 0, expectSnapshot: true);
          var handshake = new byte[17];
          handshake[0] = 0x01;
          Buffer.BlockCopy(ticketBytes, 0, handshake, 1, 16);
          await ConnectWithHandshakeAsync(handshake, _shutdown.Token).ConfigureAwait(false);
          return;
        }
        finally
        {
          _connectGate.Release();
        }
      }
      catch (OperationCanceledException) when (_shutdown.IsCancellationRequested)
      {
        return;
      }
      catch
      {
        delay = TimeSpan.FromMilliseconds(Math.Min(delay.TotalMilliseconds * 2, 2000));
      }
    }
  }

  private void ProcessStreamBytes(byte[] bytes)
  {
    int index = 0;
    while (index < bytes.Length)
    {
      switch (_snapshotStage)
      {
        case SnapshotStage.WaitingForSnapshot:
          {
            // Decide whether this stream actually starts with a GHOSTSNP snapshot.
            int take = Math.Min(8 - _snapshotBuffer.Count, bytes.Length - index);
            for (int i = 0; i < take; i++) _snapshotBuffer.Add(bytes[index + i]);
            index += take;
            if (_snapshotBuffer.Count < 8) return;
            bool isSnapshot = true;
            for (int i = 0; i < SnapshotMagic.Length; i++)
            {
              if (_snapshotBuffer[i] != SnapshotMagic[i]) { isSnapshot = false; break; }
            }
            if (isSnapshot)
            {
              _snapshotStage = SnapshotStage.BufferingSnapshot;
              _snapshotScanOffset = 0;
            }
            else
            {
              var buffered = _snapshotBuffer.ToArray();
              _snapshotBuffer.Clear();
              _snapshotStage = SnapshotStage.Streaming;
              ProcessStreaming(buffered);
            }
            break;
          }
        case SnapshotStage.BufferingSnapshot:
          {
            if (TryProcessSnapshotChunk(bytes, ref index)) break;
            // Still buffering; avoid unbounded memory on a malformed stream.
            if (_snapshotBuffer.Count > SnapshotMaxBytes)
            {
              var snapshot = _snapshotBuffer.ToArray();
              _snapshotBuffer.Clear();
              _snapshotStage = SnapshotStage.Streaming;
              EmitSnapshot(snapshot);
            }
            break;
          }
        case SnapshotStage.Streaming:
          {
            ProcessStreaming(bytes.AsSpan(index));
            index = bytes.Length;
            break;
          }
      }
    }
  }

  // 快照边界优先由宿主解码器判定；非活动块不会收到 resize APC，不能依赖它来放行快照。
  private bool TryProcessSnapshotChunk(byte[] bytes, ref int index)
  {
    int take = Math.Min(4096, bytes.Length - index);
    for (int i = 0; i < take; i++) _snapshotBuffer.Add(bytes[index + i]);
    index += take;

    byte[] candidate = _snapshotBuffer.ToArray();
    if (SnapshotComplete is not null && SnapshotComplete(candidate))
    {
      // 整段（含可能的尾部 VT）交给 LoadSnapshot，由其按 SOURCE_OFFSET 拆出 trailingVt。
      _snapshotBuffer.Clear();
      _snapshotScanOffset = 0;
      _snapshotStage = SnapshotStage.Streaming;
      _candidate.Clear();
      _apcStage = ApcStage.Normal;
      EmitSnapshot(candidate);
      return true;
    }

    var buffer = CollectionsMarshal.AsSpan(_snapshotBuffer);
    if (TryFindResizeApc(buffer, _snapshotScanOffset, out int apcStart, out int apcEnd, out var apc, out int resumeScan))
    {
      var snapshot = new byte[apcStart];
      buffer.Slice(0, apcStart).CopyTo(snapshot);
      var trailing = new byte[buffer.Length - apcEnd];
      buffer.Slice(apcEnd).CopyTo(trailing);

      _snapshotBuffer.Clear();
      _snapshotScanOffset = 0;
      _snapshotStage = SnapshotStage.Streaming;
      _candidate.Clear();
      _apcStage = ApcStage.Normal;

      EmitSnapshot(snapshot);
      HandleApc(apc);
      _consumedBytes += apcEnd - apcStart;
      if (trailing.Length > 0) ProcessStreaming(trailing);
      return true;
    }
    // Resume scanning at the start of an incomplete APC, or just before the tail
    // so a prefix split across chunks is still detected.
    _snapshotScanOffset = resumeScan;
    return false;
  }

  private bool TryFindResizeApc(
    ReadOnlySpan<byte> buffer, int start,
    out int apcStart, out int apcEnd, out RexDataApc? apc, out int resumeScan)
  {
    apcStart = 0;
    apcEnd = 0;
    apc = null;
    resumeScan = Math.Max(0, buffer.Length - ApcPrefix.Length - 1);
    for (int i = Math.Max(0, start); i <= buffer.Length - ApcPrefix.Length; i++)
    {
      if (buffer[i] != 0x1B) continue;
      bool prefixMatches = true;
      for (int k = 1; k < ApcPrefix.Length; k++)
      {
        if (buffer[i + k] != ApcPrefix[k]) { prefixMatches = false; break; }
      }
      if (!prefixMatches) continue;

      int p = i + ApcPrefix.Length;
      ulong nonce = 0;
      int digits = 0;
      bool overflow = false;
      while (p < buffer.Length && buffer[p] >= (byte)'0' && buffer[p] <= (byte)'9')
      {
        digits++;
        ulong digit = (ulong)(buffer[p] - (byte)'0');
        if (nonce > (ulong.MaxValue - digit) / 10) overflow = true;
        else nonce = nonce * 10 + digit;
        p++;
      }
      if (digits == 0 || overflow || p >= buffer.Length || buffer[p] != (byte)';')
        continue;
      if (nonce != _channelNonce) continue;
      p++;

      int q = p;
      while (q + 1 < buffer.Length && !(buffer[q] == 0x1B && buffer[q + 1] == 0x5C)) q++;
      if (q + 1 >= buffer.Length)
      {
        resumeScan = i; // Need more bytes to finish this APC.
        return false;
      }
      var candidate = RexJson.ParseDataApc(buffer.Slice(p, q - p));
      if (candidate?.Type == "resize")
      {
        apcStart = i;
        apcEnd = q + 2;
        apc = candidate;
        return true;
      }
    }
    return false;
  }

  private void ProcessStreaming(ReadOnlySpan<byte> data)
  {
    int index = 0;
    while (index < data.Length)
    {
      switch (_apcStage)
      {
        case ApcStage.Normal:
          {
            int esc = -1;
            for (int i = index; i < data.Length; i++)
            {
              if (data[i] == 0x1B) { esc = i; break; }
            }
            if (esc < 0)
            {
              EmitVt(data.Slice(index));
              index = data.Length;
              break;
            }
            if (esc > index) EmitVt(data.Slice(index, esc - index));
            _candidate.Clear();
            _candidate.Add(0x1B);
            _apcStage = ApcStage.Esc;
            index = esc + 1;
            break;
          }
        case ApcStage.Esc:
          {
            byte b = data[index++];
            if (b == (byte)'_')
            {
              _candidate.Add(b);
              _apcStage = ApcStage.Prefix;
            }
            else
            {
              RejectCandidateAndHandleByte(b);
            }
            break;
          }
        case ApcStage.Prefix:
          {
            byte b = data[index++];
            int pos = _candidate.Count;
            if (pos < ApcPrefix.Length && b == ApcPrefix[pos])
            {
              _candidate.Add(b);
              if (_candidate.Count == ApcPrefix.Length) _apcStage = ApcStage.Nonce;
            }
            else
            {
              RejectCandidateAndHandleByte(b);
            }
            break;
          }
        case ApcStage.Nonce:
          {
            byte b = data[index++];
            if (b == (byte)';')
            {
              _candidate.Add(b);
              _apcStage = ApcStage.Json;
            }
            else if (b >= (byte)'0' && b <= (byte)'9' && _candidate.Count < ApcPrefix.Length + 20)
            {
              _candidate.Add(b);
            }
            else
            {
              RejectCandidateAndHandleByte(b);
            }
            break;
          }
        case ApcStage.Json:
          {
            byte b = data[index++];
            _candidate.Add(b);
            int count = _candidate.Count;
            if (b == (byte)0x5C && count >= 2 && _candidate[count - 2] == 0x1B)
            {
              var candidate = CollectionsMarshal.AsSpan(_candidate);
              if (TryHandleCompleteApc(candidate))
              {
                _consumedBytes += candidate.Length;
              }
              else
              {
                EmitVt(candidate);
              }
              _candidate.Clear();
              _apcStage = ApcStage.Normal;
            }
            else if (count > MaxApcBytes)
            {
              // Far too long for a Rex control message: it was printed by a program.
              EmitVt(CollectionsMarshal.AsSpan(_candidate));
              _candidate.Clear();
              _apcStage = ApcStage.Normal;
            }
            break;
          }
      }
    }
  }

  private void RejectCandidateAndHandleByte(byte b)
  {
    if (_candidate.Count > 0) EmitVt(CollectionsMarshal.AsSpan(_candidate));
    _candidate.Clear();
    _apcStage = ApcStage.Normal;
    if (b == 0x1B)
    {
      _candidate.Add(b);
      _apcStage = ApcStage.Esc;
    }
    else
    {
      EmitVt(stackalloc byte[] { b });
    }
  }

  // 仅当 APC 携带 WELCOME nonce 时视为 Rex 控制消息；否则作为 VT 原样输出。
  private bool TryHandleCompleteApc(ReadOnlySpan<byte> candidate)
  {
    // Layout: ESC _ rex1 ; <decimal nonce> ; <json> ESC \
    int semicolon = candidate.Slice(ApcPrefix.Length).IndexOf((byte)';');
    if (semicolon < 0) return false;
    var nonceSpan = candidate.Slice(ApcPrefix.Length, semicolon);
    ulong nonce = 0;
    foreach (byte b in nonceSpan)
    {
      if (b < (byte)'0' || b > (byte)'9') return false;
      ulong digit = (ulong)(b - (byte)'0');
      if (nonce > (ulong.MaxValue - digit) / 10) return false;
      nonce = nonce * 10 + digit;
    }
    if (nonce != _channelNonce) return false;

    int jsonStart = ApcPrefix.Length + semicolon + 1;
    var jsonSpan = candidate.Slice(jsonStart, candidate.Length - jsonStart - 2); // strip ESC \
    HandleApc(RexJson.ParseDataApc(jsonSpan));
    return true;
  }

  private void HandleApc(RexDataApc? apc)
  {
    if (apc is null) return;
    try
    {
      switch (apc.Type)
      {
        case "resize":
          ResizeReceived?.Invoke(new RexTerminalGridSize(
            apc.Cols ?? 80, apc.Rows ?? 24,
            apc.CellWidthPx ?? 0, apc.CellHeightPx ?? 0));
          break;
        case "theme":
          ThemeReceived?.Invoke(new RexTerminalColors(
            apc.Foreground, apc.Background, apc.Cursor, apc.Scheme));
          break;
        case "child_exited":
          ChildExited?.Invoke(apc.ExitCode ?? 0);
          break;
        default:
          break;
      }
    }
    catch
    {
      // Subscriber failure must not break the data reader loop.
    }
  }

  private void EmitSnapshot(byte[] snapshot)
  {
    try { SnapshotReceived?.Invoke(snapshot); } catch { }
    _consumedBytes += snapshot.Length;
  }

  private void EmitVt(ReadOnlySpan<byte> bytes)
  {
    if (bytes.IsEmpty) return;
    try { VtDataReceived?.Invoke(bytes.ToArray()); } catch { }
    _consumedBytes += bytes.Length;
  }

  private void SetState(RexConnectionState state, string detail)
  {
    _state = state;
    try { StateChanged?.Invoke(state, detail); } catch { }
  }

  private void ThrowIfDisposed()
  {
    if (Volatile.Read(ref _disposed) != 0) throw new ObjectDisposedException(nameof(RexDataClient));
  }

  public async ValueTask DisposeAsync()
  {
    if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
    _shutdown.Cancel();
    _readerCts?.Cancel();
    _readerCts?.Dispose();
    if (_transport is not null) await _transport.DisposeAsync().ConfigureAwait(false);
    _transport = null;
    _shutdown.Dispose();
    _connectGate.Dispose();
  }

  private enum SnapshotStage
  {
    WaitingForSnapshot,
    BufferingSnapshot,
    Streaming,
  }

  private enum ApcStage
  {
    Normal,
    Esc,
    Prefix,
    Nonce,
    Json,
  }
}
