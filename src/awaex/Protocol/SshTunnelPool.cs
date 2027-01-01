using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using awaex.Platform;
using awaex.Settings;

namespace Awaex.Protocol;

// 同一 SSH 目标共享一条本地端口转发：control、data 与 watcher 不再各自重复认证拨号。
public static class SshTunnelPool
{
  private sealed class Tunnel
  {
    public Process Process { get; }
    public string LocalEndpoint { get; }

    public Tunnel(Process process, int port)
    {
      Process = process;
      LocalEndpoint = "ws://127.0.0.1:" + port.ToString(CultureInfo.InvariantCulture);
    }
  }

  private static readonly Dictionary<string, Tunnel> Tunnels = new(StringComparer.OrdinalIgnoreCase);
  private static readonly SemaphoreSlim Gate = new(1, 1);

  public static async Task<string> GetAsync(string endpoint, CancellationToken ct = default)
  {
    var target = SshTarget.Parse(endpoint);
    if (string.IsNullOrEmpty(target.Host)) throw new ArgumentException(RexTransport.DescribeUnsupportedEndpoint(endpoint));
    string key = NormalizeKey(target);
    var alive = FindAlive(key);
    if (alive is not null) return alive.LocalEndpoint;

    await Gate.WaitAsync(ct).ConfigureAwait(false);
    try
    {
      alive = FindAlive(key);
      if (alive is not null) return alive.LocalEndpoint;
      var created = await CreateAsync(target, key, ct).ConfigureAwait(false);
      lock (Tunnels) Tunnels[key] = created;
      _ = WatchAsync(key, created);
      return created.LocalEndpoint;
    }
    finally
    {
      Gate.Release();
    }
  }

  // 对端可能已重启但 ssh 进程尚未退出；握手失败时丢弃旧端口让下一次连接重建。
  public static async Task InvalidateAsync(string endpoint)
  {
    string key = NormalizeKey(SshTarget.Parse(endpoint));
    Tunnel? removed;
    await Gate.WaitAsync().ConfigureAwait(false);
    try
    {
      lock (Tunnels)
      {
        Tunnels.Remove(key, out removed);
      }
    }
    finally
    {
      Gate.Release();
    }
    if (removed is not null) Kill(removed.Process);
  }

  // 进程退出时由宿主同步调用；不等待异步门闩，避免 ProcessExit 期间悬挂。
  public static Task DisposeAsync()
  {
    Tunnel[] all;
    lock (Tunnels)
    {
      all = new Tunnel[Tunnels.Count];
      Tunnels.Values.CopyTo(all, 0);
      Tunnels.Clear();
    }
    foreach (var tunnel in all) Kill(tunnel.Process);
    return Task.CompletedTask;
  }

  private static Tunnel? FindAlive(string key)
  {
    lock (Tunnels)
    {
      if (Tunnels.TryGetValue(key, out var tunnel) && !tunnel.Process.HasExited) return tunnel;
      Tunnels.Remove(key);
      return null;
    }
  }

  private static string NormalizeKey(SshTarget target)
  {
    string user = string.IsNullOrEmpty(target.User) ? string.Empty : target.User + "@";
    string port = target.Port > 0 && target.Port != 22
      ? ":" + target.Port.ToString(CultureInfo.InvariantCulture)
      : string.Empty;
    return user + target.Host + port;
  }

  private static async Task<Tunnel> CreateAsync(SshTarget target, string fallbackKey, CancellationToken ct)
  {
    var secret = await SshSecrets.GetAsync(target.Key, ct).ConfigureAwait(false) ??
      await SshSecrets.GetAsync(fallbackKey, ct).ConfigureAwait(false);
    bool hadSecret = !string.IsNullOrEmpty(secret);
    string hostArg = target.User is { Length: > 0 } user ? user + "@" + target.Host : target.Host;

    string remoteSocket = await ResolveRemoteSocketAsync(target, hostArg, secret, hadSecret, ct).ConfigureAwait(false);
    int localPort = FreeLoopbackPort();
    var psi = BuildSshForwardStartInfo(target.Host, hostArg, target.Port, localPort, remoteSocket, secret, hadSecret);
    Process? process = null;
    try
    {
      process = Process.Start(psi) ?? throw new IOException("Could not start ssh.");
      var errors = process.StandardError.ReadToEndAsync(CancellationToken.None);
      if (!await WaitForLoopbackPortAsync(localPort, process, errors, ct).ConfigureAwait(false))
      {
        string detail = await ReadSshErrorAsync(errors, ct.IsCancellationRequested ? 300 : 2000).ConfigureAwait(false);
        if (ct.IsCancellationRequested)
          throw new IOException(ConnectionErrors.FromDetail(target.Key, "timed out"));
        if (!hadSecret && LooksLikeAuthFailure(detail)) throw new RexSshSecretRequiredException(target.Key);
        throw new IOException(detail.Length > 0
          ? ConnectionErrors.FromDetail(target.Key, detail)
          : awaex.I18n.LanguageService.Format("error.connect.failed", ConnectionErrors.DisplayTarget(target.Key)));
      }
      return new Tunnel(process, localPort);
    }
    catch
    {
      if (process is not null) Kill(process);
      throw;
    }
  }

  private static async Task WatchAsync(string key, Tunnel tunnel)
  {
    try { await tunnel.Process.WaitForExitAsync().ConfigureAwait(false); }
    catch { }
    finally
    {
      lock (Tunnels)
      {
        if (Tunnels.TryGetValue(key, out var current) && ReferenceEquals(current, tunnel))
          Tunnels.Remove(key);
      }
      tunnel.Process.Dispose();
    }
  }

  private static void Kill(Process process)
  {
    try
    {
      if (!process.HasExited)
      {
        process.StandardInput.Close();
        if (!process.WaitForExit(800)) process.Kill(entireProcessTree: true);
      }
    }
    catch { try { process.Kill(entireProcessTree: true); } catch { } }
    process.Dispose();
  }

  // 先用一次短连接问远端 rex 自己监听的 socket 路径，兼容自定义 REX_SERVER 与 uid。
  private static async Task<string> ResolveRemoteSocketAsync(SshTarget target, string hostArg, string? secret,
    bool hadSecret, CancellationToken ct)
  {
    var psi = new ProcessStartInfo
    {
      FileName = OperatingSystem.IsWindows() ? "ssh.exe" : "ssh",
      UseShellExecute = false,
      CreateNoWindow = true,
      RedirectStandardInput = true,
      RedirectStandardOutput = true,
      RedirectStandardError = true,
    };
    AddCommonSshOptions(psi, target.Host, target.Port, hadSecret, secret);
    psi.ArgumentList.Add(hostArg);
    psi.ArgumentList.Add("rex");
    psi.ArgumentList.Add("whoami");
    psi.ArgumentList.Add("--json");
    Task<string>? stderr = null;
    try
    {
      using var proc = Process.Start(psi) ?? throw new IOException("Could not start ssh.");
      var stdout = proc.StandardOutput.ReadToEndAsync();
      stderr = proc.StandardError.ReadToEndAsync();
      using var wait = CancellationTokenSource.CreateLinkedTokenSource(ct);
      wait.CancelAfter(TimeSpan.FromSeconds(10));
      await proc.WaitForExitAsync(wait.Token).ConfigureAwait(false);
      string json = await stdout.ConfigureAwait(false);
      using var doc = JsonDocument.Parse(json);
      if (doc.RootElement.TryGetProperty("endpoint", out var ep) && ep.ValueKind == JsonValueKind.String)
      {
        string value = ep.GetString() ?? string.Empty;
        if (value.StartsWith("unix://", StringComparison.OrdinalIgnoreCase)) return value[7..];
        if (value.StartsWith('/')) return value;
      }
    }
    catch (Exception ex)
    {
      if (ex is RexSshSecretRequiredException) throw;
      if (!hadSecret && stderr is not null &&
          LooksLikeAuthFailure(await ReadSshErrorAsync(stderr, 300).ConfigureAwait(false)))
        throw new RexSshSecretRequiredException(target.Key);
      // 探测失败时退回 Linux 默认 socket，让后续隧道和握手报出真正的错误。
    }
    return "/run/user/1000/rex/server.sock";
  }

  private static ProcessStartInfo BuildSshForwardStartInfo(string host, string hostArg, int port, int localPort,
    string remoteSocket, string? secret, bool hadSecret)
  {
    var psi = new ProcessStartInfo
    {
      FileName = OperatingSystem.IsWindows() ? "ssh.exe" : "ssh",
      UseShellExecute = false,
      CreateNoWindow = true,
      RedirectStandardInput = true,
      RedirectStandardOutput = true,
      RedirectStandardError = true,
    };
    AddCommonSshOptions(psi, host, port, hadSecret, secret);
    psi.ArgumentList.Add("-N");
    psi.ArgumentList.Add("-T");
    psi.ArgumentList.Add("-o");
    psi.ArgumentList.Add("ExitOnForwardFailure=yes");
    psi.ArgumentList.Add("-o");
    psi.ArgumentList.Add("StreamLocalBindUnlink=yes");
    psi.ArgumentList.Add("-o");
    psi.ArgumentList.Add("ServerAliveInterval=15");
    psi.ArgumentList.Add("-o");
    psi.ArgumentList.Add("ServerAliveCountMax=20");
    psi.ArgumentList.Add("-L");
    psi.ArgumentList.Add($"127.0.0.1:{localPort}:{remoteSocket}");
    psi.ArgumentList.Add(hostArg);
    return psi;
  }

  private static void AddCommonSshOptions(ProcessStartInfo psi, string host, int port, bool hadSecret, string? secret)
  {
    var agentSocket = SshAgentSocket.Resolve(
      Environment.GetEnvironmentVariable("SSH_AUTH_SOCK"),
      SettingsStore.GetString(SshAgentSocket.ModeKey),
      SettingsStore.GetString(SshAgentSocket.SocketKey));
    if (agentSocket is not null) psi.Environment["SSH_AUTH_SOCK"] = agentSocket;
    // Windows 上 localhost 常先解析到 ::1 再等 8 秒超时才回退 127.0.0.1，直接走 IPv4 省掉这段等待。
    if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase))
      psi.ArgumentList.Add("-4");
    psi.ArgumentList.Add("-o");
    psi.ArgumentList.Add("StrictHostKeyChecking=accept-new");
    psi.ArgumentList.Add("-o");
    psi.ArgumentList.Add("BatchMode=" + (hadSecret ? "no" : "yes"));
    psi.ArgumentList.Add("-o");
    psi.ArgumentList.Add("NumberOfPasswordPrompts=1");
    psi.ArgumentList.Add("-o");
    psi.ArgumentList.Add("ConnectTimeout=8");
    if (port > 0)
    {
      psi.ArgumentList.Add("-p");
      psi.ArgumentList.Add(port.ToString(CultureInfo.InvariantCulture));
    }
    if (hadSecret)
    {
      // 口令只经子进程环境变量交给 awaex 自己的 askpass 助手，不落盘、不进命令行。
      psi.Environment["SSH_ASKPASS"] = Environment.ProcessPath ?? string.Empty;
      psi.Environment["SSH_ASKPASS_REQUIRE"] = "force";
      psi.Environment[SshAskpass.ModeEnvVar] = "1";
      psi.Environment[SshAskpass.SecretEnvVar] = secret;
      if (string.IsNullOrEmpty(psi.Environment.TryGetValue("DISPLAY", out var display) ? display : null))
        psi.Environment["DISPLAY"] = ":0";
    }
  }

  private static int FreeLoopbackPort()
  {
    var listener = new TcpListener(IPAddress.Loopback, 0);
    listener.Start();
    int port = ((IPEndPoint)listener.LocalEndpoint).Port;
    listener.Stop();
    return port;
  }

  private static async Task<bool> WaitForLoopbackPortAsync(int port, Process process, Task<string> errors, CancellationToken ct)
  {
    for (int i = 0; i < 40; i++)
    {
      if (process.HasExited) return false;
      try
      {
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, port, ct).ConfigureAwait(false);
        return true;
      }
      catch
      {
        if (ct.IsCancellationRequested) return false;
        await Task.Delay(150, ct).ConfigureAwait(false);
      }
    }
    return false;
  }

  // ssh 失败时标准错误可能还没写完，最多等 2 秒取已有内容。
  private static async Task<string> ReadSshErrorAsync(Task<string> errors, int timeoutMs)
  {
    try
    {
      var done = await Task.WhenAny(errors, Task.Delay(timeoutMs)).ConfigureAwait(false);
      return done == errors ? errors.Result.Trim() : string.Empty;
    }
    catch { return string.Empty; }
  }

  // 只有认证相关输出才当成“要口令”；连接被拒、远端没装 rex 等直接报原文。
  private static bool LooksLikeAuthFailure(string detail)
  {
    if (detail.Length == 0) return true;
    return detail.Contains("Permission denied", StringComparison.OrdinalIgnoreCase) ||
      detail.Contains("Authentication failed", StringComparison.OrdinalIgnoreCase) ||
      detail.Contains("publickey", StringComparison.OrdinalIgnoreCase) ||
      detail.Contains("Host key verification", StringComparison.OrdinalIgnoreCase);
  }
}
