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
/// Live window-drag resize: local VT reflow must happen on every frame while the
/// ordered server resize calls are coalesced latest-wins so stale echoes cannot
/// reflow the grid backwards.
/// </summary>
public sealed class LiveResizeTests
{
	const string BlockId = "block:b1";

	sealed class MeasuredCanvas : ITerminalCanvas
	{
		public Node Element { get; } = new TextNode(string.Empty);
		public double CellWidthPx { get; private set; }
		public double CellHeightPx { get; private set; }
		public event Action<double, double>? CellMetricsChanged;

		public void UpdateFrame(TerminalFrame frame) { }
		public void SetFont(string fontFamily, double fontSizePx, double lineHeightFactor) { }

		public void SetMeasured(double width, double height)
		{
			CellWidthPx = width;
			CellHeightPx = height;
			CellMetricsChanged?.Invoke(width, height);
		}
	}

	static async Task<(KeyboardRoutingTests.FakeClient Client, KeyboardRoutingTests.RecordingEngine Engine,
		SessionController Controller, MeasuredCanvas Canvas)> CreateController()
	{
		var client = new KeyboardRoutingTests.FakeClient();
		var engine = new KeyboardRoutingTests.RecordingEngine();
		var canvas = new MeasuredCanvas();
		AppServices.RexClientFactory = () => client;
		AppServices.TerminalEngineFactory = () => engine;
		AppServices.TerminalCanvasFactory = () => canvas;
		AppServices.PaneTerminalEngineFactory = () => new KeyboardRoutingTests.RecordingEngine();
		AppServices.PaneTerminalCanvasFactory = _ => new MeasuredCanvas();

		var controller = new SessionController(AppPreferences.Load());
		await controller.ConnectAsync("unix:///test");
		var layout = new RexSplitLayout(RexLayoutAxis.Horizontal,
			new[] { new RexLayoutChild(1, new RexPaneLayout(BlockId)) });
		var win = new RexWindowInfo("w1", "Window", BlockId, Layout: layout,
			Panes: new[] { new RexWindowPane(BlockId, "shell", null, null, null, null) });
		client.RaiseView(new RexSessionInfo("S", null, new[] { win },
			Array.Empty<RexSessionEntryInfo>(), "session:s1")
		{ ActiveWindowId = "w1" });
		return (client, engine, controller, canvas);
	}

	static void RestoreFactories()
	{
		AppServices.RexClientFactory = null;
		AppServices.TerminalEngineFactory = null;
		AppServices.TerminalCanvasFactory = null;
		AppServices.PaneTerminalEngineFactory = null;
		AppServices.PaneTerminalCanvasFactory = null;
	}

	[Fact]
	public async Task Drag_resizes_local_engine_every_frame_and_coalesces_server_calls()
	{
		var prevClient = AppServices.RexClientFactory;
		var prevEngine = AppServices.TerminalEngineFactory;
		var prevCanvas = AppServices.TerminalCanvasFactory;
		var prevPaneEngine = AppServices.PaneTerminalEngineFactory;
		var prevPaneCanvas = AppServices.PaneTerminalCanvasFactory;
		try
		{
			var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
			var (client, engine, controller, _) = await CreateController();
			client.ResizeBlockHandler = (_, _, _, _, _) => gate.Task;

			using (controller)
			{
				double cw = controller.CellWidthPx;
				double ch = controller.CellHeightPx;
				await controller.ResizeToViewport(800, 400);
				Assert.Single(client.ResizeCalls);
				Assert.Single(engine.Resizes);
				int firstCols = (int)Math.Floor(800 / cw);
				int firstRows = (int)Math.Floor(400 / ch);
				Assert.Equal((firstCols, firstRows), engine.Resizes[0]);

				// Fast drag: several intermediate frames while the first resize is still in flight.
				await controller.ResizeToViewport(600, 400);
				await controller.ResizeToViewport(400, 400);
				await controller.ResizeToViewport(300, 400);

				int finalCols = (int)Math.Floor(300 / cw);
				int finalRows = (int)Math.Floor(400 / ch);
				Assert.Equal((finalCols, finalRows), engine.Resizes[^1]);
				Assert.Equal(4, engine.Resizes.Count);
				Assert.Single(client.ResizeCalls);

				// A stale echo for an earlier frame must not reflow the local engine backwards.
				client.RaisePaneGridSize(BlockId, new RexTerminalGridSize(firstCols, firstRows, 8, 18));
				Assert.Equal((finalCols, finalRows), engine.Resizes[^1]);

				gate.SetResult();
				await Task.Delay(50);

				// Latest-wins: the server only receives the final drag size.
				Assert.Equal(2, client.ResizeCalls.Count);
				Assert.Equal((finalCols, finalRows, (int)Math.Round(cw), (int)Math.Round(ch)),
					(client.ResizeCalls[1].Cols, client.ResizeCalls[1].Rows,
					 client.ResizeCalls[1].CellW, client.ResizeCalls[1].CellH));
			}
		}
		finally
		{
			RestoreFactories();
			AppServices.RexClientFactory = prevClient;
			AppServices.TerminalEngineFactory = prevEngine;
			AppServices.TerminalCanvasFactory = prevCanvas;
			AppServices.PaneTerminalEngineFactory = prevPaneEngine;
			AppServices.PaneTerminalCanvasFactory = prevPaneCanvas;
		}
	}

	[Fact]
	public async Task PreviewLayoutShares_reflows_panes_live_before_commit()
	{
		var prevClient = AppServices.RexClientFactory;
		var prevEngine = AppServices.TerminalEngineFactory;
		var prevCanvas = AppServices.TerminalCanvasFactory;
		var prevPaneEngine = AppServices.PaneTerminalEngineFactory;
		var prevPaneCanvas = AppServices.PaneTerminalCanvasFactory;
		try
		{
			var client = new KeyboardRoutingTests.FakeClient();
			var primaryEngine = new KeyboardRoutingTests.RecordingEngine();
			var engines = new System.Collections.Generic.List<KeyboardRoutingTests.RecordingEngine> { primaryEngine };
			AppServices.RexClientFactory = () => client;
			AppServices.TerminalEngineFactory = () => primaryEngine;
			AppServices.TerminalCanvasFactory = () => new MeasuredCanvas();
			AppServices.PaneTerminalEngineFactory = () =>
			{
				var e = new KeyboardRoutingTests.RecordingEngine();
				engines.Add(e);
				return e;
			};
			AppServices.PaneTerminalCanvasFactory = _ => new MeasuredCanvas();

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
				Array.Empty<RexSessionEntryInfo>(), "session:s1")
			{ ActiveWindowId = "w1" });

			double cw = controller.CellWidthPx;
			await controller.ResizeToViewport(800, 400);
			int halfCols = (int)Math.Floor(400 / cw);
			Assert.Equal(halfCols, engines[0].Resizes[^1].Cols);
			Assert.Equal(halfCols, engines[1].Resizes[^1].Cols);

			// Dragging the divider previews 75% / 25% before any session.resize_pane commit.
			controller.PreviewLayoutShares(Array.Empty<int>(), new[] { 0.75, 0.25 });
			Assert.Equal(0, client.ResizePaneCalls);
			Assert.Equal((int)Math.Floor(600 / cw), engines[0].Resizes[^1].Cols);
			Assert.Equal((int)Math.Floor(200 / cw), engines[1].Resizes[^1].Cols);
		}
		finally
		{
			RestoreFactories();
			AppServices.RexClientFactory = prevClient;
			AppServices.TerminalEngineFactory = prevEngine;
			AppServices.TerminalCanvasFactory = prevCanvas;
			AppServices.PaneTerminalEngineFactory = prevPaneEngine;
			AppServices.PaneTerminalCanvasFactory = prevPaneCanvas;
		}
	}

	[Fact]
	public async Task Measured_cell_metrics_recompute_grid_and_reach_server()
	{
		var prevClient = AppServices.RexClientFactory;
		var prevEngine = AppServices.TerminalEngineFactory;
		var prevCanvas = AppServices.TerminalCanvasFactory;
		var prevPaneEngine = AppServices.PaneTerminalEngineFactory;
		var prevPaneCanvas = AppServices.PaneTerminalCanvasFactory;
		try
		{
			var (client, engine, controller, canvas) = await CreateController();
			using (controller)
			{
				await controller.ResizeToViewport(900, 400);
				Assert.Single(client.ResizeCalls);
				double approxCols = (int)Math.Floor(900 / controller.CellWidthPx);

				// After first paint, the canvas knows the real measured cell metrics.
				canvas.SetMeasured(9.0, 20.0);
				await Task.Delay(50);

				Assert.Equal(9.0, controller.CellWidthPx);
				Assert.Equal(20.0, controller.CellHeightPx);
				Assert.Equal((100, 20), engine.Resizes[^1]);
				Assert.Equal(2, client.ResizeCalls.Count);
				Assert.Equal((100, 20, 9, 20),
					(client.ResizeCalls[1].Cols, client.ResizeCalls[1].Rows,
					 client.ResizeCalls[1].CellW, client.ResizeCalls[1].CellH));
				Assert.NotEqual(approxCols, client.ResizeCalls[1].Cols);
			}
		}
		finally
		{
			RestoreFactories();
			AppServices.RexClientFactory = prevClient;
			AppServices.TerminalEngineFactory = prevEngine;
			AppServices.TerminalCanvasFactory = prevCanvas;
			AppServices.PaneTerminalEngineFactory = prevPaneEngine;
			AppServices.PaneTerminalCanvasFactory = prevPaneCanvas;
		}
	}
}
