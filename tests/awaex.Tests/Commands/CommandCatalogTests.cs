using System;
using System.Linq;
using AwAUI.Platform;
using awaex.Commands;
using awaex.Settings;
using Xunit;

namespace awaex.Tests;

public sealed class CommandCatalogTests : IDisposable
{
	public void Dispose() => ShortcutStore.ResetAll();

	[Fact]
	public void Catalog_has_unique_ids_and_every_group_is_known()
	{
		Assert.NotEmpty(CommandCatalog.All);
		Assert.Equal(CommandCatalog.All.Count, CommandCatalog.All.Select(c => c.Id).Distinct().Count());
		foreach (var c in CommandCatalog.All)
			Assert.Contains(c.Group, CommandCatalog.Groups);
	}

	[Theory]
	[InlineData("Ctrl+Shift+P", "ctrl+shift+p")]
	[InlineData("cmd+shift+p", "shift+cmd+p")]
	[InlineData("super+alt+k", "alt+cmd+k")]
	[InlineData("control+option+1", "ctrl+alt+1")]
	[InlineData("shift", "")]
	public void Normalize_merges_aliases_and_fixed_order(string raw, string expected)
		=> Assert.Equal(expected, CommandCatalog.Normalize(raw));

	[Theory]
	[InlineData(PhysicalKey.KeyN, KeyModifiers.Control | KeyModifiers.Shift, "ctrl+shift+n")]
	[InlineData(PhysicalKey.Comma, KeyModifiers.Control, "ctrl+,")]
	[InlineData(PhysicalKey.ArrowLeft, KeyModifiers.Control | KeyModifiers.Alt, "ctrl+alt+left")]
	[InlineData(PhysicalKey.Equal, KeyModifiers.Control | KeyModifiers.Shift, "ctrl+shift+=")]
	[InlineData(PhysicalKey.F11, KeyModifiers.None, "f11")]
	public void ChordOf_matches_the_table(PhysicalKey key, KeyModifiers mods, string expected)
		=> Assert.Equal(expected, CommandCatalog.ChordOf(key, null, mods));

	[Fact]
	public void Default_chords_resolve_to_the_expected_command()
	{
		Assert.Equal("app.commandPalette", ShortcutStore.Resolve("ctrl+shift+p"));
		Assert.Equal("app.settings", ShortcutStore.Resolve("ctrl+,"));
		var quickTerminal = Assert.Single(CommandCatalog.All, command => command.Id == "app.quickTerminal");
		Assert.Equal("Open Quick Terminal", quickTerminal.Title);
		Assert.NotEmpty(CommandCatalog.KeysFor(quickTerminal));
		Assert.Equal("tab.new", ShortcutStore.Resolve("ctrl+shift+t"));
		Assert.Equal("session.new", ShortcutStore.Resolve("ctrl+shift+n"));
		Assert.Equal("block.splitRight", ShortcutStore.Resolve("ctrl+shift+d"));
		Assert.Equal("block.splitDown", ShortcutStore.Resolve("ctrl+shift+e"));
		Assert.Equal("app.undoClose", ShortcutStore.Resolve("ctrl+shift+z"));
		Assert.Null(ShortcutStore.Resolve("ctrl+c")); // plain Ctrl+letter belongs to the terminal
	}

	[Fact]
	public void Basic_shortcuts_resolve()
	{
		Assert.Equal("tab.goTo1", ShortcutStore.Resolve("ctrl+alt+1"));
		Assert.Equal("tab.goTo9", ShortcutStore.Resolve("ctrl+alt+9"));
		Assert.Equal("tab.moveBackward", ShortcutStore.Resolve("ctrl+shift+pageup"));
		Assert.Equal("tab.moveForward", ShortcutStore.Resolve("ctrl+shift+pagedown"));
		Assert.Equal("session.next", ShortcutStore.Resolve("ctrl+alt+pagedown"));
		Assert.Equal("session.previous", ShortcutStore.Resolve("ctrl+alt+pageup"));
		Assert.Equal("block.splitLeft", ShortcutStore.Resolve("ctrl+shift+left"));
		Assert.Equal("block.splitUp", ShortcutStore.Resolve("ctrl+shift+up"));
		Assert.Equal("block.splitBestFit", ShortcutStore.Resolve("ctrl+shift+enter"));
		Assert.Equal("block.focusNext", ShortcutStore.Resolve("ctrl+alt+]"));
		Assert.Equal("block.focusPrevious", ShortcutStore.Resolve("ctrl+alt+["));
		Assert.Equal("block.moveLeft", ShortcutStore.Resolve("ctrl+alt+shift+left"));
		Assert.Equal("block.scrollTop", ShortcutStore.Resolve("ctrl+shift+home"));
		Assert.Equal("block.scrollBottom", ShortcutStore.Resolve("ctrl+shift+end"));
		Assert.Equal("block.pageUp", ShortcutStore.Resolve("shift+pageup"));
		Assert.Equal("block.pageDown", ShortcutStore.Resolve("shift+pagedown"));
		Assert.Equal("block.selectAll", ShortcutStore.Resolve("ctrl+shift+a"));
		Assert.Equal("app.diagnostics", ShortcutStore.Resolve("ctrl+shift+,"));
		Assert.Equal("block.paste", ShortcutStore.Resolve("shift+insert"));
	}

	[Fact]
	public void Default_chords_never_collide()
	{
		var seen = new System.Collections.Generic.Dictionary<string, string>();
		foreach (var c in CommandCatalog.All)
		{
			foreach (var key in CommandCatalog.KeysFor(c))
			{
				if (!seen.TryGetValue(key, out var owner)) { seen[key] = c.Id; continue; }
				// Only the documented shared close key (window.close) may share a chord.
				Assert.True(c.Id == "block.close" || owner == "block.close",
					$"Chord '{key}' is claimed by both '{owner}' and '{c.Id}'");
			}
		}
	}

	[Fact]
	public void Recording_unbinding_and_resetting_work()
	{
		const string id = "app.settings";
		ShortcutStore.Record(id, "Ctrl+Alt+S");
		Assert.Equal("ctrl+alt+s", ShortcutStore.Raw(id));
		Assert.Equal(id, ShortcutStore.Resolve("ctrl+alt+s"));
		Assert.Null(ShortcutStore.Resolve("ctrl+,"));

		ShortcutStore.Unbind(id);
		Assert.True(ShortcutStore.IsUnbound(id));
		Assert.Null(ShortcutStore.Resolve("ctrl+alt+s"));

		ShortcutStore.Reset(id);
		Assert.False(SettingsStore.HasOverride("shortcuts." + id));
		Assert.Equal("app.settings", ShortcutStore.Resolve("ctrl+,"));
	}

	[Fact]
	public void A_recorded_chord_takes_priority_and_first_command_wins()
	{
		Assert.Equal("app.commandPalette", ShortcutStore.Resolve("ctrl+shift+p"));
		ShortcutStore.Record("tab.new", "ctrl+shift+p"); // user override beats the palette default
		Assert.Equal("tab.new", ShortcutStore.Resolve("ctrl+shift+p"));
		Assert.Equal("tab.new", ShortcutStore.FindConflict("ctrl+shift+p", "app.reloadPlugins"));
		ShortcutStore.Record("app.reloadPlugins", "ctrl+shift+p");
		Assert.Equal("app.reloadPlugins", ShortcutStore.Resolve("ctrl+shift+p")); // earliest catalog claim wins
	}

	[Fact]
	public void Recorded_chord_overrides_an_earlier_default()
	{
		Assert.False(ShortcutStore.IsCustomized("window.close"));
		Assert.Equal("window.toggleFullScreen", ShortcutStore.Resolve("f11"));

		ShortcutStore.Record("window.close", "f11");
		Assert.True(ShortcutStore.IsCustomized("window.close"));
		Assert.Equal("window.close", ShortcutStore.Resolve("f11"));
		Assert.Null(ShortcutStore.Resolve("ctrl+shift+w"));

		ShortcutStore.Unbind("window.close");
		Assert.True(ShortcutStore.IsCustomized("window.close"));
		Assert.Equal("window.toggleFullScreen", ShortcutStore.Resolve("f11"));
		Assert.Null(ShortcutStore.Resolve("ctrl+shift+w"));

		ShortcutStore.Reset("window.close");
		Assert.False(ShortcutStore.IsCustomized("window.close"));
		Assert.Equal("window.toggleFullScreen", ShortcutStore.Resolve("f11"));
		Assert.Equal("window.close", ShortcutStore.Resolve("ctrl+shift+w"));
	}

	[Fact]
	public void Recording_stands_down_all_app_shortcuts()
	{
		ShortcutStore.IsRecording = true;
		try { Assert.Null(ShortcutStore.Resolve("ctrl+shift+p")); }
		finally { ShortcutStore.IsRecording = false; }
		Assert.Equal("app.commandPalette", ShortcutStore.Resolve("ctrl+shift+p"));
	}
}
