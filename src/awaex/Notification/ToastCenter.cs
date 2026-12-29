using System.Globalization;
using AwAUI.Shadcn;
using awaex.Settings;

namespace awaex.Notification;

public enum ToastKind
{
  Info,
  Working,
  Blocked,
  Error,
  Done,
  Success,
}

public sealed record ToastItem(
  string Id,
  ToastKind Kind,
  string Title,
  string Body,
  string? BlockId,
  string? WindowId,
  long CreatedAtMs);

// OSC 7501 活动通知的纯策略与队列，NativeAOT 安全。
// 开关读 SettingsStore；队列上限 MaxItems，DedupeWindowMs 内对相同 (BlockId, tone) 去重。
public static class ToastCenter
{
  public const int DurationMs = 6000;

  // 同一 block + tone 在该时间窗内的重复告警会被丢弃。
  public const int DedupeWindowMs = 3000;

  public const int MaxItems = 4;

  public const string PositionSettingKey = "notifications.toast_position";

  static readonly object Gate = new();
  static readonly List<ToastItem> Queued = new();
  static readonly Dictionary<string, long> LastShown = new(StringComparer.Ordinal);
  static long _nextId;

  public static event Action? Changed;

  // 测试可注入的单调时钟（毫秒）；默认用 Environment.TickCount64。
  public static Func<long>? Clock { get; set; }

  public static IReadOnlyList<ToastItem> Items
  {
    get
    {
      lock (Gate) return Queued.ToArray();
    }
  }

  public static ToasterPosition Position
    => ToPosition(SettingsStore.GetString(PositionSettingKey));

  // 与 ShouldNotify 不同，应用内 toast 不依赖 notifications.system 开关。
  public static bool ShouldToast(string tone)
  {
    if (!SettingsStore.GetBool("notifications.enabled")) return false;
    string key = PerToneKey(tone);
    return key.Length != 0 && SettingsStore.GetBool(key);
  }

  // 项目不打包音频资源，提示音由系统通知在 notifications.system 开启时提供。
  public static bool ShouldPlaySystemSound()
    => SettingsStore.GetBool("notifications.enabled")
       && SettingsStore.GetBool("notifications.sound")
       && SettingsStore.GetBool("notifications.system");

  // "None" 静音；否则由宿主 beep 钩子播放指定提示音。
  public static bool ShouldPlaySystemSound(string? tone)
    => NotificationSettings.ShouldPlaySound(tone);

  public static ToastKind ToToastKind(string tone) => NormalizeTone(tone) switch
  {
    "blocked" => ToastKind.Blocked,
    "error" => ToastKind.Error,
    "working" => ToastKind.Working,
    "done" => ToastKind.Done,
    "success" => ToastKind.Success,
    _ => ToastKind.Info,
  };

  public static ToasterPosition ToPosition(string? value)
  {
    if (string.IsNullOrWhiteSpace(value)) return ToasterPosition.BottomRight;
    var compact = new string(value!.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
    return compact switch
    {
      "topleft" => ToasterPosition.TopLeft,
      "topcenter" => ToasterPosition.TopCenter,
      "topright" => ToasterPosition.TopRight,
      "bottomleft" => ToasterPosition.BottomLeft,
      "bottomcenter" => ToasterPosition.BottomCenter,
      "bottomright" => ToasterPosition.BottomRight,
      _ => ToasterPosition.BottomRight,
    };
  }

  // 被同 block 去重窗口拦截时返回 null；调用方应先过 ShouldToast。
  public static ToastItem? Show(
    string tone,
    string title,
    string? body = null,
    string? blockId = null,
    string? windowId = null,
    long? nowMs = null)
    => Add(ToToastKind(tone), title, body, blockId, windowId, NormalizeTone(tone), nowMs);

  // 通用 info / success toast；被去重窗口拦截时返回 null。
  public static ToastItem? Show(
    ToastKind kind,
    string title,
    string? body = null,
    string? blockId = null,
    string? windowId = null,
    long? nowMs = null)
    => Add(kind, title, body, blockId, windowId, ToneForKind(kind), nowMs);

  public static int PruneExpired(long? nowMs = null)
  {
    long now = nowMs ?? Now();
    bool removed = false;
    lock (Gate)
    {
      for (int i = Queued.Count - 1; i >= 0; i--)
      {
        if (now >= Queued[i].CreatedAtMs && now - Queued[i].CreatedAtMs < DurationMs) continue;
        Queued.RemoveAt(i);
        removed = true;
      }
    }
    if (removed) RaiseChanged();
    return removed ? 1 : 0;
  }

  public static bool Dismiss(string id)
  {
    if (string.IsNullOrEmpty(id)) return false;
    bool removed;
    lock (Gate) removed = Queued.RemoveAll(item => string.Equals(item.Id, id, StringComparison.Ordinal)) > 0;
    if (removed) RaiseChanged();
    return removed;
  }

  public static void Clear()
  {
    bool had;
    lock (Gate)
    {
      had = Queued.Count > 0;
      Queued.Clear();
    }
    if (had) RaiseChanged();
  }

  public static void Reset()
  {
    bool had;
    lock (Gate)
    {
      had = Queued.Count > 0;
      Queued.Clear();
      LastShown.Clear();
    }
    Clock = null;
    if (had) RaiseChanged();
  }

  public static ToastOptions ToOptions(ToastItem item)
  {
    string id = item.Id;
    return new ToastOptions
    {
      Id = item.Id,
      Title = item.Title,
      Description = string.IsNullOrEmpty(item.Body) ? null : item.Body,
      Variant = ToVariant(item.Kind),
      Duration = DurationMs,
      Dismissible = true,
      OnDismiss = () => Dismiss(id),
    };
  }

  public static string? PushTo(ToastStore? store, ToastItem? item)
  {
    if (store is null || item is null) return null;
    return store.Show(ToOptions(item));
  }

  public static void PushAllTo(ToastStore? store)
  {
    if (store is null) return;
    foreach (var item in Items) PushTo(store, item);
  }

  static ToastItem? Add(
    ToastKind kind,
    string title,
    string? body,
    string? blockId,
    string? windowId,
    string toneKey,
    long? nowMs)
  {
    long now = nowMs ?? Now();
    bool dedupe = toneKey is "blocked" or "error" or "working" or "done";
    ToastItem item;
    lock (Gate)
    {
      if (dedupe)
      {
        string key = (blockId ?? string.Empty) + "\u001f" + toneKey;
        // The same block/tone is already on screen: repeated status updates should
        // refresh nothing instead of stacking identical toasts.
        foreach (var existing in Queued)
        {
          if (existing.Kind == kind &&
            string.Equals(existing.BlockId ?? string.Empty, blockId ?? string.Empty, StringComparison.Ordinal))
            return null;
        }
        if (LastShown.TryGetValue(key, out long last)
          && now >= last
          && now - last < DedupeWindowMs)
        {
          return null;
        }
        LastShown[key] = now;
        if (LastShown.Count > 128) PruneLastShown(now);
      }

      string id = "awaex-toast-" + Interlocked.Increment(ref _nextId).ToString(CultureInfo.InvariantCulture);
      item = new ToastItem(id, kind, title ?? string.Empty, body ?? string.Empty, blockId, windowId, now);
      Queued.Add(item);
      while (Queued.Count > MaxItems) Queued.RemoveAt(0);
    }
    RaiseChanged();
    return item;
  }

  static void PruneLastShown(long now)
  {
    List<string>? stale = null;
    foreach (var pair in LastShown)
    {
      if (now >= pair.Value && now - pair.Value >= DedupeWindowMs)
        (stale ??= new List<string>()).Add(pair.Key);
    }
    if (stale is null) return;
    foreach (var key in stale) LastShown.Remove(key);
  }

  static long Now() => Clock is not null ? Clock() : Environment.TickCount64;

  static void RaiseChanged() => Changed?.Invoke();

  static string PerToneKey(string? tone) => NormalizeTone(tone) switch
  {
    "blocked" => "notifications.blocked",
    "error" => "notifications.error",
    "working" => "notifications.working",
    "done" => "notifications.done",
    _ => string.Empty,
  };

  static string ToneForKind(ToastKind kind) => kind switch
  {
    ToastKind.Working => "working",
    ToastKind.Blocked => "blocked",
    ToastKind.Error => "error",
    ToastKind.Done => "done",
    ToastKind.Success => "success",
    _ => "info",
  };

  static ToastVariant ToVariant(ToastKind kind) => kind switch
  {
    ToastKind.Blocked => ToastVariant.Warning,
    ToastKind.Error => ToastVariant.Error,
    // Loading 变体永不自动关闭；连接中提示同样需要有界存活，避免异常路径漏关后常驻。
    ToastKind.Working => ToastVariant.Info,
    ToastKind.Done => ToastVariant.Success,
    ToastKind.Success => ToastVariant.Success,
    _ => ToastVariant.Info,
  };

  static string NormalizeTone(string? tone)
  {
    if (string.IsNullOrWhiteSpace(tone)) return "idle";
    var s = tone!.TrimStart();
    if (s.StartsWith("blocked", StringComparison.OrdinalIgnoreCase)) return "blocked";
    if (s.StartsWith("error", StringComparison.OrdinalIgnoreCase)) return "error";
    if (s.StartsWith("working", StringComparison.OrdinalIgnoreCase)) return "working";
    if (s.StartsWith("done", StringComparison.OrdinalIgnoreCase)) return "done";
    if (s.StartsWith("success", StringComparison.OrdinalIgnoreCase)) return "success";
    return "idle";
  }
}
