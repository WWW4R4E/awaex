using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AwAUI.Platform;
using awaex.Settings;

namespace awaex.Platform;

// ssh://[user@]host[:port] 的解析结果；Key 用作内存口令的稳定标识。
public readonly record struct SshTarget(string Host, string? User, int Port)
{
  public string Key => (string.IsNullOrEmpty(User) ? string.Empty : User + "@") + Host +
    (Port > 0 ? ":" + Port.ToString(CultureInfo.InvariantCulture) : string.Empty);

  public static SshTarget Parse(string endpoint)
  {
    if (Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) && !string.IsNullOrEmpty(uri.Host))
    {
      var user = string.IsNullOrEmpty(uri.UserInfo) ? null : Uri.UnescapeDataString(uri.UserInfo);
      return new SshTarget(uri.Host, user, uri.Port);
    }

    // 兜底：去掉 scheme 后按 [user@]host[:port] 拆。
    var body = endpoint ?? string.Empty;
    int scheme = body.IndexOf("://", StringComparison.Ordinal);
    if (scheme >= 0) body = body[(scheme + 3)..];
    int slash = body.IndexOf('/');
    if (slash >= 0) body = body[..slash];
    string? name = null;
    int at = body.LastIndexOf('@');
    if (at >= 0) { name = body[..at]; body = body[(at + 1)..]; }
    int port = 0;
    int colon = body.LastIndexOf(':');
    if (colon > 0 && int.TryParse(body[(colon + 1)..], out var parsed) && parsed > 0)
    {
      port = parsed;
      body = body[..colon];
    }
    return new SshTarget(body, name, port);
  }
}

// SSH 口令按 SshTarget.Key 存放：内存缓存供拨号前同步判断，同时写入平台安全存储
// （Windows 凭据管理器 / macOS Keychain），只有平台不支持时才退回纯内存。
// 不写 config.ini、不写日志；ssh 只接受口令牌，系统钥匙链里的密码它自己不会去取。
public static class SshSecrets
{
  const string StoragePrefix = "awaex.ssh.";
  static readonly Dictionary<string, string> Secrets = new(StringComparer.OrdinalIgnoreCase);

  static SecureStorage? Storage =>
    SettingsStore.Platform?.SecureStorage is { IsSupported: true } storage ? storage : null;

  public static bool Has(string key)
  {
    lock (Secrets) return Secrets.ContainsKey(key);
  }

  // 同步读只查内存；首次拨号前由 GetAsync 从安全存储补齐。
  public static string? Get(string key)
  {
    lock (Secrets) return Secrets.TryGetValue(key, out var value) ? value : null;
  }

  public static async Task<string?> GetAsync(string key, CancellationToken ct = default)
  {
    if (Get(key) is { Length: > 0 } cached) return cached;
    if (Storage is not { } storage) return null;
    try
    {
      var stored = await storage.GetAsync(StoragePrefix + key, ct).ConfigureAwait(false);
      if (string.IsNullOrEmpty(stored)) return null;
      lock (Secrets) Secrets[key] = stored;
      return stored;
    }
    catch { return null; }
  }

  public static void Set(string key, string? secret)
  {
    lock (Secrets)
    {
      if (string.IsNullOrEmpty(secret)) Secrets.Remove(key);
      else Secrets[key] = secret;
    }
    _ = PersistAsync(key, secret);
  }

  static async Task PersistAsync(string key, string? secret)
  {
    if (Storage is not { } storage) return;
    try
    {
      if (string.IsNullOrEmpty(secret)) await storage.RemoveAsync(StoragePrefix + key).ConfigureAwait(false);
      else await storage.SetAsync(StoragePrefix + key, secret).ConfigureAwait(false);
    }
    catch { }
  }
}

// ssh 要口令时不经过终端：把 awaex 自己当成 SSH_ASKPASS 助手，口令经子进程环境变量带过去。
// 宿主在 Main 的第一行调用 TryServe，命中就直接写标准输出退出，不启动界面也不注册单实例。
public static class SshAskpass
{
  public const string ModeEnvVar = "AWAEX_SSH_ASKPASS";
  public const string SecretEnvVar = "AWAEX_SSH_ASKPASS_SECRET";

  public static bool TryServe(out int exitCode)
  {
    exitCode = 0;
    if (!string.Equals(Environment.GetEnvironmentVariable(ModeEnvVar), "1", StringComparison.Ordinal))
      return false;
    try
    {
      var stdout = Console.OpenStandardOutput();
      var bytes = Encoding.UTF8.GetBytes(
        (Environment.GetEnvironmentVariable(SecretEnvVar) ?? string.Empty) + "\n");
      stdout.Write(bytes, 0, bytes.Length);
      stdout.Flush();
    }
    catch { exitCode = 1; }
    return true;
  }
}
