using System.Globalization;
using System.Text;
using Awaex;
using awaex.Notification;

namespace awaex.Windowing;

// 窗口列表的名称、路径、程序类型与活动状态展示。
// 纯计算，不用反射，除启动时读取一次的主目录外无可变静态状态。
public static class WindowPresentation
{
  // 标题优先级：用户自定义名 > 按偏好排序的生成标题 / OSC 标题 > 程序名。
  // Main 保证非空。
  public static (string Main, string Detail) TitleParts(RexWindowInfo w, bool preferGeneratedTitles = true)
  {
    var label = (w.Label ?? string.Empty).Trim();
    var process = (w.Process ?? string.Empty).Trim();
    var cwd = (w.Cwd ?? string.Empty).Trim();
    var title = (w.Title ?? string.Empty).Trim();

    // A given name wins. Rex's generated labels are not names.
    if (HasCustomLabel(label)) return (label, string.Empty);

    bool hasGeneratedFolderTitle = cwd.Length > 0 && IsShell(process);
    if (preferGeneratedTitles && hasGeneratedFolderTitle)
    {
      var folder = FolderTitleParts(cwd);
      return (NonEmpty(folder.Main) ?? (label.Length > 0 ? label : "Window"), folder.Detail);
    }

    // Otherwise trust what the program itself set as its OSC title.
    if (MeaningfulTitle(title, process))
    {
      var detail = !HasPathSeparator(title) && cwd.Length > 0 ? ShortPath(cwd) : string.Empty;
      return (title, detail);
    }

    if (hasGeneratedFolderTitle)
    {
      var folder = FolderTitleParts(cwd);
      return (NonEmpty(folder.Main) ?? (label.Length > 0 ? label : "Window"), folder.Detail);
    }

    var main = process;
    var pathDetail = cwd.Length > 0 ? ShortPath(cwd) : string.Empty;
    if (string.IsNullOrWhiteSpace(main)) main = HasCustomLabel(label) ? label : "~";
    if (string.IsNullOrWhiteSpace(main)) main = w.Id;
    if (string.IsNullOrWhiteSpace(main)) main = "~";
    return (main.Trim(), pathDetail);
  }

  // 显示用短路径：规范化 file:// URL 与分隔符、折叠重复斜杠、主目录换为 ~。
  // 避免产生 ~// 之类结果。
  public static string ShortPath(string path)
  {
    if (string.IsNullOrWhiteSpace(path)) return string.Empty;
    var s = path.Trim();

    // OSC 7 cwd values commonly arrive as file:// URLs (file://localhost/... is
    // UNC-looking on some runtimes); %20 and friends are unescaped here too.
    if (s.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
    {
      if (Uri.TryCreate(s, UriKind.Absolute, out var uri))
      {
        var local = Uri.UnescapeDataString(uri.LocalPath);
        if (local.StartsWith("\\\\localhost\\", StringComparison.OrdinalIgnoreCase))
          local = "/" + local.Substring("\\\\localhost\\".Length);
        s = local;
      }
      else
      {
        s = s.Substring("file:".Length).TrimStart('/');
      }
    }

    s = Collapse(s.Replace('\\', '/'));
    if (s.Length > 1) s = s.TrimEnd('/');
    if (s.Length == 0) return string.Empty;

    // file:///C:/Users/me can arrive with a leading slash on Unix hosts.
    if (s.Length > 3 && s[0] == '/' && char.IsLetter(s[1]) && s[2] == ':' && s[3] == '/')
      s = s.Substring(1);

    foreach (var home in Homes)
    {
      var cmp = OperatingSystem.IsWindows() || (home.Length > 1 && home[1] == ':')
        ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
      if (s.Equals(home, cmp)) return "~";
      if (s.Length > home.Length && s.StartsWith(home, cmp) && s[home.Length] == '/')
        return "~" + s.Substring(home.Length);
    }
    return s;
  }

  public static string ProgramKind(string? process)
  {
    if (string.IsNullOrWhiteSpace(process)) return "other";
    var p = NormalizeProgram(process);
    if (p.Length == 0) return "other";
    var lower = p.ToLowerInvariant();

    if (IsShellName(lower)) return "shell";

    // Case-insensitive substring matching;
    // "opencode" is an awaex-only kind. Specific agents precede the broad "code"/"git".
    if (Has(lower, "claude")) return "claude";
    if (Has(lower, "codex", "openai")) return "codex";
    if (Has(lower, "opencode")) return "opencode";
    if (Has(lower, "gemini")) return "gemini";
    if (Has(lower, "cursor")) return "cursor";
    if (Has(lower, "nvim", "neovim", "vim", "vi", "hx", "helix", "nano", "emacs", "code", "zed", "sublime"))
      return "editor";
    if (Has(lower, "lazygit", "git", "tig", "jj")) return "git";
    if (Has(lower, "docker", "podman", "kubectl", "k9s", "orb")) return "docker";
    if (Has(lower, "zsh", "bash", "fish", "dash", "ksh", "tcsh", "csh", "nu", "pwsh",
        "powershell", "cmd", "terminal", "shell")) return "shell";
    return "other";
  }

  // 取自 Rex 的 OSC 7501 program_status；无状态记录时返回 null（普通 shell 不算活动）。
  public static string? ActivityTone(RexWindowInfo w)
    => w.ProgramStatus is { Count: > 0 } ? ProgramStatusCatalog.ToneOf(w.ProgramStatus) : null;

  // 从 OSC 7501 状态串（如 "working: building"）判定活动色调。
  public static string ActivityTone(string? status)
  {
    if (string.IsNullOrWhiteSpace(status)) return "idle";
    var s = status.TrimStart();
    if (s.StartsWith("blocked", StringComparison.OrdinalIgnoreCase)) return "blocked";
    if (s.StartsWith("error", StringComparison.OrdinalIgnoreCase)) return "error";
    if (s.StartsWith("working", StringComparison.OrdinalIgnoreCase)) return "working";
    if (s.StartsWith("done", StringComparison.OrdinalIgnoreCase)) return "done";
    if (s.StartsWith("idle", StringComparison.OrdinalIgnoreCase)) return "idle";
    return "idle";
  }

  public static string StatusSummary(string? status)
  {
    if (string.IsNullOrWhiteSpace(status)) return "Idle";
    var s = status.Trim();
    var tone = ActivityTone(s);
    var label = tone switch
    {
      "blocked" => "Blocked",
      "error" => "Error",
      "working" => "Working",
      "done" => "Done",
      _ => "Idle",
    };

    string detail = string.Empty;
    int colon = s.IndexOf(':');
    if (colon > 0 && s.Substring(0, colon).Trim().Equals(tone, StringComparison.OrdinalIgnoreCase))
      detail = s.Substring(colon + 1).Trim();
    if (detail.Length == 0 && tone == "idle") detail = s;
    if (detail.Length == 0) return label;
    if (detail.Length > 60) detail = detail.Substring(0, 57) + "...";
    return label + " · " + detail;
  }

  // 按 BlockCount 生成最多 3 个稳定 chip；逐 block 列表尚未提供，只能由前台进程/标签推断。
  // id 用 windowId:0/:1/:2 作稳定键。
  public static IReadOnlyList<BlockChip> BlockChips(RexWindowInfo w)
  {
    int count = w.BlockCount > 0 ? Math.Min(w.BlockCount, 3) : 1;
    var kind = ProgramKind(w.Process);
    if (kind == "other")
    {
      // Fall back to the label and title when the process name is unrecognized.
      var fromLabel = ProgramKind(w.Label);
      kind = fromLabel != "other" ? fromLabel : ProgramKind(w.Title);
    }
    var glyph = GlyphFor(kind);
    var chips = new List<BlockChip>(count);
    for (int i = 0; i < count; i++)
      chips.Add(new BlockChip(w.Id + ":" + i.ToString(CultureInfo.InvariantCulture), glyph, kind));
    return chips;
  }

  // ---- internals -------------------------------------------------------

  static readonly string[] Homes = BuildHomes();

  static string[] BuildHomes()
  {
    var list = new List<string>(3);
    void Add(string? raw)
    {
      if (string.IsNullOrWhiteSpace(raw)) return;
      var n = Collapse(raw.Replace('\\', '/')).TrimEnd('/');
      if (n.Length == 0 || n == "/") return;
      if (!list.Contains(n, StringComparer.OrdinalIgnoreCase)) list.Add(n);
    }
    try { Add(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)); }
    catch { /* no user profile on this host */ }
    Add(Environment.GetEnvironmentVariable("HOME"));
    Add(Environment.GetEnvironmentVariable("USERPROFILE"));
    return list.ToArray();
  }

  static string Collapse(string value)
  {
    var sb = new StringBuilder(value.Length);
    bool lastSlash = false;
    foreach (var c in value)
    {
      if (c == '/')
      {
        if (lastSlash) continue;
        lastSlash = true;
      }
      else lastSlash = false;
      sb.Append(c);
    }
    return sb.ToString();
  }

  static string? NonEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

  static string BaseName(string path)
  {
    var s = ShortPath(path);
    if (s == "~" || s == "/") return s;
    var parts = s.Split('/', StringSplitOptions.RemoveEmptyEntries);
    return parts.Length > 0 ? parts[^1] : s;
  }

  static (string Main, string Detail) FolderTitleParts(string cwd)
  {
    var path = ShortPath(cwd);
    if (path.Length == 0) path = cwd.Replace('\\', '/');
    var name = BaseName(cwd);
    if (name.Length == 0) name = path;
    var detail = path.EndsWith(name, StringComparison.Ordinal)
      ? path.Substring(0, path.Length - name.Length) : string.Empty;
    return (name, detail);
  }

  static bool HasPathSeparator(string value)
    => value.IndexOfAny(['\\', '/', '~']) >= 0;

  // Rex 自动生成的标签是占位符，不算用户命名。
  static bool HasCustomLabel(string label)
  {
    if (label.Length == 0) return false;
    return !IsDefaultLabel(label);
  }

  static bool IsDefaultLabel(string value)
  {
    if (value.Length == 0) return true;
    if (value == "~") return true;
    if (value.Equals("Shell", StringComparison.OrdinalIgnoreCase) ||
      value.Equals("Window", StringComparison.OrdinalIgnoreCase)) return true;
    foreach (var prefix in new[] { "Window ", "Shell " })
    {
      if (!value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
      var rest = value.Substring(prefix.Length).Trim();
      if (rest.Length == 0) return true;
      bool idLike = true;
      foreach (var c in rest)
      {
        if (!char.IsLetterOrDigit(c) && c != '-' && c != '_' && c != ':')
        {
          idLike = false;
          break;
        }
      }
      if (idLike) return true;
    }
    return false;
  }

  // 登录 shell 的进程名带前导 '-'，去掉后再做匹配。
  static string NormalizeProgram(string? process)
  {
    if (string.IsNullOrWhiteSpace(process)) return string.Empty;
    var t = process.Trim();
    int cut = t.LastIndexOfAny(['/', '\\']);
    if (cut >= 0) t = t.Substring(cut + 1);
    if (t.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) t = t.Substring(0, t.Length - 4);
    return t.TrimStart('-').Trim();
  }

  static bool IsShell(string process) => IsShellName(NormalizeProgram(process).ToLowerInvariant());

  static bool IsShellName(string lower) => lower switch
  {
    "zsh" or "bash" or "fish" or "nu" or "sh" or "dash" or "ksh" or "tcsh" or "csh"
      or "pwsh" or "powershell" or "cmd" => true,
    _ => false,
  };

  // 仅含 shell 自身可执行文件路径的 OSC 标题没有信息量，不作为窗口名。
  static bool MeaningfulTitle(string title, string process)
  {
    if (title.Length == 0) return false;
    // Exact match against the program name; case matters for titles such as
    // "OpenCode" vs the program name "opencode".
    if (title.Equals(process, StringComparison.Ordinal)) return false;
    if (title.Equals(NormalizeProgram(process), StringComparison.Ordinal)) return false;
    if (title.EndsWith("pwsh.exe", StringComparison.OrdinalIgnoreCase) ||
      title.EndsWith("powershell.exe", StringComparison.OrdinalIgnoreCase) ||
      title.EndsWith("cmd.exe", StringComparison.OrdinalIgnoreCase)) return false;
    if (title.StartsWith("Windows PowerShell", StringComparison.OrdinalIgnoreCase) ||
      title.StartsWith("Administrator:", StringComparison.OrdinalIgnoreCase)) return false;
    if (title == "~" || title.Equals("Shell", StringComparison.OrdinalIgnoreCase)) return false;
    return true;
  }

  static bool Has(string value, params string[] needles)
  {
    foreach (var n in needles)
      if (value.Contains(n, StringComparison.OrdinalIgnoreCase)) return true;
    return false;
  }

  static string GlyphFor(string kind) => kind switch
  {
    "claude" => "✳",
    "codex" => "⬡",
    "opencode" => "◇",
    "gemini" => "✦",
    "cursor" => "➤",
    "git" => "⑂",
    "docker" => "▣",
    "editor" => "✎",
    "shell" => ">_",
    _ => "•",
  };
}

public sealed record BlockChip(string Id, string Glyph, string Kind);
