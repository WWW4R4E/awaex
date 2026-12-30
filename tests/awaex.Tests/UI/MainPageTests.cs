using System;
using System.Linq;
using AwAUI;
using AwAUI.Headless;
using AwAUI.Platform;
using AwAUI.Render;
using AwAUI.Text;
using AwAUI.UI;
using Awaex;
using awaex.Settings;
using Xunit;
using awaex.Views.Overlays;
using awaex.Views.Settings.Pages;
using awaex.Views.Workspace;

namespace awaex.Tests;

public sealed class MainPageTests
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

	[Fact]
	public void MainPage_mounts_with_terminal_and_sidebar_layout()
	{
		var wasCompleted = HelloPage.IsCompleted();
		var wasSidebarOpen = awaex.Settings.SettingsStore.GetBool("interface.sidebar_visible");
		HelloPage.MarkCompleted();
		awaex.Settings.SettingsStore.SetBool("interface.sidebar_visible", true);
		try
		{
			var root = new UIRoot();
			root.Mount(TestViews.MainPage());
			root.RunFrame();

			// Left block: full-bleed terminal host. Right block: settings gear + add button, no duplicate status dot.
			var terminalHost = Find(root.RootElement, e => e.Classes.Contains("awaex-terminal-host"));
			Assert.NotNull(terminalHost);
			// A stray '}' in .awaui markup compiles to a literal TextNode; it must not leak into the UI.
			Assert.DoesNotContain(terminalHost.ElementChildren, e => e.TextContent == "}");
			Assert.Null(Find(root.RootElement, e => e.Classes.Contains("awaex-dot")));
			Assert.DoesNotContain("连接已断开", root.RootElement.TextContent);
			Assert.Contains("未连接", root.RootElement.TextContent);
		}
		finally
		{
			awaex.Settings.SettingsStore.SetBool("interface.sidebar_visible", wasSidebarOpen);
			awaex.Settings.SettingsStore.SetBool(HelloPage.OnboardingCompletedKey, wasCompleted);
		}
	}

	[Theory]
	[InlineData("Left", "awaex-sidebar-left")]
	[InlineData("Right", "awaex-sidebar-right")]
	[InlineData("Bottom", "awaex-topbar-below")]
	public void MainPage_applies_toolbar_layout(string placement, string expectedClass)
	{
		var wasCompleted = HelloPage.IsCompleted();
		var wasPlacement = awaex.Settings.SettingsStore.GetString("interface.tab_placement");
		var wasSidebar = awaex.Settings.SettingsStore.GetBool("interface.sidebar_visible");
		HelloPage.MarkCompleted();
		awaex.Settings.SettingsStore.SetString("interface.tab_placement", placement);
		awaex.Settings.SettingsStore.SetBool("interface.sidebar_visible", placement is "Left" or "Right");
		try
		{
			var root = new UIRoot();
			root.Mount(TestViews.MainPage());
			root.RunFrame();

			Assert.NotNull(Find(root.RootElement, e => e.Classes.Contains(expectedClass)));
		}
		finally
		{
			awaex.Settings.SettingsStore.SetString("interface.tab_placement", wasPlacement);
			awaex.Settings.SettingsStore.SetBool("interface.sidebar_visible", wasSidebar);
			awaex.Settings.SettingsStore.SetBool(HelloPage.OnboardingCompletedKey, wasCompleted);
		}
	}

	[Fact]
	public void MainPage_first_run_shows_full_page_welcome()
	{
		var wasCompleted = HelloPage.IsCompleted();
		awaex.Settings.SettingsStore.SetBool(HelloPage.OnboardingCompletedKey, false);
		try
		{
			var root = new UIRoot();
			root.Mount(TestViews.MainPage());
			root.RunFrame();

			Assert.NotNull(Find(root.RootElement, e => e.Classes.Contains("awaex-hello-host")));
			Assert.Contains("Welcome, " + Environment.UserName, root.RootElement.TextContent);
			Assert.Contains("Get Started with awaex", root.RootElement.TextContent);
			Assert.DoesNotContain("连接已断开", root.RootElement.TextContent);
		}
		finally
		{
			awaex.Settings.SettingsStore.SetBool(HelloPage.OnboardingCompletedKey, wasCompleted);
		}
	}

	[Fact]
	public void MainPage_welcome_tab_does_not_overlap_terminal_blocks()
	{
		var prevClient = AppServices.RexClientFactory;
		var prevEngine = AppServices.TerminalEngineFactory;
		var prevCanvas = AppServices.TerminalCanvasFactory;
		var prevBlockEngine = AppServices.BlockTerminalEngineFactory;
		var prevBlockCanvas = AppServices.BlockTerminalCanvasFactory;
		HelloPage.MarkCompleted(); // other tests assume onboarding is completed by default
		var wasCompleted = HelloPage.IsCompleted();
		UIHost? host = null;
		try
		{
			SettingsStore.SetBool(HelloPage.OnboardingCompletedKey, false);
			var client = new KeyboardRoutingTests.FakeClient();
			AppServices.RexClientFactory = () => client;
			AppServices.TerminalEngineFactory = () => new KeyboardRoutingTests.RecordingEngine();
			AppServices.TerminalCanvasFactory = () => new KeyboardRoutingTests.NullCanvas();
			AppServices.BlockTerminalEngineFactory = () => new KeyboardRoutingTests.RecordingEngine();
			AppServices.BlockTerminalCanvasFactory = _ => new KeyboardRoutingTests.NullCanvas();

			const string b1 = "block:b1", b2 = "block:b2";
			var layout = new RexSplitLayout(RexLayoutAxis.Horizontal, new[]
			{
				new RexLayoutChild(0.5, new RexBlockLayout(b1)),
				new RexLayoutChild(0.5, new RexBlockLayout(b2)),
			});
			var win = new RexWindowInfo("w1", "Window", b1, Layout: layout,
				Blocks: new[]
				{
					new RexWindowBlock(b1, "shell", null, null, null, null),
					new RexWindowBlock(b2, "shell", null, null, null, null),
				});
			var view = new RexSessionInfo("S", null, new[] { win },
				Array.Empty<RexSessionEntryInfo>(), "session:s1")
			{ ActiveWindowId = "w1" };

			UIHost Launch()
			{
				var platform = new HeadlessPlatform();
				var options = new WindowOptions { Size = new Size(800, 600) };
				var window = (HeadlessWindow)platform.CreateWindow(options);
				var uiHost = new UIHost(window, new SoftwareRenderBackend(),
					new DefaultTextEngine(new FontCollection()),
					platform.Dispatcher, platform.HeadlessSettings, options);
				window.Show();
				uiHost.Mount(TestViews.MainPage());
				uiHost.RunFrame();
				client.RaiseView(view);
				uiHost.RunFrame();
				uiHost.RunFrame();
				return uiHost;
			}

			// First-run welcome is a full-page tab: no terminal blocks/dividers behind it.
			host = Launch();
			Assert.NotNull(Find(host.Root.RootElement, e => e.Classes.Contains("awaex-hello-host")));
			Assert.Null(Find(host.Root.RootElement, e => e.Classes.Contains("awaex-terminal-block")));
			Assert.Null(Find(host.Root.RootElement, e => e.Classes.Contains("awaex-block-divider")));

			// Once onboarding is finished the split blocks appear with no welcome page on top.
			host.Dispose();
			host = null;
			HelloPage.MarkCompleted();
			host = Launch();
			Assert.Null(Find(host.Root.RootElement, e => e.Classes.Contains("awaex-hello-host")));
			Assert.Equal(2, Count(host.Root.RootElement, e => e.Classes.Contains("awaex-terminal-block")));
			Assert.NotNull(Find(host.Root.RootElement, e => e.Classes.Contains("awaex-block-divider")));
		}
		finally
		{
			try { host?.Dispose(); } catch { }
			AppServices.RexClientFactory = prevClient;
			AppServices.TerminalEngineFactory = prevEngine;
			AppServices.TerminalCanvasFactory = prevCanvas;
			AppServices.BlockTerminalEngineFactory = prevBlockEngine;
			AppServices.BlockTerminalCanvasFactory = prevBlockCanvas;
			SettingsStore.SetBool(HelloPage.OnboardingCompletedKey, wasCompleted);
		}
	}

	static int Count(Element element, Func<Element, bool> predicate)
	{
		int n = predicate(element) ? 1 : 0;
		foreach (var child in element.ElementChildren) n += Count(child, predicate);
		return n;
	}

	[Fact]
	public void FindBar_renders_regex_and_case_toggles_with_active_state()
	{
		var root = new UIRoot();
		root.Mount(new FindBar { Query = "needle", Total = 3, Selected = 0, Regex = true, CaseSensitive = false });
		root.RunFrame();

		var text = root.RootElement.TextContent;
		Assert.Contains(".*", text);
		Assert.Contains("Aa", text);
		Assert.Contains("1/3", text);
		var active = Find(root.RootElement, e => e.Classes.Contains("awaex-findbar-toggle-active"));
		Assert.NotNull(active);
		// Only the regex toggle is active.
		var secondActive = active is null ? null : FindExcluding(root.RootElement, active, e => e.Classes.Contains("awaex-findbar-toggle-active"));
		Assert.Null(secondActive);
	}

	private static Element? FindExcluding(Element element, Element exclude, Func<Element, bool> predicate)
	{
		if (!ReferenceEquals(element, exclude) && predicate(element)) return element;
		foreach (var child in element.ElementChildren)
		{
			if (ReferenceEquals(child, exclude)) continue;
			var found = FindExcluding(child, exclude, predicate);
			if (found is not null) return found;
		}
		return null;
	}

	static void Click(UIHost host, HeadlessWindow window, Element? element)
	{
		Assert.NotNull(element);
		var center = element.BoundingRect.Center;
		window.SendPointer(new RawPointerEvent(RawPointerEventType.Down, PointerType.Mouse, 1,
			center, PointerButtons.Left, PointerButtons.Left, KeyModifiers.None, TimeSpan.Zero));
		host.RunFrame();
		window.SendPointer(new RawPointerEvent(RawPointerEventType.Up, PointerType.Mouse, 1,
			center, PointerButtons.Left, PointerButtons.None, KeyModifiers.None, TimeSpan.FromMilliseconds(16)));
		host.RunFrame();
	}

	[Fact]
	public void MainPage_welcome_step_survives_toolbar_layout_switches()
	{
		var wasCompleted = HelloPage.IsCompleted();
		var wasPlacement = SettingsStore.GetString("interface.tab_placement");
		var wasSidebar = SettingsStore.GetBool("interface.sidebar_visible");
		UIHost? host = null;
		try
		{
			SettingsStore.SetBool(HelloPage.OnboardingCompletedKey, false);
			SettingsStore.SetString("interface.tab_placement", "Right");
			SettingsStore.SetBool("interface.sidebar_visible", true);

			var platform = new HeadlessPlatform();
			var options = new WindowOptions { Size = new Size(900, 700) };
			var window = (HeadlessWindow)platform.CreateWindow(options);
			var uiHost = new UIHost(window, new SoftwareRenderBackend(),
				new DefaultTextEngine(new FontCollection()),
				platform.Dispatcher, platform.HeadlessSettings, options);
			window.Show();
			uiHost.Mount(TestViews.MainPage());
			uiHost.RunFrame();
			host = uiHost;

			Click(uiHost, window, Find(uiHost.Root.RootElement, e =>
				e.Classes.Contains("awaex-hello-pill") && e.TextContent == "Continue →"));
			Assert.Contains("Customize the look and feel of awaex", uiHost.Root.RootElement.TextContent);

			// Collapsing the sidebar inserts the topbar above the terminal host; the
			// keyed host must keep the HelloPage component (and its step) alive.
			Click(uiHost, window, Find(uiHost.Root.RootElement, e =>
				e.Classes.Contains("awaex-hello-option") && e.TextContent == "Tabs below"));
			Assert.Equal("Bottom", SettingsStore.GetString("interface.tab_placement"));
			Assert.Contains("Customize the look and feel of awaex", uiHost.Root.RootElement.TextContent);

			Click(uiHost, window, Find(uiHost.Root.RootElement, e =>
				e.Classes.Contains("awaex-hello-option") && e.TextContent == "Sidebar on left"));
			Assert.Equal("Left", SettingsStore.GetString("interface.tab_placement"));
			Assert.Contains("Customize the look and feel of awaex", uiHost.Root.RootElement.TextContent);
		}
		finally
		{
			try { host?.Dispose(); } catch { }
			SettingsStore.SetString("interface.tab_placement", wasPlacement);
			SettingsStore.SetBool("interface.sidebar_visible", wasSidebar);
			SettingsStore.SetBool(HelloPage.OnboardingCompletedKey, wasCompleted);
		}
	}

	[Fact]
	public void SettingsPage_mounts_with_nav_and_content_layout()
	{
		var root = new UIRoot();
		root.Mount(new SettingsPage());
		root.RunFrame();

		var text = root.RootElement.TextContent;
		Assert.Contains("General", text);
		Assert.Contains("Terminal", text);
		Assert.Contains("Remote Hosts", text);
		Assert.NotNull(Find(root.RootElement, e => e.Classes.Contains("awaex-settings-nav-row-active")));
	}
}

