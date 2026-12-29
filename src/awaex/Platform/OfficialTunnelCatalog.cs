using System;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace awaex.Platform;

// 官方客户端通过 ssh -L 把远端 Rex socket 转到本机端口。它已连着某台主机时，
// awaex 直接复用这条隧道，避免重启后因内存口令丢失而要求重新输入。
public static class OfficialTunnelCatalog
{
  public static async Task<string?> FindLocalEndpointAsync(string sshEndpoint, CancellationToken ct = default)
  {
    if (string.IsNullOrWhiteSpace(sshEndpoint) ||
        !sshEndpoint.StartsWith("ssh://", StringComparison.OrdinalIgnoreCase)) return null;
    var target = SshTarget.Parse(sshEndpoint);
    if (string.IsNullOrEmpty(target.Host)) return null;

    string? commandLines = await ReadSshCommandLinesAsync(ct).ConfigureAwait(false);
    Diag.Write($"TUNNEL scan endpoint={sshEndpoint} host={target.Host} cmdLen={commandLines?.Length ?? 0}");
    if (string.IsNullOrEmpty(commandLines)) return null;

    foreach (var line in commandLines.Split('\n'))
    {
      if (!line.Contains(target.Host, StringComparison.OrdinalIgnoreCase)) continue;
      Diag.Write($"TUNNEL match line={line.Trim()}");
      var match = Regex.Match(line, @"-L\s+127\.0\.0\.1:(\d{2,5}):");
      if (!match.Success) continue;
      if (!int.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int port) ||
          port <= 0 || port > 65535) continue;
      bool listening = await IsLoopbackListeningAsync(port, ct).ConfigureAwait(false);
      Diag.Write($"TUNNEL port={port} listening={listening}");
      if (!listening) continue;
      return "ws://127.0.0.1:" + port.ToString(CultureInfo.InvariantCulture);
    }
    return null;
  }

  static async Task<string?> ReadSshCommandLinesAsync(CancellationToken ct)
  {
    var psi = new ProcessStartInfo
    {
      FileName = OperatingSystem.IsWindows() ? "powershell.exe" : "ps",
      UseShellExecute = false,
      CreateNoWindow = true,
      RedirectStandardOutput = true,
      RedirectStandardError = true,
    };
    if (OperatingSystem.IsWindows())
    {
      psi.ArgumentList.Add("-NoProfile");
      psi.ArgumentList.Add("-NonInteractive");
      psi.ArgumentList.Add("-Command");
      psi.ArgumentList.Add("Get-CimInstance Win32_Process -Filter \"Name='ssh.exe'\" | ForEach-Object { $_.CommandLine }");
    }
    else
    {
      psi.ArgumentList.Add("-axo");
      psi.ArgumentList.Add("args");
    }
    try
    {
      using var proc = Process.Start(psi);
      if (proc is null) return null;
      var stdout = proc.StandardOutput.ReadToEndAsync();
      using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
      timeout.CancelAfter(TimeSpan.FromSeconds(4));
      await proc.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
      return await stdout.ConfigureAwait(false);
    }
    catch { return null; }
  }

  static async Task<bool> IsLoopbackListeningAsync(int port, CancellationToken ct)
  {
    try
    {
      using var client = new TcpClient();
      await client.ConnectAsync(IPAddress.Loopback, port, ct).ConfigureAwait(false);
      return true;
    }
    catch { return false; }
  }
}
