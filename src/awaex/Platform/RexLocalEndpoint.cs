using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Awaex.Protocol;

namespace awaex.Platform;

// 优先用 REX_SERVER（--endpoint 也写这里），否则按平台推导本地监听地址：
// Windows 命名管道、Unix 域套接字；不硬编码 UID/用户名，均从当前账户与运行时目录构造。
public static partial class RexLocalEndpoint
{
  public const string EnvVar = "REX_SERVER";
  public const string PipeEnvVar = "REX_PIPE";
  const string XdgRuntimeDirEnvVar = "XDG_RUNTIME_DIR";
  const string XdgStateHomeEnvVar = "XDG_STATE_HOME";
  const string SocketFileName = "server.sock";

  public static string Placeholder =>
    OperatingSystem.IsWindows() ? "npipe:////./pipe/rex-<SID> 或 ws://host:port" :
    OperatingSystem.IsMacOS() ? "unix://~/Library/Application Support/rex/server.sock 或 ws://host:port" :
    "unix://$XDG_RUNTIME_DIR/rex/server.sock 或 ws://host:port";

  public static string Resolve() => Resolve(Environment.GetEnvironmentVariable);

  // 注入环境读取函数，便于测试不同平台与变量组合。
  public static string Resolve(Func<string, string?> getEnv)
  {
    var explicitEndpoint = getEnv(EnvVar);
    if (!string.IsNullOrWhiteSpace(explicitEndpoint)) return explicitEndpoint.Trim();

    if (OperatingSystem.IsWindows()) return ResolveWindows(getEnv);
    if (OperatingSystem.IsMacOS()) return ResolveMacOS(getEnv);
    return ResolveUnix(getEnv);
  }

  public static bool IsAvailable(string endpoint)
  {
    if (string.IsNullOrWhiteSpace(endpoint)) return false;
    try
    {
      if (RexTransport.TryGetNamedPipeName(endpoint, out var pipeName))
        return OperatingSystem.IsWindows() && File.Exists(@"\\.\pipe\" + pipeName);
      if (RexTransport.TryGetUnixSocketPath(endpoint, out var socketPath))
        return File.Exists(socketPath);
    }
    catch { }
    return false;
  }

  // Windows 回退顺序：REX_PIPE → rexapp 的 server-start.log → 当前用户 SID。
  public static string ResolveWindows(Func<string, string?> getEnv)
  {
    var pipe = getEnv(PipeEnvVar);
    if (!string.IsNullOrWhiteSpace(pipe)) return ToNpipe(pipe.Trim());

    // rexapp writes the exact pipe (including any REX_RUNTIME_DIR suffix) here.
    var logged = ReadPipeFromServerStartLog(getEnv);
    if (!string.IsNullOrWhiteSpace(logged)) return logged;

    var sid = CurrentUserSid();
    return sid is null ? string.Empty : ToNpipe("rex-" + sid);
  }

  public static string ToNpipe(string pipe)
  {
    pipe = pipe.Trim().Replace('\\', '/').TrimStart('/');
    if (pipe.StartsWith("./pipe/", StringComparison.OrdinalIgnoreCase)) pipe = pipe["./pipe/".Length..];
    else if (pipe.StartsWith("pipe/", StringComparison.OrdinalIgnoreCase)) pipe = pipe["pipe/".Length..];
    return string.IsNullOrEmpty(pipe) ? string.Empty : "npipe:////./pipe/" + pipe;
  }

  static string UnixSocketPath(string directory, string subDir) =>
    "unix://" + directory.Trim().Replace('\\', '/').TrimEnd('/') + "/" + subDir + "/" + SocketFileName;

  static string? ReadPipeFromServerStartLog(Func<string, string?> getEnv)
  {
    try
    {
      var local = getEnv("LOCALAPPDATA");
      if (string.IsNullOrWhiteSpace(local)) return null;
      var log = Path.Combine(local, "Superlogical", "Rex", "bin", "server-start.log");
      if (!File.Exists(log)) return null;
      foreach (var line in File.ReadAllLines(log))
      {
        const string marker = "Rex server running at ";
        int index = line.IndexOf(marker, StringComparison.Ordinal);
        if (index < 0) continue;
        var endpoint = line[(index + marker.Length)..].Trim();
        int space = endpoint.IndexOf(' ');
        if (space > 0) endpoint = endpoint[..space].Trim();
        if (endpoint.StartsWith("npipe://", StringComparison.OrdinalIgnoreCase)) return endpoint;
      }
    }
    catch { }
    return null;
  }

  static string? CurrentUserSid()
  {
    if (!OperatingSystem.IsWindows()) return null;
    try
    {
      var sid = WindowsIdentity.GetCurrent().User?.Value;
      return string.IsNullOrWhiteSpace(sid) ? null : sid;
    }
    catch { return null; }
  }

  // macOS 优先 $XDG_RUNTIME_DIR/rex，否则退回 ~/Library/Application Support/rex。
  public static string ResolveMacOS(Func<string, string?> getEnv)
  {
    var runtimeDir = getEnv(XdgRuntimeDirEnvVar);
    if (!string.IsNullOrWhiteSpace(runtimeDir))
      return UnixSocketPath(runtimeDir, "rex");

    var home = getEnv("HOME");
    if (string.IsNullOrWhiteSpace(home)) home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    return string.IsNullOrWhiteSpace(home)
      ? string.Empty
      : UnixSocketPath(home + "/Library/Application Support", "rex");
  }

  // Linux/FreeBSD 优先 $XDG_RUNTIME_DIR（或 /run/user/<uid>），否则退回 ~/.local/state/rex/run。
  public static string ResolveUnix(Func<string, string?> getEnv)
  {
    // Linux personal server: $XDG_RUNTIME_DIR/rex/server.sock (usually /run/user/<uid>/rex).
    var runtimeDir = getEnv(XdgRuntimeDirEnvVar);
    if (string.IsNullOrWhiteSpace(runtimeDir))
    {
      var uid = getEnv("UID");
      if (string.IsNullOrWhiteSpace(uid) && !OperatingSystem.IsWindows()) uid = GetEffectiveUid().ToString();
      if (!string.IsNullOrWhiteSpace(uid)) runtimeDir = "/run/user/" + uid.Trim();
    }
    if (!string.IsNullOrWhiteSpace(runtimeDir))
      return UnixSocketPath(runtimeDir, "rex");

    // Containers / FreeBSD without /run/user: ~/.local/state/rex/run/server.sock.
    var stateHome = getEnv(XdgStateHomeEnvVar);
    if (string.IsNullOrWhiteSpace(stateHome))
    {
      var home = getEnv("HOME");
      if (string.IsNullOrWhiteSpace(home)) home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
      if (string.IsNullOrWhiteSpace(home)) return string.Empty;
      stateHome = home.Replace('\\', '/').TrimEnd('/') + "/.local/state";
    }
    return UnixSocketPath(stateHome, "rex/run");
  }

  [LibraryImport("libc", EntryPoint = "geteuid")]
  private static partial uint GetEffectiveUid();
}
