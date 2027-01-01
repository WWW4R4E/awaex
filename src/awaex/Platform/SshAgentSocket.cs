using System;

namespace awaex.Platform;

// SSH agent 来源：System 沿用 awaex 进程环境的 SSH_AUTH_SOCK，Custom 用用户填的
// socket 路径（留空回退环境值）。其余值一律归一化为 System。
public static class SshAgentSocket
{
  public const string ModeKey = "remote_hosts.ssh_agent";
  public const string SocketKey = "remote_hosts.ssh_agent_socket";
  public const string ModeSystem = "System";
  public const string ModeCustom = "Custom";

  public static string NormalizeMode(string? mode) =>
    string.Equals(mode, ModeCustom, StringComparison.Ordinal) ? ModeCustom : ModeSystem;

  // 供拨号侧计算要写进 ssh 子进程环境的 SSH_AUTH_SOCK；null 表示保持子进程默认环境。
  public static string? Resolve(string? envValue, string? mode, string? customSocket)
  {
    if (NormalizeMode(mode) != ModeCustom) return envValue;
    return string.IsNullOrWhiteSpace(customSocket) ? envValue : customSocket;
  }
}
