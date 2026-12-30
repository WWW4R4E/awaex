using System;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Awaex;
using Awaex.Protocol;
using awaex.I18n;
using awaex.Platform;
using awaex.Settings;

namespace awaex.Settings.Catalogs;

// server.status 上报的内置 Tailscale 状态。
public sealed record RexTailscaleStatus(
  string State,
  string? DnsName = null,
  string? AuthUrl = null,
  string? Account = null,
  string? HttpsUrl = null,
  string? Error = null);

// Rex server.status 的服务级视图（API revision 65）。
public sealed record RexServerStatus(
  int Pid,
  string InstanceId,
  string? HostId,
  string? StartedAt,
  int SessionCount,
  bool ExitEmpty,
  int ApiRevision = 0,
  int ApiMinRevision = 0,
  RexTailscaleStatus? Tailscale = null,
  string? PairingState = null);

public sealed record RexServerVersion(
  string RexVersion,
  string? Platform = null,
  string? Commit = null,
  string? BuiltAt = null,
  int ApiRevision = 0,
  int ApiMinRevision = 0,
  bool Dirty = false);

public sealed record ServerCommandResult(bool Ok, string Message);

// 供 Server 设置页使用的可选协议接缝，由 RexSessionClient 实现；
// 与 IRexSessionClient 分离，让非 Rex 测试客户端保持简单且 NativeAOT 安全。
public interface IRexServerControl
{
  Task<JsonElement?> ServerStatusAsync(CancellationToken ct = default);
  Task<JsonElement?> ServerVersionAsync(CancellationToken ct = default);
  Task ServerStopAsync(bool ifIdle = false, CancellationToken ct = default);
  Task<JsonElement?> TailscaleEnableAsync(bool allowTailnetMembers = false, CancellationToken ct = default);
  Task<JsonElement?> TailscaleLoginAsync(CancellationToken ct = default);
  Task<JsonElement?> TailscaleLogoutAsync(CancellationToken ct = default);
}

// 跨窗口共享的本地 Rex 服务状态：状态、版本、连接、Tailscale 登录链接与持久化设置。
// 主窗口会话客户端发布协议数据，Server 设置页订阅 Changed。
public static class ServerCatalog
{
  public const string ExecutablePathKey = "server.executable_path";
  public const string ChannelKey = "server.channel";
  public const string SystemServiceKey = "server.system_service";
  public const string RuntimeModeKey = "server.runtime_mode";
  public const string EulaAcceptedKey = "server.eula_accepted";

  // Superlogical 的 Rex 最终用户许可协议（约束下载的服务端）。
  public const string EulaUrl = "https://www.superlogical.com/terms";

  public const string RuntimeManaged = "Managed";
  public const string RuntimeBringYourOwn = "BringYourOwn";

  public const string ChannelBundled = "Bundled";

  public static readonly string[] Channels = [ChannelBundled, "Stable", "Preview", "Snapshot"];

  static RexServerStatus? _status;
  static RexServerVersion? _version;
  static RexConnectionState _connection = RexConnectionState.Disconnected;
  static string _endpoint = string.Empty;
  static string _error = string.Empty;
  static string? _tailscaleAuthUrl;

  public static RexServerStatus? Status => _status;
  public static RexServerVersion? Version => _version;
  public static RexConnectionState Connection => _connection;
  public static string Endpoint => _endpoint;
  public static string LastError => _error;
  public static string? TailscaleAuthUrl => _tailscaleAuthUrl;

  // 设置侧栏「Server」旁显示的简短状态。
  public static string NavStatus => LanguageService.Translate(_connection switch
  {
    RexConnectionState.Connected or RexConnectionState.Reconnecting => "Running",
    RexConnectionState.Connecting => "Connecting",
    _ => "Stopped",
  });

  // 已连接服务端的 API 版本范围是否覆盖 RexJson.ApiRevision；
  // 尚未读到版本信息时返回 null。
  public static bool? IsCompatible
  {
    get
    {
      var v = _version;
      if (v is not null && v.ApiRevision > 0)
        return v.ApiRevision >= RexJson.ApiRevision &&
          (v.ApiMinRevision <= 0 || v.ApiMinRevision <= RexJson.ApiRevision);
      var s = _status;
      if (s is not null && s.ApiRevision > 0)
        return s.ApiRevision >= RexJson.ApiRevision &&
          (s.ApiMinRevision <= 0 || s.ApiMinRevision <= RexJson.ApiRevision);
      return null;
    }
  }

  public static string ExecutablePath
  {
    get => SettingsStore.GetString(ExecutablePathKey);
    set => SettingsStore.SetString(ExecutablePathKey, value ?? string.Empty);
  }

  // 本地 rex 的来源：Managed 为 awaex 下载的固定版本，
  // BringYourOwn 为系统 Rex、自定义路径或外部启动的服务端。
  public static string RuntimeMode
  {
    get => string.Equals(SettingsStore.GetString(RuntimeModeKey),
      RuntimeManaged, StringComparison.OrdinalIgnoreCase) ? RuntimeManaged : RuntimeBringYourOwn;
    set
    {
      SettingsStore.SetString(RuntimeModeKey, value == RuntimeManaged ? RuntimeManaged : RuntimeBringYourOwn);
      Notify();
    }
  }

  public static bool IsManagedRuntime => RuntimeMode == RuntimeManaged;

  // 用户须先接受 Rex EULA，awaex 才会代其下载 Rex。
  public static bool EulaAccepted
  {
    get => SettingsStore.GetBool(EulaAcceptedKey);
    set { SettingsStore.SetBool(EulaAcceptedKey, value); Notify(); }
  }

  public static string Channel
  {
    get
    {
      var saved = SettingsStore.GetString(ChannelKey);
      foreach (var c in Channels)
        if (string.Equals(c, saved, StringComparison.OrdinalIgnoreCase)) return c;
      return ChannelBundled;
    }
    set => SettingsStore.SetString(ChannelKey, value ?? ChannelBundled);
  }

  public static string DescribeChannel(string? channel) => LanguageService.Translate(
    (channel ?? ChannelBundled) switch
    {
      "Stable" => "The stable release channel.",
      "Preview" => "The preview release channel.",
      "Snapshot" => "The latest development snapshot.",
      _ => "The server that comes with Rex.",
    });

  public static bool SystemService
  {
    get => SettingsStore.GetBool(SystemServiceKey);
    set
    {
      SettingsStore.SetBool(SystemServiceKey, value);
      Notify();
    }
  }

  public static event Action? Changed;

  // 解析 server.status 或 session.bootstrap.server_status 载荷。
  public static RexServerStatus? ParseStatus(JsonElement? element)
  {
    if (element is not JsonElement el || el.ValueKind != JsonValueKind.Object) return null;
    int pid = GetInt(el, "pid");
    string instance = GetString(el, "instance_id") ?? string.Empty;
    if (pid <= 0 && instance.Length == 0) return null;

    RexTailscaleStatus? tailscale = null;
    if (el.TryGetProperty("tailscale", out var ts) && ts.ValueKind == JsonValueKind.Object)
    {
      var state = GetString(ts, "state") ?? "disabled";
      string? httpsUrl = null;
      if (ts.TryGetProperty("https", out var https) && https.ValueKind == JsonValueKind.Object)
        httpsUrl = GetString(https, "url");
      string? account = null;
      if (ts.TryGetProperty("account", out var acc) && acc.ValueKind == JsonValueKind.Object)
        account = GetString(acc, "login_name");
      tailscale = new RexTailscaleStatus(state, GetString(ts, "dns_name"), GetString(ts, "auth_url"),
        account, httpsUrl, GetString(ts, "error"));
    }

    return new RexServerStatus(
      pid, instance, GetString(el, "host_id"), GetString(el, "started_at"),
      GetInt(el, "session_count"), GetBool(el, "exit_empty"),
      GetInt(el, "api_revision"), GetInt(el, "api_min_revision"),
      tailscale, PairingState: GetPairingState(el));
  }

  public static RexServerVersion? ParseVersion(JsonElement? element)
  {
    if (element is not JsonElement el || el.ValueKind != JsonValueKind.Object) return null;
    var version = GetString(el, "rex_version");
    if (string.IsNullOrWhiteSpace(version)) return null;
    return new RexServerVersion(version!, GetString(el, "platform"), GetString(el, "commit"),
      GetString(el, "built_at"), GetInt(el, "api_revision"), GetInt(el, "api_min_revision"),
      GetBool(el, "dirty"));
  }

  public static void PublishStatus(JsonElement? element)
  {
    var parsed = ParseStatus(element);
    _status = parsed;
    if (parsed?.Tailscale?.AuthUrl is { Length: > 0 } url)
      _tailscaleAuthUrl = url;
    Notify();
  }

  public static void PublishVersion(JsonElement? element)
  {
    _version = ParseVersion(element);
    Notify();
  }

  public static void PublishTailscaleAuthUrl(string? url)
  {
    _tailscaleAuthUrl = string.IsNullOrWhiteSpace(url) ? null : url;
    Notify();
  }

  public static void PublishConnection(RexConnectionState state, string? endpoint, string? error = null)
  {
    _connection = state;
    _endpoint = endpoint ?? string.Empty;
    _error = error ?? string.Empty;
    Notify();
  }

  public static void MarkStopped()
  {
    _connection = RexConnectionState.Disconnected;
    _status = null;
    _version = null;
    _tailscaleAuthUrl = null;
    _error = string.Empty;
    Notify();
  }

  public static string ResolveExecutablePath(Func<string, string?> getEnv) =>
    ResolveExecutablePath(ExecutablePath, getEnv);

  public static string ResolveExecutablePath(string? customPath, Func<string, string?> getEnv)
  {
    if (RuntimeMode == RuntimeManaged && RexRuntime.IsInstalled(getEnv))
      return RexRuntime.ManagedExecutablePath(getEnv);
    if (!string.IsNullOrWhiteSpace(customPath))
    {
      var trimmed = customPath.Trim();
      if (File.Exists(trimmed)) return Path.GetFullPath(trimmed);
    }
    return BundledExecutablePath(getEnv);
  }

  public static string BundledExecutablePath(Func<string, string?> getEnv)
  {
    try
    {
      if (OperatingSystem.IsWindows())
      {
        var local = getEnv("LOCALAPPDATA");
        if (!string.IsNullOrWhiteSpace(local))
          return Path.Combine(local, "Superlogical", "Rex", "bin", "rex.exe");
      }
      else if (OperatingSystem.IsMacOS())
      {
        var home = getEnv("HOME");
        if (!string.IsNullOrWhiteSpace(home))
          return Path.Combine(home, "Library", "Application Support", "Superlogical", "Rex", "bin", "rex");
      }
      else
      {
        var dataHome = getEnv("XDG_DATA_HOME");
        if (string.IsNullOrWhiteSpace(dataHome))
        {
          var home = getEnv("HOME");
          if (!string.IsNullOrWhiteSpace(home)) dataHome = Path.Combine(home, ".local", "share");
        }
        if (!string.IsNullOrWhiteSpace(dataHome))
          return Path.Combine(dataHome, "rex", "bin", "rex");
      }
    }
    catch { }
    return OperatingSystem.IsWindows() ? "rex.exe" : "rex";
  }

  static void Notify()
  {
    try { Changed?.Invoke(); } catch { }
  }

  static string? GetString(JsonElement el, string name) =>
    el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

  static int GetInt(JsonElement el, string name) =>
    el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? n : 0;

  static bool GetBool(JsonElement el, string name) =>
    el.TryGetProperty(name, out var v) && (v.ValueKind == JsonValueKind.True || v.ValueKind == JsonValueKind.False)
      ? v.GetBoolean() : false;

  static string? GetPairingState(JsonElement el) =>
    el.TryGetProperty("pairing", out var p) && p.ValueKind == JsonValueKind.Object ? GetString(p, "state") : null;
}

// 连接 Server 设置页与主窗口会话客户端及本地 rex CLI；
// 由 MainPage.OnMount 注册、OnUnmount 清理。
public static class ServerBridge
{
  public static Func<Task<RexServerStatus?>>? Refresh { get; set; }
  public static Func<Task<ServerCommandResult>>? Stop { get; set; }
  public static Func<Task<ServerCommandResult>>? Start { get; set; }
  public static Func<Task<ServerCommandResult>>? Restart { get; set; }
  public static Func<bool, Task<string>>? SetSystemService { get; set; }
  public static Func<Task<string>>? TailscaleSignIn { get; set; }
  public static Func<Task<string>>? TailscaleSignOut { get; set; }

  public static void Clear()
  {
    Refresh = null;
    Stop = null;
    Start = null;
    Restart = null;
    SetSystemService = null;
    TailscaleSignIn = null;
    TailscaleSignOut = null;
  }
}
