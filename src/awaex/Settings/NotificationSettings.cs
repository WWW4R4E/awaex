using System;

namespace awaex.Settings;

/// <summary>
/// Pure, NativeAOT-safe settings keys and policy helpers shared by the Notifications page
/// (General / Program Status / System Notifications) and the live notification consumers.
/// No bundled audio assets: sounds are delivered via OS notification cues and the host's
/// system beep hook (<see cref="Awaex.AppServices.PlayNotificationSound"/>).
/// </summary>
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

	/// <summary>Sound choices for each OSC 7501 program status state, in display order.</summary>
	public static readonly string[] SoundNames = ["None", "Loading", "Attention", "Error", "Success"];

	/// <summary>Settings key holding the chosen sound for an OSC 7501 tone.</summary>
	public static string SoundKey(string? tone)
	{
		string key = ToneKey(tone);
		return key.Length == 0 ? string.Empty : "notifications.sound." + key;
	}

	/// <summary>Rex's default sound for each program status state.</summary>
	public static string DefaultSound(string? tone) => ToneKey(tone) switch
	{
		"working" => "Loading",
		"blocked" => "Attention",
		"error" => "Error",
		"done" => "Success",
		_ => "None",
	};

	/// <summary>Configured sound name for an OSC 7501 tone, tolerant of unknown values.</summary>
	public static string SoundForTone(string? tone)
	{
		string key = SoundKey(tone);
		if (key.Length == 0) return "None";
		string value = SettingsStore.GetString(key, DefaultSound(tone));
		foreach (var known in SoundNames)
			if (string.Equals(value, known, StringComparison.OrdinalIgnoreCase)) return known;
		return DefaultSound(tone);
	}

	/// <summary>Normalized per-state switch key used by OSC 7501 gating.</summary>
	public static string ToneKey(string? tone) => ToneOf(tone) switch
	{
		"blocked" => "blocked",
		"error" => "error",
		"working" => "working",
		"done" => "done",
		_ => string.Empty,
	};

	/// <summary>Normalized OSC 7501 tone (<c>blocked</c> / <c>error</c> / <c>working</c> / <c>done</c> / <c>idle</c>).</summary>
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

	/// <summary>Master switch for OS notifications ("Show system notifications").</summary>
	public static bool ShouldShowSystemNotifications()
		=> SettingsStore.GetBool(KeyEnabled, true) && SettingsStore.GetBool(KeySystem, true);

	/// <summary>OS notifications originating from terminal programs (OSC 7501 / OSC 9 / OSC 777).</summary>
	public static bool ShouldShowTerminalNotifications()
		=> ShouldShowSystemNotifications() && SettingsStore.GetBool(KeyTerminalNotifications, true);

	/// <summary>Whether an OSC 7501 state change plays the configured sound cue.</summary>
	public static bool ShouldPlaySound(string? tone)
		=> ShouldShowTerminalNotifications()
		   && SoundForTone(tone) != "None"
		   && !SettingsStore.GetBool(KeyDisableAllSounds, false);

	/// <summary>Whether a terminal BEL plays the system bell.</summary>
	public static bool ShouldPlayTerminalBell()
		=> SettingsStore.GetBool(KeyTerminalBell, true)
		   && !SettingsStore.GetBool(KeyDisableAllSounds, false);

	public static bool ShowActivityInTabs => SettingsStore.GetBool(KeyShowActivityInTabs, true);
	public static bool IncludeIdleInActivity => SettingsStore.GetBool(KeyIncludeIdleInActivity, true);
	public static bool AnimateBlockedTabs => SettingsStore.GetBool(KeyAnimateBlockedTabs, true);
	public static bool BadgeTaskbarIcon => SettingsStore.GetBool(KeyBadgeTaskbarIcon, true);

	/// <summary>
	/// Any per-state sound selected? Kept in sync with the legacy <c>notifications.sound</c>
	/// boolean so older callers and installs stay consistent.
	/// </summary>
	public static bool AnyStatusSoundEnabled()
	{
		foreach (var tone in new[] { "working", "blocked", "error", "done" })
			if (SoundForTone(tone) != "None") return true;
		return false;
	}
}
