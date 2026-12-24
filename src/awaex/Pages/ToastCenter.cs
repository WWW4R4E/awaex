using System.Globalization;
using AwAUI.Shadcn;
using awaex.Settings;

namespace awaex.Pages;

/// <summary>Visual category of an in-app toast.</summary>
public enum ToastKind
{
	Info,
	Working,
	Blocked,
	Error,
	Done,
	Success,
}

/// <summary>One in-app notification queued by <see cref="ToastCenter"/>.</summary>
public sealed record ToastItem(
	string Id,
	ToastKind Kind,
	string Title,
	string Body,
	string? BlockId,
	string? WindowId,
	long CreatedAtMs);

/// <summary>
/// Pure, NativeAOT-safe toast policy + queue for OSC 7501 activity notifications.
/// Gating reads <see cref="SettingsStore"/>; the queue is capped at <see cref="MaxItems"/>
/// and deduplicates repeated (BlockId, tone) alerts inside <see cref="DedupeWindowMs"/>.
/// </summary>
public static class ToastCenter
{
	/// <summary>How long a toast stays on screen (milliseconds).</summary>
	public const int DurationMs = 6000;

	/// <summary>Repeated alerts for the same block + tone inside this window are dropped.</summary>
	public const int DedupeWindowMs = 3000;

	/// <summary>Maximum number of queued toasts (oldest are dropped first).</summary>
	public const int MaxItems = 4;

	public const string PositionSettingKey = "notifications.toast_position";

	static readonly object Gate = new();
	static readonly List<ToastItem> Queued = new();
	static readonly Dictionary<string, long> LastShown = new(StringComparer.Ordinal);
	static long _nextId;

	/// <summary>Raised after the queue changes (Show / Dismiss / Clear / Reset).</summary>
	public static event Action? Changed;

	/// <summary>
	/// Optional monotonic clock in milliseconds for tests. When null,
	/// <see cref="Environment.TickCount64"/> is used.
	/// </summary>
	public static Func<long>? Clock { get; set; }

	/// <summary>Snapshot of the queued toasts, oldest first.</summary>
	public static IReadOnlyList<ToastItem> Items
	{
		get
		{
			lock (Gate) return Queued.ToArray();
		}
	}

	/// <summary>Configured toast corner, tolerant of unknown / missing values.</summary>
	public static ToasterPosition Position
		=> ToPosition(SettingsStore.GetString(PositionSettingKey, "BottomRight"));

	/// <summary>
	/// Whether a tone change should raise an in-app toast. The master switch and the
	/// per-state event switch must agree; unlike <c>ShouldNotify</c> this does not
	/// depend on the OS notification (<c>notifications.system</c>) switch.
	/// </summary>
	public static bool ShouldToast(string tone)
	{
		if (!SettingsStore.GetBool("notifications.enabled", true)) return false;
		string key = PerToneKey(tone);
		return key.Length != 0 && SettingsStore.GetBool(key, true);
	}

	/// <summary>
	/// Whether the OS notification should play its system sound. There is no bundled
	/// audio asset: sound is delivered through the OS notification cue when system
	/// notifications are enabled.
	/// </summary>
	public static bool ShouldPlaySystemSound()
		=> SettingsStore.GetBool("notifications.enabled", true)
		   && SettingsStore.GetBool("notifications.sound", false)
		   && SettingsStore.GetBool("notifications.system", true);

	/// <summary>
	/// Per-state sound policy from the Program Status sound dropdowns. "None" silences
	/// the OS notification cue; otherwise the named sound is played by the host beep hook
	/// and the OS notification is raised with sound enabled.
	/// </summary>
	public static bool ShouldPlaySystemSound(string? tone)
		=> NotificationSettings.ShouldPlaySound(tone);

	/// <summary>Map an OSC 7501 tone string to the toast kind used by the UI.</summary>
	public static ToastKind ToToastKind(string tone) => NormalizeTone(tone) switch
	{
		"blocked" => ToastKind.Blocked,
		"error" => ToastKind.Error,
		"working" => ToastKind.Working,
		"done" => ToastKind.Done,
		"success" => ToastKind.Success,
		_ => ToastKind.Info,
	};

	/// <summary>Map a persisted setting string to a <see cref="ToasterPosition"/>.</summary>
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

	/// <summary>
	/// Enqueue a toast for an OSC 7501 tone. Returns null when the alert is dropped by
	/// the per-block dedupe window. Callers gate with <see cref="ShouldToast"/> first.
	/// </summary>
	public static ToastItem? Show(
		string tone,
		string title,
		string? body = null,
		string? blockId = null,
		string? windowId = null,
		long? nowMs = null)
		=> Add(ToToastKind(tone), title, body, blockId, windowId, NormalizeTone(tone), nowMs);

	/// <summary>Enqueue a toast with an explicit kind (used for generic info / success toasts).</summary>
	public static ToastItem? Show(
		ToastKind kind,
		string title,
		string? body = null,
		string? blockId = null,
		string? windowId = null,
		long? nowMs = null)
		=> Add(kind, title, body, blockId, windowId, ToneForKind(kind), nowMs);

	/// <summary>
	/// Remove toasts that have been visible for at least <see cref="DurationMs"/>.
	/// Returns the number of removed items.
	/// </summary>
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

	/// <summary>Remove one queued toast by id. Returns false when it was not present.</summary>
	public static bool Dismiss(string id)
	{
		if (string.IsNullOrEmpty(id)) return false;
		bool removed;
		lock (Gate) removed = Queued.RemoveAll(item => string.Equals(item.Id, id, StringComparison.Ordinal)) > 0;
		if (removed) RaiseChanged();
		return removed;
	}

	/// <summary>Remove all queued toasts.</summary>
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

	/// <summary>Clear queue, dedupe history and the test clock. Intended for tests.</summary>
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

	/// <summary>Build Shadcn toast options for a queued item.</summary>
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

	/// <summary>Push a queued item into a Shadcn <see cref="ToastStore"/>.</summary>
	public static string? PushTo(ToastStore? store, ToastItem? item)
	{
		if (store is null || item is null) return null;
		return store.Show(ToOptions(item));
	}

	/// <summary>Push every currently queued item into a Shadcn store.</summary>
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
		ToastKind.Working => ToastVariant.Loading,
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
