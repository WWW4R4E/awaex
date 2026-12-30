using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Awaex;
using Awaex.Protocol;
using AwAUI;
using AwAUI.Headless;
using AwAUI.Platform;
using AwAUI.Render;
using AwAUI.Text;
using AwAUI.UI;
using awaex.Windowing;
using awaex.Views.Overlays;
using awaex.Views.Windowing;
using awaex.Settings.Catalogs;
using awaex.Platform.Updates;
using Xunit;

namespace awaex.Tests;

public sealed class AppMenuTests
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

	static void Collect(Element element, Func<Element, bool> predicate, List<Element> results)
	{
		if (predicate(element)) results.Add(element);
		foreach (var child in element.ElementChildren) Collect(child, predicate, results);
	}

	[Fact]
	public void AppMenu_renders_rex_style_menu_entries()
	{
		var root = new UIRoot();
		root.Mount(new AppMenu());
		root.RunFrame();

		var text = root.RootElement.TextContent;
		Assert.Contains("New Tab", text);
		Assert.Contains("New Window", text);
		Assert.Contains("Tab", text);
		Assert.Contains("Block", text);
		Assert.Contains("Settings …", text);
		Assert.Contains("Command Palette …", text);
		Assert.Contains("Close Window", text);
		Assert.NotNull(Find(root.RootElement, e => e.Classes.Contains("awaex-app-menu")));
	}

	[Fact]
	public void AppMenu_renders_segoe_glyphs_on_windows()
	{
		var root = new UIRoot();
		root.Mount(new AppMenu { UseWindowsGlyphs = true });
		root.RunFrame();

		var glyphs = new List<Element>();
		Collect(root.RootElement, e => e.Classes.Contains("awaex-menu-glyph"), glyphs);

		Assert.Equal(7, glyphs.Count);
		var segoe = glyphs.Where(g => g.Classes.Contains("awaex-menu-segoe")).Select(g => g.TextContent).ToArray();
		Assert.Equal(6, segoe.Length);
		Assert.Contains("\uE78B", segoe); // NewWindow
		Assert.Contains("\uE8BB", segoe); // ChromeClose
		foreach (var badGlyph in new[] { "▢", "⚙", "⌘", "↓", "ⓘ", "PanelLeft" })
			Assert.DoesNotContain(badGlyph, root.RootElement.TextContent);
	}

	[Fact]
	public void AppMenu_renders_vector_icons_on_other_platforms()
	{
		var root = new UIRoot();
		root.Mount(new AppMenu { UseWindowsGlyphs = false });
		root.RunFrame();

		var glyphs = new List<Element>();
		Collect(root.RootElement, e => e.Classes.Contains("awaex-menu-glyph"), glyphs);

		Assert.Equal(7, glyphs.Count);
		Assert.All(glyphs, g => Assert.NotEmpty(g.ElementChildren));
		foreach (var badGlyph in new[] { "▢", "⚙", "⌘", "↓", "ⓘ" })
			Assert.DoesNotContain(badGlyph, root.RootElement.TextContent);
	}

	[Fact]
	public void AppMenuCatalog_matches_rex_cascading_submenus()
	{
		static string Labels(string group) => string.Join("|", AppMenuCatalog.Rows(group).Select(r => r.Label));

		Assert.Contains("New Tab", Labels("Tab"));
		Assert.Contains("Close Tab", Labels("Tab"));
		Assert.Contains("Close Other Tabs", Labels("Tab"));
		Assert.Contains("Go To Anything…", Labels("Tab"));
		Assert.Contains("Rename Tab…", Labels("Tab"));

		Assert.Contains("Split Right", Labels("Block"));
		Assert.Contains("Split Down", Labels("Block"));
		Assert.Contains("Close Block", Labels("Block"));

		Assert.Contains("Insert File…", Labels("Edit"));
		Assert.Contains("Reset Terminal", Labels("Edit"));

		Assert.Contains("Increase Font Size", Labels("View"));
		Assert.Contains("Toggle Theme", Labels("View"));
		Assert.Contains("Toggle Fullscreen", Labels("View"));

		Assert.Contains("Switch Session…", Labels("Session"));
		Assert.Contains("Close Session", Labels("Session"));
		Assert.Contains("Add Remote Host…", Labels("Session"));

		Assert.Contains("Go to Favorite…", Labels("Favorites"));
		Assert.Contains("Theme", Labels("Preferences"));
		Assert.Contains("Tab Placement", Labels("Preferences"));
		Assert.Contains("Restart Server…", Labels("Server"));
		Assert.Contains("Stop Server…", Labels("Server"));
	}

	[Fact]
	public void ShellCatalog_lists_installed_shells_with_admin_variants_on_windows()
	{
		var shells = ShellCatalog.Available();
		Assert.NotEmpty(shells);
		Assert.All(shells, s => Assert.True(File.Exists(s.Command)));

		if (OperatingSystem.IsWindows())
		{
			Assert.Contains(shells, s => s.Label == "Command Prompt" && !s.IsAdmin);
			Assert.Contains(shells, s => s.Label == "PowerShell" && !s.IsAdmin);
			Assert.Contains(shells, s => s.Label == "Command Prompt (Admin)" && s.IsAdmin);
			Assert.Contains(shells, s => s.Label == "PowerShell (Admin)" && s.IsAdmin);
			Assert.Contains(shells, s => s.Label == "WSL" && s.Shortcut == "Ctrl+Alt+W");
		}
		else
		{
			Assert.DoesNotContain(shells, s => s.IsAdmin);
		}
	}

	[Fact]
	public void ActivityPopover_sidebar_mode_uses_flat_sidebar_card()
	{
		var root = new UIRoot();
		root.Mount(new ActivityPopover { InSidebar = true });
		root.RunFrame();

		Assert.NotNull(Find(root.RootElement, e => e.Classes.Contains("awaex-act-card-sidebar")));
		Assert.Contains("No programs are working or waiting.", root.RootElement.TextContent);
	}

	[Fact]
	public void ActivityPopover_shows_only_windows_with_rex_program_status()
	{
		var shell = new RexWindowInfo("window:shell", "Window shell", "block:shell",
			Process: "pwsh.exe", Cwd: "C:/Users/123/Desktop/awaex");
		var working = new RexWindowInfo("window:agent", "Window agent", "block:agent",
			ProgramStatus: [new("a", "opencode", "opencode", "working", null, "Refactor", "Editing files", null, null)]);
		var root = new UIRoot();
		root.Mount(new ActivityPopover { Windows = [shell, working] });
		root.RunFrame();

		var text = root.RootElement.TextContent;
		Assert.Contains("Editing files", text);
		Assert.DoesNotContain("pwsh.exe", text);
	}

	[Fact]
	public void About_awaex_row_shows_version_without_rex_link()
	{
		var platform = new HeadlessPlatform();
		var options = new WindowOptions { Size = new Size(900, 700) };
		var window = (HeadlessWindow)platform.CreateWindow(options);
		using var host = new UIHost(window, new SoftwareRenderBackend(),
			new DefaultTextEngine(new FontCollection()),
			platform.Dispatcher, platform.HeadlessSettings, options);
		window.Show();
		bool closed = false;
		bool checkedForUpdates = false;
		UpdateBridge.CheckForUpdates = manual =>
		{
			checkedForUpdates = manual;
			return Task.FromResult(UpdateCheckResult.NoRelease);
		};
		try
		{
			host.Mount(new AppMenu { OnClose = () => closed = true });
			host.RunFrame();

			var menuText = host.Root.RootElement.TextContent;
			Assert.Contains("About awaex", menuText);
			Assert.DoesNotContain("About Rex", menuText);
			Assert.Contains("Check for Updates", menuText);

			var row = Find(host.Root.RootElement, e =>
				e.Classes.Contains("awaex-menu-row") && e.TextContent.Contains("About awaex", StringComparison.Ordinal));
			Assert.NotNull(row);
			var center = row.BoundingRect.Center;
			window.SendPointer(new RawPointerEvent(RawPointerEventType.Down, PointerType.Mouse, 1,
				center, PointerButtons.Left, PointerButtons.Left, KeyModifiers.None, TimeSpan.Zero));
			host.RunFrame();
			window.SendPointer(new RawPointerEvent(RawPointerEventType.Up, PointerType.Mouse, 1,
				center, PointerButtons.Left, PointerButtons.None, KeyModifiers.None, TimeSpan.FromMilliseconds(16)));
			host.RunFrame();

			var updatesRow = Find(host.Root.RootElement, e =>
				e.Classes.Contains("awaex-menu-row") && e.TextContent.Contains("Check for Updates", StringComparison.Ordinal));
			Assert.NotNull(updatesRow);
			var updatesCenter = updatesRow!.BoundingRect.Center;
			window.SendPointer(new RawPointerEvent(RawPointerEventType.Down, PointerType.Mouse, 1,
				updatesCenter, PointerButtons.Left, PointerButtons.Left, KeyModifiers.None, TimeSpan.Zero));
			host.RunFrame();
			window.SendPointer(new RawPointerEvent(RawPointerEventType.Up, PointerType.Mouse, 1,
				updatesCenter, PointerButtons.Left, PointerButtons.None, KeyModifiers.None, TimeSpan.FromMilliseconds(16)));
			host.RunFrame();
			Assert.True(checkedForUpdates);

			Assert.True(closed);
			Assert.Empty(platform.HeadlessLauncher.LaunchUriCalls);
		}
		finally { UpdateBridge.Clear(); }
	}

	[Fact]
	public void Cascading_submenu_click_aligns_to_parent_and_theme_picker_opens()
	{
		var platform = new HeadlessPlatform();
		var options = new WindowOptions { Size = new Size(900, 700) };
		var window = (HeadlessWindow)platform.CreateWindow(options);
		using var host = new UIHost(window, new SoftwareRenderBackend(),
			new DefaultTextEngine(new FontCollection()),
			platform.Dispatcher, platform.HeadlessSettings, options);
		window.Show();

		void Click(Element element)
		{
			var center = element.BoundingRect.Center;
			window.SendPointer(new RawPointerEvent(RawPointerEventType.Down, PointerType.Mouse, 1,
				center, PointerButtons.Left, PointerButtons.Left, KeyModifiers.None, TimeSpan.Zero));
			host.RunFrame();
			window.SendPointer(new RawPointerEvent(RawPointerEventType.Up, PointerType.Mouse, 1,
				center, PointerButtons.Left, PointerButtons.None, KeyModifiers.None, TimeSpan.FromMilliseconds(16)));
			host.RunFrame();
		}

		Element? Row(string label) => Find(host.Root.RootElement, e =>
			e.Classes.Contains("awaex-menu-row") && e.TextContent.Contains(label, StringComparison.Ordinal));

		try
		{
			host.Mount(new AppMenu());
			host.RunFrame();

			var searchRow = Find(host.Root.RootElement, e => e.Classes.Contains("awaex-menu-search"));
			var searchInput = Find(host.Root.RootElement, e => e.Classes.Contains("awaex-menu-search-input"));
			Assert.NotNull(searchRow);
			Assert.NotNull(searchInput);
			Assert.True(searchInput!.BoundingRect.Bottom <= searchRow!.BoundingRect.Bottom + 1,
				$"search input bottom {searchInput.BoundingRect.Bottom} exceeds search row bottom {searchRow.BoundingRect.Bottom}");

			var preferences = Row("Preferences")!;
			Click(preferences);
			Click(preferences); // hover + repeated click must keep the submenu aligned to its row
			var submenu = Find(host.Root.RootElement, e => e.Classes.Contains("awaex-menu-submenu"));
			Assert.NotNull(submenu);
			Assert.True(Math.Abs(submenu!.BoundingRect.Y - preferences.BoundingRect.Y) < 8,
				$"submenu Y={submenu.BoundingRect.Y} should align with Preferences row Y={preferences.BoundingRect.Y}");

			Click(Row("Theme")!);
			var third = Find(host.Root.RootElement, e => e.Classes.Contains("awaex-menu-submenu-3"));
			Assert.NotNull(third);
			Assert.Contains("Auto", third!.TextContent);
			Assert.Contains("Dark", third.TextContent);
			Assert.Contains("Light", third.TextContent);

			Click(Row("Change Theme…")!);
			var picker = Find(host.Root.RootElement, e => e.Classes.Contains("awaex-theme-picker"));
			Assert.NotNull(picker);
			Assert.Contains("Default Dark", picker!.TextContent);
		}
		finally { }
	}

	[Fact]
	public void Open_new_tab_shell_rows_dispatch_selected_shell()
	{
		var platform = new HeadlessPlatform();
		var options = new WindowOptions { Size = new Size(900, 700) };
		var window = (HeadlessWindow)platform.CreateWindow(options);
		using var host = new UIHost(window, new SoftwareRenderBackend(),
			new DefaultTextEngine(new FontCollection()),
			platform.Dispatcher, platform.HeadlessSettings, options);
		window.Show();

		string? command = null;
		void Click(Element element)
		{
			var center = element.BoundingRect.Center;
			window.SendPointer(new RawPointerEvent(RawPointerEventType.Down, PointerType.Mouse, 1,
				center, PointerButtons.Left, PointerButtons.Left, KeyModifiers.None, TimeSpan.Zero));
			host.RunFrame();
			window.SendPointer(new RawPointerEvent(RawPointerEventType.Up, PointerType.Mouse, 1,
				center, PointerButtons.Left, PointerButtons.None, KeyModifiers.None, TimeSpan.FromMilliseconds(16)));
			host.RunFrame();
		}
		Element? Row(string label) => Find(host.Root.RootElement, e =>
			e.Classes.Contains("awaex-menu-row") && e.TextContent.Contains(label, StringComparison.Ordinal));

		try
		{
			host.Mount(new AppMenu { OnCommand = id => command = id });
			host.RunFrame();

			Click(Row("Open New Tab")!);
			Click(Row("Command Prompt")!);
			Assert.Equal(AppMenuActions.Shell("cmd"), command);

			var shell = ShellCatalog.Find("cmd");
			Assert.NotNull(shell);
			var block = RexSessionClient.ShellBlock(shellPath: shell!.Command);
			Assert.Equal(shell.Command, block["options"]?["shell"]?.GetValue<string>());
		}
		finally { }
	}

	[Fact]
	public void Native_menu_bar_maps_all_app_menu_groups_and_live_state()
	{
		var state = new NativeMenuState(
			[new RexWindowInfo("window:1", "alpha", "block:1", Title: "zsh ~")],
			[new RexSessionEntryInfo("session:1", "work")],
			"window:1", "session:1",
			id => id == "tab.new" ? "Cmd+T" : "", UpdateAvailable: false);

		var menu = NativeMenuBuilder.BuildMenu(state);
		var titles = menu.Items.Where(i => i.Submenu is not null).Select(i => i.Text).ToArray();
		foreach (var group in AppMenuCatalog.GroupKeys)
			Assert.Contains(group, titles);
		Assert.Contains("File", titles);
		Assert.Contains("Help", titles);

		NativeMenuItem? Find(NativeMenu m, Func<NativeMenuItem, bool> p)
		{
			foreach (var item in m.Items)
			{
				if (p(item)) return item;
				if (item.Submenu is { } sub && Find(sub, p) is { } hit) return hit;
			}
			return null;
		}

		Assert.Equal(NativeMenuItemRole.About, Find(menu, i => i.Text == "About awaex")?.Role);
		Assert.Equal(NativeMenuItemRole.Preferences, Find(menu, i => i.Text == "Settings …")?.Role);
		Assert.Equal(NativeMenuItemRole.Quit, Find(menu, i => i.Text == "Quit awaex")?.Role);
		Assert.Equal("Meta+T", Find(menu, i => i.Text == "New Tab")?.Gesture);
		Assert.True(Find(menu, i => i.Text == "zsh ~")?.IsChecked);
		Assert.True(Find(menu, i => i.Text == "work")?.IsChecked);
		Assert.Equal("Meta+Shift+N", NativeMenuBuilder.MacGesture("Cmd+Shift+N"));
	}
}
