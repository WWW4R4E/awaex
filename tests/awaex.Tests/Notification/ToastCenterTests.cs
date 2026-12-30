using System;
using System.Collections.Generic;
using System.Linq;
using AwAUI.Shadcn;
using AwAUI.UI;
using awaex.Notification;
using awaex.Settings;
using Xunit;
using awaex.Shell.Interaction;
using awaex.Views.Notification;
using awaex.Views.Settings.Pages;

namespace awaex.Tests;

public sealed class ToastCenterTests
{
	static readonly string[] BoolKeys =
	[
		"notifications.enabled",
		"notifications.working",
		"notifications.blocked",
		"notifications.error",
		"notifications.done",
		"notifications.system",
		"notifications.sound",
		"notifications.terminal_bell",
		"notifications.badge_taskbar_icon",
		"notifications.terminal_notifications",
		"notifications.show_activity_in_tabs",
		"notifications.include_idle_in_activity",
		"notifications.animate_blocked_tabs",
		"interface.disable_all_sounds",
	];

	static readonly string[] SoundKeys =
	[
		"notifications.sound.working",
		"notifications.sound.blocked",
		"notifications.sound.error",
		"notifications.sound.done",
	];

	sealed class SettingsScope : IDisposable
	{
		readonly Dictionary<string, bool> _bools = new(StringComparer.Ordinal);
		readonly Dictionary<string, string> _strings = new(StringComparer.Ordinal);

		public SettingsScope()
		{
			foreach (var key in BoolKeys) _bools[key] = SettingsStore.GetBool(key);
			_strings["notifications.toast_position"] = SettingsStore.GetString("notifications.toast_position");
			foreach (var key in SoundKeys)
				_strings[key] = SettingsStore.GetString(key);
		}

		public void Dispose()
		{
			foreach (var pair in _bools) SettingsStore.SetBool(pair.Key, pair.Value);
			foreach (var pair in _strings) SettingsStore.SetString(pair.Key, pair.Value);
		}
	}

	static Element? Find(Element element, Func<Element, bool> predicate)
	{
		if (predicate(element)) return element;
		foreach (var child in element.ElementChildren)
		{
			var found = Find(child, predicate);
			if (found is not null) return found;
		}
		return null;
	}

	[Fact]
	public void ShouldToast_honors_master_and_per_tone_switches()
	{
		using var scope = new SettingsScope();
		ToastCenter.Reset();
		SettingsStore.SetBool("notifications.enabled", true);
		SettingsStore.SetBool("notifications.system", false);
		SettingsStore.SetBool("notifications.working", true);
		SettingsStore.SetBool("notifications.blocked", false);
		SettingsStore.SetBool("notifications.error", true);
		SettingsStore.SetBool("notifications.done", false);

		Assert.True(ToastCenter.ShouldToast("working"));
		Assert.True(ToastCenter.ShouldToast("error: boom"));
		Assert.False(ToastCenter.ShouldToast("blocked"));
		Assert.False(ToastCenter.ShouldToast("done"));
		Assert.False(ToastCenter.ShouldToast("idle"));
		Assert.False(ToastCenter.ShouldToast("unknown"));
		Assert.False(ProgramStatusCatalog.ShouldToast("blocked"));

		SettingsStore.SetBool("notifications.enabled", false);
		Assert.False(ToastCenter.ShouldToast("working"));
		Assert.False(ToastCenter.ShouldToast("error"));
	}

	[Fact]
	public void ShouldPlaySystemSound_requires_enabled_sound_and_system()
	{
		using var scope = new SettingsScope();
		SettingsStore.SetBool("notifications.enabled", true);
		SettingsStore.SetBool("notifications.system", true);
		SettingsStore.SetBool("notifications.sound", true);
		Assert.True(ToastCenter.ShouldPlaySystemSound());
		Assert.True(ProgramStatusCatalog.ShouldPlaySystemSound());

		SettingsStore.SetBool("notifications.sound", false);
		Assert.False(ToastCenter.ShouldPlaySystemSound());

		SettingsStore.SetBool("notifications.sound", true);
		SettingsStore.SetBool("notifications.system", false);
		Assert.False(ToastCenter.ShouldPlaySystemSound());

		SettingsStore.SetBool("notifications.system", true);
		SettingsStore.SetBool("notifications.enabled", false);
		Assert.False(ToastCenter.ShouldPlaySystemSound());
	}

	[Theory]
	[InlineData("blocked", ToastKind.Blocked)]
	[InlineData("blocked: waiting for input", ToastKind.Blocked)]
	[InlineData("error", ToastKind.Error)]
	[InlineData("error: exit 1", ToastKind.Error)]
	[InlineData("working", ToastKind.Working)]
	[InlineData("working: compiling", ToastKind.Working)]
	[InlineData("done", ToastKind.Done)]
	[InlineData("success", ToastKind.Success)]
	[InlineData("idle", ToastKind.Info)]
	[InlineData("", ToastKind.Info)]
	[InlineData("something else", ToastKind.Info)]
	public void ToToastKind_maps_tones(string tone, ToastKind expected)
	{
		Assert.Equal(expected, ToastCenter.ToToastKind(tone));
		Assert.Equal(expected, ProgramStatusCatalog.ToToastKind(tone));
	}

	[Theory]
	[InlineData("TopLeft", ToasterPosition.TopLeft)]
	[InlineData("TopCenter", ToasterPosition.TopCenter)]
	[InlineData("TopRight", ToasterPosition.TopRight)]
	[InlineData("BottomLeft", ToasterPosition.BottomLeft)]
	[InlineData("BottomCenter", ToasterPosition.BottomCenter)]
	[InlineData("BottomRight", ToasterPosition.BottomRight)]
	[InlineData("top-right", ToasterPosition.TopRight)]
	[InlineData("bottom_left", ToasterPosition.BottomLeft)]
	[InlineData("not-a-position", ToasterPosition.BottomRight)]
	[InlineData("", ToasterPosition.BottomRight)]
	[InlineData(null, ToasterPosition.BottomRight)]
	public void ToPosition_maps_known_values_and_falls_back(string? value, ToasterPosition expected)
		=> Assert.Equal(expected, ToastCenter.ToPosition(value));

	[Fact]
	public void Position_reads_setting_with_tolerant_fallback()
	{
		using var scope = new SettingsScope();
		SettingsStore.SetString("notifications.toast_position", "TopCenter");
		Assert.Equal(ToasterPosition.TopCenter, ToastCenter.Position);

		SettingsStore.SetString("notifications.toast_position", "nonsense");
		Assert.Equal(ToasterPosition.BottomRight, ToastCenter.Position);
	}

	[Fact]
	public void Dedupe_drops_same_block_and_tone_inside_window()
	{
		ToastCenter.Reset();
		try
		{
			long now = 1000;
			ToastCenter.Clock = () => now;

			var first = ToastCenter.Show("blocked", "Need input", "Approve?", "block-1", "win-1");
			Assert.NotNull(first);

			now = 2500;
			Assert.Null(ToastCenter.Show("blocked", "Need input", "Approve?", "block-1", "win-1"));

			now = 4000; // outside the dedupe window, but the first toast is still on screen
			Assert.Null(ToastCenter.Show("blocked", "Need input", "Approve?", "block-1", "win-1"));
			Assert.True(ToastCenter.Dismiss(first!.Id));

			var second = ToastCenter.Show("blocked", "Need input", "Approve?", "block-1", "win-1");
			Assert.NotNull(second);
			Assert.NotEqual(first.Id, second!.Id);

			now = 4100;
			Assert.NotNull(ToastCenter.Show("error", "Boom", "exit 1", "block-1", "win-1"));
			Assert.NotNull(ToastCenter.Show("blocked", "Other block", null, "block-2", "win-1"));
		}
		finally
		{
			ToastCenter.Reset();
		}
	}

	[Fact]
	public void Show_accepts_explicit_timestamp()
	{
		ToastCenter.Reset();
		try
		{
			var first = ToastCenter.Show("working", "Compiling", null, "b1", "w1", 500);
			Assert.NotNull(first);
			Assert.Equal(500, first!.CreatedAtMs);
			Assert.Null(ToastCenter.Show("working", "Compiling", null, "b1", "w1", 3499));
			Assert.True(ToastCenter.Dismiss(first.Id));
			Assert.NotNull(ToastCenter.Show("working", "Compiling", null, "b1", "w1", 3500));
		}
		finally
		{
			ToastCenter.Reset();
		}
	}

	[Fact]
	public void PruneExpired_removes_toasts_after_duration()
	{
		ToastCenter.Reset();
		try
		{
			long now = 1000;
			ToastCenter.Clock = () => now;
			var working = ToastCenter.Show("working", "awaex · Working", "Running", "b1", "w1");
			Assert.NotNull(working);

			now = 1000 + ToastCenter.DurationMs - 1;
			ToastCenter.PruneExpired();
			Assert.Single(ToastCenter.Items);

			now = 1000 + ToastCenter.DurationMs;
			ToastCenter.PruneExpired();
			Assert.Empty(ToastCenter.Items);
		}
		finally
		{
			ToastCenter.Reset();
		}
	}

	[Fact]
	public void Repeated_working_status_does_not_stack_duplicate_toasts()
	{
		ToastCenter.Reset();
		try
		{
			long now = 1000;
			ToastCenter.Clock = () => now;
			Assert.NotNull(ToastCenter.Show("working", "awaex · Working", "Running", "b1", "w1"));
			now = 5000; // past the dedupe window while the first toast is still queued
			Assert.Null(ToastCenter.Show("working", "awaex · Working", "Running", "b1", "w1"));
			Assert.Single(ToastCenter.Items);
		}
		finally
		{
			ToastCenter.Reset();
		}
	}

	[Fact]
	public void Queue_keeps_only_the_latest_four_toasts()
	{
		ToastCenter.Reset();
		try
		{
			for (int i = 0; i < 5; i++)
				ToastCenter.Show(ToastKind.Info, "title-" + i, null, null, null, i * 100);

			var items = ToastCenter.Items;
			Assert.Equal(ToastCenter.MaxItems, items.Count);
			Assert.Equal(4, items.Count);
			Assert.DoesNotContain(items, item => item.Title == "title-0");
			Assert.Equal("title-1", items[0].Title);
			Assert.Equal("title-4", items[^1].Title);
		}
		finally
		{
			ToastCenter.Reset();
		}
	}

	[Fact]
	public void Dismiss_and_Clear_remove_items_and_raise_changed()
	{
		ToastCenter.Reset();
		int changed = 0;
		Action handler = () => changed++;
		ToastCenter.Changed += handler;
		try
		{
			var a = ToastCenter.Show(ToastKind.Info, "A");
			var b = ToastCenter.Show(ToastKind.Success, "B");
			Assert.NotNull(a);
			Assert.NotNull(b);
			Assert.Equal(2, changed);

			Assert.True(ToastCenter.Dismiss(a!.Id));
			Assert.False(ToastCenter.Dismiss("missing-id"));
			Assert.Single(ToastCenter.Items);
			Assert.Equal(3, changed);

			ToastCenter.Clear();
			Assert.Empty(ToastCenter.Items);
			Assert.Equal(4, changed);

			ToastCenter.Clear();
			Assert.Equal(4, changed);
		}
		finally
		{
			ToastCenter.Changed -= handler;
			ToastCenter.Reset();
		}
	}

	[Fact]
	public void ToOptions_maps_kinds_to_shadcn_variants()
	{
		var cases = new (ToastKind Kind, ToastVariant Variant)[]
		{
			(ToastKind.Info, ToastVariant.Info),
			(ToastKind.Working, ToastVariant.Info),
			(ToastKind.Blocked, ToastVariant.Warning),
			(ToastKind.Error, ToastVariant.Error),
			(ToastKind.Done, ToastVariant.Success),
			(ToastKind.Success, ToastVariant.Success),
		};
		foreach (var (kind, variant) in cases)
		{
			var item = new ToastItem("id-" + kind, kind, "Title", "Body", "b1", "w1", 123);
			var options = ToastCenter.ToOptions(item);
			Assert.Equal(item.Id, options.Id);
			Assert.Equal("Title", options.Title);
			Assert.Equal("Body", options.Description);
			Assert.Equal(variant, options.Variant);
			Assert.Equal(ToastCenter.DurationMs, options.Duration);
		}
	}

	[Fact]
	public void PushTo_adds_to_store_and_store_dismiss_syncs_back()
	{
		ToastCenter.Reset();
		try
		{
			var item = ToastCenter.Show("error", "Build failed", "exit 1", "b1", "w1", 1234);
			Assert.NotNull(item);
			var store = new ToastStore();
			var id = ToastCenter.PushTo(store, item);

			Assert.Equal(item!.Id, id);
			Assert.Equal(1, store.Count);
			var entry = store.Toasts[0];
			Assert.Equal("Build failed", entry.Options.Title);
			Assert.Equal("exit 1", entry.Options.Description);
			Assert.Equal(ToastVariant.Error, entry.Options.Variant);
			Assert.Equal(ToastCenter.DurationMs, entry.Options.Duration);

			Assert.True(store.Dismiss(id!));
			Assert.Empty(ToastCenter.Items);
		}
		finally
		{
			ToastCenter.Reset();
		}
	}

	[Fact]
	public void NotificationsSettings_shows_rex_program_status_and_system_sections()
	{
		using var scope = new SettingsScope();
		var root = new UIRoot();
		root.Mount(new NotificationsSettings());
		root.RunFrame();

		var text = root.RootElement.TextContent;
		Assert.Contains("General", text);
		Assert.Contains("Terminal Bell", text);
		Assert.Contains("Program Status", text);
		Assert.Contains("Working", text);
		Assert.Contains("Blocked", text);
		Assert.Contains("Error", text);
		Assert.Contains("Done", text);
		Assert.Contains("Show activity in tabs", text);
		Assert.Contains("Include idle processes in activity", text);
		Assert.Contains("Animate blocked tabs", text);
		Assert.Contains("System Notifications", text);
		Assert.Contains("Show system notifications", text);
		Assert.Contains("Badge taskbar icon", text);
		Assert.Contains("Terminal notifications", text);
		Assert.Equal(4, Count(root.RootElement, e => e.Classes.Contains("awaex-set-notif-sound")));
		Assert.NotNull(Find(root.RootElement, e => e.Classes.Contains("awaex-set-group")));
		Assert.NotNull(Find(root.RootElement, e => e.Classes.Contains("awaex-set-row")));
	}

	[Fact]
	public void NotificationsSettings_embedded_visibility_hides_legacy_awaex_rows()
	{
		SettingsVisibility.LoadEmbedded();
		var root = new UIRoot();
		root.Mount(new NotificationsSettings());
		root.RunFrame();

		var text = root.RootElement.TextContent;
		Assert.Contains("Terminal Bell", text);
		Assert.Contains("Program Status", text);
		Assert.Contains("System Notifications", text);
		Assert.DoesNotContain("Enable notifications", text);
		Assert.DoesNotContain("Toast position", text);
		Assert.DoesNotContain("Events", text);
		Assert.DoesNotContain("Delivery", text);
	}

	static int Count(Element element, Func<Element, bool> predicate)
	{
		int n = predicate(element) ? 1 : 0;
		foreach (var child in element.ElementChildren) n += Count(child, predicate);
		return n;
	}

	[Fact]
	public void Per_state_sound_dropdowns_gate_system_sound()
	{
		using var scope = new SettingsScope();
		SettingsStore.SetBool("notifications.enabled", true);
		SettingsStore.SetBool("notifications.system", true);
		SettingsStore.SetBool("notifications.terminal_notifications", true);
		SettingsStore.SetBool("interface.disable_all_sounds", false);

		foreach (var (tone, sound) in new[] { ("working", "Loading"), ("blocked", "Attention"), ("error", "Error"), ("done", "Success") })
		{
			SettingsStore.SetString(NotificationSettings.SoundKey(tone), sound);
			Assert.Equal(sound, NotificationSettings.SoundForTone(tone));
			Assert.True(ToastCenter.ShouldPlaySystemSound(tone));
			Assert.True(ProgramStatusCatalog.ShouldPlaySystemSound(tone));
		}

		SettingsStore.SetString(NotificationSettings.SoundKey("error"), "None");
		Assert.False(ToastCenter.ShouldPlaySystemSound("error: exit 1"));
		Assert.True(ToastCenter.ShouldPlaySystemSound("done"));

		SettingsStore.SetBool("notifications.terminal_notifications", false);
		Assert.False(NotificationSettings.ShouldShowTerminalNotifications());
		Assert.False(ToastCenter.ShouldPlaySystemSound("done"));
		Assert.False(ProgramStatusCatalog.ShouldNotify("done"));
	}

	[Fact]
	public void TerminalAlertParser_detects_bell_and_osc_notifications()
	{
		var alerts = TerminalAlertParser.Scan(System.Text.Encoding.UTF8.GetBytes(
			"hello\a\x1B]9;Build ready\a\x1B]777;notify;Deploy;Finished\a\x1B]9;Tests passed\x1B\\"));
		Assert.True(alerts.Bell);
		Assert.Equal(3, alerts.Notifications.Count);
		Assert.Equal(("awaex", "Build ready"), alerts.Notifications[0]);
		Assert.Equal(("Deploy", "Finished"), alerts.Notifications[1]);
		Assert.Equal(("awaex", "Tests passed"), alerts.Notifications[2]);

		var plain = TerminalAlertParser.Scan(System.Text.Encoding.UTF8.GetBytes("plain text"));
		Assert.False(plain.Bell);
		Assert.Empty(plain.Notifications);

		// 真实数据流会把 ESC、']' 和正文拆成多块送达，扫描器需跨块拼接。
		var stream = new TerminalAlertParser();
		Assert.Empty(stream.Feed(new byte[] { 0x1B }).Notifications);
		Assert.Empty(stream.Feed(System.Text.Encoding.UTF8.GetBytes("]9;Chunked")).Notifications);
		var stDone = stream.Feed(new byte[] { 0x1B, (byte)'\\' });
		Assert.False(stDone.Bell);
		Assert.Equal(("awaex", "Chunked"), Assert.Single(stDone.Notifications));
	}

	[Fact]
	public void ToastHost_mirrors_ToastCenter_queue_into_store()
	{
		ToastCenter.Reset();
		var root = new UIRoot();
		var store = new ToastStore();
		try
		{
			root.Mount(new ToastHost { Store = store, Position = ToasterPosition.TopLeft });
			root.RunFrame();
			Assert.Equal(0, store.Count);

			var item = ToastCenter.Show("done", "Build finished", "All green", "b1", "w1", 1000);
			Assert.NotNull(item);
			root.RunFrame();
			Assert.Equal(1, store.Count);
			Assert.Contains("Build finished", root.RootElement.TextContent);

			Assert.True(ToastCenter.Dismiss(item!.Id));
			root.RunFrame();
			Assert.Equal(0, store.Count);
		}
		finally
		{
			root.Unmount();
			ToastCenter.Reset();
		}
	}
}
