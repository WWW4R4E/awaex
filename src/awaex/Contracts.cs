using System.Text.Json;
using System.Text.Json.Nodes;
using AwAUI.UI;
using awaex.Plugins;

namespace Awaex;

/// <summary>Shared contracts between the protocol layer, the terminal engine, and the UI.</summary>

public enum RexConnectionState
{
	Disconnected,
	Connecting,
	Connected,
	Reconnecting,
	Error,
}

public sealed record RexTerminalGridSize(int Columns, int Rows, int CellWidthPx, int CellHeightPx);

public sealed record RexTerminalColors(string? Foreground, string? Background, string? Cursor, string? Scheme);

/// <summary>One pane (Rex block) inside a window; used for the sidebar's pane chips.</summary>
public sealed record RexWindowPane(
	string Id,
	string? Label,
	string? Process,
	string? Cwd,
	string? Title,
	string? Status);

/// <summary>How a split divides its space: horizontally (before left / after right) or vertically (before top / after bottom).</summary>
public enum RexLayoutAxis
{
	Horizontal,
	Vertical,
}

public abstract record RexLayoutNode;
public sealed record RexPaneLayout(string BlockId) : RexLayoutNode;
public sealed record RexLayoutChild(double Share, RexLayoutNode Node);
public sealed record RexSplitLayout(
	RexLayoutAxis Axis,
	IReadOnlyList<RexLayoutChild> Children,
	string? SplitId = null) : RexLayoutNode;
public sealed record RexFloatInfo(
	string? LayerId,
	string? BlockId,
	double X,
	double Y,
	double W,
	double H,
	bool Minimized = false,
	int ZIndex = 0,
	RexLayoutNode? Layout = null,
	IReadOnlyList<string>? BlockIds = null)
{
	public IReadOnlyList<string> AllBlockIds =>
		BlockIds is { Count: > 0 } ids ? ids
		: BlockId is { Length: > 0 } id ? new[] { id }
		: Array.Empty<string>();
}
public sealed record RexWindowInfo(
	string Id,
	string Label,
	string? FocusedBlockId,
	string? Title = null,
	string? Cwd = null,
	string? Process = null,
	string? Status = null,
	string? Flavor = null,
	string? HostId = null,
	int BlockCount = 0,
	bool IsRemote = false,
	IReadOnlyList<RexWindowPane>? Panes = null,
	RexLayoutNode? Layout = null,
	string? ZoomedBlockId = null,
	bool Zoomed = false,
	IReadOnlyList<RexFloatInfo>? Floats = null,
	IReadOnlyList<RexProgramStatusRecord>? ProgramStatus = null);

public sealed record RexHostInfo(
	string Id,
	string Label,
	IReadOnlyList<string> Endpoints,
	string? HostId = null,
	string? Icon = null,
	string? Source = null);
public sealed record RexSessionEntryInfo(
	string Id,
	string Label,
	IReadOnlyList<RexWindowInfo>? Windows = null,
	string? ActiveWindowId = null);
public sealed record RexProgramStatusRecord(
	string? Id,
	string? App,
	string? EffectiveApp,
	string State,
	string? Kind,
	string? Title,
	string? Msg,
	int? Progress,
	string? UpdatedAt);
public sealed record RexActivityState(
	string? BlockId,
	string? WindowId,
	string? SessionId,
	IReadOnlyList<RexProgramStatusRecord> Records,
	string Tone,
	string? Brief);

public sealed record RexSessionInfo(
	string? Label,
	string? ActiveWindowId,
	IReadOnlyList<RexWindowInfo> Windows,
	IReadOnlyList<RexSessionEntryInfo>? Sessions = null,
	string? SessionId = null);

public sealed record TerminalCell(
	string Grapheme,
	byte FgR, byte FgG, byte FgB,
	byte BgR, byte BgG, byte BgB,
	bool Bold, bool Italic, bool Underline, bool Inverse, bool Wide, bool Spacer);

public sealed record TerminalSearchMatch(int Row, int StartCol, int EndCol, bool IsCurrent = false);
public sealed record TerminalSelectionSpan(int Row, int StartCol, int EndCol);

/// <summary>
/// One Kitty graphics placement on the terminal viewport (current animation frame).
/// Layer: 0 = below cell backgrounds, 1 = below text, 2 = above text.
/// Format matches libghostty's image format enum (0 RGB, 1 RGBA, 2 PNG, 3 GrayAlpha, 4 Gray).
/// <see cref="CellOffsetX"/> / <see cref="CellOffsetY"/> are the placement's sub-cell pixel
/// offsets from the top-left of its first cell (render-state CELL_OFFSET_X/Y, in terminal
/// cell pixels); the rendered destination is shrunk by the same offsets at the trailing edge.
/// </summary>
public sealed record TerminalImage(
	int Layer,
	int ViewportCol,
	int ViewportRow,
	int GridCols,
	int GridRows,
	int PixelWidth,
	int PixelHeight,
	int SourceX,
	int SourceY,
	int SourceWidth,
	int SourceHeight,
	uint ImageId,
	int Format,
	byte[] Pixels,
	int Generation = 0,
	bool Compressed = false,
	uint PlacementId = 0,
	float CellOffsetX = 0f,
	float CellOffsetY = 0f);

public sealed record TerminalFrame(
	IReadOnlyList<IReadOnlyList<TerminalCell>> Rows,
	int CursorX, int CursorY,
	bool CursorVisible,
	bool CursorBlinking,
	int ScrollbackRows,
	int TotalRows,
	string? DefaultBackgroundHex,
	string? DefaultForegroundHex,
	string? CursorColorHex,
	IReadOnlyList<TerminalSearchMatch>? SearchMatches = null,
	IReadOnlyList<TerminalImage>? Images = null,
	IReadOnlyList<TerminalSelectionSpan>? Selection = null);

/// <summary>Control + data channel client for one Rex Server terminal block.</summary>
public interface IRexSessionClient : IAsyncDisposable
{
	event Action<RexConnectionState, string>? StateChanged;
	event Action<string>? SessionTitleChanged;
	event Action<RexSessionInfo>? SessionViewChanged;
	event Action<RexTerminalGridSize>? GridSizeChanged;
	event Action<RexTerminalColors>? ColorsChanged;
	event Action<byte[]>? SnapshotReceived;
	event Action<byte[]>? VtDataReceived;
	event Action<int>? ChildExited;
	/// <summary>Service-level session list changed (session_created/destroyed/moved, attach_all).</summary>
	event Action<IReadOnlyList<RexSessionEntryInfo>>? SessionListChanged;
	/// <summary>Service-level host list changed (hosts.list/put/remove).</summary>
	event Action<IReadOnlyList<RexHostInfo>>? HostListChanged;
	/// <summary>OSC 7501 program status changed for a block/window.</summary>
	event Action<RexActivityState>? ActivityChanged;

	// ── Per-pane terminal streams (multi-pane) ──
	/// <summary>A GHOSTSNP snapshot arrived for a specific block's terminal stream.</summary>
	event Action<string, byte[]>? PaneSnapshotReceived;
	/// <summary>Live VT bytes arrived for a specific block's terminal stream.</summary>
	event Action<string, byte[]>? PaneVtDataReceived;
	/// <summary>Resize APC arrived for a specific block's terminal stream.</summary>
	event Action<string, RexTerminalGridSize>? PaneGridSizeChanged;
	/// <summary>Theme APC arrived for a specific block's terminal stream.</summary>
	event Action<string, RexTerminalColors>? PaneColorsChanged;
	/// <summary>The child process of a specific block exited.</summary>
	event Action<string, int>? PaneChildExited;

	/// <summary>Block whose terminal stream is currently bound (for frame caching).</summary>
	string? ActiveBlockId { get; }

	/// <param name="endpoint">unix:///path, ws://host:port or wss://host:port</param>
	Task ConnectAsync(string endpoint, CancellationToken ct = default);

	/// <summary>Send a key event through client.key so server Lua bindings see it first. e.g. "enter", "ctrl+c", "arrow_up", "A".</summary>
	Task SendKeyAsync(string key, CancellationToken ct = default);

	/// <summary>
	/// Send real typed text (from the OS text-input / IME channel). Single characters go through
	/// <c>client.key</c> so Lua bindings still see them; longer commits use the block's write method.
	/// </summary>
	Task SendTextAsync(string text, CancellationToken ct = default);

	/// <summary>Send a bracketed paste through block.event.</summary>
	Task SendPasteAsync(string text, CancellationToken ct = default);

	/// <summary>Send a bracketed paste to one block (used when right-clicking a non-focused pane).</summary>
	Task SendPasteToBlockAsync(string blockId, string text, CancellationToken ct = default) => SendPasteAsync(text, ct);

	/// <summary>Forward a terminal mouse event through block.event to the block's app.</summary>
	Task SendMouseAsync(string blockId, string action, string? button, IReadOnlyList<string>? buttons,
		string mods, int col, int row, CancellationToken ct = default) => Task.CompletedTask;

	/// <summary>Forward a terminal wheel event through block.event to the block's app.</summary>
	Task SendWheelAsync(string blockId, double deltaX, double deltaY, string deltaMode,
		string mods, int col, int row, CancellationToken ct = default) => Task.CompletedTask;

	/// <summary>Make a window active and re-point the terminal data stream at its focused block.</summary>
	Task<bool> FocusWindowAsync(string windowId, CancellationToken ct = default);

	/// <summary>Cycle the active window (session.focus_next_window / session.focus_previous_window).</summary>
	Task<bool> CycleWindowAsync(bool next, CancellationToken ct = default);

	/// <summary>Create a session (with one shell window) on the paired service and attach to it.</summary>
	Task<string?> CreateSessionAsync(CancellationToken ct = default);

	/// <summary>Create a window with one shell block. Returns the new window id.</summary>
	Task<string?> NewWindowAsync(CancellationToken ct = default);

	/// <summary>Create a window whose shell block starts <paramref name="shellPath"/> (null = default shell).</summary>
	Task<string?> NewWindowAsync(string? shellPath, CancellationToken ct = default) => NewWindowAsync(ct);

	/// <summary>Close a window; undoable keeps its blocks alive for client.undo_close.</summary>
	Task CloseWindowAsync(string windowId, bool destroyEmptySession = true, CancellationToken ct = default);

	/// <summary>Split the focused block horizontally (side by side) or vertically (stacked).</summary>
	Task NewSplitAsync(string direction, CancellationToken ct = default);

	/// <summary>Move focus to the nearest pane in a direction (left/right/up/down).</summary>
	Task FocusDirectionAsync(string direction, CancellationToken ct = default);

	/// <summary>Focus the next/previous pane in the active window (session.focus_next_pane / focus_previous_pane).</summary>
	Task<bool> FocusNextPaneAsync(bool previous = false, CancellationToken ct = default);

	/// <summary>Close one block (block.close); undoable keeps it for client.undo_close.</summary>
	Task CloseBlockAsync(string blockId, bool undoable = true, CancellationToken ct = default);

	/// <summary>Clear the terminal's screen and scrollback (com.superlogical.terminal.clear).</summary>
	Task ClearTerminalAsync(string blockId, CancellationToken ct = default);

	/// <summary>Reset the terminal to its starting state (com.superlogical.terminal.reset).</summary>
	Task ResetTerminalAsync(string blockId, CancellationToken ct = default);

	/// <summary>Focus one block (session.focus_block), making its window active and routing typing there.</summary>
	Task<bool> FocusBlockAsync(string blockId, CancellationToken ct = default);

	/// <summary>Move the divider between two blocks (session.resize_pane).</summary>
	Task<bool> ResizePaneAsync(string sessionId, string beforeBlockId, string afterBlockId, string direction, double ratio, CancellationToken ct = default);

	/// <summary>Zoom a block to fill its window, restore it, or toggle (session.zoom_block).</summary>
	Task<bool> ZoomBlockAsync(string? blockId = null, bool? zoom = null, CancellationToken ct = default);

	/// <summary>Swap the places of two blocks (session.swap_blocks).</summary>
	Task<bool> SwapBlocksAsync(string blockId, string otherBlockId, CancellationToken ct = default);

	/// <summary>Move a block into a new split beside an anchor block (session.move_block).</summary>
	Task<bool> MoveBlockAsync(string blockId, string anchorBlockId, string side, string direction, double ratio = 0.5, CancellationToken ct = default);

	// ── Floating layers (session.new_layer / float_block / resize_layer / set_layer_state / close_layer / raise_layer / lower_layer) ──
	/// <summary>Create a new floating layer with one shell block; returns the new layer id.</summary>
	Task<string?> NewLayerAsync(double x, double y, double w, double h, string? flavor = null, bool focus = true, CancellationToken ct = default);
	/// <summary>Move a tiled block into a new floating layer; returns the new layer id.</summary>
	Task<string?> FloatBlockAsync(string blockId, double x, double y, double w, double h, CancellationToken ct = default);
	/// <summary>Move or resize a floating layer (bounds are fractions of the window).</summary>
	Task<bool> ResizeLayerAsync(string layerId, double x, double y, double w, double h, CancellationToken ct = default);
	/// <summary>Minimize or restore a floating layer; optional focus raises and focuses it in the same change.</summary>
	Task<bool> SetLayerStateAsync(string layerId, bool minimized, bool focus = false, CancellationToken ct = default);
	/// <summary>Close a floating layer and every block in it.</summary>
	Task<bool> CloseLayerAsync(string layerId, CancellationToken ct = default);
	/// <summary>Raise a floating layer to the front (or just above another floating layer).</summary>
	Task<bool> RaiseLayerAsync(string layerId, string? relativeLayerId = null, CancellationToken ct = default);
	/// <summary>Lower a floating layer to the back (or just below another floating layer).</summary>
	Task<bool> LowerLayerAsync(string layerId, string? relativeLayerId = null, CancellationToken ct = default);

	/// <summary>Reopen the most recently closed pane/window/session.</summary>
	Task UndoCloseAsync(CancellationToken ct = default);

	/// <summary>Re-read session.view and publish an enriched window list.</summary>
	Task RefreshViewAsync(CancellationToken ct = default);

	Task SendFocusAsync(bool focused, CancellationToken ct = default);

	/// <summary>Claim block ownership and request a terminal grid size.</summary>
	Task ResizeAsync(int cols, int rows, int cellWidthPx, int cellHeightPx, CancellationToken ct = default);

	/// <summary>Claim ownership and request a grid size for a specific block (multi-pane).</summary>
	Task ResizeBlockAsync(string blockId, int cols, int rows, int cellWidthPx, int cellHeightPx, CancellationToken ct = default);

	/// <summary>Sync terminal default colors with the app theme.</summary>
	Task SetThemeAsync(bool dark, CancellationToken ct = default);

	/// <summary>Sync terminal default colors for a specific block (multi-pane).</summary>
	Task SetBlockThemeAsync(string blockId, bool dark, CancellationToken ct = default);

	// ── Sessions (objects on the connected service) ──
	Task<IReadOnlyList<RexSessionEntryInfo>> ListSessionsAsync(CancellationToken ct = default);
	Task<bool> SelectSessionAsync(string sessionId, CancellationToken ct = default);
	Task<bool> RenameSessionAsync(string sessionId, string label, CancellationToken ct = default);
	Task<bool> CloseSessionAsync(string sessionId, CancellationToken ct = default);

	// ── Hosts (multi-host management) ──
	Task<IReadOnlyList<RexHostInfo>> ListHostsAsync(CancellationToken ct = default);
	Task<bool> PutHostAsync(string? id, string label, IReadOnlyList<string> endpoints, CancellationToken ct = default);
	Task<bool> RemoveHostAsync(string id, CancellationToken ct = default);

	// ── Tabs / windows (multi-tab editing) ──
	Task<bool> RenameWindowAsync(string windowId, string label, CancellationToken ct = default);
	Task<bool> MoveWindowAsync(string windowId, string? beforeWindowId, CancellationToken ct = default);
	Task<bool> CloseOtherWindowsAsync(string keepWindowId, CancellationToken ct = default);

	// ── OSC 7501 program status ──
	Task<IReadOnlyList<RexProgramStatusRecord>> GetProgramStatusAsync(string blockId, CancellationToken ct = default);
	Task SubscribeActivityAsync(CancellationToken ct = default);

	// ── Client Lua / plugins (Rex server-side Lua) ──
	/// <summary>Load Lua scripts for this client (client.set_script); an empty list unloads them.</summary>
	Task<ClientScriptResult> SetScriptAsync(IReadOnlyList<ClientScript> scripts, CancellationToken ct = default);
	/// <summary>Fetch this client's merged bindings/actions (client.keymap).</summary>
	Task<ClientKeymapInfo> GetKeymapAsync(IReadOnlyList<ClientAction>? clientActions = null, CancellationToken ct = default);
	/// <summary>Run a configuration-file or block action as this client (client.action).</summary>
	Task PerformClientActionAsync(string action, string? sessionId = null, string? blockId = null, JsonObject? args = null, string? origin = null, CancellationToken ct = default);
	/// <summary>Answer a client_call_requested / client_perform_requested / client_prompt_requested event.</summary>
	Task ReplyClientCallAsync(string callId, JsonElement? result = null, string? errorCode = null, string? errorMessage = null, CancellationToken ct = default);
}

/// <summary>Local terminal emulator replica, implemented with libghostty-vt on desktop.</summary>
public interface ITerminalEngine : IDisposable
{
	/// <summary>Decode a GHOSTSNP snapshot. Returns trailing bytes that belong to the live VT stream.</summary>
	bool LoadSnapshot(ReadOnlySpan<byte> snapshotWithMagic, out byte[] trailingVt);

	void WriteVt(ReadOnlySpan<byte> bytes);
	void Resize(int cols, int rows);
	void ScrollBy(int deltaLines);
	void ScrollToTop();
	void ScrollToBottom();
	int Cols { get; }
	int Rows { get; }
	TerminalFrame CaptureFrame();

	// ── Find Bar search (libghostty-vt ghostty_search_*; covers scrollback) ──
	/// <summary>Set the search needle (null/empty clears it).</summary>
	void SetSearchNeedle(string? needle);
	/// <summary>Run the search to completion against the current terminal contents.</summary>
	void RunSearch();
	/// <summary>Select the next/previous match (scrolls the viewport when needed).</summary>
	bool SearchSelect(bool previous);
	int SearchTotalMatches { get; }
	/// <summary>Selected match index (newest→oldest), or -1 when nothing is selected.</summary>
	int SearchSelectedIndex { get; }

	// ── Search mode (regex / case-sensitive); default native behavior when both false ──
	void SetSearchMode(bool regex, bool caseSensitive) { }

	// ── Selection / copy ──
	void SelectAll() { }
	void ClearSelection() { }
	bool HasSelection => false;
	/// <summary>Set a viewport selection from inclusive start/end cell coordinates (row, col).</summary>
	void SetSelection(int startRow, int startCol, int endRow, int endCol, bool rectangle = false) { }
	/// <summary>Text of the current selection (screen + scrollback), or null when empty.</summary>
	string? GetSelectedText() => null;

	// ── Cell pixel metrics (for Kitty placement geometry) ──
	void SetCellPixelSize(double cellWidthPx, double cellHeightPx) { }

	// ── Terminal input modes (used to decide whether mouse events go to the app or local UI) ──
	/// <summary>True while the running program enabled any xterm mouse tracking mode (9/1000/1002/1003).</summary>
	bool IsMouseTrackingEnabled => false;
}

/// <summary>Custom-drawn terminal view provided by the platform head.</summary>
public interface ITerminalCanvas
{
	Node Element { get; }
	void UpdateFrame(TerminalFrame frame);
	void SetFont(string fontFamily, double fontSizePx, double lineHeightFactor);
	/// <summary>
	/// Apply shared (platform-independent) terminal appearance options to this canvas.
	/// Default no-op keeps headless/test implementations compatible.
	/// </summary>
	void SetAppearance(awaex.Settings.CommonSettings.TerminalOptions options) { }
	/// <summary>Request a paint-only invalidation (e.g. after backdrop/opacity changes).</summary>
	void InvalidatePaint() { }
	/// <summary>Briefly flash the current selection highlight as copy feedback.</summary>
	void FlashSelection() { }
	/// <summary>Actual cell width in px (0 when not measured yet).</summary>
	double CellWidthPx => 0;
	/// <summary>Actual cell height in px (0 when not measured yet).</summary>
	double CellHeightPx => 0;
	/// <summary>Raised when measured cell metrics change (first paint, font change, DPI change).</summary>
	event Action<double, double>? CellMetricsChanged
	{
		add { }
		remove { }
	}
}

/// <summary>Host-provided factories; assigned by each platform head.</summary>
public static class AppServices
{
	public static Func<IRexSessionClient>? RexClientFactory { get; set; }
	public static Func<ITerminalEngine>? TerminalEngineFactory { get; set; }
	public static Func<ITerminalCanvas>? TerminalCanvasFactory { get; set; }

	/// <summary>
	/// Optional per-pane engine factory (one independent engine per pane). When null,
	/// <see cref="TerminalEngineFactory"/> is used as a fallback (a host that shares one
	/// engine across panes must provide this to render more than one pane correctly).
	/// </summary>
	public static Func<ITerminalEngine>? PaneTerminalEngineFactory { get; set; }

	/// <summary>Optional per-pane canvas factory bound to the given engine.</summary>
	public static Func<ITerminalEngine, ITerminalCanvas>? PaneTerminalCanvasFactory { get; set; }

	/// <summary>Optional host system beep ("Bell", "Loading", "Attention", "Error", "Success").</summary>
	public static Action<string>? PlayNotificationSound { get; set; }

	/// <summary>Optional host callback for terminal-originated OSC 9 / OSC 777 notifications.</summary>
	public static Action<string, string>? ShowTerminalNotification { get; set; }
}
