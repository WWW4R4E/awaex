using System.Text.Json;
using Awaex;
using awaex.Settings;

namespace awaex.Notification;

// OSC 7501 Program Status 的纯解析与聚合工具（block.method "program_status" 的响应）。
// 只用 JsonElement.TryGetProperty 读取，不用反射，满足 NativeAOT / trimmed 安全。
public static class ProgramStatusCatalog
{
  // 展示顺序即紧急度：需要关注的在前，idle 在最后。
  public static readonly string[] Tones = ["blocked", "error", "working", "done", "idle"];

  const int BriefLimit = 80;

  // 未知状态与 idle 都排 0 级。
  public static int Rank(string state) => ToneOfState(state) switch
  {
    "blocked" => 4,
    "error" => 3,
    "working" => 2,
    "done" => 1,
    _ => 0,
  };

  public static string ToneOf(IReadOnlyList<RexProgramStatusRecord> records)
  {
    if (records is null) return "idle";
    string tone = "idle";
    int best = 0;
    foreach (var record in records)
    {
      if (record is null) continue;
      int rank = Rank(record.State ?? string.Empty);
      if (rank <= best) continue;
      best = rank;
      tone = ToneOfState(record.State);
    }
    return tone;
  }

  // 紧急度相同时保留第一条。
  public static RexProgramStatusRecord? UrgentOf(IReadOnlyList<RexProgramStatusRecord>? records)
  {
    if (records is null) return null;
    RexProgramStatusRecord? urgent = null;
    int best = -1;
    foreach (var record in records)
    {
      if (record is null) continue;
      int rank = Rank(record.State ?? string.Empty);
      if (rank <= best) continue;
      best = rank;
      urgent = record;
    }
    return urgent;
  }

  public static string? BriefOf(IReadOnlyList<RexProgramStatusRecord> records)
    => BriefOf(UrgentOf(records));

  public static string? BriefOf(RexProgramStatusRecord? record)
    => record is null ? null : Cap(FirstNonEmpty(record.Msg, record.Title, record.EffectiveApp));

  public static string Summary(RexActivityState state)
  {
    if (state is null) return "Idle";
    var records = state.Records ?? Array.Empty<RexProgramStatusRecord>();
    string tone = KnownTone(state.Tone) ? state.Tone : ToneOf(records);
    string label = LabelOf(tone);
    string? brief = Cap(FirstNonEmpty(state.Brief, BriefOf(records)));
    return string.IsNullOrEmpty(brief) ? label : label + " · " + brief;
  }

  // 所有状态圆点共用的形状；颜色走 app.css 里的 status-* 语义令牌，换主题或调色只改那一处。
  public const string DotBaseClass = "awaex-dot inline-block w-[7px] h-[7px] rounded-full shrink-0";

  // 连接状态圆点：主界面与设置页共用，避免各写一份颜色表。
  public static string ConnectionDotClass(RexConnectionState state) => DotBaseClass + " " + (state switch
  {
    RexConnectionState.Connected => "bg-status-done",
    RexConnectionState.Connecting or RexConnectionState.Reconnecting => "bg-status-working",
    RexConnectionState.Error => "bg-status-error",
    _ => "bg-status-idle",
  });

  public static string DotClass(string tone, bool animateBlocked = false)
  {
    string cls = DotBaseClass + " " + (ToneOfState(tone) switch
    {
      "blocked" or "error" => "bg-status-error",
      "working" => "bg-status-working",
      "done" => "bg-status-done",
      _ => "bg-status-idle",
    });
    if (animateBlocked && ToneOfState(tone) is "blocked" or "error")
      cls += " animate-[awaex-pulse_1.1s_ease-in-out_infinite]";
    return cls;
  }

  // 兼容 {"records":[...]}、裸数组和 "result" 包装；缺字段或类型不对一律安全忽略。
  public static IReadOnlyList<RexProgramStatusRecord> ParseRecords(JsonElement? result)
  {
    if (result is null) return Array.Empty<RexProgramStatusRecord>();
    var root = result.Value;

    if (root.ValueKind == JsonValueKind.Object
      && root.TryGetProperty("result", out var nested)
      && nested.ValueKind == JsonValueKind.Object
      && nested.TryGetProperty("records", out _))
    {
      root = nested;
    }

    JsonElement records;
    if (root.ValueKind == JsonValueKind.Object)
    {
      if (!root.TryGetProperty("records", out records)) return Array.Empty<RexProgramStatusRecord>();
    }
    else if (root.ValueKind == JsonValueKind.Array)
    {
      records = root;
    }
    else
    {
      return Array.Empty<RexProgramStatusRecord>();
    }
    if (records.ValueKind != JsonValueKind.Array) return Array.Empty<RexProgramStatusRecord>();

    var list = new List<RexProgramStatusRecord>();
    foreach (var item in records.EnumerateArray())
    {
      if (item.ValueKind != JsonValueKind.Object) continue;
      list.Add(new RexProgramStatusRecord(
        ReadString(item, "id"),
        ReadString(item, "app"),
        ReadString(item, "effective_app"),
        ReadString(item, "state") ?? "idle",
        ReadString(item, "kind"),
        ReadString(item, "title"),
        ReadString(item, "msg"),
        ReadInt(item, "progress"),
        ReadString(item, "updated_at")));
    }
    return list;
  }

  // 总开关、投递开关与按状态的事件开关需同时满足。
  public static bool ShouldNotify(string tone)
  {
    if (!NotificationSettings.ShouldShowTerminalNotifications()) return false;
    string key = ToneOfState(tone) switch
    {
      "blocked" => "notifications.blocked",
      "error" => "notifications.error",
      "working" => "notifications.working",
      "done" => "notifications.done",
      _ => string.Empty,
    };
    return key.Length != 0 && SettingsStore.GetBool(key);
  }

  // ---- toast / sound policy (delegates to ToastCenter) -----------------

  // 与 ShouldNotify 不同，应用内 toast 不依赖 notifications.system 开关。
  public static bool ShouldToast(string tone) => ToastCenter.ShouldToast(tone);

  public static bool ShouldPlaySystemSound() => ToastCenter.ShouldPlaySystemSound();

  public static bool ShouldPlaySystemSound(string? tone) => ToastCenter.ShouldPlaySystemSound(tone);

  public static ToastKind ToToastKind(string tone) => ToastCenter.ToToastKind(tone);

  // ---- tone helpers ----------------------------------------------------

  public static string ToneOfState(string? state)
  {
    if (string.IsNullOrWhiteSpace(state)) return "idle";
    var s = state.TrimStart();
    foreach (var tone in Tones)
      if (s.StartsWith(tone, StringComparison.OrdinalIgnoreCase)) return tone;
    return "idle";
  }

  static bool KnownTone(string? tone)
  {
    if (tone is null) return false;
    foreach (var known in Tones)
      if (string.Equals(tone, known, StringComparison.Ordinal)) return true;
    return false;
  }

  public static string LabelOf(string tone) => tone switch
  {
    "blocked" => "Blocked",
    "error" => "Error",
    "working" => "Working",
    "done" => "Done",
    _ => "Idle",
  };

  // ---- internals -------------------------------------------------------

  static string? FirstNonEmpty(params string?[] values)
  {
    foreach (var value in values)
      if (!string.IsNullOrWhiteSpace(value)) return value!.Trim();
    return null;
  }

  static string? Cap(string? text)
  {
    if (string.IsNullOrWhiteSpace(text)) return null;
    var s = text.Trim();
    return s.Length <= BriefLimit ? s : s.Substring(0, BriefLimit - 3) + "...";
  }

  static string? ReadString(JsonElement obj, string name)
    => obj.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
      ? value.GetString()
      : null;

  static int? ReadInt(JsonElement obj, string name)
  {
    if (!obj.TryGetProperty(name, out var value)) return null;
    if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var n)) return n;
    if (value.ValueKind == JsonValueKind.String && int.TryParse(value.GetString(), out var parsed)) return parsed;
    return null;
  }
}
