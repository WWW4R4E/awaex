using System;
using System.Threading.Tasks;
using AwAUI;
using AwAUI.UI;
using Awaex;
using awaex.Pages;
using awaex.Settings;
using Xunit;

namespace awaex.Tests;

/// <summary>
/// Copy feedback: the "Play animation on copy" flash must reach the canvas that owns
/// the selected text (focused pane, including the primary canvas).
/// </summary>
public sealed class CopyFlashTests
{
	sealed class FlashingCanvas : ITerminalCanvas
	{
		public Node Element { get; } = new TextNode(string.Empty);
		public int FlashCalls;
		public void UpdateFrame(TerminalFrame frame) { }
		public void SetFont(string fontFamily, double fontSizePx, double lineHeightFactor) { }
		public void FlashSelection() => FlashCalls++;
	}

	[Fact]
	public async Task FlashSelection_targets_focused_pane_canvas()
	{
		var prevClient = AppServices.RexClientFactory;
		var prevEngine = AppServices.TerminalEngineFactory;
		var prevCanvas = AppServices.TerminalCanvasFactory;
		var prevPaneEngine = AppServices.PaneTerminalEngineFactory;
		var prevPaneCanvas = AppServices.PaneTerminalCanvasFactory;
		try
		{
			var client = new KeyboardRoutingTests.FakeClient();
			var primaryCanvas = new FlashingCanvas();
			var paneCanvas = new FlashingCanvas();
			AppServices.RexClientFactory = () => client;
			AppServices.TerminalEngineFactory = () => new KeyboardRoutingTests.RecordingEngine();
			AppServices.TerminalCanvasFactory = () => primaryCanvas;
			AppServices.PaneTerminalEngineFactory = () => new KeyboardRoutingTests.RecordingEngine();
			AppServices.PaneTerminalCanvasFactory = _ => paneCanvas;

			using var controller = new SessionController(AppPreferences.Load());
			await controller.ConnectAsync("unix:///test");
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
				Array.Empty<RexSessionEntryInfo>(), "session:s1") { ActiveWindowId = "w1" });
			await controller.ResizeToViewport(800, 400);

			await controller.FocusPaneAsync(b2);
			controller.FlashSelection();
			Assert.Equal(1, paneCanvas.FlashCalls);
			Assert.Equal(0, primaryCanvas.FlashCalls);

			await controller.FocusPaneAsync(b1);
			controller.FlashSelection();
			Assert.Equal(1, primaryCanvas.FlashCalls);
			Assert.Equal(1, paneCanvas.FlashCalls);
		}
		finally
		{
			AppServices.RexClientFactory = prevClient;
			AppServices.TerminalEngineFactory = prevEngine;
			AppServices.TerminalCanvasFactory = prevCanvas;
			AppServices.PaneTerminalEngineFactory = prevPaneEngine;
			AppServices.PaneTerminalCanvasFactory = prevPaneCanvas;
		}
	}
}
