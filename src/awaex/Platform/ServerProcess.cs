using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using awaex.Settings.Catalogs;

namespace awaex.Platform;

// 执行本地 rex CLI 处理控制 RPC 未覆盖的生命周期操作（安装/卸载系统服务、启动脱离式服务等）。
// 均为尽力而为：失败时返回可读消息而不抛异常。
public static class ServerProcess
{
  public const int DefaultTimeoutMs = 20000;

  public static bool IsSupported =>
    OperatingSystem.IsWindows() || OperatingSystem.IsLinux() || OperatingSystem.IsMacOS();

  public static Task<(bool Ok, string Output)> RunAsync(string arguments, int timeoutMs = DefaultTimeoutMs) =>
    RunAsync(ServerCatalog.ResolveExecutablePath(Environment.GetEnvironmentVariable), arguments, timeoutMs);

  public static Task<(bool Ok, string Output)> RunAsync(string executable, string arguments,
    int timeoutMs = DefaultTimeoutMs) =>
    RunProcessAsync(executable,
      arguments.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), timeoutMs);

  // 本地端点未运行时尝试用可用的 rex 启动本机服务；显式端点覆盖交给外部管理。
  public static bool ShouldStartLocalServer(string endpoint, Func<string, string?> getEnv)
  {
    if (!string.IsNullOrWhiteSpace(getEnv(RexLocalEndpoint.EnvVar))) return false;
    if (!string.IsNullOrWhiteSpace(getEnv(RexLocalEndpoint.PipeEnvVar))) return false;
    string local = RexLocalEndpoint.Resolve(getEnv);
    if (string.IsNullOrWhiteSpace(local) || !string.Equals(endpoint.Trim(), local, StringComparison.Ordinal)) return false;
    if (RexLocalEndpoint.IsAvailable(endpoint)) return false;
    string exe = ServerCatalog.ResolveExecutablePath(ServerCatalog.ExecutablePath, getEnv);
    return !string.IsNullOrWhiteSpace(exe) && File.Exists(exe);
  }

  // 需要时启动本机服务并轮询等待监听就绪；Attempted=false 表示无需由 awaex 启动。
  public static async Task<(bool Attempted, bool Ok, string Output)> EnsureLocalServerStartedAsync(
    string endpoint, Func<string, string?> getEnv, int waitMs = 10000)
  {
    if (!ShouldStartLocalServer(endpoint, getEnv))
      return (false, RexLocalEndpoint.IsAvailable(endpoint), string.Empty);
    var (ok, output) = await RunAsync("server start").ConfigureAwait(false);
    if (!ok) return (true, false, output);
    for (int waited = 0; waited < waitMs && !RexLocalEndpoint.IsAvailable(endpoint); waited += 250)
      await Task.Delay(250).ConfigureAwait(false);
    bool available = RexLocalEndpoint.IsAvailable(endpoint);
    return (true, available, available ? string.Empty : "Rex Server did not become available after starting.");
  }

  public static async Task<(bool Ok, string Output)> RunProcessAsync(string executable,
    IReadOnlyList<string> args, int timeoutMs = DefaultTimeoutMs)
  {
    if (!IsSupported || string.IsNullOrWhiteSpace(executable))
      return (false, "Server commands are not available on this platform.");

    try
    {
      var psi = new ProcessStartInfo
      {
        FileName = executable,
        UseShellExecute = false,
        CreateNoWindow = true,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        RedirectStandardInput = true,
      };
      foreach (var arg in args)
        psi.ArgumentList.Add(arg);

      // Never inherit REX_SERVER / REX_PIPE: CLI commands must act on the local machine's
      // default server even when awaex was launched with --endpoint pointing elsewhere.
      psi.Environment.Remove(RexLocalEndpoint.EnvVar);
      psi.Environment.Remove(RexLocalEndpoint.PipeEnvVar);

      using var process = Process.Start(psi);
      if (process is null) return (false, "Could not start the rex executable.");

      // Close stdin so install never blocks on an interactive password prompt.
      process.StandardInput.Close();
      var stdout = process.StandardOutput.ReadToEndAsync();
      var stderr = process.StandardError.ReadToEndAsync();
      var exit = process.WaitForExitAsync();
      var completed = await Task.WhenAny(exit, Task.Delay(timeoutMs)).ConfigureAwait(false);
      if (completed != exit)
      {
        try { process.Kill(entireProcessTree: true); } catch { }
        return (false, "rex command timed out.");
      }

      await exit.ConfigureAwait(false);
      string output = (await stdout.ConfigureAwait(false)).Trim();
      string err = (await stderr.ConfigureAwait(false)).Trim();
      if (err.Length > 0) output = output.Length > 0 ? output + "\n" + err : err;
      return (process.ExitCode == 0, output.Length > 0 ? output : "rex command completed.");
    }
    catch (Exception ex)
    {
      return (false, ex.Message);
    }
  }

  // Windows 上通过 UAC 提权让 rex CLI 注册服务，awaex 本身无需以管理员启动。
  public static Task<(bool Ok, string Output)> RunSystemServiceAsync(bool install) =>
    RunSystemServiceAsync(install, OperatingSystem.IsWindows() ? 180000 : DefaultTimeoutMs);

  public static async Task<(bool Ok, string Output)> RunSystemServiceAsync(bool install, int timeoutMs)
  {
    var args = install ? "server install" : "server uninstall";
    if (OperatingSystem.IsWindows())
    {
      string executable = ServerCatalog.ResolveExecutablePath(Environment.GetEnvironmentVariable);
      return await RunElevatedAsync(executable, args, timeoutMs).ConfigureAwait(false);
    }
    return await RunAsync(args, timeoutMs).ConfigureAwait(false);
  }

  public static async Task<(bool Ok, string Output)> RunElevatedAsync(string executable,
    string arguments, int timeoutMs = 180000)
  {
    if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(executable))
      return await RunProcessAsync(executable,
        arguments.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
        DefaultTimeoutMs).ConfigureAwait(false);

    string dir = Path.Combine(Path.GetTempPath(), "awaex-elevate-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(dir);
    string bat = Path.Combine(dir, "rex.cmd");
    string outputPath = Path.Combine(dir, "output.txt");
    string codePath = Path.Combine(dir, "code.txt");
    try
    {
      string exe = executable.Replace("%", "%%");
      File.WriteAllText(bat,
        "@\"" + exe + "\" " + arguments + " > \"" + outputPath + "\" 2>&1\r\n" +
        "echo %ERRORLEVEL%> \"" + codePath + "\"\r\n");

      var psi = new ProcessStartInfo
      {
        FileName = bat,
        UseShellExecute = true,
        Verb = "runas",
        WindowStyle = ProcessWindowStyle.Hidden,
        WorkingDirectory = Path.GetDirectoryName(executable) ?? dir,
      };

      using var process = Process.Start(psi);
      if (process is null) return (false, "Could not start the elevated rex command.");
      {
        var sw = Stopwatch.StartNew();
        while (!File.Exists(codePath) && sw.ElapsedMilliseconds < timeoutMs)
          await Task.Delay(200).ConfigureAwait(false);
        if (!File.Exists(codePath))
        {
          try { process.Kill(); } catch { }
          return (false, "Elevated rex command timed out.");
        }
        await process.WaitForExitAsync().ConfigureAwait(false);
      }
      await Task.Delay(100).ConfigureAwait(false);
      string output = File.Exists(outputPath) ? File.ReadAllText(outputPath).Trim() : string.Empty;
      string code = File.Exists(codePath) ? File.ReadAllText(codePath).Trim() : string.Empty;
      return code == "0"
        ? (true, output.Length > 0 ? output : "rex command completed.")
        : (false, output.Length > 0 ? output : "rex command failed.");
    }
    catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
    {
      return (false, "Administrator elevation was cancelled.");
    }
    catch (Exception ex)
    {
      return (false, ex.Message);
    }
    finally
    {
      try { Directory.Delete(dir, recursive: true); } catch { }
    }
  }

  // 通过 sc.exe 查询 Windows 服务，或 systemctl 查询 Linux rex.socket 是否启用。
  public static async Task<bool> DetectSystemServiceAsync()
  {
    if (OperatingSystem.IsWindows())
    {
      var (ok, output) = await RunProcessAsync("sc.exe", ["query", "state=", "all"], 6000).ConfigureAwait(false);
      if (!ok) return false;
      foreach (var line in output.Split('\n'))
      {
        var trimmed = line.Trim();
        if (!trimmed.StartsWith("SERVICE_NAME:", StringComparison.OrdinalIgnoreCase)) continue;
        var name = trimmed["SERVICE_NAME:".Length..].Trim();
        if (name.Equals("Rex", StringComparison.OrdinalIgnoreCase) ||
          name.Equals("RexServer", StringComparison.OrdinalIgnoreCase) ||
          name.StartsWith("RexServer", StringComparison.OrdinalIgnoreCase))
          return true;
      }
      return false;
    }
    if (OperatingSystem.IsLinux())
    {
      var (ok, output) = await RunProcessAsync("systemctl", ["is-enabled", "rex.socket"], 6000).ConfigureAwait(false);
      return ok && output.Trim().Equals("enabled", StringComparison.OrdinalIgnoreCase);
    }
    return false;
  }
}
