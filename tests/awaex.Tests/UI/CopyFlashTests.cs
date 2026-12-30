using System;
using System.Threading.Tasks;
using AwAUI;
using AwAUI.UI;
using Awaex;
using Xunit;
using awaex.Settings;
using awaex.Shell.Services;

namespace awaex.Tests;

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
	public async Task FlashSelection_targets_focused_block_canvas()
	{
		var prevClient = AppServices.RexClientFactory;
		var prevEngine = AppServices.TerminalEngineFactory;
		var prevCanvas = AppServices.TerminalCanvasFactory;
		var prevBlockEngine = AppServices.BlockTerminalEngineFactory;
		var prevBlockCanvas = AppServices.BlockTerminalCanvasFactory;
		try
		{
			var client = new KeyboardRoutingTests.FakeClient();
			var primaryCanvas = new FlashingCanvas();
			var blockCanvas = new FlashingCanvas();
			AppServices.RexClientFactory = () => client;
			AppServices.TerminalEngineFactory = () => new KeyboardRoutingTests.RecordingEngine();
			AppServices.TerminalCanvasFactory = () => primaryCanvas;
			AppServices.BlockTerminalEngineFactory = () => new KeyboardRoutingTests.RecordingEngine();
			AppServices.BlockTerminalCanvasFactory = _ => blockCanvas;

			using var controller = new SessionController(AppPreferences.Load());
			await controller.ConnectAsync("unix:///test");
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
			client.RaiseView(new RexSessionInfo("S", null, new[] { win },
				Array.Empty<RexSessionEntryInfo>(), "session:s1")
			{ ActiveWindowId = "w1" });
			await controller.ResizeToViewport(800, 400);

			await controller.FocusBlockAsync(b2);
			controller.FlashSelection();
			Assert.Equal(1, blockCanvas.FlashCalls);
			Assert.Equal(0, primaryCanvas.FlashCalls);

			await controller.FocusBlockAsync(b1);
			controller.FlashSelection();
			Assert.Equal(1, primaryCanvas.FlashCalls);
			Assert.Equal(1, blockCanvas.FlashCalls);
		}
		finally
		{
			AppServices.RexClientFactory = prevClient;
			AppServices.TerminalEngineFactory = prevEngine;
			AppServices.TerminalCanvasFactory = prevCanvas;
			AppServices.BlockTerminalEngineFactory = prevBlockEngine;
			AppServices.BlockTerminalCanvasFactory = prevBlockCanvas;
		}
	}
}
