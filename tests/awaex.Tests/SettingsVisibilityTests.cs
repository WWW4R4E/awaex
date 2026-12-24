using System;
using System.Linq;
using awaex.Settings;
using Xunit;

namespace awaex.Tests;

/// <summary>Built-in JSON visibility switch for settings categories, sections and rows.</summary>
public sealed class SettingsVisibilityTests : IDisposable
{
	public void Dispose() => SettingsVisibility.LoadEmbedded();

	[Fact]
	public void Embedded_manifest_hides_only_the_baseline_entries()
	{
		Assert.True(SettingsVisibility.IsVisible("general"));
		Assert.True(SettingsVisibility.IsVisible("interface.window.ui_scale_factor"));
		Assert.True(SettingsVisibility.IsVisible("shortcuts.commands.window.toggleFullScreen"));
		Assert.False(SettingsVisibility.IsVisible("plugins"));
		Assert.False(SettingsVisibility.IsVisible("plugins.installed.init_lua"));
		Assert.False(SettingsVisibility.IsVisible("plugins.behaviour.enable_plugins"));
		Assert.False(SettingsVisibility.IsVisible("server.tailscale"));
		Assert.False(SettingsVisibility.IsVisible("server.tailscale.sign_in"));
		Assert.False(SettingsVisibility.IsVisible("general.installation.open_setup"));
		Assert.False(SettingsVisibility.IsVisible("general.installation.copy_debug_info"));
		Assert.True(SettingsVisibility.IsVisible("app-menu.check_for_updates"));
		Assert.True(SettingsVisibility.IsVisible("general.updates"));
		Assert.False(SettingsVisibility.IsVisible("general.updates.update_channel"));
		Assert.True(SettingsVisibility.IsVisible("general.installation.check_for_updates_button"));
		Assert.Contains("plugins", SettingsVisibility.HiddenIds);
		Assert.False(string.IsNullOrWhiteSpace(SettingsVisibility.Reason("plugins")));
	}

	[Fact]
	public void Hiding_a_section_hides_all_its_rows_but_not_siblings()
	{
		SettingsVisibility.Load("""
            {
              "$comment": "test manifest",
              "hidden": {
                "interface.quick-terminal": "not implemented",
                "interface.window.boomer_mode": "Rex-only"
              }
            }
            """);

		Assert.False(SettingsVisibility.IsVisible("interface.quick-terminal"));
		Assert.False(SettingsVisibility.IsVisible("interface.quick-terminal.shortcut"));
		Assert.False(SettingsVisibility.IsVisible("interface.quick-terminal.hide_during_screen_sharing"));
		Assert.False(SettingsVisibility.IsVisible("interface.window.boomer_mode"));
		Assert.True(SettingsVisibility.IsVisible("interface.window.ui_scale_factor"));
		Assert.True(SettingsVisibility.IsVisible("interface.tabs"));
		Assert.True(SettingsVisibility.IsVisible("general"));
		Assert.Equal("Rex-only", SettingsVisibility.Reason("interface.window.boomer_mode"));
	}

	[Fact]
	public void Hiding_a_category_and_array_form_work()
	{
		SettingsVisibility.Load("""{ "hidden": ["developer.performance", "terminal"] }""");

		Assert.False(SettingsVisibility.IsVisible("developer.performance"));
		Assert.False(SettingsVisibility.IsVisible("developer.performance.show_fps_overlay"));
		Assert.True(SettingsVisibility.IsVisible("developer.diagnostics.log_level"));
		Assert.False(SettingsVisibility.IsVisible("terminal.cursor.blink_cursor"));
		Assert.True(SettingsVisibility.IsVisible("general"));
	}

	[Fact]
	public void Invalid_json_keeps_current_visibility()
	{
		SettingsVisibility.Load("""{ "hidden": { "developer.protocol": "test" } }""");
		SettingsVisibility.Load("{ not valid json");
		Assert.False(SettingsVisibility.IsVisible("developer.protocol"));
		Assert.True(SettingsVisibility.IsVisible("developer.diagnostics"));
	}

	[Fact]
	public void Search_results_respect_hidden_ids()
	{
		Assert.DoesNotContain(SettingsSearchCatalog.Search("plugins"), e => e.CategoryId == "plugins");
		Assert.DoesNotContain(SettingsSearchCatalog.Search("Boomer Mode"), e => e.Id == "interface.window.boomer_mode");
		Assert.Contains(SettingsSearchCatalog.Search("UI Scale Factor"), e => e.Id == "interface.window.ui_scale_factor");

		SettingsVisibility.Load("""{ "hidden": { "interface.window.ui_scale_factor": "Rex-only" } }""");
		Assert.DoesNotContain(SettingsSearchCatalog.Search("UI Scale Factor"), e => e.Id == "interface.window.ui_scale_factor");
	}

	[Fact]
	public void Every_search_entry_has_a_unique_hierarchical_id()
	{
		var ids = SettingsSearchCatalog.Entries.Select(e => e.Id).ToArray();
		Assert.Equal(ids.Length, ids.Distinct(StringComparer.OrdinalIgnoreCase).Count());
		Assert.All(ids, id => Assert.Contains('.', id));
	}
}
