using System;
using awaex.I18n;

namespace Awaex.Protocol;

// 按底层实际报错归类连接提示；只陈述错误里出现的事实，不推测具体是哪种服务或运行环境。
public static class ConnectionErrors
{
  public static string Describe(string endpoint, Exception? error)
    => Classify(endpoint, error?.Message ?? string.Empty);

  public static string FromDetail(string endpoint, string detail)
    => Classify(endpoint, detail ?? string.Empty);

  public static string DisplayTarget(string endpoint)
  {
    if (string.IsNullOrWhiteSpace(endpoint)) return endpoint ?? string.Empty;
    foreach (var scheme in new[] { "ssh://", "wss://", "ws://", "npipe://", "unix://" })
      if (endpoint.StartsWith(scheme, StringComparison.OrdinalIgnoreCase))
        return endpoint[scheme.Length..].TrimEnd('/');
    return endpoint;
  }

  static string Classify(string endpoint, string detail)
  {
    string target = DisplayTarget(endpoint);
    if (ContainsAny(detail, "Connection refused", "ECONNREFUSED", "banner exchange"))
      return LanguageService.Format("error.connect.refused", target);
    if (ContainsAny(detail, "timed out", "timeout", "ConnectTimeout"))
      return LanguageService.Format("error.connect.timeout", target);
    if (ContainsAny(detail, "Permission denied", "Authentication failed", "publickey",
        "Too many authentication failures"))
      return LanguageService.Format("error.ssh.authFailed", target);
    if (ContainsAny(detail, "Host key verification", "known hosts", "Host key mismatch"))
      return LanguageService.Format("error.ssh.hostKey", target);
    if (ContainsAny(detail, "Could not resolve hostname", "Name or service not known",
        "getaddrinfo", "nodename nor servname"))
      return LanguageService.Format("error.connect.dns", target);
    if (ContainsAny(detail, "No route to host", "Network is unreachable", "Network unreachable"))
      return LanguageService.Format("error.connect.network", target);
    if (ContainsAny(detail, "Could not request local forwarding", "administratively prohibited",
        "forward failed", "remote socket", "Unix domain socket"))
      return LanguageService.Format("error.ssh.forwardFailed", target, detail.Trim());
    return LanguageService.Format("error.connect.generic", target, detail.Trim());
  }

  static bool ContainsAny(string haystack, params string[] needles)
  {
    foreach (var needle in needles)
      if (haystack.Contains(needle, StringComparison.OrdinalIgnoreCase)) return true;
    return false;
  }
}
