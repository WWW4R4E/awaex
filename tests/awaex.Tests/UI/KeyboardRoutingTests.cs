using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AwAUI;
using AwAUI.Platform;
using AwAUI.UI;
using Awaex;
using Xunit;
using Awaex.Protocol;
using awaex.Settings;
using awaex.Shell.Services;
using awaex.Views.Workspace;

#pragma warning disable CS0067 // Fake client implements the full interface; unused events are expected.
namespace awaex.Tests;

public sealed class KeyboardRoutingTests
{
	internal sealed class FakeClient : IRexSessionClient
	{
		public string? SessionId { get; set; }
		public readonly List<(string BlockId, int Cols, int Rows, int CellW, int CellH)> ResizeCalls = new();
		public Func<string, int, int, int, int, Task>? ResizeBlockHandler;
		public int NewWindowCalls;
		public int SessionCalls;
		public int FocusWindowCalls;
		public int SplitCalls;
		public int KeyCalls;
		public int TextCalls;
		public int FocusBlockCalls;
		public int ZoomCalls;
		public int ResizeBlockCalls;
		public int SwapCalls;
		public int MoveCalls;
		public int FocusNextBlockCalls;
		public string? LastKey;

		public event Action<RexConnectionState, string>? StateChanged;
		public event Action<string>? SessionTitleChanged;
		public event Action<RexSessionInfo>? SessionViewChanged;
		public event Action<RexTerminalGridSize>? GridSizeChanged;
		public event Action<RexTerminalColors>? ColorsChanged;
		public event Action<byte[]>? SnapshotReceived;
		public event Action<byte[]>? VtDataReceived;
		public event Action<int>? ChildExited;
		public event Action<IReadOnlyList<RexSessionEntryInfo>>? SessionListChanged;
		public event Action<IReadOnlyList<RexHostInfo>>? HostListChanged;
		public event Action<RexActivityState>? ActivityChanged;
		public event Action<string, byte[]>? BlockSnapshotReceived;
		public event Action<string, byte[]>? BlockVtDataReceived;
		public event Action<string, RexTerminalGridSize>? BlockGridSizeChanged;
		public event Action<string, RexTerminalColors>? BlockColorsChanged;
		public event Action<string, int>? BlockChildExited;

		public string? ActiveBlockId => null;

		public Task ConnectAsync(string endpoint, CancellationToken ct = default) => Task.CompletedTask;
		public Task SendKeyAsync(string key, CancellationToken ct = default)
		{
			KeyCalls++;
			LastKey = key;
			return Task.CompletedTask;
		}
		public Task SendTextAsync(string text, CancellationToken ct = default) { TextCalls++; return Task.CompletedTask; }
		public Task SendPasteAsync(string text, CancellationToken ct = default) => Task.CompletedTask;
		public Task SendFocusAsync(bool focused, CancellationToken ct = default) => Task.CompletedTask;
		public Task<bool> FocusWindowAsync(string windowId, CancellationToken ct = default)
		{
			FocusWindowCalls++;
			return Task.FromResult(true);
		}
		public Task<bool> CycleWindowAsync(bool next, CancellationToken ct = default) => Task.FromResult(true);
		public Task<string?> CreateSessionAsync(CancellationToken ct = default)
		{
			SessionCalls++;
			return Task.FromResult<string?>("session:test");
		}
		public Task<string?> NewWindowAsync(CancellationToken ct = default)
		{
			NewWindowCalls++;
			return Task.FromResult<string?>("window:test");
		}
		public Task CloseWindowAsync(string windowId, bool destroyEmptySession = true, bool keepUndo = true, CancellationToken ct = default) => Task.CompletedTask;
		public Task NewSplitAsync(string direction, CancellationToken ct = default)
		{
			SplitCalls++;
			return Task.CompletedTask;
		}
		public Task FocusDirectionAsync(string direction, CancellationToken ct = default) => Task.CompletedTask;
		public Task<bool> FocusBlockAsync(string blockId, CancellationToken ct = default)
		{
			FocusBlockCalls++;
			return Task.FromResult(true);
		}
		public Task<bool> ResizeBlockAsync(string sessionId, string beforeBlockId, string afterBlockId,
			string direction, double ratio, CancellationToken ct = default)
		{
			ResizeBlockCalls++;
			return Task.FromResult(true);
		}
		public Task<bool> ZoomBlockAsync(string? blockId = null, bool? zoom = null, CancellationToken ct = default)
		{
			ZoomCalls++;
			return Task.FromResult(true);
		}
		public Task<bool> SwapBlocksAsync(string blockId, string otherBlockId, CancellationToken ct = default)
		{
			SwapCalls++;
			return Task.FromResult(true);
		}
		public Task<bool> MoveBlockAsync(string blockId, string anchorBlockId, string side, string direction,
			double ratio = 0.5, CancellationToken ct = default)
		{
			MoveCalls++;
			return Task.FromResult(true);
		}
		public Task<string?> NewLayerAsync(double x, double y, double w, double h, string? flavor = null,
			bool focus = true, CancellationToken ct = default) => Task.FromResult<string?>(null);
		public Task<string?> LayerBlockAsync(string blockId, double x, double y, double w, double h,
			CancellationToken ct = default) => Task.FromResult<string?>(null);
		public Task<bool> ResizeLayerAsync(string layerId, double x, double y, double w, double h,
			CancellationToken ct = default) => Task.FromResult(true);
		public Task<bool> SetLayerStateAsync(string layerId, bool minimized, bool focus = false,
			CancellationToken ct = default) => Task.FromResult(true);
		public Task<bool> CloseLayerAsync(string layerId, CancellationToken ct = default) => Task.FromResult(true);
		public Task<bool> RaiseLayerAsync(string layerId, string? relativeLayerId = null,
			CancellationToken ct = default) => Task.FromResult(true);
		public Task<bool> LowerLayerAsync(string layerId, string? relativeLayerId = null,
			CancellationToken ct = default) => Task.FromResult(true);
		public Task UndoCloseAsync(CancellationToken ct = default) => Task.CompletedTask;
		public Task RefreshViewAsync(CancellationToken ct = default) => Task.CompletedTask;
		public void PublishCurrentState() { }
		public Task ResizeAsync(int cols, int rows, int cw, int ch, CancellationToken ct = default) => Task.CompletedTask;
		public Task ResizeBlockAsync(string blockId, int cols, int rows, int cw, int ch, CancellationToken ct = default)
		{
			ResizeCalls.Add((blockId, cols, rows, cw, ch));
			return ResizeBlockHandler?.Invoke(blockId, cols, rows, cw, ch) ?? Task.CompletedTask;
		}
		public Task SetThemeAsync(bool dark, CancellationToken ct = default) => Task.CompletedTask;
		public Task SetBlockThemeAsync(string blockId, bool dark, CancellationToken ct = default) => Task.CompletedTask;
		public Task<IReadOnlyList<RexSessionEntryInfo>> ListSessionsAsync(CancellationToken ct = default) =>
			Task.FromResult<IReadOnlyList<RexSessionEntryInfo>>(Array.Empty<RexSessionEntryInfo>());
		public Task<bool> SelectSessionAsync(string id, CancellationToken ct = default) => Task.FromResult(true);
		public Task<bool> RenameSessionAsync(string id, string label, CancellationToken ct = default) => Task.FromResult(true);
		public Task<bool> CloseSessionAsync(string id, CancellationToken ct = default, bool keepUndo = true) => Task.FromResult(true);
		public Task<IReadOnlyList<RexHostInfo>> ListHostsAsync(CancellationToken ct = default) =>
			Task.FromResult<IReadOnlyList<RexHostInfo>>(Array.Empty<RexHostInfo>());
		public Task<bool> PutHostAsync(string? id, string label, IReadOnlyList<string> endpoints, CancellationToken ct = default) => Task.FromResult(true);
		public Task<bool> RemoveHostAsync(string id, CancellationToken ct = default) => Task.FromResult(true);
		public Task<bool> RenameWindowAsync(string id, string label, CancellationToken ct = default) => Task.FromResult(true);
		public Task<bool> MoveSessionAsync(string id, string? before, CancellationToken ct = default) => Task.FromResult(true);
		public Task<bool> MoveWindowAsync(string id, string? before, CancellationToken ct = default) => Task.FromResult(true);
		public Task<bool> MoveWindowAsync(string sessionId, string id, string? before, CancellationToken ct = default) => Task.FromResult(true);
		public Task<bool> CloseOtherWindowsAsync(string keep, CancellationToken ct = default) => Task.FromResult(true);
		public Task<IReadOnlyList<RexProgramStatusRecord>> GetProgramStatusAsync(string id, CancellationToken ct = default) =>
			Task.FromResult<IReadOnlyList<RexProgramStatusRecord>>(Array.Empty<RexProgramStatusRecord>());
		public Task SubscribeActivityAsync(CancellationToken ct = default) => Task.CompletedTask;
		public Task<bool> FocusNextBlockAsync(bool previous = false, CancellationToken ct = default)
		{
			FocusNextBlockCalls++;
			return Task.FromResult(true);
		}
		public Task CloseBlockAsync(string blockId, bool undoable = true, CancellationToken ct = default) => Task.CompletedTask;
		public Task ClearTerminalAsync(string blockId, CancellationToken ct = default) => Task.CompletedTask;
		public Task ResetTerminalAsync(string blockId, CancellationToken ct = default) => Task.CompletedTask;
		public Task<awaex.Plugins.ClientScriptResult> SetScriptAsync(IReadOnlyList<awaex.Plugins.ClientScript> scripts, CancellationToken ct = default) =>
			Task.FromResult(awaex.Plugins.ClientScriptResult.Empty);
		public Task<awaex.Plugins.ClientKeymapInfo> GetKeymapAsync(IReadOnlyList<awaex.Plugins.ClientAction>? clientActions = null, CancellationToken ct = default) =>
			Task.FromResult(awaex.Plugins.ClientKeymapInfo.Empty);
		public Task<IReadOnlyList<awaex.Plugins.ClientDiagnostic>> ServerConfigReloadAsync(CancellationToken ct = default) =>
			Task.FromResult<IReadOnlyList<awaex.Plugins.ClientDiagnostic>>(Array.Empty<awaex.Plugins.ClientDiagnostic>());
		public Task PerformClientActionAsync(string action, string? sessionId = null, string? blockId = null,
			System.Text.Json.Nodes.JsonObject? args = null, string? origin = null, CancellationToken ct = default) => Task.CompletedTask;
		public Task ReplyClientCallAsync(string callId, System.Text.Json.JsonElement? result = null,
			string? errorCode = null, string? errorMessage = null, CancellationToken ct = default) => Task.CompletedTask;
		public ValueTask DisposeAsync() => ValueTask.CompletedTask;

		public void RaiseView(RexSessionInfo info) => SessionViewChanged?.Invoke(info);
		public void RaiseBlockVt(string blockId, byte[] data) => BlockVtDataReceived?.Invoke(blockId, data);
		public void RaiseBlockGridSize(string blockId, RexTerminalGridSize size) => BlockGridSizeChanged?.Invoke(blockId, size);
		public void RaiseLegacyVt(byte[] data) => VtDataReceived?.Invoke(data);
	}

	internal sealed class RecordingEngine : ITerminalEngine
	{
		public readonly List<byte[]> Writes = new();
		public readonly List<(int Cols, int Rows)> Resizes = new();
		public int SelectAllCalls;
		public int ClearSelectionCalls;
		public int SetSelectionCalls;
		public int GetSelectedTextCalls;
		public int SearchSelectCalls;
		public int RunSearchCalls;
		public int SetSearchModeCalls;
		public bool RegexMode;
		public bool CaseSensitiveMode;
		public bool LastSearchPrevious;
		public string? SearchNeedle;
		public int SearchTotalOnRun;
		public int Total;
		public int Selected = -1;
		public string? SelectedText;
		public bool LastSetSelectionRectangle;
		public int LastSetSelectionStartRow, LastSetSelectionStartCol, LastSetSelectionEndRow, LastSetSelectionEndCol;
		private bool _hasSelection;

		public int Cols => 80;
		public int Rows => 24;
		public int SearchTotalMatches => Total;
		public int SearchSelectedIndex => Selected;
		public bool HasSelection => _hasSelection;
		public bool LoadSnapshot(ReadOnlySpan<byte> snapshotWithMagic, out byte[] trailingVt)
		{
			trailingVt = Array.Empty<byte>();
			return false;
		}
		public void WriteVt(ReadOnlySpan<byte> bytes) => Writes.Add(bytes.ToArray());
		public void Resize(int cols, int rows) => Resizes.Add((cols, rows));
		public void ScrollBy(int deltaLines) { }
		public void ScrollToTop() { }
		public void ScrollToBottom() { }
		public TerminalFrame CaptureFrame() => new(Array.Empty<IReadOnlyList<TerminalCell>>(), 0, 0, false, false, 0, 0, null, null, null);
		public void SetSearchNeedle(string? needle) { SearchNeedle = needle; }
		public void RunSearch()
		{
			RunSearchCalls++;
			if (string.IsNullOrEmpty(SearchNeedle))
			{
				Total = 0;
				Selected = -1;
			}
			else
			{
				Total = SearchTotalOnRun;
				Selected = -1;
			}
		}
		public bool SearchSelect(bool previous)
		{
			SearchSelectCalls++;
			LastSearchPrevious = previous;
			if (Total <= 0) return false;
			if (Selected < 0) Selected = previous ? Total - 1 : 0;
			else Selected = (Selected + (previous ? -1 : 1) + Total) % Total;
			return true;
		}
		public void SetSearchMode(bool regex, bool caseSensitive)
		{
			SetSearchModeCalls++;
			RegexMode = regex;
			CaseSensitiveMode = caseSensitive;
		}
		public void SelectAll()
		{
			SelectAllCalls++;
			_hasSelection = true;
			SelectedText = "all text";
		}
		public void ClearSelection()
		{
			ClearSelectionCalls++;
			_hasSelection = false;
		}
		public void SetSelection(int startRow, int startCol, int endRow, int endCol, bool rectangle = false)
		{
			SetSelectionCalls++;
			LastSetSelectionStartRow = startRow;
			LastSetSelectionStartCol = startCol;
			LastSetSelectionEndRow = endRow;
			LastSetSelectionEndCol = endCol;
			LastSetSelectionRectangle = rectangle;
			_hasSelection = true;
		}
		public string? GetSelectedText()
		{
			GetSelectedTextCalls++;
			return SelectedText;
		}
		public void Dispose() { }
	}

	internal sealed class NullCanvas : ITerminalCanvas
	{
		public Node Element { get; } = new TextNode(string.Empty);
		public void UpdateFrame(TerminalFrame frame) { }
		public void SetFont(string fontFamily, double fontSizePx, double lineHeightFactor) { }
	}

	private static RawKeyEvent Down(PhysicalKey key, KeyModifiers mods = KeyModifiers.None) =>
		new(RawKeyEventType.Down, key, mods, false, 0, TimeSpan.Zero);

	[Fact]
	public void CtrlShiftN_dispatches_NewSession()
	{
		var client = new FakeClient();
		var previous = AppServices.RexClientFactory;
		AppServices.RexClientFactory = () => client;
		try
		{
			var root = new UIRoot();
			root.Mount(TestViews.MainPage());
			root.RunFrame();
			root.Input.DispatchKey(Down(PhysicalKey.KeyN, KeyModifiers.Control | KeyModifiers.Shift));
			Assert.True(client.SessionCalls > 0, "Ctrl+Shift+N never reached IRexSessionClient.CreateSessionAsync");
		}
		finally { AppServices.RexClientFactory = previous; }
	}

	[Fact]
	public void CtrlShiftD_dispatches_NewSplit()
	{
		var client = new FakeClient();
		var previous = AppServices.RexClientFactory;
		AppServices.RexClientFactory = () => client;
		try
		{
			var root = new UIRoot();
			root.Mount(TestViews.MainPage());
			root.RunFrame();
			root.Input.DispatchKey(Down(PhysicalKey.KeyD, KeyModifiers.Control | KeyModifiers.Shift));
			Assert.True(client.SplitCalls > 0, "Ctrl+Shift+D never reached IRexSessionClient.NewSplitAsync");
		}
		finally { AppServices.RexClientFactory = previous; }
	}

	[Fact]
	public void CtrlAltZ_dispatches_ZoomBlock()
	{
		var client = new FakeClient();
		var previous = AppServices.RexClientFactory;
		AppServices.RexClientFactory = () => client;
		try
		{
			var root = new UIRoot();
			root.Mount(TestViews.MainPage());
			root.RunFrame();
			root.Input.DispatchKey(Down(PhysicalKey.KeyZ, KeyModifiers.Control | KeyModifiers.Alt));
			Assert.True(client.ZoomCalls > 0, "Ctrl+Alt+Z never reached IRexSessionClient.ZoomBlockAsync");
		}
		finally { AppServices.RexClientFactory = previous; }
	}

	[Fact]
	public void Shortcut_still_works_when_focus_moved_to_a_sidebar_button()
	{
		var client = new FakeClient();
		var previous = AppServices.RexClientFactory;
		AppServices.RexClientFactory = () => client;
		try
		{
			var root = new UIRoot();
			root.Mount(TestViews.MainPage());
			root.RunFrame();
			var button = Find(root.RootElement, e => e.Classes.Contains("inline-flex"));
			Assert.NotNull(button);
			button!.Focus();
			root.Input.DispatchKey(Down(PhysicalKey.KeyN, KeyModifiers.Control | KeyModifiers.Shift));
			Assert.True(client.SessionCalls > 0,
				"Shortcut was lost after focus moved out of the terminal host");
		}
		finally { AppServices.RexClientFactory = previous; }
	}

	private static Element? Find(Element element, Func<Element, bool> predicate)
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
	public void CtrlAltBracketRight_dispatches_FocusNextBlock()
	{
		var client = new FakeClient();
		var previous = AppServices.RexClientFactory;
		AppServices.RexClientFactory = () => client;
		try
		{
			var root = new UIRoot();
			root.Mount(TestViews.MainPage());
			root.RunFrame();
			root.Input.DispatchKey(Down(PhysicalKey.BracketRight, KeyModifiers.Control | KeyModifiers.Alt));
			Assert.True(client.FocusNextBlockCalls > 0, "Ctrl+Alt+] never reached FocusNextBlockAsync");
		}
		finally { AppServices.RexClientFactory = previous; }
	}

	[Fact]
	public void CtrlC_is_forwarded_to_client_key()
	{
		var client = new FakeClient();
		var previous = AppServices.RexClientFactory;
		var wasCompleted = HelloPage.IsCompleted();
		HelloPage.MarkCompleted();
		AppServices.RexClientFactory = () => client;
		try
		{
			var root = new UIRoot();
			root.Mount(TestViews.MainPage());
			root.RunFrame();
			root.Input.DispatchKey(Down(PhysicalKey.KeyC, KeyModifiers.Control));
			Assert.Equal("ctrl+c", client.LastKey);
		}
		finally
		{
			AppServices.RexClientFactory = previous;
			awaex.Settings.SettingsStore.SetBool(HelloPage.OnboardingCompletedKey, wasCompleted);
		}
	}

	[Fact]
	public async Task Duplicate_block_and_legacy_VT_delivery_is_written_only_once()
	{
		// Regression: RexSessionClient raises both BlockVtDataReceived and the legacy
		// VtDataReceived for the active block. RexDataClient emits escape sequences as
		// byte-split chunks (ESC, '[', rest), so writing every chunk twice turns ESC[
		// into ESC ESC [ [ and prints the rest of the sequence as literal text.
		var client = new FakeClient();
		var engine = new RecordingEngine();
		var prevClient = AppServices.RexClientFactory;
		var prevEngine = AppServices.TerminalEngineFactory;
		var prevCanvas = AppServices.TerminalCanvasFactory;
		var prevBlockEngine = AppServices.BlockTerminalEngineFactory;
		var prevBlockCanvas = AppServices.BlockTerminalCanvasFactory;
		AppServices.RexClientFactory = () => client;
		AppServices.TerminalEngineFactory = () => engine;
		AppServices.TerminalCanvasFactory = () => new NullCanvas();
		AppServices.BlockTerminalEngineFactory = () => new RecordingEngine();
		AppServices.BlockTerminalCanvasFactory = _ => new NullCanvas();
		try
		{
			using var controller = new SessionController(AppPreferences.Load());
			await controller.ConnectAsync("unix:///test");
			var layout = new RexSplitLayout(RexLayoutAxis.Horizontal,
				new[] { new RexLayoutChild(1, new RexBlockLayout("block:b1")) });
			var win = new RexWindowInfo("w1", "Window", "block:b1", Layout: layout,
				Blocks: new[] { new RexWindowBlock("block:b1", "shell", null, null, null, null) });
			client.RaiseView(new RexSessionInfo("S", null, new[] { win },
				Array.Empty<RexSessionEntryInfo>(), "session:s1")
			{ ActiveWindowId = "w1" });

			var chunks = new[]
			{
				new byte[] { 0x1B },
				new byte[] { (byte)'[' },
				Encoding.UTF8.GetBytes("?2004h"),
			};
			foreach (var chunk in chunks)
			{
				client.RaiseBlockVt("block:b1", chunk);
				client.RaiseLegacyVt(chunk);
			}

			var written = engine.Writes.SelectMany(b => b).ToArray();
			var expected = chunks.SelectMany(b => b).ToArray();
			Assert.Equal(expected, written);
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

	[Fact]
	public void Block_selectAll_invokes_engine_and_copy_reads_engine_selection()
	{
		var client = new FakeClient();
		var engine = new RecordingEngine();
		var prevClient = AppServices.RexClientFactory;
		var prevEngine = AppServices.TerminalEngineFactory;
		var prevCanvas = AppServices.TerminalCanvasFactory;
		AppServices.RexClientFactory = () => client;
		AppServices.TerminalEngineFactory = () => engine;
		AppServices.TerminalCanvasFactory = () => new NullCanvas();
		try
		{
			var root = new UIRoot();
			root.Mount(TestViews.MainPage());
			root.RunFrame();

			root.Input.DispatchKey(Down(PhysicalKey.KeyA, KeyModifiers.Control | KeyModifiers.Shift));
			Assert.Equal(1, engine.SelectAllCalls);
			Assert.True(engine.HasSelection);

			engine.SelectedText = "engine selection";
			root.Input.DispatchKey(Down(PhysicalKey.KeyC, KeyModifiers.Control | KeyModifiers.Shift));
			Assert.True(engine.GetSelectedTextCalls > 0,
				"block.copy must prefer the terminal engine selection over DOM selection");
		}
		finally
		{
			AppServices.RexClientFactory = prevClient;
			AppServices.TerminalEngineFactory = prevEngine;
			AppServices.TerminalCanvasFactory = prevCanvas;
		}
	}

	[Fact]
	public void SessionController_selection_wrappers_forward_to_primary_engine()
	{
		var client = new FakeClient();
		var engine = new RecordingEngine();
		var prevClient = AppServices.RexClientFactory;
		var prevEngine = AppServices.TerminalEngineFactory;
		var prevCanvas = AppServices.TerminalCanvasFactory;
		AppServices.RexClientFactory = () => client;
		AppServices.TerminalEngineFactory = () => engine;
		AppServices.TerminalCanvasFactory = () => new NullCanvas();
		try
		{
			using var controller = new SessionController(AppPreferences.Load());
			Assert.False(controller.HasSelection);
			controller.SelectAll();
			Assert.Equal(1, engine.SelectAllCalls);
			Assert.True(controller.HasSelection);

			engine.SelectedText = "copied";
			Assert.Equal("copied", controller.GetSelectedText());

			controller.SetSelection(1, 2, 3, 4);
			Assert.Equal(1, engine.SetSelectionCalls);
			Assert.Equal((1, 2, 3, 4), (engine.LastSetSelectionStartRow, engine.LastSetSelectionStartCol,
				engine.LastSetSelectionEndRow, engine.LastSetSelectionEndCol));

			controller.ClearSelection();
			Assert.Equal(1, engine.ClearSelectionCalls);
			Assert.False(controller.HasSelection);
		}
		finally
		{
			AppServices.RexClientFactory = prevClient;
			AppServices.TerminalEngineFactory = prevEngine;
			AppServices.TerminalCanvasFactory = prevCanvas;
		}
	}

	[Fact]
	public void MainPage_find_auto_selects_first_match_and_f3_works_when_closed()
	{
		var client = new FakeClient();
		var engine = new RecordingEngine { SearchTotalOnRun = 3 };
		var prevClient = AppServices.RexClientFactory;
		var prevEngine = AppServices.TerminalEngineFactory;
		var prevCanvas = AppServices.TerminalCanvasFactory;
		AppServices.RexClientFactory = () => client;
		AppServices.TerminalEngineFactory = () => engine;
		AppServices.TerminalCanvasFactory = () => new NullCanvas();
		try
		{
			var root = new UIRoot();
			root.Mount(TestViews.MainPage());
			root.RunFrame();

			root.Input.DispatchKey(Down(PhysicalKey.KeyF, KeyModifiers.Control | KeyModifiers.Shift));
			root.RunFrame();
			Assert.NotNull(Find(root.RootElement, e => e.Classes.Contains("awaex-findbar")));

			root.Input.DispatchTextInput("needle");
			root.RunFrame();
			Assert.Equal("needle", engine.SearchNeedle);
			Assert.True(engine.RunSearchCalls > 0);
			Assert.True(engine.SearchSelectCalls > 0, "query change should auto-select the first match");
			Assert.Equal(0, engine.SearchSelectedIndex);
			Assert.Contains("1/3", root.RootElement.TextContent);

			// Escape closes and clears the search needle.
			root.Input.DispatchKey(Down(PhysicalKey.Escape));
			root.RunFrame();
			Assert.Null(Find(root.RootElement, e => e.Classes.Contains("awaex-findbar")));
			Assert.Null(engine.SearchNeedle);

			// F3 with Find Bar closed and a retained query re-runs and steps.
			int selectsBefore = engine.SearchSelectCalls;
			root.Input.DispatchKey(Down(PhysicalKey.F3));
			Assert.Equal("needle", engine.SearchNeedle);
			Assert.True(engine.SearchSelectCalls > selectsBefore);
			Assert.Null(Find(root.RootElement, e => e.Classes.Contains("awaex-findbar")));
		}
		finally
		{
			AppServices.RexClientFactory = prevClient;
			AppServices.TerminalEngineFactory = prevEngine;
			AppServices.TerminalCanvasFactory = prevCanvas;
		}
	}
}

