using System;
using System.IO;

namespace awaex.Platform;

// 临时诊断日志：仅 AWAEX_DIAG=1 时写 %TEMP%\awaex-diag.log。
public static class Diag
{
  static readonly string? LogPath = Environment.GetEnvironmentVariable("AWAEX_DIAG") == "1"
    ? System.IO.Path.Combine(System.IO.Path.GetTempPath(), "awaex-diag.log") : null;

  public static void Write(string message)
  {
    var path = LogPath;
    if (path is null) return;
    try { File.AppendAllText(path, $"{DateTime.Now:HH:mm:ss.fff} {message}\n"); } catch { }
  }
}
