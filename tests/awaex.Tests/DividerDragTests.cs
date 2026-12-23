using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using AwAUI;
using AwAUI.Headless;
using AwAUI.Platform;
using AwAUI.Render;
using AwAUI.Text;
using AwAUI.UI;
using Awaex;
using awaex.Pages;
using awaex.Settings;
using Xunit;

namespace awaex.Tests;

/// <summary>
/// Headless pointer-drag test for the pane divider: verifies both panes' rects and
/// terminal engines reflow while the pointer is still down (not just on release).
/// </summary>
public sealed class DividerDragTests
{
	static Element? FindById(Element element, string id)
	{
		if (string.Equals(element.Id, id, StringComparison.Ordinal)) return element;
		foreach (var child in element.ElementChildren)
		{
			var found = FindById(child, id);
			if (found is not null) return found;
		}
		return null;
	}

	[Fact]
	public async Task Divider_drag_reflows_both_panes_live()
	{
		var prevClient = AppServices.RexClientFactory;
		var prevEngine = AppServices.TerminalEngineFactory;
		var prevCanvas = AppServices.TerminalCanvasFactory;
		var prevPaneEngine = AppServices.PaneTerminalEngineFactory;
		var prevPaneCanvas = AppServices.PaneTerminalCanvasFactory;
		var wasCompleted = HelloPage.IsCompleted();
		UIHost? host = null;
		try
		{
			HelloPage.MarkCompleted();
			var client = new KeyboardRoutingTests.FakeClient();
			var primaryEngine = new KeyboardRoutingTests.RecordingEngine();
			var engines = new List<KeyboardRoutingTests.RecordingEngine> { primaryEngine };
			AppServices.RexClientFactory = () => client;
			AppServices.TerminalEngineFactory = () => primaryEngine;
			AppServices.TerminalCanvasFactory = () => new KeyboardRoutingTests.NullCanvas();
			AppServices.PaneTerminalEngineFactory = () =>
			{
				var e = new KeyboardRoutingTests.RecordingEngine();
				engines.Add(e);
				return e;
			};
			AppServices.PaneTerminalCanvasFactory = _ => new KeyboardRoutingTests.NullCanvas();

			var platform = new HeadlessPlatform();
			var options = new WindowOptions { Size = new Size(800, 600) };
			var window = (HeadlessWindow)platform.CreateWindow(options);
			host = new UIHost(window, new SoftwareRenderBackend(),
				new DefaultTextEngine(new FontCollection()),
				platform.Dispatcher, platform.HeadlessSettings, options);
			window.Show();
			host.Mount(new MainPage());
			host.RunFrame();

			const string b1 = "block:b1", b2 = "block:b2";
			var layout = new RexSplitLayout(RexLayoutAxis.Horizontal, new[]
			{
				new RexLayoutChild(0.5, new RexPaneLayout(b1)),
				new RexLayoutChild(0.5, new RexPaneLayout(b2)),
			});
			var win = new RexWindowInfo("w1", "Window", b1, Layout: layout,
				Panes: new[]
				{
					new RexWindowPane(b1, "shell", null, null, null, null),
					new RexWindowPane(b2, "shell", null, null, null, null),
				});
			client.RaiseView(new RexSessionInfo("S", null, new[] { win },
				Array.Empty<RexSessionEntryInfo>(), "session:s1")
			{ ActiveWindowId = "w1" });
			host.RunFrame();
			host.RunFrame();
			host.RunFrame();

			var divider = FindById(host.Root.RootElement, "awaex-divider-:0");
			var pane1 = FindById(host.Root.RootElement, "awaex-pane-" + b1);
			Assert.NotNull(divider);
			Assert.NotNull(pane1);
			int initialLeftCols = engines[0].Resizes[^1].Cols;
			double initialLeftWidth = pane1.BoundingRect.Width;
			var start = new Point(
				divider.BoundingRect.X + divider.BoundingRect.Width / 2,
				divider.BoundingRect.Y + divider.BoundingRect.Height / 2);
			window.SendPointer(new RawPointerEvent(RawPointerEventType.Down, PointerType.Mouse, 1,
				start, PointerButtons.Left, PointerButtons.Left, KeyModifiers.None, TimeSpan.Zero));
			window.SendPointer(new RawPointerEvent(RawPointerEventType.Move, PointerType.Mouse, 1,
				start + new Point(120, 0), PointerButtons.None, PointerButtons.Left,
				KeyModifiers.None, TimeSpan.FromMilliseconds(16)));
			host.RunFrame();

			Assert.Equal(0, client.ResizePaneCalls);
			Assert.Equal(2, engines.Count);
			// The left pane's container and its terminal grid both grow by ~120px before release.
			Assert.True(pane1.BoundingRect.Width > initialLeftWidth + 100,
				$"left pane width stayed {pane1.BoundingRect.Width} (was {initialLeftWidth})");
			Assert.True(engines[0].Resizes[^1].Cols > initialLeftCols,
				$"left engine cols stayed {engines[0].Resizes[^1].Cols} (was {initialLeftCols})");
			Assert.True(engines[1].Resizes[^1].Cols < 28,
				$"right engine cols stayed {engines[1].Resizes[^1].Cols}");
			await Task.CompletedTask;
		}
		finally
		{
			try { host?.Dispose(); } catch { }
			AppServices.RexClientFactory = prevClient;
			AppServices.TerminalEngineFactory = prevEngine;
			AppServices.TerminalCanvasFactory = prevCanvas;
			AppServices.PaneTerminalEngineFactory = prevPaneEngine;
			AppServices.PaneTerminalCanvasFactory = prevPaneCanvas;
			SettingsStore.SetBool(HelloPage.OnboardingCompletedKey, wasCompleted);
		}
	}
}
