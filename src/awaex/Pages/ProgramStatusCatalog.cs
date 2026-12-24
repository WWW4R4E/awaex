using System.Text.Json;
using Awaex;
using awaex.Settings;

namespace awaex.Pages;

/// <summary>
/// Pure, deterministic helpers for OSC 7501 Program Status records (the reply of
/// <c>block.method "program_status"</c>). Everything is read with
/// <c>JsonElement.TryGetProperty</c>: no reflection, no serialization metadata,
/// so the whole catalog is NativeAOT / trim-safe.
/// </summary>
public static class ProgramStatusCatalog
{
	/// <summary>Display order mirrors urgency: attention first, idle last.</summary>
	public static readonly string[] Tones = ["blocked", "error", "working", "done", "idle"];

	const int BriefLimit = 80;

	/// <summary>
	/// Urgency of a state string such as "blocked: waiting for input".
	/// Unknown / idle states rank 0.
	/// </summary>
	public static int Rank(string state) => ToneOfState(state) switch
	{
		"blocked" => 4,
		"error" => 3,
		"working" => 2,
		"done" => 1,
		_ => 0,
	};

	/// <summary>The most urgent tone among the records; idle when there are none.</summary>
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

	/// <summary>The most urgent record (first one when all are idle), or null when none were reported.</summary>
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

	/// <summary>Msg (else Title) of the most urgent record, capped at ~80 characters.</summary>
	public static string? BriefOf(IReadOnlyList<RexProgramStatusRecord> records)
		=> BriefOf(UrgentOf(records));

	/// <summary>Plain-text brief of one record, capped at ~80 characters.</summary>
	public static string? BriefOf(RexProgramStatusRecord? record)
		=> record is null ? null : Cap(FirstNonEmpty(record.Msg, record.Title, record.EffectiveApp));

	/// <summary>"Blocked · waiting for input" style text for an aggregated activity state.</summary>
	public static string Summary(RexActivityState state)
	{
		if (state is null) return "Idle";
		var records = state.Records ?? Array.Empty<RexProgramStatusRecord>();
		string tone = KnownTone(state.Tone) ? state.Tone : ToneOf(records);
		string label = LabelOf(tone);
		string? brief = Cap(FirstNonEmpty(state.Brief, BriefOf(records)));
		return string.IsNullOrEmpty(brief) ? label : label + " · " + brief;
	}

	/// <summary>CSS dot classes for the shared activity/dot primitives.</summary>
	public static string DotClass(string tone, bool animateBlocked = false)
	{
		string cls = ToneOfState(tone) switch
		{
			"blocked" => "awaex-dot awaex-act-blocked inline-block w-[7px] h-[7px] rounded-full shrink-0 bg-[#ef4444]",
			"error" => "awaex-dot awaex-act-blocked inline-block w-[7px] h-[7px] rounded-full shrink-0 bg-[#ef4444]",
			"working" => "awaex-dot awaex-dot-pending inline-block w-[7px] h-[7px] rounded-full shrink-0 bg-[#f59e0b]",
			"done" => "awaex-dot awaex-dot-connected inline-block w-[7px] h-[7px] rounded-full shrink-0 bg-[#22c55e]",
			_ => "awaex-dot awaex-dot-idle inline-block w-[7px] h-[7px] rounded-full shrink-0 bg-[#9ca3af]",
		};
		if (animateBlocked && ToneOfState(tone) is "blocked" or "error")
			cls += " animate-[awaex-pulse_1.1s_ease-in-out_infinite]";
		return cls;
	}

	/// <summary>
	/// Tolerantly parse <c>{"records":[{id,app,effective_app,state,kind,title,msg,progress,updated_at}]}</c>.
	/// Missing fields, wrong value kinds, a bare array, or a "result" wrapper are all safe.
	/// </summary>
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

	/// <summary>
	/// Whether a tone change should raise an OS notification. The master switch, the
	/// delivery switch, and the per-state event switch all have to agree.
	/// </summary>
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
		return key.Length != 0 && SettingsStore.GetBool(key, true);
	}

	// ---- toast / sound policy (delegates to ToastCenter) -----------------

	/// <summary>
	/// Whether a tone change should raise an in-app toast. Independent of the
	/// <c>notifications.system</c> switch (unlike <see cref="ShouldNotify"/>).
	/// </summary>
	public static bool ShouldToast(string tone) => ToastCenter.ShouldToast(tone);

	/// <summary>
	/// Whether the OS notification should play its system sound
	/// (<c>notifications.enabled &amp;&amp; notifications.sound &amp;&amp; notifications.system</c>).
	/// </summary>
	public static bool ShouldPlaySystemSound() => ToastCenter.ShouldPlaySystemSound();

	/// <summary>Per-state sound policy from the Program Status sound dropdowns.</summary>
	public static bool ShouldPlaySystemSound(string? tone) => ToastCenter.ShouldPlaySystemSound(tone);

	/// <summary>Map an OSC 7501 tone string to a <see cref="ToastKind"/>.</summary>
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

	/// <summary>Display label for a known OSC 7501 tone.</summary>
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
