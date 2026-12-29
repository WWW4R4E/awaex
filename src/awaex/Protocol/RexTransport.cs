using System;
using System.Buffers;
using System.Buffers.Binary;
using System.IO;
using System.IO.Pipes;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Awaex.Protocol;

public readonly struct RexTransportMessage
{
  public bool IsText { get; }
  public bool IsBinary { get; }
  public string Text { get; }
  public byte[] Binary { get; }

  private RexTransportMessage(bool isText, string text, byte[] binary)
  {
    IsText = isText;
    IsBinary = !isText;
    Text = text;
    Binary = binary;
  }

  public static RexTransportMessage FromText(string text) => new(true, text, Array.Empty<byte>());
  public static RexTransportMessage FromBinary(byte[] binary) => new(false, string.Empty, binary);
}

// ssh 还没有口令：调用方应就地提示输入，再用同一次连接重试。
public sealed class RexSshSecretRequiredException : Exception
{
  public string Target { get; }

  public RexSshSecretRequiredException(string target)
    : base("The SSH host " + target + " needs a secret.") => Target = target;
}

public sealed class RexTransportClosedException : Exception
{
  public int Status { get; }
  public string Reason { get; }

  public RexTransportClosedException(int status, string reason)
    : base($"Rex connection closed (status {status}{(string.IsNullOrEmpty(reason) ? "" : ", " + reason)}).")
  {
    Status = status;
    Reason = reason ?? string.Empty;
  }
}

// 本地 Unix 套接字/命名管道需手工完成 HTTP/1.1 Upgrade，再交给 WebSocket.CreateFromStream；
// 本类不写日志，避免泄露重连令牌或数据票据。
public sealed class RexTransport : IAsyncDisposable
{
  private const int MaxMessageBytes = 4 * 1024 * 1024;
  private static readonly UTF8Encoding StrictUtf8 = new(false, true);

  private ClientWebSocket? _clientWebSocket;
  private WebSocket? _webSocket;
  private Socket? _unixSocket;
  private NetworkStream? _unixStream;
  private NamedPipeClientStream? _pipeStream;
  private readonly SemaphoreSlim _sendGate = new(1, 1);
  private int _disposed;

  public bool IsConnected => Volatile.Read(ref _disposed) == 0 && _webSocket is not null &&
                 (_webSocket.State == WebSocketState.Open || _webSocket.State == WebSocketState.CloseReceived);

  // endpoint 支持 unix:///path、/absolute/path、Windows 命名管道 npipe:////./pipe/name、ws://、wss://
  // 与 ssh://user@host[:port]（ssh -L 转发远端 Rex Server 的监听 socket）；path 如 /api/control、/api/data。
  public async Task ConnectAsync(string endpoint, string path, string subprotocol, CancellationToken ct = default)
  {
    ThrowIfDisposed();
    if (string.IsNullOrWhiteSpace(endpoint)) throw new ArgumentException("Endpoint is required.", nameof(endpoint));
    if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("Path is required.", nameof(path));
    if (string.IsNullOrWhiteSpace(subprotocol)) throw new ArgumentException("Subprotocol is required.", nameof(subprotocol));
    if (!path.StartsWith("/", StringComparison.Ordinal)) path = "/" + path;

    if (TryGetUnixSocketPath(endpoint, out var socketPath))
    {
      await ConnectUnixAsync(socketPath, path, subprotocol, ct).ConfigureAwait(false);
    }
    else if (TryGetNamedPipeName(endpoint, out var pipeName))
    {
      if (!OperatingSystem.IsWindows()) throw new ArgumentException(DescribeUnsupportedEndpoint(endpoint));
      await ConnectNamedPipeAsync(pipeName, path, subprotocol, ct).ConfigureAwait(false);
    }
    else if (endpoint.StartsWith("ws://", StringComparison.OrdinalIgnoreCase) ||
         endpoint.StartsWith("wss://", StringComparison.OrdinalIgnoreCase))
    {
      await ConnectTcpAsync(endpoint, path, subprotocol, ct).ConfigureAwait(false);
    }
    else if (endpoint.StartsWith("ssh://", StringComparison.OrdinalIgnoreCase))
    {
      await ConnectSshAsync(endpoint, path, subprotocol, ct).ConfigureAwait(false);
    }
    else
    {
      throw new ArgumentException(DescribeUnsupportedEndpoint(endpoint));
    }
  }

  public static string DescribeUnsupportedEndpoint(string endpoint)
  {
    string? hint = null;
    if (endpoint.StartsWith("npipe://", StringComparison.OrdinalIgnoreCase) && !OperatingSystem.IsWindows())
    {
      hint = awaex.I18n.LanguageService.T("error.endpoint.npipeOnUnix");
    }
    else if (OperatingSystem.IsWindows() &&
         (endpoint.StartsWith("unix:///run/user/", StringComparison.OrdinalIgnoreCase) ||
          endpoint.StartsWith("/run/user/", StringComparison.OrdinalIgnoreCase)))
    {
      hint = awaex.I18n.LanguageService.T("error.endpoint.unixOnWindows");
    }

    var formats = OperatingSystem.IsWindows()
      ? "npipe:////./pipe/<name>、ws://... 或 wss://..."
      : "unix:///path、/absolute/path、ws://... 或 wss://...";
    return awaex.I18n.LanguageService.Format("error.endpoint.unsupported", endpoint, formats) +
         (hint is null ? string.Empty : " " + hint);
  }

  // 兼容 npipe:////./pipe/name、npipe://./pipe/name 和 \.\pipe\name 三种写法。
  public static bool TryGetNamedPipeName(string endpoint, out string pipeName)
  {
    pipeName = string.Empty;
    if (string.IsNullOrWhiteSpace(endpoint)) return false;
    string candidate;
    if (endpoint.StartsWith("npipe://", StringComparison.OrdinalIgnoreCase))
      candidate = endpoint.Substring("npipe://".Length);
    else if (endpoint.StartsWith(@"\\.\pipe\", StringComparison.OrdinalIgnoreCase))
      candidate = endpoint.Substring(@"\\.\pipe\".Length);
    else return false;

    candidate = candidate.TrimStart('/', '\\');
    if (candidate.StartsWith("./pipe/", StringComparison.OrdinalIgnoreCase)) candidate = candidate["./pipe/".Length..];
    else if (candidate.StartsWith("pipe/", StringComparison.OrdinalIgnoreCase)) candidate = candidate["pipe/".Length..];
    if (candidate.Length == 0 || candidate.IndexOfAny(['/', '\\']) >= 0) return false;
    pipeName = candidate;
    return true;
  }

  // 兼容 unix:///path、unix://path（前缀后补 /）及直接使用 /absolute/path。
  public static bool TryGetUnixSocketPath(string endpoint, out string path)
  {
    path = string.Empty;
    if (string.IsNullOrWhiteSpace(endpoint)) return false;
    if (endpoint.StartsWith("unix://", StringComparison.OrdinalIgnoreCase))
    {
      var candidate = endpoint.Substring("unix://".Length);
      // unix:///run/user/1000/rex/server.sock -> /run/user/1000/rex/server.sock
      // unix://run/user/1000/rex/server.sock   -> /run/user/1000/rex/server.sock
      if (!candidate.StartsWith("/", StringComparison.Ordinal)) candidate = "/" + candidate;
      path = candidate;
      return true;
    }
    if (endpoint.StartsWith("/", StringComparison.Ordinal))
    {
      path = endpoint;
      return true;
    }
    return false;
  }

  private async Task ConnectTcpAsync(string endpoint, string path, string subprotocol, CancellationToken ct)
  {
    var baseUri = endpoint.EndsWith("/", StringComparison.Ordinal) ? endpoint : endpoint + "/";
    var uri = new Uri(new Uri(baseUri), path.TrimStart('/'));
    var ws = new ClientWebSocket();
    try
    {
      ws.Options.AddSubProtocol(subprotocol);
      await ws.ConnectAsync(uri, ct).ConfigureAwait(false);
      _clientWebSocket = ws;
      _webSocket = ws;
    }
    catch
    {
      ws.Dispose();
      throw;
    }
  }

  // ssh:// 与官方 Rex.app 对齐：把远端 Rex Server 的监听 socket 通过 ssh -L 转到本机端口，
  // 再按普通 ws:// 连接那台 Server；口令仍由 awaex 的 askpass 助手从内存提供。
  // 等 Rex Server 统一接管主机连接后可整块移除。
  private async Task ConnectSshAsync(string endpoint, string path, string subprotocol, CancellationToken ct)
  {
    string localEndpoint = await SshTunnelPool.GetAsync(endpoint, ct).ConfigureAwait(false);
    try
    {
      await ConnectAsync(localEndpoint, path, subprotocol, ct).ConfigureAwait(false);
    }
    catch
    {
      // 隧道空闲后可能被对端关闭而 ssh 进程尚未退出：失效重建一次即可。
      await SshTunnelPool.InvalidateAsync(endpoint).ConfigureAwait(false);
      localEndpoint = await SshTunnelPool.GetAsync(endpoint, ct).ConfigureAwait(false);
      await ConnectAsync(localEndpoint, path, subprotocol, ct).ConfigureAwait(false);
    }
  }

  private async Task ConnectUnixAsync(string socketPath, string path, string subprotocol, CancellationToken ct)
  {
    var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
    NetworkStream? stream = null;
    try
    {
      await socket.ConnectAsync(new UnixDomainSocketEndPoint(socketPath), ct).ConfigureAwait(false);
      stream = new NetworkStream(socket, ownsSocket: false);
      await ConnectStreamAsync(stream, path, subprotocol, ct).ConfigureAwait(false);
      _unixSocket = socket;
      _unixStream = stream;
    }
    catch
    {
      stream?.Dispose();
      socket.Dispose();
      throw;
    }
  }

  private async Task ConnectNamedPipeAsync(string pipeName, string path, string subprotocol, CancellationToken ct)
  {
    // Rex identifies the caller through the pipe's impersonation token; anything below
    // Identification is rejected with 403 "connection was not classified by its listener".
    // Asynchronous (overlapped) I/O is required: WebSocket.CreateFromStream receives in a
    // background loop while callers send on the same stream. With PipeOptions.None .NET
    // serializes sync-handle ReadAsync/WriteAsync behind one semaphore, so the pending
    // receive blocks every send (the hello/welcome succeeds, then session.bootstrap hangs).
    var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous,
      TokenImpersonationLevel.Identification);
    try
    {
      try
      {
        await pipe.ConnectAsync(5_000, ct).ConfigureAwait(false);
      }
      catch (TimeoutException)
      {
        throw new IOException(awaex.I18n.LanguageService.Format("error.local.notResponding", pipeName));
      }
      await ConnectStreamAsync(pipe, path, subprotocol, ct).ConfigureAwait(false);
      _pipeStream = pipe;
    }
    catch
    {
      pipe.Dispose();
      throw;
    }
  }

  private async Task ConnectStreamAsync(Stream stream, string path, string subprotocol, CancellationToken ct)
  {
    var keyBytes = new byte[16];
    RandomNumberGenerator.Fill(keyBytes);
    var key = Convert.ToBase64String(keyBytes);
    var request =
      $"GET {path} HTTP/1.1\r\n" +
      "Host: localhost\r\n" +
      "Upgrade: websocket\r\n" +
      "Connection: Upgrade\r\n" +
      $"Sec-WebSocket-Key: {key}\r\n" +
      "Sec-WebSocket-Version: 13\r\n" +
      $"Sec-WebSocket-Protocol: {subprotocol}\r\n" +
      "\r\n";
    await stream.WriteAsync(StrictUtf8.GetBytes(request), ct).ConfigureAwait(false);
    await stream.FlushAsync(ct).ConfigureAwait(false);

    var (headers, leftover) = await ReadHttpHeadersAsync(stream, ct).ConfigureAwait(false);
    ValidateUpgradeResponse(headers, subprotocol);

    var prefixStream = new PrefixStream(leftover, stream);
    // isServer: false masks outgoing client frames; keepAlive: 30s (server pings every 120s).
    _webSocket = WebSocket.CreateFromStream(prefixStream, isServer: false, subprotocol, TimeSpan.FromSeconds(30));
  }

  private static async Task<(string Headers, byte[] Leftover)> ReadHttpHeadersAsync(Stream stream, CancellationToken ct)
  {
    const int maxHeaderBytes = 16 * 1024;
    var buffer = new byte[4096];
    var collected = new byte[maxHeaderBytes];
    int collectedCount = 0;
    while (collectedCount < maxHeaderBytes)
    {
      int read = await stream.ReadAsync(buffer.AsMemory(0, Math.Min(buffer.Length, maxHeaderBytes - collectedCount)), ct)
        .ConfigureAwait(false);
      if (read <= 0) throw new IOException("Unix socket closed before the WebSocket upgrade response.");
      Buffer.BlockCopy(buffer, 0, collected, collectedCount, read);
      collectedCount += read;

      int headerEnd = FindHeaderTerminator(collected, collectedCount);
      if (headerEnd >= 0)
      {
        int headerLength = headerEnd + 4;
        var headers = Encoding.ASCII.GetString(collected, 0, headerEnd);
        var leftover = new byte[collectedCount - headerLength];
        Buffer.BlockCopy(collected, headerLength, leftover, 0, leftover.Length);
        return (headers, leftover);
      }
    }
    throw new IOException("WebSocket upgrade response headers exceeded 16 KiB.");
  }

  private static int FindHeaderTerminator(byte[] data, int count)
  {
    for (int i = 0; i <= count - 4; i++)
    {
      if (data[i] == (byte)'\r' && data[i + 1] == (byte)'\n' &&
        data[i + 2] == (byte)'\r' && data[i + 3] == (byte)'\n')
      {
        return i;
      }
    }
    return -1;
  }

  private static void ValidateUpgradeResponse(string headers, string expectedSubprotocol)
  {
    using var reader = new StringReader(headers);
    var statusLine = reader.ReadLine() ?? string.Empty;
    if (!statusLine.StartsWith("HTTP/1.1 101", StringComparison.OrdinalIgnoreCase) &&
      !statusLine.StartsWith("HTTP/1.0 101", StringComparison.OrdinalIgnoreCase))
    {
      throw new IOException($"WebSocket upgrade failed: {statusLine.Trim()}");
    }
    bool upgradeOk = false;
    string? negotiated = null;
    string? line;
    while ((line = reader.ReadLine()) is not null)
    {
      int colon = line.IndexOf(':');
      if (colon < 0) continue;
      var name = line.Substring(0, colon).Trim();
      var value = line.Substring(colon + 1).Trim();
      if (name.Equals("Upgrade", StringComparison.OrdinalIgnoreCase) &&
        value.Equals("websocket", StringComparison.OrdinalIgnoreCase))
      {
        upgradeOk = true;
      }
      else if (name.Equals("Sec-WebSocket-Protocol", StringComparison.OrdinalIgnoreCase))
      {
        negotiated = value;
      }
    }
    if (!upgradeOk) throw new IOException("WebSocket upgrade response missing Upgrade: websocket.");
    if (!string.IsNullOrEmpty(negotiated) &&
      !negotiated.Equals(expectedSubprotocol, StringComparison.OrdinalIgnoreCase))
    {
      throw new IOException($"Server negotiated unexpected subprotocol '{negotiated}'.");
    }
  }

  public async Task SendTextAsync(string text, CancellationToken ct = default)
  {
    ThrowIfDisposed();
    var ws = _webSocket ?? throw new InvalidOperationException("Transport is not connected.");
    var bytes = StrictUtf8.GetBytes(text ?? string.Empty);
    await _sendGate.WaitAsync(ct).ConfigureAwait(false);
    try
    {
      await ws.SendAsync(bytes, WebSocketMessageType.Text, endOfMessage: true, ct).ConfigureAwait(false);
    }
    finally
    {
      _sendGate.Release();
    }
  }

  public async Task SendBinaryAsync(ReadOnlyMemory<byte> data, CancellationToken ct = default)
  {
    ThrowIfDisposed();
    var ws = _webSocket ?? throw new InvalidOperationException("Transport is not connected.");
    await _sendGate.WaitAsync(ct).ConfigureAwait(false);
    try
    {
      await ws.SendAsync(data, WebSocketMessageType.Binary, endOfMessage: true, ct).ConfigureAwait(false);
    }
    finally
    {
      _sendGate.Release();
    }
  }

  // 拼装分片为完整消息；收到关闭帧或 EOF 时抛 RexTransportClosedException。
  public async Task<RexTransportMessage> ReceiveAsync(CancellationToken ct = default)
  {
    ThrowIfDisposed();
    var ws = _webSocket ?? throw new InvalidOperationException("Transport is not connected.");
    var buffer = new byte[8192];
    var writer = new ArrayBufferWriter<byte>();
    WebSocketMessageType messageType = WebSocketMessageType.Binary;
    while (true)
    {
      var result = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), ct).ConfigureAwait(false);
      if (result.MessageType == WebSocketMessageType.Close)
      {
        throw new RexTransportClosedException(
          (int)(result.CloseStatus ?? WebSocketCloseStatus.NormalClosure),
          result.CloseStatusDescription ?? string.Empty);
      }
      if (result.MessageType == WebSocketMessageType.Text) messageType = WebSocketMessageType.Text;
      else if (result.MessageType == WebSocketMessageType.Binary) messageType = WebSocketMessageType.Binary;

      if (result.Count > 0)
      {
        if (writer.WrittenCount + result.Count > MaxMessageBytes)
        {
          throw new RexTransportClosedException(1009, "message exceeds transport limit");
        }
        var span = writer.GetSpan(result.Count);
        buffer.AsSpan(0, result.Count).CopyTo(span);
        writer.Advance(result.Count);
      }
      if (result.EndOfMessage)
      {
        var payload = writer.WrittenSpan.ToArray();
        return messageType == WebSocketMessageType.Text
          ? RexTransportMessage.FromText(StrictUtf8.GetString(payload))
          : RexTransportMessage.FromBinary(payload);
      }
    }
  }

  public async Task CloseAsync(CancellationToken ct = default)
  {
    var ws = _webSocket;
    if (ws is null) return;
    try
    {
      using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
      timeout.CancelAfter(TimeSpan.FromSeconds(1));
      if (ws.State == WebSocketState.Open || ws.State == WebSocketState.CloseReceived)
      {
        await ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", timeout.Token).ConfigureAwait(false);
      }
    }
    catch
    {
      // Best-effort close frame; disposal below releases OS resources.
    }
    finally
    {
      ws.Dispose();
      _pipeStream?.Dispose();
      _unixStream?.Dispose();
      _unixSocket?.Dispose();
      _webSocket = null;
      _clientWebSocket = null;
      _pipeStream = null;
      _unixStream = null;
      _unixSocket = null;
    }
  }

  private void ThrowIfDisposed()
  {
    if (Volatile.Read(ref _disposed) != 0) throw new ObjectDisposedException(nameof(RexTransport));
  }

  public async ValueTask DisposeAsync()
  {
    if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
    await CloseAsync().ConfigureAwait(false);
    _sendGate.Dispose();
  }

  // 先吐出 HTTP 升级头之后多读到的字节，再转发到底层流。
  private sealed class PrefixStream : Stream
  {
    private byte[]? _prefix;
    private int _prefixOffset;
    private readonly Stream _inner;

    public PrefixStream(byte[] prefix, Stream inner)
    {
      _prefix = prefix.Length == 0 ? null : prefix;
      _inner = inner;
    }

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => _inner.CanWrite;
    public override long Length => throw new NotSupportedException();
    public override long Position
    {
      get => throw new NotSupportedException();
      set => throw new NotSupportedException();
    }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
    public override int Read(Span<byte> buffer)
    {
      int copied = DrainPrefix(buffer);
      return copied > 0 ? copied : _inner.Read(buffer);
    }

    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
      int copied = DrainPrefix(buffer.Span);
      return copied > 0 ? ValueTask.FromResult(copied) : _inner.ReadAsync(buffer, cancellationToken);
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
      => ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    private int DrainPrefix(Span<byte> destination)
    {
      var prefix = _prefix;
      if (prefix is null || destination.IsEmpty) return 0;
      int available = prefix.Length - _prefixOffset;
      int count = Math.Min(available, destination.Length);
      prefix.AsSpan(_prefixOffset, count).CopyTo(destination);
      _prefixOffset += count;
      if (_prefixOffset >= prefix.Length) _prefix = null;
      return count;
    }

    public override void Write(byte[] buffer, int offset, int count) => _inner.Write(buffer, offset, count);
    public override void Write(ReadOnlySpan<byte> buffer) => _inner.Write(buffer);
    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
      => _inner.WriteAsync(buffer, offset, count, cancellationToken);
    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
      => _inner.WriteAsync(buffer, cancellationToken);
    public override void Flush() => _inner.Flush();
    public override Task FlushAsync(CancellationToken cancellationToken) => _inner.FlushAsync(cancellationToken);
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    protected override void Dispose(bool disposing)
    {
      if (disposing) _inner.Dispose();
      base.Dispose(disposing);
    }
  }
}
