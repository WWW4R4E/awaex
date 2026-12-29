using System;
using System.Collections.Generic;
using System.Linq;
using Awaex;

namespace awaex.Platform;

public enum RemoteTargetKind
{
  Direct,
  Ssh,
  // pair:// 与 tailnet:// 只能由 Rex 自己拨号：awaex 只登记，并把指引交回浮层。
  RexManaged,
}

// Endpoint 是写进 Rex 主机列表的写法（Rex 只认 http/https/ssh/pair 与裸 host:port），
// Connect 是 awaex 自己拨号的写法（ws/wss/unix/npipe/ssh）。两者对 ws 与裸主机名不同，
// 不能混用：把 ws:// 交给 Rex 会直接报 unsupported scheme，把 https:// 交给传输层同样被拒。
// Persist 为 false 表示本机管道这类只在本机有意义、不能进主机列表的地址。
public sealed record RemoteTarget(
  string Label,
  string Endpoint,
  RemoteTargetKind Kind,
  string? Connect = null,
  string? Hint = null,
  bool Persist = true);

public readonly record struct RemoteConnectOutcome(bool Ok, string Message, bool NeedsSecret = false)
{
  public static RemoteConnectOutcome Success(string message) => new(true, message);

  public static RemoteConnectOutcome Failure(string message) => new(false, message);

  public static RemoteConnectOutcome Secret(string message) => new(false, message, true);
}

// 连接串 → 标签 + 两种 endpoint 写法；纯字符串归一化，不触网也不写设置。
public static class RemoteTargetParser
{
  public static bool TryParse(string? input, IReadOnlyList<RexHostInfo> existing,
    out RemoteTarget? target, out string error)
  {
    target = null;
    error = string.Empty;
    var text = (input ?? string.Empty).Trim();
    if (text.Length == 0)
    {
      error = "Enter a host or connection string.";
      return false;
    }

    var body = StripLabel(text, out var explicitLabel);
    if (body.Length == 0)
    {
      error = "Enter a host or connection string.";
      return false;
    }
    if (body.Any(char.IsControl))
    {
      error = "The connection string has a control character.";
      return false;
    }

    var lower = body.ToLowerInvariant();
    string endpoint;
    string? connect;
    RemoteTargetKind kind;
    string? hint = null;
    bool persist = true;

    if (lower.StartsWith("pair://", StringComparison.Ordinal))
    {
      endpoint = body;
      connect = null;
      kind = RemoteTargetKind.RexManaged;
      hint = "pair:// needs a host already paired in Rex. Pair it first with rex pair.";
    }
    else if (lower.StartsWith("tailnet://", StringComparison.Ordinal))
    {
      endpoint = body;
      connect = null;
      kind = RemoteTargetKind.RexManaged;
      hint = "tailnet:// is how a server listens. Enter the Tailscale name instead, such as studio.tail1234.ts.net.";
    }
    else if (lower.StartsWith("ssh://", StringComparison.Ordinal))
    {
      // ssh 由本机 OpenSSH 转发远端 Rex Server 的监听 socket，再由 awaex Attach 那台 Server。
      endpoint = body;
      connect = body;
      kind = RemoteTargetKind.Ssh;
      hint = "Runs ssh on this machine and connects to Rex on the remote host.";
    }
    else if (lower.Contains("://", StringComparison.Ordinal))
    {
      if (lower.StartsWith("ws://", StringComparison.Ordinal))
      {
        endpoint = "http://" + body[5..];
        connect = body;
      }
      else if (lower.StartsWith("wss://", StringComparison.Ordinal))
      {
        endpoint = "https://" + body[6..];
        connect = body;
      }
      else if (lower.StartsWith("http://", StringComparison.Ordinal))
      {
        endpoint = body;
        connect = "ws://" + body[7..];
      }
      else if (lower.StartsWith("https://", StringComparison.Ordinal))
      {
        endpoint = body;
        connect = "wss://" + body[8..];
      }
      else if (lower.StartsWith("unix://", StringComparison.Ordinal) ||
        lower.StartsWith("npipe://", StringComparison.Ordinal))
      {
        endpoint = body;
        connect = body;
        persist = false;
      }
      else
      {
        error = "Unsupported connection string.";
        return false;
      }
      kind = RemoteTargetKind.Direct;
    }
    else if (body.StartsWith('/'))
    {
      endpoint = body;
      connect = body;
      persist = false;
      kind = RemoteTargetKind.Direct;
    }
    else if (body.Contains('@'))
    {
      endpoint = "ssh://" + body;
      connect = endpoint;
      kind = RemoteTargetKind.Ssh;
      hint = "Runs ssh on this machine and connects to Rex on the remote host.";
    }
    else if (body.IndexOf(' ') >= 0)
    {
      error = "Unsupported connection string.";
      return false;
    }
    else
    {
      // 带端口是 Rex 的明文监听；无端口的名字按 Tailscale 的 HTTPS 监听处理。
      endpoint = body;
      connect = HasPort(body) ? "ws://" + body : "wss://" + body;
      kind = RemoteTargetKind.Direct;
    }

    var label = Uniquify(explicitLabel ?? DeriveLabel(body), existing, endpoint);
    target = new RemoteTarget(label, endpoint, kind, connect, hint, persist);
    return true;
  }

  static string StripLabel(string input, out string? label)
  {
    label = null;
    int eq = input.IndexOf('=');
    if (eq <= 0 || eq >= input.Length - 1) return input;
    var candidate = input[..eq].Trim();
    if (!IsLabel(candidate)) return input;
    label = candidate;
    return input[(eq + 1)..].Trim();
  }

  // 等号左侧放行 @ 等 Rex 既有主机标签里允许的字符；带 / 的片段是 URL，不能当标签吃掉。
  static bool IsLabel(string value)
  {
    if (value.Length == 0 || value.Length > 256) return false;
    if (value.Contains('/') || value.Contains('\\') || value.Contains("://", StringComparison.Ordinal)) return false;
    foreach (var c in value)
      if (char.IsControl(c) || c == '=') return false;
    return true;
  }

  static bool HasPort(string value)
  {
    int colon = value.LastIndexOf(':');
    if (colon <= 0 || colon == value.Length - 1) return false;
    for (int i = colon + 1; i < value.Length; i++)
      if (!char.IsDigit(value[i])) return false;
    return true;
  }

  public static string DeriveLabel(string value)
  {
    var s = value;
    int scheme = s.IndexOf("://", StringComparison.Ordinal);
    if (scheme >= 0) s = s[(scheme + 3)..];
    int slash = s.IndexOf('/');
    if (slash >= 0) s = s[..slash];
    int at = s.LastIndexOf('@');
    if (at >= 0) s = s[(at + 1)..];
    int colon = s.LastIndexOf(':');
    if (colon > 0 && s.IndexOf(':') == colon) s = s[..colon];
    int dot = s.IndexOf('.');
    if (dot > 0) s = s[..dot];

    var chars = s.Where(c => char.IsLetterOrDigit(c) || c == '_' || c == '.' || c == '-').ToArray();
    var label = new string(chars).Trim('-', '.', '_');
    if (label.Length > 40) label = label[..40];
    return label.Length == 0 ? "host" : label;
  }

  static string Uniquify(string label, IReadOnlyList<RexHostInfo> existing, string endpoint)
  {
    bool Taken(string candidate)
    {
      foreach (var host in existing)
        if (string.Equals(host.Label, candidate, StringComparison.OrdinalIgnoreCase)) return true;
      return false;
    }

    // 重连已有主机时沿用它的原标签，不再生成 localhost-2 这类重复名字。
    foreach (var host in existing)
      if (string.Equals(host.Label, label, StringComparison.OrdinalIgnoreCase) &&
          host.Endpoints.Any(e => RexManagement.SameEndpoint(e, endpoint)))
        return host.Label;

    if (!Taken(label)) return label;
    for (int i = 2; i < 1000; i++)
    {
      var next = label + "-" + i;
      if (!Taken(next)) return next;
    }
    return label + "-" + Guid.NewGuid().ToString("N")[..6];
  }
}
