using System;
using System.Collections.Generic;
using System.Linq;
using AwAUI;
using AwAUI.Headless;
using AwAUI.Platform;
using AwAUI.Render;
using AwAUI.Text;
using AwAUI.UI;
using awaex.I18n;
using awaex.Settings;
using awaex.Settings.Catalogs;
using Xunit;
using awaex;
using awaex.Views.Settings.Pages;

namespace awaex.Tests;

public sealed class SettingsPageTests : IDisposable
{
	// Component layout tests render every section/row, ignoring the built-in hidden manifest.
	public SettingsPageTests() => SettingsVisibility.Load("""{ "hidden": {} }""");
	public void Dispose() => SettingsVisibility.LoadEmbedded();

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

	static Component CreatePage(string key) => key switch
	{
		"general" => new GeneralSettings(),
		"interface-window" => new InterfaceWindowSettings(),
		"interface-block" => new InterfaceBlockSettings(),
		"interface-app" => new InterfaceAppSettings(),
		"themes" => new ThemesSettings(),
		"terminal-typography" => new TerminalTypographySettings(),
		"terminal-behavior" => new TerminalBehaviorSettings(),
		"shells" => new ShellsSettings(),
		"shortcuts" => new ShortcutsSettings(),
		"notifications" => new NotificationsSettings(),
		"plugins" => new PluginsSettings(),
		"remote-hosts" => new RemoteHostsSettings(),
		"server" => new ServerSettings(),
		"developer" => new DeveloperSettings(),
		_ => throw new ArgumentOutOfRangeException(nameof(key)),
	};

	[Theory]
	[InlineData("general", "Installation", "Updates", "App", "Client Info")]
	[InlineData("interface-window", "Window", "Tabs")]
	[InlineData("interface-block", "Blocks", "Active Block", "Undo Close", "Menus and Toasts")]
	[InlineData("interface-app", "Animation", "Rendering", "Sounds", "Quick Terminal")]
	[InlineData("themes", "Appearance", "Light Mode", "Dark Mode")]
	[InlineData("terminal-typography", "Typography", "Colors", "Cursor", "Scrolling")]
	[InlineData("terminal-behavior", "Selection", "Selection Colors", "Uploads", "Compose Input", "Titles", "New Sessions", "Advanced")]
	[InlineData("shells", "Startup Command", "New tabs open", "Shells", "Add Shell…")]
	[InlineData("shortcuts", "Window", "App", "Session", "Tab", "Block", "Edit", "View")]
	[InlineData("notifications", "General", "Terminal Bell", "Program Status", "System Notifications")]
	[InlineData("plugins", "Installed", "Behaviour", "Marketplace")]
	[InlineData("remote-hosts", "Hosts", "SSH")]
	[InlineData("server", "Rex Server", "Server Version")]
	[InlineData("developer", "Diagnostics", "Protocol", "Performance", "Experimental")]
	public void Settings_page_mounts_with_expected_sections(string key, params string[] sections)
	{
		var root = new UIRoot();
		root.Mount(CreatePage(key));
		root.RunFrame();

		var text = root.RootElement.TextContent;
		foreach (var section in sections) Assert.Contains(section, text);
		Assert.NotNull(Find(root.RootElement, e => e.Classes.Contains("awaex-set-group")));
		Assert.NotNull(Find(root.RootElement, e => e.Classes.Contains("awaex-set-row")));
	}

	[Fact]
	public void Quick_terminal_shortcut_is_configured_only_in_shortcuts_page()
	{
		var shortcutsRoot = new UIRoot();
		shortcutsRoot.Mount(new ShortcutsSettings());
		shortcutsRoot.RunFrame();
		Assert.Contains("Open Quick Terminal", shortcutsRoot.RootElement.TextContent);

		var interfaceRoot = new UIRoot();
		interfaceRoot.Mount(new InterfaceAppSettings());
		interfaceRoot.RunFrame();
		Assert.Null(Find(interfaceRoot.RootElement, e =>
			string.Equals(e.GetAttribute("data-setting-id"), "interface.quick-terminal.shortcut", StringComparison.Ordinal)));
	}

	static List<Element> Collect(Element element, Func<Element, bool> predicate)
	{
		var list = new List<Element>();
		Walk(element);
		return list;

		void Walk(Element e)
		{
			if (predicate(e)) list.Add(e);
			foreach (var child in e.ElementChildren) Walk(child);
		}
	}

	[Theory]
	[InlineData("terminal-typography", "Font size", "font-size-step-up", "font-size-step-down")]
	[InlineData("interface-window", "Sidebar Text Size", "sidebar-text-size-step-up", "sidebar-text-size-step-down")]
	public void Numeric_stepper_has_separate_up_and_down_buttons(
		string key, string label, string upId, string downId)
	{
		var platform = new HeadlessPlatform();
		var options = new WindowOptions { Size = new Size(900, 700) };
		var window = (HeadlessWindow)platform.CreateWindow(options);
		using var host = new UIHost(window, new SoftwareRenderBackend(),
			new DefaultTextEngine(new FontCollection()),
			platform.Dispatcher, platform.HeadlessSettings, options);
		window.Show();
		host.Mount(CreatePage(key));
		host.RunFrame();

		var root = host.Root.RootElement;
		Assert.Contains(label, root.TextContent, StringComparison.OrdinalIgnoreCase);
		var steppers = Collect(root, e => e.Classes.Contains("awaex-set-stepper"));
		Assert.NotEmpty(steppers);
		foreach (var stepper in steppers)
		{
			var buttons = Collect(stepper, e => e.Classes.Contains("awaex-set-stepper-btn"));
			Assert.Equal(2, buttons.Count);
			var up = Find(stepper, e => e.Id == upId);
			var down = Find(stepper, e => e.Id == downId);
			Assert.NotNull(up);
			Assert.NotNull(down);
			// Two distinct, non-overlapping halves — not one combined up/down icon.
			Assert.True(up!.BoundingRect.Width >= 20 && up.BoundingRect.Height >= 10);
			Assert.True(down!.BoundingRect.Width >= 20 && down.BoundingRect.Height >= 10);
			Assert.True(up.BoundingRect.Y + up.BoundingRect.Height <= down.BoundingRect.Y + 1,
				$"up button ({up.BoundingRect}) overlaps down button ({down.BoundingRect})");
		}
	}

	[Fact]
	public void Terminal_behavior_renders_selection_colors_section_and_rows()
	{
		var root = new UIRoot();
		root.Mount(new TerminalBehaviorSettings());
		root.RunFrame();

		var text = root.RootElement.TextContent;
		Assert.Contains("Selection Colors", text);
		Assert.Contains("Selection Foreground", text);
		Assert.Contains("Selection Background", text);
		Assert.NotNull(Find(root.RootElement, e => e.Classes.Contains("awaex-selection-preview")));

		var savedLanguage = LanguageService.Current;
		try
		{
			LanguageService.SetLanguage("zh-CN");
			root.RunFrame();
			var zhText = root.RootElement.TextContent;
			Assert.Contains("选择颜色", zhText);
			Assert.Contains("选择前景色", zhText);
			Assert.Contains("选择背景色", zhText);
		}
		finally
		{
			LanguageService.SetLanguage(savedLanguage);
		}

		SettingsVisibility.Load("""{ "hidden": { "terminal.selection-colors": "test" } }""");
		var hidden = new UIRoot();
		hidden.Mount(new TerminalBehaviorSettings());
		hidden.RunFrame();
		Assert.DoesNotContain("Selection Colors", hidden.RootElement.TextContent);
		Assert.DoesNotContain("Selection Foreground", hidden.RootElement.TextContent);
	}

	[Fact]
	public void Settings_window_renders_nav_and_page_header()
	{
		var root = new UIRoot();
		root.Mount(new SettingsPage());
		root.RunFrame();

		var text = root.RootElement.TextContent;
		Assert.Contains("General", text);
		Assert.Contains("Remote Hosts", text);
		Assert.Contains("Check for updates", text);
		Assert.NotNull(Find(root.RootElement, e => e.Classes.Contains("awaex-set-title")));
		Assert.NotNull(Find(root.RootElement, e => e.Classes.Contains("awaex-set-head")));
	}

	[Fact]
	public void Sidebar_categories_follow_reference_order()
	{
		var ids = SettingsIcons.Categories.Select(c => c.Id).ToArray();
		int Index(string id) => Array.IndexOf(ids, id);
		Assert.True(Index("server") < Index("general"));
		Assert.True(Index("general") < Index("remote-hosts"));
		Assert.True(Index("remote-hosts") < Index("interface"));
		Assert.True(Index("interface") < Index("themes"));
		Assert.True(Index("themes") < Index("terminal"));
		Assert.True(Index("terminal") < Index("shells"));
		Assert.True(Index("shells") < Index("shortcuts"));
		Assert.True(Index("shortcuts") < Index("integrations"));
		Assert.True(Index("integrations") < Index("notifications"));
		Assert.True(Index("notifications") < Index("developer"));
	}

	[Fact]
	public void General_shows_current_version_once_without_installed_version_duplicate()
	{
		SettingsVisibility.LoadEmbedded();
		var root = new UIRoot();
		root.Mount(new GeneralSettings());
		root.RunFrame();

		var text = root.RootElement.TextContent;
		Assert.DoesNotContain("Installed Version", text);
		Assert.Contains("Current Version", text);
		Assert.Contains(AppVersion.Current, text);
	}

	[Fact]
	public void Remote_hosts_defaults_to_this_computer_and_add_button()
	{
		SettingsVisibility.LoadEmbedded();
		var root = new UIRoot();
		root.Mount(new RemoteHostsSettings());
		root.RunFrame();

		var text = root.RootElement.TextContent;
		Assert.Contains("This Computer", text);
		Assert.Contains("Connected", text);
		Assert.Contains("Add Remote Host…", text);
		Assert.DoesNotContain("No hosts", text);
	}

	[Fact]
	public void Default_manifest_shows_updates_and_general_app_client_info()
	{
		SettingsVisibility.LoadEmbedded();
		foreach (var id in new[]
		{
			"general.updates", "general.updates.check_for_updates",
			"general.installation.check_for_updates_button", "app-menu.check_for_updates",
			"general.app", "general.app.show_tray_icon",
			"general.client-info", "general.client-info.remote_control",
			"interface.quick-terminal",
		})
			Assert.True(SettingsVisibility.IsVisible(id), id);
		foreach (var id in new[]
		{
			"terminal.selection.use_compose_input_on_unsafe_paste",
			"terminal.uploads.files_to_upload_at_once",
			"terminal.compose-input.send_with",
			"terminal.compose-input.use_terminal_font",
			"themes.light-mode.open", "themes.dark-mode-active.add",
		})
			Assert.True(SettingsVisibility.IsVisible(id), id);

		var general = new UIRoot();
		general.Mount(new GeneralSettings());
		general.RunFrame();
		var generalText = general.RootElement.TextContent;
		Assert.Contains("Installation", generalText);
		Assert.Contains(AppVersion.Current, generalText);
		Assert.Contains(AppInstallInfo.Location, generalText);
		Assert.DoesNotContain("Superlogical", generalText);
		var statusRow = Find(general.RootElement, e =>
			e.Classes.Contains("awaex-set-row") && e.TextContent.Contains("Status", StringComparison.Ordinal));
		Assert.NotNull(statusRow);
		Assert.True(statusRow!.TextContent.Contains("Running", StringComparison.Ordinal) ||
			statusRow.TextContent.Contains("Connecting", StringComparison.Ordinal) ||
			statusRow.TextContent.Contains("Stopped", StringComparison.Ordinal));
		Assert.DoesNotContain("0.1.1-preview.60", generalText);

		Assert.Contains("Download New Updates When Available", generalText);
		Assert.Contains("Check for Updates", generalText);
		Assert.Contains("App", generalText);
		Assert.Contains("Show Tray Icon", generalText);
		Assert.Contains("Client Info", generalText);
		Assert.Contains("Remote Control", generalText);
		Assert.DoesNotContain("Connection", generalText);
		Assert.DoesNotContain("Open Rex Setup", generalText);
		Assert.DoesNotContain("Copy Debug Info", generalText);

		var app = new UIRoot();
		app.Mount(new InterfaceAppSettings());
		app.RunFrame();
		var appText = app.RootElement.TextContent;
		Assert.Contains("Quick Terminal", appText);
		Assert.DoesNotContain("Show Tray Icon", appText);
		Assert.DoesNotContain("App Icon", appText);
		Assert.DoesNotContain("Client Info", appText);
	}

	[Fact]
	public void Accent_swatches_follow_external_theme_and_accent_changes()
	{
		var previousDark = SettingsStore.GetString(ThemePalette.KeyDarkTheme);
		var previousAccent = SettingsStore.GetString(ThemePalette.KeyAccentDark);
		var previousSystem = SettingsStore.GetBool("themes.use_system_accent_color");
		var previousPlatform = SettingsStore.Platform;
		try
		{
			SettingsStore.Platform = null;
			SettingsStore.SetBool("themes.use_system_accent_color", false);
			SettingsStore.SetString(ThemePalette.KeyAccentDark, ThemePalette.AccentAutoValue);
			SettingsStore.SetString(ThemePalette.KeyDarkTheme, "default-dark");

			var root = new UIRoot();
			root.Mount(new ThemesSettings());
			root.RunFrame();
			string DarkSwatch() => Find(
				Collect(root.RootElement, e => e.Classes.Contains("awaex-accent-color-picker"))[0],
				e => e.GetAttribute("part") == "swatch")!.InlineStyle ?? string.Empty;

			var before = DarkSwatch();
			ThemePalette.Select("dracula");
			root.RunFrame();
			var afterTheme = DarkSwatch();
			Assert.NotEqual(before, afterTheme);

			ThemePalette.SetCustomAccent(true, "#11AA22");
			root.RunFrame();
			var afterCustom = DarkSwatch();
			Assert.NotEqual(afterTheme, afterCustom);
			Assert.Contains("17, 170, 34", afterCustom);

			ThemePalette.SetCustomAccent(true, null);
			root.RunFrame();
			Assert.Equal(afterTheme, DarkSwatch());
		}
		finally
		{
			SettingsStore.Platform = previousPlatform;
			SettingsStore.SetString(ThemePalette.KeyDarkTheme, previousDark);
			SettingsStore.SetString(ThemePalette.KeyAccentDark, previousAccent);
			SettingsStore.SetBool("themes.use_system_accent_color", previousSystem);
		}
	}
}
