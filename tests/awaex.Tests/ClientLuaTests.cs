using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AwAUI.UI;
using awaex.Pages;
using awaex.Plugins;
using awaex.Settings;
using Xunit;

namespace awaex.Tests;

/// <summary>
/// Client Lua (Rex init.lua): keymap parser, init.lua loading, shared store and settings pages.
/// </summary>
public sealed class ClientLuaTests
{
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

	static string CreateTempDir()
	{
		var path = Path.Combine(Path.GetTempPath(), "awaex-clientlua-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(path);
		return path;
	}

	static void DeleteTempDir(string path)
	{
		try { if (Directory.Exists(path)) Directory.Delete(path, true); }
		catch { }
	}

	[Fact]
	public void Parser_reads_typical_keymap_json()
	{
		const string json = """
        {
          "all_keys": true,
          "bindings": [
            {"keys": ["ctrl+n"], "action": "pane.split", "source": "init.lua:12"},
            {"keys": ["ctrl+a", "b"], "action": "dev_layout", "mode": "resize", "source": "init.lua:20"}
          ],
          "actions": [
            {
              "name": "dev_layout",
              "title": "Open Dev Layout",
              "description": "Open the development layout",
              "category": "Actions",
              "keywords": "dev layout",
              "kind": "lua",
              "repeats": true,
              "source": "init.lua:3"
            },
            {"name": "pane.split", "kind": "client", "title": "Split Pane"}
          ],
          "diagnostics": [
            {"severity": "error", "message": "unknown key \"hoem\"", "source": "init.lua:5",
             "key": "ctrl+hoem", "action": "pane.zoom", "mode": "resize"},
            {"severity": "warning", "message": "shadowed binding"}
          ]
        }
        """;

		var info = ClientKeymapParser.Parse(json);

		Assert.True(info.AllKeys);
		Assert.Equal(2, info.Bindings.Count);
		Assert.Equal(new[] { "ctrl+n" }, info.Bindings[0].Keys);
		Assert.Equal("pane.split", info.Bindings[0].Action);
		Assert.Null(info.Bindings[0].Mode);
		Assert.Equal("init.lua:12", info.Bindings[0].Source);
		Assert.Equal(new[] { "ctrl+a", "b" }, info.Bindings[1].Keys);
		Assert.Equal("resize", info.Bindings[1].Mode);

		Assert.Equal(2, info.Actions.Count);
		var dev = info.Actions[0];
		Assert.Equal("dev_layout", dev.Name);
		Assert.Equal("Open Dev Layout", dev.Title);
		Assert.Equal("Open the development layout", dev.Description);
		Assert.Equal("Actions", dev.Category);
		Assert.Equal(new[] { "dev", "layout" }, dev.Keywords);
		Assert.Equal("lua", dev.Kind);
		Assert.True(dev.Repeats);
		Assert.Equal("init.lua:3", dev.Source);
		Assert.False(info.Actions[1].Repeats);
		Assert.Null(info.Actions[1].Keywords);

		Assert.Equal(2, info.Diagnostics.Count);
		Assert.Equal("error", info.Diagnostics[0].Severity);
		Assert.Equal("unknown key \"hoem\"", info.Diagnostics[0].Message);
		Assert.Equal("ctrl+hoem", info.Diagnostics[0].Key);
		Assert.Equal("pane.zoom", info.Diagnostics[0].Action);
		Assert.Equal("resize", info.Diagnostics[0].Mode);
		Assert.Equal("init.lua:5", info.Diagnostics[0].Source);
		Assert.Equal("warning", info.Diagnostics[1].Severity);
	}

	[Fact]
	public void Parser_tolerates_missing_and_mistyped_fields()
	{
		const string json = """
        {
          "all_keys": "true",
          "bindings": [
            {"keys": "ctrl+x", "action": "a"},
            {"keys": ["ctrl+y"]},
            {"action": "missing_keys"},
            "bad-entry",
            {"keys": [1, "ctrl+z", null], "action": "z", "mode": 42, "source": true}
          ],
          "actions": [
            {"name": "a"},
            {"title": "no name"},
            {"name": 5},
            {"name": "b", "keywords": ["one", "two"], "repeats": "true"}
          ],
          "diagnostics": {"severity": "error", "message": "single diagnostic object"}
        }
        """;

		var info = ClientKeymapParser.Parse(json);

		Assert.True(info.AllKeys);
		Assert.Equal(2, info.Bindings.Count);
		Assert.Equal(new[] { "ctrl+x" }, info.Bindings[0].Keys);
		Assert.Null(info.Bindings[0].Source);
		Assert.Equal("z", info.Bindings[1].Action);
		Assert.Equal(new[] { "ctrl+z" }, info.Bindings[1].Keys);
		Assert.Null(info.Bindings[1].Mode);
		Assert.Null(info.Bindings[1].Source);

		Assert.Equal(2, info.Actions.Count);
		Assert.Equal("a", info.Actions[0].Name);
		Assert.Null(info.Actions[0].Title);
		Assert.Equal("b", info.Actions[1].Name);
		Assert.Equal(new[] { "one", "two" }, info.Actions[1].Keywords);
		Assert.True(info.Actions[1].Repeats);

		Assert.Single(info.Diagnostics);
		Assert.Equal("error", info.Diagnostics[0].Severity);
		Assert.Equal("single diagnostic object", info.Diagnostics[0].Message);
	}

	[Fact]
	public void Parser_handles_empty_null_and_other_diagnostic_shapes()
	{
		Assert.Empty(ClientKeymapParser.Parse("[]").Bindings);
		Assert.Empty(ClientKeymapParser.Parse("not json").Actions);
		Assert.Empty(ClientKeymapParser.Parse(string.Empty).Diagnostics);

		var nulls = ClientKeymapParser.Parse("""{"bindings":null,"actions":null,"diagnostics":null,"all_keys":1}""");
		Assert.Empty(nulls.Bindings);
		Assert.Empty(nulls.Actions);
		Assert.Empty(nulls.Diagnostics);
		Assert.False(nulls.AllKeys);

		var map = ClientKeymapParser.Parse("""
        {"diagnostics":{"first":{"severity":"warning","message":"m1"},"second":{"message":"m2"}}}
        """);
		Assert.Equal(2, map.Diagnostics.Count);
		Assert.Equal("warning", map.Diagnostics[0].Severity);
		Assert.Equal("m1", map.Diagnostics[0].Message);
		Assert.Equal("warning", map.Diagnostics[1].Severity);
		Assert.Equal("m2", map.Diagnostics[1].Message);

		var text = ClientKeymapParser.Parse("""{"diagnostics":"plain problem"}""");
		Assert.Single(text.Diagnostics);
		Assert.Equal("plain problem", text.Diagnostics[0].Message);
	}

	[Fact]
	public void Parser_reads_set_script_result()
	{
		const string json = """
        {
          "bindings": ["ctrl+g", 7, "cmd+left"],
          "all_keys": false,
          "diagnostics": [
            {"severity": "error", "source": "init.lua:5", "message": "unknown key \"hoem\""}
          ]
        }
        """;

		var result = ClientKeymapParser.ParseScriptResult(json);

		Assert.Equal(new[] { "ctrl+g", "cmd+left" }, result.Bindings);
		Assert.False(result.AllKeys);
		Assert.Single(result.Diagnostics);
		Assert.Equal("init.lua:5", result.Diagnostics[0].Source);
		Assert.Empty(ClientKeymapParser.ParseScriptResult("not json").Bindings);
	}

	[Fact]
	public void LoadScripts_reads_init_lua_and_sorted_plugins()
	{
		bool oldEnabled = SettingsStore.GetBool("plugins.enabled", true);
		string oldDir = SettingsStore.GetString("plugins.dir", string.Empty);
		var dir = CreateTempDir();
		try
		{
			var plugins = Path.Combine(dir, "plugins");
			Directory.CreateDirectory(plugins);
			File.WriteAllText(Path.Combine(dir, "init.lua"), "rex.bind('ctrl+g', function() end)\n");
			File.WriteAllText(Path.Combine(plugins, "b.lua"), "return 'b'");
			File.WriteAllText(Path.Combine(plugins, "a.lua"), "return 'a'");
			File.WriteAllText(Path.Combine(plugins, "ignored.txt"), "not lua");

			SettingsStore.SetBool("plugins.enabled", true);
			SettingsStore.SetString("plugins.dir", dir);

			var scripts = ClientLuaConfig.LoadScripts(out var error);

			Assert.Null(error);
			Assert.Equal(3, scripts.Count);
			Assert.Equal("init.lua", scripts[0].Name);
			Assert.Contains("ctrl+g", scripts[0].Source);
			Assert.Equal("plugins/a.lua", scripts[1].Name);
			Assert.Equal("return 'a'", scripts[1].Source);
			Assert.Equal("plugins/b.lua", scripts[2].Name);
			Assert.Equal("return 'b'", scripts[2].Source);
			Assert.Equal(Path.Combine(dir, "init.lua"), ClientLuaConfig.ResolveInitLuaPath());
		}
		finally
		{
			SettingsStore.SetBool("plugins.enabled", oldEnabled);
			SettingsStore.SetString("plugins.dir", oldDir);
			DeleteTempDir(dir);
		}
	}

	[Fact]
	public void LoadScripts_returns_empty_for_missing_file_or_disabled_plugins()
	{
		bool oldEnabled = SettingsStore.GetBool("plugins.enabled", true);
		string oldDir = SettingsStore.GetString("plugins.dir", string.Empty);
		var dir = CreateTempDir();
		try
		{
			SettingsStore.SetBool("plugins.enabled", true);
			SettingsStore.SetString("plugins.dir", Path.Combine(dir, "missing"));
			var missing = ClientLuaConfig.LoadScripts(out var missingError);
			Assert.Empty(missing);
			Assert.Null(missingError);

			File.WriteAllText(Path.Combine(dir, "init.lua"), "return true");
			SettingsStore.SetString("plugins.dir", dir);
			SettingsStore.SetBool("plugins.enabled", false);
			Assert.Empty(ClientLuaConfig.LoadScripts());
		}
		finally
		{
			SettingsStore.SetBool("plugins.enabled", oldEnabled);
			SettingsStore.SetString("plugins.dir", oldDir);
			DeleteTempDir(dir);
		}
	}

	[Fact]
	public void Store_Update_publishes_snapshots_and_Changed()
	{
		int changes = 0;
		Action handler = () => changes++;
		ClientLuaStore.Changed += handler;
		try
		{
			var scripts = new List<ClientScript> { new("init.lua", "return 1") };
			var keymap = new ClientKeymapInfo(
				new List<ClientBinding> { new(new[] { "ctrl+n" }, "pane.split", null, "init.lua:1") },
				new List<ClientAction> { new("dev_layout", "Open Dev Layout", Source: "init.lua:3") },
				new List<ClientDiagnostic> { new("warning", "careful", "init.lua:4") },
				true);
			var loadedAt = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);

			ClientLuaStore.Update(scripts, keymap, enabled: true, lastError: null, loadedAt: loadedAt);

			Assert.Equal(1, changes);
			Assert.Single(ClientLuaStore.Scripts);
			Assert.Single(ClientLuaStore.Bindings);
			Assert.Single(ClientLuaStore.Actions);
			Assert.Single(ClientLuaStore.Diagnostics);
			Assert.True(ClientLuaStore.Enabled);
			Assert.Equal(loadedAt, ClientLuaStore.LoadedAt);
			Assert.Null(ClientLuaStore.LastError);

			ClientLuaStore.UpdateError("connection lost", enabled: false);
			Assert.Equal(2, changes);
			Assert.False(ClientLuaStore.Enabled);
			Assert.Equal("connection lost", ClientLuaStore.LastError);
			Assert.Single(ClientLuaStore.Scripts);

			ClientLuaStore.Reset();
			Assert.Equal(3, changes);
			Assert.Empty(ClientLuaStore.Scripts);
			Assert.Empty(ClientLuaStore.Bindings);
			Assert.Empty(ClientLuaStore.Actions);
			Assert.Empty(ClientLuaStore.Diagnostics);
			Assert.True(ClientLuaStore.Enabled);
			Assert.Null(ClientLuaStore.LoadedAt);
			Assert.Null(ClientLuaStore.LastError);
		}
		finally
		{
			ClientLuaStore.Changed -= handler;
			ClientLuaStore.Reset();
			ClientLuaBridge.Clear();
		}
	}

	[Fact]
	public void PluginsSettings_shows_store_state()
	{
		bool oldEnabled = SettingsStore.GetBool("plugins.enabled", true);
		string oldDir = SettingsStore.GetString("plugins.dir", string.Empty);
		var dir = CreateTempDir();
		var root = new UIRoot();
		try
		{
			SettingsStore.SetBool("plugins.enabled", true);
			SettingsStore.SetString("plugins.dir", dir);
			File.WriteAllText(Path.Combine(dir, "init.lua"), "return 1");
			ClientLuaStore.Update(
				new List<ClientScript> { new("init.lua", "rex.bind('ctrl+g', function() end)") },
				new List<ClientBinding>
				{
					new(new[] { "ctrl+g" }, "dev_layout", null, "init.lua:12"),
				},
				new List<ClientAction>
				{
					new("dev_layout", "Open Dev Layout", Kind: "lua", Source: "init.lua:3"),
				},
				new List<ClientDiagnostic>
				{
					new("error", "unknown key \"hoem\"", "init.lua:5", "pane.zoom", "ctrl+hoem"),
				},
				enabled: true,
				lastError: null,
				loadedAt: new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero));

			SettingsVisibility.Load("""{ "hidden": {} }""");
			root.Mount(new PluginsSettings());
			root.RunFrame();

			var text = root.RootElement.TextContent;
			Assert.Contains("Installed", text);
			Assert.Contains("Behaviour", text);
			Assert.Contains("Marketplace", text);
			Assert.Contains("init.lua", text);
			Assert.Contains("Scripts (1)", text);
			Assert.Contains("Open Dev Layout", text);
			Assert.Contains("dev_layout", text);
			Assert.Contains("ctrl+g", text);
			Assert.Contains("source: init.lua:12", text);
			Assert.Contains("unknown key \"hoem\"", text);
			Assert.Contains("Reload plugins", text);
			Assert.NotNull(Find(root.RootElement, e => e.Classes.Contains("awaex-set-group")));
			Assert.NotNull(Find(root.RootElement, e => e.Classes.Contains("awaex-set-row")));
		}
		finally
		{
			root.Unmount();
			ClientLuaStore.Reset();
			ClientLuaBridge.Clear();
			SettingsVisibility.LoadEmbedded();
			SettingsStore.SetBool("plugins.enabled", oldEnabled);
			SettingsStore.SetString("plugins.dir", oldDir);
			DeleteTempDir(dir);
		}
	}

	[Fact]
	public void ShortcutsSettings_shows_lua_bindings_and_reacts_to_store_changes()
	{
		var root = new UIRoot();
		try
		{
			ClientLuaStore.Update(
				new List<ClientScript> { new("init.lua", "return 1") },
				new List<ClientBinding>
				{
					new(new[] { "ctrl+g" }, "dev_layout", null, "init.lua:12"),
				},
				new List<ClientAction>
				{
					new("dev_layout", "Open Dev Layout", Kind: "lua", Source: "init.lua:3"),
				},
				new List<ClientDiagnostic>(),
				enabled: true);

			root.Mount(new ShortcutsSettings());
			root.RunFrame();

			var text = root.RootElement.TextContent;
			foreach (var group in new[] { "Window", "App", "Session", "Tab", "Pane", "Edit", "View" })
				Assert.Contains(group, text);
			Assert.Contains("From Rex / init.lua", text);
			Assert.Contains("Open Dev Layout", text);
			Assert.Contains("ctrl+g", text);
			Assert.Contains("source: init.lua:12", text);

			ClientLuaStore.Update(
				new List<ClientScript> { new("init.lua", "return 2") },
				new List<ClientBinding>
				{
					new(new[] { "ctrl+h" }, "other_action", null, "init.lua:30"),
				},
				new List<ClientAction>
				{
					new("other_action", "Other Action", Kind: "lua", Source: "init.lua:28"),
				},
				new List<ClientDiagnostic>(),
				enabled: true);
			root.RunFrame();

			var updated = root.RootElement.TextContent;
			Assert.Contains("Other Action", updated);
			Assert.Contains("ctrl+h", updated);
			Assert.Contains("source: init.lua:30", updated);
		}
		finally
		{
			root.Unmount();
			ClientLuaStore.Reset();
			ClientLuaBridge.Clear();
		}
	}

	[Fact]
	public void ShortcutsSettings_shows_hint_when_no_lua_bindings()
	{
		var root = new UIRoot();
		try
		{
			ClientLuaStore.Reset();
			root.Mount(new ShortcutsSettings());
			root.RunFrame();

			var text = root.RootElement.TextContent;
			Assert.Contains("From Rex / init.lua", text);
			Assert.Contains("No Lua bindings", text);
		}
		finally
		{
			root.Unmount();
			ClientLuaStore.Reset();
		}
	}
}
