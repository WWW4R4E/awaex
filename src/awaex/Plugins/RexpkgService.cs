using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace awaex.Plugins;

public sealed record RexpkgInstall(string Id, string? Commit, bool Modified);

public sealed record RexpkgResult(bool Ok, string Output, string? Error = null);

// 外部 rexpkg CLI 的封装：安装/卸载/列表/诊断都交给 rexpkg，
// 它自带 rex config check 验证与失败回滚。rexpkg 未安装时各方法返回失败但不抛异常。
public static class RexpkgService
{
  static readonly TimeSpan CommandTimeout = TimeSpan.FromSeconds(120);
  static bool? _available;

  public static event Action? Changed;

  // rexpkg 是否可用；首次检测后缓存，界面可调 ResetDetection 强制重查。
  public static bool Available
  {
    get
    {
      if (_available is null)
      {
        var probe = RunAsync("--help", CancellationToken.None).GetAwaiter().GetResult();
        _available = probe.Ok;
      }
      return _available.Value;
    }
  }

  public static void ResetDetection() => _available = null;

  public static async Task<RexpkgResult> InstallAsync(string id, CancellationToken ct = default)
  {
    var result = await RunAsync($"install {Quote(id)} -y", ct).ConfigureAwait(false);
    NotifyChanged(result.Ok);
    return result;
  }

  public static async Task<RexpkgResult> RemoveAsync(string id, CancellationToken ct = default)
  {
    var result = await RunAsync($"remove {Quote(id)} -y", ct).ConfigureAwait(false);
    NotifyChanged(result.Ok);
    return result;
  }

  public static async Task<RexpkgResult> UpdateAsync(string? id, CancellationToken ct = default)
  {
    var spec = string.IsNullOrWhiteSpace(id) ? string.Empty : Quote(id.Trim()) + " ";
    var result = await RunAsync($"update {spec}-y", ct).ConfigureAwait(false);
    NotifyChanged(result.Ok);
    return result;
  }

  // rexpkg list：优先按 JSON 行解析，失败时退回纯文本行（id [commit] [*modified]）。
  public static async Task<IReadOnlyList<RexpkgInstall>> ListAsync(CancellationToken ct = default)
  {
    var result = await RunAsync("list", ct).ConfigureAwait(false);
    if (!result.Ok) return Array.Empty<RexpkgInstall>();
    return ParseList(result.Output);
  }

  public static IReadOnlyList<RexpkgInstall> ParseList(string output)
  {
    var list = new List<RexpkgInstall>();
    if (string.IsNullOrWhiteSpace(output)) return list;
    foreach (var raw in output.Split('\n'))
    {
      var line = raw.Trim();
      if (line.Length == 0) continue;
      if (line.StartsWith('{'))
      {
        TryParseJsonLine(line, list);
        continue;
      }
      if (line.Contains(' ') && !line.Contains('\t') && line.Split(' ').Length > 4) continue; // 表头/说明行
      var fields = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
      if (fields.Length == 0) continue;
      var id = fields[0].TrimEnd('*', ':');
      if (!LooksLikeId(id)) continue;
      string? commit = fields.Length > 1 && LooksLikeCommit(fields[^1]) ? fields[^1] : null;
      bool modified = line.Contains('*') && !id.Contains('*') || fields[0].EndsWith('*');
      list.Add(new RexpkgInstall(id, commit, modified));
    }
    return list;
  }

  static void TryParseJsonLine(string line, List<RexpkgInstall> list)
  {
    try
    {
      using var doc = JsonDocument.Parse(line);
      var root = doc.RootElement;
      if (root.ValueKind != JsonValueKind.Object) return;
      var id = root.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String ? idEl.GetString() : null;
      if (string.IsNullOrWhiteSpace(id)) return;
      string? commit = root.TryGetProperty("commit", out var commitEl) && commitEl.ValueKind == JsonValueKind.String
        ? commitEl.GetString() : null;
      bool modified = root.TryGetProperty("modified", out var modEl) && modEl.ValueKind == JsonValueKind.True;
      list.Add(new RexpkgInstall(id!, commit, modified));
    }
    catch { }
  }

  // 只把像插件 id 的 token 当条目，过滤掉 rexpkg 的人类可读输出。
  static bool LooksLikeId(string value) =>
    value.Length > 0 && value.All(c => char.IsLetterOrDigit(c) || c == '-' || c == '_')
    && value.Any(char.IsLetterOrDigit);

  static bool LooksLikeCommit(string value) =>
    value.Length is >= 7 and <= 40 && value.All(c => char.IsLetterOrDigit(c));

  // doctor 是只读诊断，输出人类可读；原样返回供 UI 展示。
  public static async Task<RexpkgResult> DoctorAsync(CancellationToken ct = default) =>
    await RunAsync("doctor", ct).ConfigureAwait(false);

  static async Task<RexpkgResult> RunAsync(string arguments, CancellationToken ct)
  {
    var psi = new ProcessStartInfo
    {
      FileName = "rexpkg",
      Arguments = arguments,
      UseShellExecute = false,
      CreateNoWindow = true,
      RedirectStandardOutput = true,
      RedirectStandardError = true,
    };
    try
    {
      using var process = Process.Start(psi);
      if (process is null) return new RexpkgResult(false, string.Empty, "rexpkg could not be started.");
      var stdout = process.StandardOutput.ReadToEndAsync(ct).ConfigureAwait(false);
      var stderr = process.StandardError.ReadToEndAsync(ct).ConfigureAwait(false);
      var output = await stdout;
      var error = await stderr;
      if (!process.WaitForExit((int)CommandTimeout.TotalMilliseconds))
      {
        try { process.Kill(entireProcessTree: true); } catch { }
        return new RexpkgResult(false, output, "rexpkg timed out.");
      }
      return new RexpkgResult(process.ExitCode == 0, output,
        process.ExitCode == 0 ? null : FirstLine(error is { Length: > 0 } ? error : output));
    }
    catch (OperationCanceledException)
    {
      throw;
    }
    catch (Exception ex)
    {
      // PATH 上找不到 rexpkg 是常态（未安装），归一为失败结果。
      return new RexpkgResult(false, string.Empty, ex.Message);
    }
  }

  static string FirstLine(string text)
  {
    foreach (var line in text.Split('\n'))
    {
      var trimmed = line.Trim();
      if (trimmed.Length > 0) return trimmed;
    }
    return "rexpkg failed.";
  }

  static string Quote(string value) =>
    value.IndexOf(' ') < 0 && value.All(c => char.IsLetterOrDigit(c) || c == '-' || c == '_' || c == '.')
      ? value
      : "\"" + value.Replace("\"", string.Empty) + "\"";

  static void NotifyChanged(bool _) => Changed?.Invoke();
}
