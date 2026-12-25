using System;

namespace awaex.Settings;

// 纯静态键与策略辅助，NativeAOT 安全；不附带音频资源，提示音走系统通知与宿主蜂鸣钩子。
public static class NotificationSettings
{
  public const string KeyEnabled = "notifications.enabled";
  public const string KeySystem = "notifications.system";
  public const string KeyLegacySound = "notifications.sound";
  public const string KeyLegacyToastPosition = "notifications.toast_position";
  public const string KeyTerminalBell = "notifications.terminal_bell";
  public const string KeyBadgeTaskbarIcon = "notifications.badge_taskbar_icon";
  public const string KeyTerminalNotifications = "notifications.terminal_notifications";
  public const string KeyShowActivityInTabs = "notifications.show_activity_in_tabs";
  public const string KeyIncludeIdleInActivity = "notifications.include_idle_in_activity";
  public const string KeyAnimateBlockedTabs = "notifications.animate_blocked_tabs";
  public const string KeyDisableAllSounds = "interface.disable_all_sounds";

  public static readonly string[] SoundNames = ["None", "Loading", "Attention", "Error", "Success"];

  public static string SoundKey(string? tone)
  {
    string key = ToneKey(tone);
    return key.Length == 0 ? string.Empty : "notifications.sound." + key;
  }

  public static string DefaultSound(string? tone) => ToneKey(tone) switch
  {
    "working" => "Loading",
    "blocked" => "Attention",
    "error" => "Error",
    "done" => "Success",
    _ => "None",
  };

  // 读取该状态的音效名，遇到未知值回退到 Rex 默认音效。
  public static string SoundForTone(string? tone)
  {
    string key = SoundKey(tone);
    if (key.Length == 0) return "None";
    string value = SettingsStore.GetString(key);
    foreach (var known in SoundNames)
      if (string.Equals(value, known, StringComparison.OrdinalIgnoreCase)) return known;
    return DefaultSound(tone);
  }

  public static string ToneKey(string? tone) => ToneOf(tone) switch
  {
    "blocked" => "blocked",
    "error" => "error",
    "working" => "working",
    "done" => "done",
    _ => string.Empty,
  };

  public static string ToneOf(string? tone)
  {
    if (string.IsNullOrWhiteSpace(tone)) return "idle";
    var s = tone!.TrimStart();
    if (s.StartsWith("blocked", StringComparison.OrdinalIgnoreCase)) return "blocked";
    if (s.StartsWith("error", StringComparison.OrdinalIgnoreCase)) return "error";
    if (s.StartsWith("working", StringComparison.OrdinalIgnoreCase)) return "working";
    if (s.StartsWith("done", StringComparison.OrdinalIgnoreCase)) return "done";
    if (s.StartsWith("success", StringComparison.OrdinalIgnoreCase)) return "done";
    if (s.StartsWith("idle", StringComparison.OrdinalIgnoreCase)) return "idle";
    return "idle";
  }

  // 总开关与"显示系统通知"同时开启才发系统通知。
  public static bool ShouldShowSystemNotifications()
    => SettingsStore.GetBool(KeyEnabled) && SettingsStore.GetBool(KeySystem);

  // 终端程序发起的系统通知（OSC 7501 / OSC 9 / OSC 777），需先满足系统通知总开关。
  public static bool ShouldShowTerminalNotifications()
    => ShouldShowSystemNotifications() && SettingsStore.GetBool(KeyTerminalNotifications);

  public static bool ShouldPlaySound(string? tone)
    => ShouldShowTerminalNotifications()
       && SoundForTone(tone) != "None"
       && !SettingsStore.GetBool(KeyDisableAllSounds);

  public static bool ShouldPlayTerminalBell()
    => SettingsStore.GetBool(KeyTerminalBell)
       && !SettingsStore.GetBool(KeyDisableAllSounds);

  public static bool ShowActivityInTabs => SettingsStore.GetBool(KeyShowActivityInTabs);
  public static bool IncludeIdleInActivity => SettingsStore.GetBool(KeyIncludeIdleInActivity);
  public static bool AnimateBlockedTabs => SettingsStore.GetBool(KeyAnimateBlockedTabs);
  public static bool BadgeTaskbarIcon => SettingsStore.GetBool(KeyBadgeTaskbarIcon);

  // 与旧版 notifications.sound 布尔开关保持一致，兼容老调用方与旧配置。
  public static bool AnyStatusSoundEnabled()
  {
    foreach (var tone in new[] { "working", "blocked", "error", "done" })
      if (SoundForTone(tone) != "None") return true;
    return false;
  }
}
