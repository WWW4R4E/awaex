using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using AwAUI.Platform;
using AwAUI.UI;
using awaex.Plugins;
using awaex.Settings;
using Awaex;

namespace awaex.Pages;

/// <summary>One terminal pane: its block id, local engine/canvas replica and placed rect.</summary>
public sealed class TerminalPane
{
	internal TerminalPane(string blockId, ITerminalEngine engine, ITerminalCanvas canvas, bool ownsEngine)
	{
		BlockId = blockId;
		Engine = engine;
		Canvas = canvas;
		OwnsEngine = ownsEngine;
	}

	public string BlockId { get; }
	public ITerminalEngine Engine { get; }
	public ITerminalCanvas Canvas { get; }

	/// <summary>Grid size last requested from / reported by the server.</summary>
	public int Cols { get; internal set; }
	public int Rows { get; internal set; }

	/// <summary>Grid size last requested by layout (used to suppress resize echoes).</summary>
	public int RequestedCols { get; internal set; }
	public int RequestedRows { get; internal set; }

	public TerminalFrame? LastFrame { get; internal set; }
	public RexTerminalColors? Colors { get; internal set; }

	/// <summary>Rectangle inside the terminal host, in pixels.</summary>
	public PaneRect Rect { get; internal set; }

	/// <summary>Floating layer owning this pane, or null for a tiled pane.</summary>
	public RexFloatInfo? Float { get; internal set; }
	public bool IsFloat => Float is not null;

	public bool Visible { get; internal set; } = true;
	public bool IsFocused { get; internal set; }

	internal bool OwnsEngine { get; }
	internal bool IsPrimary { get; set; }
	internal bool ThemeSent { get; set; }
}

/// <summary>Latest-wins server resize target for one pane (or empty key for the primary fallback).</summary>
readonly record struct GridTarget(int Cols, int Rows, int CellWidthPx, int CellHeightPx);

/// <summary>
/// Owns one Rex session client, the local terminal engine replicas and custom-drawn canvases
/// (one per pane). High-frequency VT/snapshot callbacks are coalesced onto the UI dispatcher;
/// no <see cref="State{T}"/> is ever written from a protocol callback.
/// </summary>
public sealed class SessionController : IDisposable
{
	readonly Action<Action>? _postToUi;
	readonly Action<Action>? _postDeferredToUi;
	readonly Dictionary<string, TerminalFrame> _frameCache = new(StringComparer.Ordinal);
	readonly Dictionary<string, TerminalPane> _paneById = new(StringComparer.Ordinal);
	readonly List<TerminalPane> _paneList = new();
	IReadOnlyList<DividerRect> _dividers = Array.Empty<DividerRect>();
	readonly object _gate = new();
	readonly object _resizeSendGate = new();
	/// <summary>One in-flight com.superlogical.terminal.resize per pane, plus the latest desired size.</summary>
	readonly Dictionary<string, GridTarget> _resizeInFlight = new(StringComparer.Ordinal);
	readonly Dictionary<string, GridTarget> _resizePending = new(StringComparer.Ordinal);
	readonly Queue<WorkItem> _pending = new();
	bool _flushPosted;
	bool _disposed;
	bool _paneEventsSeen;
	long _lastBellAtMs;
	bool _primaryAssigned;
	string _lastLayoutSignature = string.Empty;

	readonly ITerminalEngine? _primaryEngine;
	readonly ITerminalCanvas? _primaryCanvas;

	RexLayoutNode? _layout;
	IReadOnlyList<RexFloatInfo> _floats = Array.Empty<RexFloatInfo>();
	string? _zoomedBlockId;
	string? _focusedBlockId;
	double _viewportWidth;
	double _viewportHeight;

	int _requestedCols;
	int _requestedRows;
	double _requestedCellWidthPx;
	double _requestedCellHeightPx;
	bool _themeSent;

	public SessionController(AppPreferences preferences, Action<Action>? postToUi = null,
		Action<Action>? postDeferredToUi = null)
	{
		_postToUi = postToUi;
		// Canvas cell metrics are measured during Paint; always defer the resulting resize
		// so it never re-enters the paint pass.
		_postDeferredToUi = postDeferredToUi ?? postToUi;
		Options = CommonSettings.ReadTerminalOptions();
		FontFamily = preferences.FontFamily;
		FontSizePx = preferences.FontSizePx;
		LineHeight = preferences.LineHeight;
		Dark = preferences.Dark;
		Endpoint = preferences.Endpoint;
		CellWidthPx = ComputeCellWidth(FontSizePx);
		CellHeightPx = ComputeCellHeight(FontSizePx, LineHeight);

		Client = AppServices.RexClientFactory?.Invoke();
		_primaryEngine = AppServices.TerminalEngineFactory?.Invoke();
		_primaryCanvas = AppServices.TerminalCanvasFactory?.Invoke();

		_primaryCanvas?.SetFont(FontFamily, FontSizePx, LineHeight);
		_primaryCanvas?.SetAppearance(Options);
		if (_primaryCanvas is not null)
			_primaryCanvas.CellMetricsChanged += OnCanvasCellMetricsChanged;

		if (Client is not null)
		{
			Client.StateChanged += OnClientStateChanged;
			Client.SessionTitleChanged += OnClientTitleChanged;
			Client.SessionViewChanged += OnClientViewChanged;
			Client.GridSizeChanged += OnClientGridSizeChanged;
			Client.ColorsChanged += OnClientColorsChanged;
			Client.SnapshotReceived += OnClientSnapshotReceived;
			Client.VtDataReceived += OnClientVtDataReceived;
			Client.ChildExited += OnClientChildExited;
			Client.SessionListChanged += OnClientSessionListChanged;
			Client.HostListChanged += OnClientHostListChanged;
			Client.ActivityChanged += OnClientActivityChanged;
			Client.PaneSnapshotReceived += OnClientPaneSnapshotReceived;
			Client.PaneVtDataReceived += OnClientPaneVtDataReceived;
			Client.PaneGridSizeChanged += OnClientPaneGridSizeChanged;
			Client.PaneColorsChanged += OnClientPaneColorsChanged;
			Client.PaneChildExited += OnClientPaneChildExited;
		}

		if (!IsReady)
			EmitState(RexConnectionState.Error, "终端组件未就绪：缺少平台客户端 / 引擎 / 画布工厂");
	}

	public IRexSessionClient? Client { get; }
	public ITerminalEngine? Engine => _primaryEngine;
	public ITerminalCanvas? Canvas => _primaryCanvas;
	public bool IsReady => Client is not null && _primaryEngine is not null && _primaryCanvas is not null;

	public RexConnectionState State { get; private set; } = RexConnectionState.Disconnected;
	public string StatusMessage { get; private set; } = "未连接";
	public string? SessionTitle { get; private set; }
	public string? CurrentSessionId { get; private set; }
	public RexTerminalColors? Colors { get; private set; }
	public string? Endpoint { get; private set; }
	public string FontFamily { get; private set; }
	public double FontSizePx { get; private set; }
	public double LineHeight { get; private set; }
	/// <summary>Snapshot of the shared (platform-independent) terminal / app settings.</summary>
	public CommonSettings.TerminalOptions Options { get; private set; }
	public bool Dark { get; private set; }
	public int Cols { get; private set; } = 120;
	public int Rows { get; private set; } = 32;
	public double CellWidthPx { get; private set; }
	public double CellHeightPx { get; private set; }

	/// <summary>Panes of the active window in layout order (empty until a view arrives).</summary>
	public IReadOnlyList<TerminalPane> Panes => _paneList.ToArray();

	/// <summary>Draggable dividers of the active tiled layout (empty when zoomed).</summary>
	public IReadOnlyList<DividerRect> Dividers => _dividers;

	/// <summary>Floating layers of the active window, in back→front order.</summary>
	public IReadOnlyList<RexFloatInfo> Floats => _floats;

	public TerminalPane? GetPane(string blockId) => FindPane(blockId);

	public string? FocusedBlockId => _focusedBlockId;
	public string? ZoomedBlockId => _zoomedBlockId;
	public RexLayoutNode? Layout => _layout;

	public event Action<RexConnectionState, string>? StateChanged;
	public event Action<string>? TitleChanged;
	public event Action<RexSessionInfo>? ViewChanged;
	public event Action<int, int, double, double>? GridChanged;
	public event Action<RexTerminalColors>? ColorsChanged;
	public event Action<IReadOnlyList<RexSessionEntryInfo>>? SessionListChanged;
	public event Action<IReadOnlyList<RexHostInfo>>? HostListChanged;
	public event Action<RexActivityState>? ActivityChanged;
	/// <summary>Raised on the UI thread when panes, rects, focus or zoom change.</summary>
	public event Action? PanesChanged;
	/// <summary>Raised on the UI thread after a terminal frame has been painted (cursor/IME tracking).</summary>
	public event Action? TerminalFramePainted;

	public static double ComputeCellWidth(double fontSizePx) => Math.Max(4.0, fontSizePx * 0.6);
	public static double ComputeCellHeight(double fontSizePx, double lineHeight) =>
		Math.Max(6.0, fontSizePx * lineHeight);

	public async Task ConnectAsync(string endpoint, CancellationToken ct = default)
	{
		if (_disposed) return;
		Endpoint = endpoint;
		if (!IsReady)
		{
			EmitState(RexConnectionState.Error, "终端组件未就绪：缺少平台工厂");
			return;
		}

		EmitState(RexConnectionState.Connecting, $"正在连接 {endpoint} ...");
		_themeSent = false;
		try
		{
			await Client!.ConnectAsync(endpoint, ct).ConfigureAwait(false);
		}
		catch (OperationCanceledException)
		{
			EmitState(RexConnectionState.Disconnected, "连接已取消");
		}
		catch (Exception ex)
		{
			EmitState(RexConnectionState.Error, ex.Message);
		}
	}

	public Task SendKeyAsync(string key, CancellationToken ct = default) =>
		Client is null || string.IsNullOrEmpty(key) || _disposed
			? Task.CompletedTask
			: SafeClientCall(c => c.SendKeyAsync(key, ct));

	public Task SendTextAsync(string text, CancellationToken ct = default) =>
		Client is null || string.IsNullOrEmpty(text) || _disposed
			? Task.CompletedTask
			: SafeClientCall(c => c.SendTextAsync(text, ct));

	public Task SendPasteAsync(string text, CancellationToken ct = default) =>
		Client is null || string.IsNullOrEmpty(text) || _disposed
			? Task.CompletedTask
			: SafeClientCall(c => c.SendPasteAsync(text, ct));

	public Task SendPasteToBlockAsync(string blockId, string text, CancellationToken ct = default) =>
		Client is null || string.IsNullOrEmpty(text) || _disposed
			? Task.CompletedTask
			: SafeClientCall(c => c.SendPasteToBlockAsync(blockId, text, ct));

	public Task SendMouseAsync(string blockId, string action, string? button, IReadOnlyList<string>? buttons,
		string mods, int col, int row, CancellationToken ct = default) =>
		Client is null || _disposed
			? Task.CompletedTask
			: SafeClientCall(c => c.SendMouseAsync(blockId, action, button, buttons, mods, col, row, ct));

	public Task SendWheelAsync(string blockId, double deltaX, double deltaY, string deltaMode,
		string mods, int col, int row, CancellationToken ct = default) =>
		Client is null || _disposed
			? Task.CompletedTask
			: SafeClientCall(c => c.SendWheelAsync(blockId, deltaX, deltaY, deltaMode, mods, col, row, ct));

	public Task<bool> FocusWindowAsync(string windowId, CancellationToken ct = default) =>
		SafeClientCall(c => c.FocusWindowAsync(windowId, ct), false);

	/// <summary>Switches to another session first (when needed) and then focuses one of its windows.</summary>
	public async Task<bool> FocusWindowInSessionAsync(string sessionId, string windowId, CancellationToken ct = default)
	{
		if (string.IsNullOrEmpty(windowId)) return false;
		if (!string.IsNullOrEmpty(sessionId) && !string.Equals(sessionId, CurrentSessionId, StringComparison.Ordinal))
		{
			if (!await SelectSessionAsync(sessionId, ct).ConfigureAwait(false)) return false;
		}
		return await FocusWindowAsync(windowId, ct).ConfigureAwait(false);
	}

	public Task<bool> CycleWindowAsync(bool next, CancellationToken ct = default) =>
		SafeClientCall(c => c.CycleWindowAsync(next, ct), false);

	public Task<string?> CreateSessionAsync(CancellationToken ct = default) =>
		SafeClientCall(c => c.CreateSessionAsync(ct), (string?)null);

	public Task<string?> NewWindowAsync(CancellationToken ct = default) =>
		SafeClientCall(c => c.NewWindowAsync(ct), (string?)null);

	public Task<string?> NewWindowAsync(string? shellPath, CancellationToken ct = default) =>
		SafeClientCall(c => c.NewWindowAsync(shellPath, ct), (string?)null);

	public Task CloseWindowAsync(string windowId, bool destroyEmptySession = true, CancellationToken ct = default) =>
		SafeClientCall(c => c.CloseWindowAsync(windowId, destroyEmptySession, ct));

	public Task NewSplitAsync(string direction, CancellationToken ct = default) =>
		SafeClientCall(c => c.NewSplitAsync(direction, ct));

	public Task FocusDirectionAsync(string direction, CancellationToken ct = default) =>
		SafeClientCall(c => c.FocusDirectionAsync(direction, ct));

	public Task<bool> FocusNextPaneAsync(bool previous = false, CancellationToken ct = default) =>
		SafeClientCall(c => c.FocusNextPaneAsync(previous, ct), false);

	public Task CloseBlockAsync(string blockId, bool undoable = true, CancellationToken ct = default) =>
		SafeClientCall(c => c.CloseBlockAsync(blockId, undoable, ct));

	public Task ClearTerminalAsync(string blockId, CancellationToken ct = default) =>
		SafeClientCall(c => c.ClearTerminalAsync(blockId, ct));

	public Task ResetTerminalAsync(string blockId, CancellationToken ct = default) =>
		SafeClientCall(c => c.ResetTerminalAsync(blockId, ct));

	/// <summary>Scrolls the focused pane to the top of its scrollback and repaints.</summary>
	public void ScrollToTop()
	{
		if (_disposed) return;
		var pane = FindFocusedPane();
		if (pane is not null)
		{
			try { pane.Engine.ScrollToTop(); PaintPane(pane); } catch { }
			return;
		}
		if (_primaryEngine is null || _primaryCanvas is null) return;
		try { _primaryEngine.ScrollToTop(); PaintCurrentFrame(); } catch { }
	}

	/// <summary>Scrolls the focused pane to the bottom of its scrollback and repaints.</summary>
	public void ScrollToBottom()
	{
		if (_disposed) return;
		var pane = FindFocusedPane();
		if (pane is not null)
		{
			try { pane.Engine.ScrollToBottom(); PaintPane(pane); } catch { }
			return;
		}
		if (_primaryEngine is null || _primaryCanvas is null) return;
		try { _primaryEngine.ScrollToBottom(); PaintCurrentFrame(); } catch { }
	}

	/// <summary>Focus a pane locally right away and tell the server (session.focus_block).</summary>
	public Task<bool> FocusPaneAsync(string blockId, CancellationToken ct = default)
	{
		if (string.IsNullOrEmpty(blockId)) return Task.FromResult(false);
		if (!string.Equals(_focusedBlockId, blockId, StringComparison.Ordinal))
		{
			_focusedBlockId = blockId;
			UpdateFocusFlags();
			RaisePanesChanged();
		}
		return SafeClientCall(c => c.FocusBlockAsync(blockId, ct), false);
	}

	/// <summary>Alias for <see cref="FocusPaneAsync"/>.</summary>
	public Task<bool> FocusBlockAsync(string blockId, CancellationToken ct = default) => FocusPaneAsync(blockId, ct);

	public Task<bool> ResizePaneAsync(string beforeBlockId, string afterBlockId, string direction,
		double ratio, CancellationToken ct = default)
	{
		if (string.IsNullOrEmpty(beforeBlockId) || string.IsNullOrEmpty(afterBlockId)) return Task.FromResult(false);
		var sid = CurrentSessionId ?? string.Empty;
		return SafeClientCall(c => c.ResizePaneAsync(sid, beforeBlockId, afterBlockId, direction, ratio, ct), false);
	}

	public Task<bool> ZoomBlockAsync(string? blockId = null, bool? zoom = null, CancellationToken ct = default) =>
		SafeClientCall(c => c.ZoomBlockAsync(blockId, zoom, ct), false);

	public Task<bool> SwapBlocksAsync(string blockId, string otherBlockId, CancellationToken ct = default) =>
		SafeClientCall(c => c.SwapBlocksAsync(blockId, otherBlockId, ct), false);

	public Task<bool> MoveBlockAsync(string blockId, string anchorBlockId, string side, string direction,
		double ratio = 0.5, CancellationToken ct = default) =>
		SafeClientCall(c => c.MoveBlockAsync(blockId, anchorBlockId, side, direction, ratio, ct), false);

	// ── Floating layers ──

	public Task<string?> NewLayerAsync(double x, double y, double w, double h, string? flavor = null,
		bool focus = true, CancellationToken ct = default) =>
		SafeClientCall(c => c.NewLayerAsync(x, y, w, h, flavor, focus, ct), (string?)null);

	public Task<string?> FloatBlockAsync(string blockId, double x, double y, double w, double h,
		CancellationToken ct = default) =>
		SafeClientCall(c => c.FloatBlockAsync(blockId, x, y, w, h, ct), (string?)null);

	public Task<bool> ResizeLayerAsync(string layerId, double x, double y, double w, double h,
		CancellationToken ct = default) =>
		SafeClientCall(c => c.ResizeLayerAsync(layerId, x, y, w, h, ct), false);

	public Task<bool> SetLayerStateAsync(string layerId, bool minimized, bool focus = false,
		CancellationToken ct = default) =>
		SafeClientCall(c => c.SetLayerStateAsync(layerId, minimized, focus, ct), false);

	public Task<bool> CloseLayerAsync(string layerId, CancellationToken ct = default) =>
		SafeClientCall(c => c.CloseLayerAsync(layerId, ct), false);

	public Task<bool> RaiseLayerAsync(string layerId, string? relativeLayerId = null, CancellationToken ct = default) =>
		SafeClientCall(c => c.RaiseLayerAsync(layerId, relativeLayerId, ct), false);

	public Task<bool> LowerLayerAsync(string layerId, string? relativeLayerId = null, CancellationToken ct = default) =>
		SafeClientCall(c => c.LowerLayerAsync(layerId, relativeLayerId, ct), false);

	/// <summary>Raises a floating layer, then focuses its block (single ordered change flow).</summary>
	public async Task<bool> FocusFloatPaneAsync(string blockId, string? layerId, CancellationToken ct = default)
	{
		if (!string.IsNullOrEmpty(layerId))
			await RaiseLayerAsync(layerId!, null, ct).ConfigureAwait(false);
		return await FocusPaneAsync(blockId, ct).ConfigureAwait(false);
	}

	/// <summary>
	/// Evenly redistributes every split in the active tiled layout via session.resize_pane.
	/// Returns true when all needed calls succeeded (or the layout was already balanced).
	/// </summary>
	public async Task<bool> BalancePanesAsync(CancellationToken ct = default)
	{
		if (_disposed || _layout is null) return false;
		var ops = PaneLayout.ComputeBalance(_layout);
		if (ops.Count == 0) return true;
		foreach (var op in ops)
		{
			bool ok = await ResizePaneAsync(op.BeforeBlockId, op.AfterBlockId, op.Direction, op.Ratio, ct)
				.ConfigureAwait(false);
			if (!ok) return false;
		}
		return true;
	}

	public Task UndoCloseAsync(CancellationToken ct = default) =>
		SafeClientCall(c => c.UndoCloseAsync(ct));

	public Task RefreshViewAsync(CancellationToken ct = default) =>
		SafeClientCall(c => c.RefreshViewAsync(ct));

	public Task<IReadOnlyList<RexSessionEntryInfo>> ListSessionsAsync(CancellationToken ct = default) =>
		SafeClientCall(c => c.ListSessionsAsync(ct), Array.Empty<RexSessionEntryInfo>());

	public Task<bool> SelectSessionAsync(string sessionId, CancellationToken ct = default) =>
		SafeClientCall(c => c.SelectSessionAsync(sessionId, ct), false);

	public Task<bool> RenameSessionAsync(string sessionId, string label, CancellationToken ct = default) =>
		SafeClientCall(c => c.RenameSessionAsync(sessionId, label, ct), false);

	public Task<bool> CloseSessionAsync(string sessionId, CancellationToken ct = default) =>
		SafeClientCall(c => c.CloseSessionAsync(sessionId, ct), false);

	public Task<IReadOnlyList<RexHostInfo>> ListHostsAsync(CancellationToken ct = default) =>
		SafeClientCall(c => c.ListHostsAsync(ct), Array.Empty<RexHostInfo>());

	public Task<bool> PutHostAsync(string? id, string label, IReadOnlyList<string> endpoints, CancellationToken ct = default) =>
		SafeClientCall(c => c.PutHostAsync(id, label, endpoints, ct), false);

	public Task<bool> RemoveHostAsync(string id, CancellationToken ct = default) =>
		SafeClientCall(c => c.RemoveHostAsync(id, ct), false);

	// ── Local Rex server management (server.status / version / stop / tailscale) ──

	public async Task<RexServerStatus?> RefreshServerAsync(CancellationToken ct = default)
	{
		if (Client is not IRexServerControl server || _disposed) return ServerCatalog.Status;
		try
		{
			await server.ServerStatusAsync(ct).ConfigureAwait(false);
			await server.ServerVersionAsync(ct).ConfigureAwait(false);
		}
		catch (Exception ex)
		{
			ServerCatalog.PublishConnection(State, Endpoint, ex.Message);
		}
		return ServerCatalog.Status;
	}

	public async Task<string> StopServerAsync(CancellationToken ct = default)
	{
		if (Client is not IRexServerControl server || _disposed)
			return "Server control is unavailable.";
		try
		{
			await server.ServerStopAsync(ifIdle: false, ct).ConfigureAwait(false);
			ServerCatalog.MarkStopped();
			return "Server stopped.";
		}
		catch (Exception ex) { return ex.Message; }
	}

	public async Task<string> TailscaleSignInAsync(CancellationToken ct = default)
	{
		if (Client is not IRexServerControl server || _disposed)
			return "Server control is unavailable.";
		try
		{
			await server.ServerStatusAsync(ct).ConfigureAwait(false);
			if (ServerCatalog.Status?.Tailscale is null)
				return "Built-in Tailscale is not supported by this server.";
			if (ServerCatalog.Status.Tailscale.State == "disabled")
				await server.TailscaleEnableAsync(allowTailnetMembers: false, ct).ConfigureAwait(false);
			await server.TailscaleLoginAsync(ct).ConfigureAwait(false);
			return ServerCatalog.TailscaleAuthUrl ?? "Waiting for the Tailscale sign-in link…";
		}
		catch (Exception ex) { return ex.Message; }
	}

	public async Task<string> TailscaleSignOutAsync(CancellationToken ct = default)
	{
		if (Client is not IRexServerControl server || _disposed)
			return "Server control is unavailable.";
		try
		{
			await server.TailscaleLogoutAsync(ct).ConfigureAwait(false);
			ServerCatalog.PublishTailscaleAuthUrl(null);
			return "Signed out of Tailscale.";
		}
		catch (Exception ex) { return ex.Message; }
	}

	public Task<bool> RenameWindowAsync(string windowId, string label, CancellationToken ct = default) =>
		SafeClientCall(c => c.RenameWindowAsync(windowId, label, ct), false);

	public Task<bool> MoveWindowAsync(string windowId, string? beforeWindowId, CancellationToken ct = default) =>
		SafeClientCall(c => c.MoveWindowAsync(windowId, beforeWindowId, ct), false);

	public Task<bool> CloseOtherWindowsAsync(string keepWindowId, CancellationToken ct = default) =>
		SafeClientCall(c => c.CloseOtherWindowsAsync(keepWindowId, ct), false);

	public Task<IReadOnlyList<RexProgramStatusRecord>> GetProgramStatusAsync(string blockId, CancellationToken ct = default) =>
		SafeClientCall(c => c.GetProgramStatusAsync(blockId, ct), Array.Empty<RexProgramStatusRecord>());

	public Task SubscribeActivityAsync(CancellationToken ct = default) =>
		SafeClientCall(c => c.SubscribeActivityAsync(ct));

	public Task<ClientScriptResult> SetScriptAsync(IReadOnlyList<ClientScript> scripts, CancellationToken ct = default) =>
		SafeClientCall(c => c.SetScriptAsync(scripts, ct), ClientScriptResult.Empty);

	public Task<ClientKeymapInfo> GetKeymapAsync(IReadOnlyList<ClientAction>? clientActions = null, CancellationToken ct = default) =>
		SafeClientCall(c => c.GetKeymapAsync(clientActions, ct), ClientKeymapInfo.Empty);

	public Task PerformClientActionAsync(string action, string? sessionId = null, string? blockId = null,
		JsonObject? args = null, string? origin = null, CancellationToken ct = default) =>
		SafeClientCall(c => c.PerformClientActionAsync(action, sessionId, blockId, args, origin, ct));

	public Task ReplyClientCallAsync(string callId, JsonElement? result = null,
		string? errorCode = null, string? errorMessage = null, CancellationToken ct = default) =>
		SafeClientCall(c => c.ReplyClientCallAsync(callId, result, errorCode, errorMessage, ct));

	public Task SendFocusAsync(bool focused, CancellationToken ct = default) =>
		Client is null || _disposed
			? Task.CompletedTask
			: SafeClientCall(c => c.SendFocusAsync(focused, ct));

	/// <summary>Applies a new font and recomputes the terminal cell metrics.</summary>
	public void SetFont(string fontFamily, double fontSizePx, double lineHeightFactor)
	{
		FontFamily = string.IsNullOrWhiteSpace(fontFamily) ? "monospace" : fontFamily.Trim();
		FontSizePx = Math.Clamp(fontSizePx, AppPreferences.MinFontSizePx, AppPreferences.MaxFontSizePx);
		LineHeight = Math.Clamp(lineHeightFactor, AppPreferences.MinLineHeight, AppPreferences.MaxLineHeight);
		CellWidthPx = Math.Max(4.0, ComputeCellWidth(FontSizePx) + Math.Clamp(Options.CharacterSpacing, -4.0, 16.0));
		CellHeightPx = ComputeCellHeight(FontSizePx, LineHeight);

		try { _primaryCanvas?.SetFont(FontFamily, FontSizePx, LineHeight); } catch { }
		foreach (var pane in _paneList)
		{
			try { pane.Canvas.SetFont(FontFamily, FontSizePx, LineHeight); } catch { }
		}
		// Re-send the current appearance so font weight/style/spacing/features from
		// CommonSettings stay authoritative after the font family/size changes.
		ApplyAppearanceToCanvases();
		Enqueue(new WorkItem(null, null, false, () => GridChanged?.Invoke(Cols, Rows, CellWidthPx, CellHeightPx)));
	}

	/// <summary>
	/// Apply a fresh snapshot of shared terminal options to the primary canvas and every pane.
	/// Dispatched through <see cref="_postToUi"/> when the host provides one (mirrors protocol
	/// work items), so settings changes never touch canvas state from a background thread.
	/// </summary>
	public void ApplyTerminalOptions(CommonSettings.TerminalOptions options)
	{
		if (_disposed || options is null) return;
		bool fontStyleChanged =
			Options.FontStyle != options.FontStyle ||
			Math.Abs(Options.FontWeight - options.FontWeight) > 0.5 ||
			Options.RenderBoldItalic != options.RenderBoldItalic ||
			Options.ForceBoldItalicStyles != options.ForceBoldItalicStyles ||
			Math.Abs(Options.CharacterSpacing - options.CharacterSpacing) > 0.01 ||
			Options.Ligatures != options.Ligatures ||
			Options.FontFeatures != options.FontFeatures;

		Options = options;
		CellWidthPx = Math.Max(4.0, ComputeCellWidth(FontSizePx) + Math.Clamp(options.CharacterSpacing, -4.0, 16.0));

		void Apply()
		{
			if (_disposed) return;
			if (fontStyleChanged)
			{
				try { _primaryCanvas?.SetFont(FontFamily, FontSizePx, LineHeight); } catch { }
				foreach (var pane in _paneList)
				{
					try { pane.Canvas.SetFont(FontFamily, FontSizePx, LineHeight); } catch { }
				}
			}
			ApplyAppearanceToCanvases();
			if (fontStyleChanged)
				Enqueue(new WorkItem(null, null, false, () => GridChanged?.Invoke(Cols, Rows, CellWidthPx, CellHeightPx)));
		}

		if (_postToUi is null) Apply();
		else
		{
			try { _postToUi(Apply); }
			catch { Apply(); }
		}
	}

	void ApplyAppearanceToCanvases()
	{
		try { _primaryCanvas?.SetAppearance(Options); } catch { }
		foreach (var pane in _paneList)
		{
			try { pane.Canvas.SetAppearance(Options); } catch { }
		}
	}

	/// <summary>Paint-only invalidation when window backdrop / opacity changes.</summary>
	public void InvalidateCanvases()
	{
		if (_disposed) return;
		void Apply()
		{
			if (_disposed) return;
			try { _primaryCanvas?.InvalidatePaint(); } catch { }
			foreach (var pane in _paneList)
			{
				try { pane.Canvas.InvalidatePaint(); } catch { }
			}
		}
		if (_postToUi is null) Apply();
		else
		{
			try { _postToUi(Apply); }
			catch { Apply(); }
		}
	}

	/// <summary>Syncs terminal colors with the application light/dark theme.</summary>
	public Task SetDark(bool dark, CancellationToken ct = default)
	{
		Dark = dark;
		if (_paneList.Count > 0)
		{
			var tasks = new List<Task>(_paneList.Count);
			foreach (var pane in _paneList)
			{
				pane.ThemeSent = true;
				tasks.Add(SafeClientCall(c => c.SetBlockThemeAsync(pane.BlockId, dark, ct)));
			}
			return Task.WhenAll(tasks);
		}
		return SafeClientCall(c => c.SetThemeAsync(dark, ct));
	}

	/// <summary>
	/// Applies provisional split shares while the user drags a pane divider so panes and
	/// their VT grids reflow live. The server layout is committed on pointer-up via
	/// <see cref="ResizePaneAsync"/>; intermediate frames are coalesced by QueueServerResize.
	/// </summary>
	public void PreviewLayoutShares(IReadOnlyList<int> path, IReadOnlyList<double> shares)
	{
		if (_layout is null || path is null || shares is null || shares.Count == 0)
			return;
		_layout = PaneLayout.WithShares(_layout, path, shares);
		if (_viewportWidth > 0 && _viewportHeight > 0)
			_ = ResizePanesCore();
	}

	/// <summary>Applies provisional floating-layer bounds while the user drags its resize grip.</summary>
	public void PreviewFloatBounds(string layerId, double x, double y, double w, double h)
	{
		if (string.IsNullOrEmpty(layerId) || _floats.Count == 0) return;
		bool changed = false;
		var floats = new List<RexFloatInfo>(_floats.Count);
		foreach (var f in _floats)
		{
			if (string.Equals(f.LayerId, layerId, StringComparison.Ordinal))
			{
				floats.Add(f with { X = x, Y = y, W = w, H = h });
				changed = true;
			}
			else floats.Add(f);
		}
		if (!changed) return;
		_floats = floats;
		foreach (var pane in _paneList)
			if (pane.Float is { } pf && string.Equals(pf.LayerId, layerId, StringComparison.Ordinal))
				pane.Float = pf with { X = x, Y = y, W = w, H = h };
		if (_viewportWidth > 0 && _viewportHeight > 0)
			_ = ResizePanesCore();
	}

	/// <summary>Computes cols/rows from the terminal viewport and requests a server resize.</summary>
	public Task ResizeToViewport(double viewportWidthPx, double viewportHeightPx, CancellationToken ct = default)
	{
		_viewportWidth = Math.Max(0, viewportWidthPx);
		_viewportHeight = Math.Max(0, viewportHeightPx);
		return ResizePanesCore(ct);
	}

	/// <summary>Resizes one pane (or the single fallback terminal) to an explicit grid.</summary>
	public Task ResizeToGrid(int cols, int rows, CancellationToken ct = default)
	{
		cols = Math.Clamp(cols, 10, 400);
		rows = Math.Clamp(rows, 4, 200);
		Cols = cols;
		Rows = rows;
		_requestedCols = cols;
		_requestedRows = rows;
		_requestedCellWidthPx = CellWidthPx;
		_requestedCellHeightPx = CellHeightPx;

		int cellW = (int)Math.Round(CellWidthPx);
		int cellH = (int)Math.Round(CellHeightPx);
		var pane = FindFocusedPane();
		if (pane is not null)
		{
			pane.RequestedCols = cols;
			pane.RequestedRows = rows;
			pane.Cols = cols;
			pane.Rows = rows;
			try { pane.Engine.Resize(cols, rows); } catch { }
			PaintPane(pane);
			QueueServerResize(pane, new GridTarget(cols, rows, cellW, cellH));
			return Task.CompletedTask;
		}

		try { _primaryEngine?.Resize(cols, rows); } catch { }
		PaintCurrentFrame();
		QueueServerResize(null, new GridTarget(cols, rows, cellW, cellH));
		return Task.CompletedTask;
	}

	async Task ResizePanesCore(CancellationToken ct = default)
	{
		if (_disposed) return;
		double w = _viewportWidth;
		double h = _viewportHeight;
		if (_paneList.Count == 0 || (_layout is null && _floats.Count == 0))
		{
			if (w > 0 && h > 0)
			{
				int cols = Math.Clamp((int)Math.Floor(w / CellWidthPx), 10, 400);
				int rows = Math.Clamp((int)Math.Floor(h / CellHeightPx), 4, 200);
				await ResizeToGrid(cols, rows, ct).ConfigureAwait(false);
			}
			return;
		}

		var result = _layout is not null
			? PaneLayout.ComputeRects(_layout, 0, 0, w, h, PaneLayout.DefaultGap)
			: new PaneLayoutResult(Array.Empty<PaneRect>(), Array.Empty<DividerRect>());
		var byBlock = new Dictionary<string, PaneRect>(StringComparer.Ordinal);
		foreach (var r in result.Panes) byBlock[r.BlockId] = r;

		var floatRects = new Dictionary<string, PaneRect>(StringComparer.Ordinal);
		if (w > 0 && h > 0)
		{
			foreach (var f in _floats)
				foreach (var r in PaneLayout.ComputeFloatRects(f, w, h, PaneLayout.DefaultGap))
					floatRects[r.BlockId] = r;
		}

		string? zoomed = _zoomedBlockId;
		_dividers = zoomed is null ? result.Dividers : Array.Empty<DividerRect>();

		foreach (var pane in _paneList)
		{
			bool isFloat = pane.Float is not null;
			if (isFloat)
			{
				var info = pane.Float!;
				pane.Visible = !info.Minimized;
				pane.Rect = floatRects.TryGetValue(pane.BlockId, out var fr)
					? fr
					: new PaneRect(pane.BlockId, 0, 0, 0, 0);
			}
			else
			{
				bool visible = zoomed is null || string.Equals(pane.BlockId, zoomed, StringComparison.Ordinal);
				pane.Visible = visible;
				if (zoomed is not null && visible)
					pane.Rect = new PaneRect(pane.BlockId, 0, 0, w, h);
				else if (byBlock.TryGetValue(pane.BlockId, out var rect))
					pane.Rect = rect;
				else
					pane.Rect = new PaneRect(pane.BlockId, 0, 0, 0, 0);
			}

			if (!pane.Visible || w <= 0 || h <= 0) continue;
			double usableH = pane.Rect.H - (isFloat ? PaneLayout.FloatHeaderHeight : 0);
			if (usableH <= 0) usableH = pane.Rect.H;
			int cols = Math.Clamp((int)Math.Floor(pane.Rect.W / CellWidthPx), 10, 400);
			int rows = Math.Clamp((int)Math.Floor(usableH / CellHeightPx), 4, 200);
			if (cols == pane.RequestedCols && rows == pane.RequestedRows) continue;

			pane.RequestedCols = cols;
			pane.RequestedRows = rows;
			pane.Cols = cols;
			pane.Rows = rows;
			try { pane.Engine.Resize(cols, rows); } catch { }
			PaintPane(pane);
			// Local VT reflow is immediate (live while dragging); the server resize is
			// coalesced latest-wins so rapid drag frames cannot queue stale grid echoes.
			QueueServerResize(pane, new GridTarget(cols, rows,
				(int)Math.Round(CellWidthPx), (int)Math.Round(CellHeightPx)));
		}

		UpdateFocusedGridProperties();
		RaisePanesChanged();
		await Task.CompletedTask.ConfigureAwait(false);
	}

	/// <summary>
	/// Coalesces rapid server resize requests to at most one in-flight call per pane.
	/// The local engine still reflows on every layout frame; only the ordered control-plane
	/// messages are collapsed so a fast window drag cannot queue out-of-order resize echoes.
	/// </summary>
	void QueueServerResize(TerminalPane? pane, GridTarget target)
	{
		string key = pane?.BlockId ?? string.Empty;
		lock (_resizeSendGate)
		{
			if (_disposed) return;
			if (_resizeInFlight.TryGetValue(key, out var active) && active.Equals(target))
			{
				_resizePending.Remove(key);
				return;
			}
			if (_resizeInFlight.ContainsKey(key))
			{
				_resizePending[key] = target;
				return;
			}
			_resizeInFlight[key] = target;
		}
		_ = DrainServerResizeAsync(key, pane, target);
	}

	async Task DrainServerResizeAsync(string key, TerminalPane? pane, GridTarget target)
	{
		while (true)
		{
			try
			{
				Task call = pane is not null
					? SafeClientCall(c => c.ResizeBlockAsync(pane.BlockId, target.Cols, target.Rows,
						target.CellWidthPx, target.CellHeightPx))
					: SafeClientCall(c => c.ResizeAsync(target.Cols, target.Rows,
						target.CellWidthPx, target.CellHeightPx));
				await call.ConfigureAwait(false);
			}
			catch
			{
				// Resize failures must never break the drag/UI loop.
			}

			lock (_resizeSendGate)
			{
				if (_disposed)
				{
					_resizeInFlight.Remove(key);
					_resizePending.Remove(key);
					return;
				}
				if (_resizePending.TryGetValue(key, out var next) && !next.Equals(target))
				{
					_resizeInFlight[key] = next;
					_resizePending.Remove(key);
					target = next;
					continue;
				}
				_resizePending.Remove(key);
				_resizeInFlight.Remove(key);
				return;
			}
		}
	}

	bool IsResizeActive(string key)
	{
		lock (_resizeSendGate)
			return _resizeInFlight.ContainsKey(key) || _resizePending.ContainsKey(key);
	}

	void OnCanvasCellMetricsChanged(double cellWidthPx, double cellHeightPx)
	{
		if (_disposed || cellWidthPx <= 0 || cellHeightPx <= 0) return;
		if (Math.Abs(CellWidthPx - cellWidthPx) < 0.01 &&
			Math.Abs(CellHeightPx - cellHeightPx) < 0.01) return;
		CellWidthPx = cellWidthPx;
		CellHeightPx = cellHeightPx;
		Action queue = () => Enqueue(new WorkItem(null, null, false, () =>
		{
			if (_disposed) return;
			if (_viewportWidth > 0 && _viewportHeight > 0)
				_ = ResizePanesCore();
			else
				GridChanged?.Invoke(Cols, Rows, CellWidthPx, CellHeightPx);
		}));
		if (_postDeferredToUi is not null) _postDeferredToUi(queue);
		else queue();
	}

	/// <summary>Scrolls the focused pane's local scrollback by deltaLines and repaints once.</summary>
	public void ScrollBy(int deltaLines)
	{
		if (deltaLines == 0 || _disposed) return;
		var pane = FindFocusedPane();
		if (pane is not null)
		{
			try
			{
				pane.Engine.ScrollBy(deltaLines);
				PaintPane(pane);
			}
			catch { }
			return;
		}
		if (_primaryEngine is null || _primaryCanvas is null) return;
		try
		{
			_primaryEngine.ScrollBy(deltaLines);
			PaintCurrentFrame();
		}
		catch { }
	}

	// ── Find Bar (focused pane; libghostty-vt ghostty_search_*) ──

	ITerminalEngine? FindFocusedEngine() => FindFocusedPane()?.Engine ?? _primaryEngine;

	void PaintFocusedOrPrimary()
	{
		var pane = FindFocusedPane();
		if (pane is not null) PaintPane(pane);
		else PaintCurrentFrame();
	}

	public void SetSearchNeedle(string? needle)
	{
		if (_disposed) return;
		try { FindFocusedEngine()?.SetSearchNeedle(needle); } catch { }
	}

	public void RunSearch()
	{
		if (_disposed) return;
		try
		{
			FindFocusedEngine()?.RunSearch();
			var pane = FindFocusedPane();
			if (pane is not null) PaintPane(pane);
			else PaintCurrentFrame();
		}
		catch { }
	}

	public bool SearchSelect(bool previous)
	{
		if (_disposed) return false;
		bool ok = false;
		try
		{
			ok = FindFocusedEngine()?.SearchSelect(previous) == true;
			var pane = FindFocusedPane();
			if (pane is not null) PaintPane(pane);
			else PaintCurrentFrame();
		}
		catch { }
		return ok;
	}

	public int SearchTotalMatches
	{
		get
		{
			try { return FindFocusedEngine()?.SearchTotalMatches ?? 0; } catch { return 0; }
		}
	}

	public int SearchSelectedIndex
	{
		get
		{
			try { return FindFocusedEngine()?.SearchSelectedIndex ?? -1; } catch { return -1; }
		}
	}

	public void SetSearchMode(bool regex, bool caseSensitive)
	{
		if (_disposed) return;
		try { FindFocusedEngine()?.SetSearchMode(regex, caseSensitive); } catch { }
	}

	// ── Selection / copy (focused pane; falls back to the primary engine) ──

	public bool HasSelection
	{
		get
		{
			try { return FindFocusedEngine()?.HasSelection == true; } catch { return false; }
		}
	}

	public void SelectAll()
	{
		if (_disposed) return;
		try
		{
			var engine = FindFocusedEngine();
			if (engine is null) return;
			engine.SelectAll();
			PaintFocusedOrPrimary();
		}
		catch { }
	}

	public void ClearSelection()
	{
		if (_disposed) return;
		try
		{
			var engine = FindFocusedEngine();
			if (engine is null) return;
			engine.ClearSelection();
			PaintFocusedOrPrimary();
		}
		catch { }
	}

	public void SetSelection(int startRow, int startCol, int endRow, int endCol, bool rectangle = false)
	{
		if (_disposed) return;
		try
		{
			var engine = FindFocusedEngine();
			if (engine is null) return;
			engine.SetSelection(startRow, startCol, endRow, endCol, rectangle);
			PaintFocusedOrPrimary();
		}
		catch { }
	}

	public string? GetSelectedText()
	{
		if (_disposed) return null;
		try { return FindFocusedEngine()?.GetSelectedText(); } catch { return null; }
	}

	/// <summary>Flash the focused pane's selection highlight after a successful copy.</summary>
	public void FlashSelection()
	{
		if (_disposed) return;
		try
		{
			var pane = FindFocusedPane();
			if (pane is not null) pane.Canvas.FlashSelection();
			else _primaryCanvas?.FlashSelection();
		}
		catch { }
	}

	/// <summary>
	/// Translates an AwAUI key event into a Rex key descriptor (e.g. "enter", "ctrl+c", "A", "arrow_up").
	/// </summary>
	/// <remarks>
	/// Desktop backends deliver hardware keys through <c>IWindowEvents.OnKey</c> with
	/// <c>DispatchKey(in raw)</c>, i.e. <c>KeyEvent.Text</c> is null. The real typed character is
	/// delivered separately via <c>OnTextInput</c>/<c>ITextInputClient</c>. <c>KeyEvent.Key</c> is the
	/// layout-aware logical key ("A" for Shift+A) and must be used instead of lowering the physical key,
	/// otherwise every capital letter is sent as its lowercase counterpart.
	/// </remarks>
	public static string FormatKey(KeyEvent e) =>
		e is null ? string.Empty : FormatKey(e.Key, e.Text, e.PhysicalKey, e.Modifiers, e.IsComposing);

	/// <summary>
	/// Pure, testable form of <see cref="FormatKey(KeyEvent)"/>. AwAUI's KeyEvent properties have
	/// internal setters, so headless tests drive this overload directly.
	/// </summary>
	public static string FormatKey(string? key, string? text, PhysicalKey physical,
		KeyModifiers mods, bool isComposing = false)
	{
		if (isComposing) return string.Empty;
		if (physical == (PhysicalKey)0 && string.IsNullOrEmpty(key) && string.IsNullOrEmpty(text))
			return string.Empty;

		bool ctrl = (mods & KeyModifiers.Control) != 0;
		bool alt = (mods & KeyModifiers.Alt) != 0;
		bool shift = (mods & KeyModifiers.Shift) != 0;
		bool meta = (mods & KeyModifiers.Meta) != 0;

		string? logical = !string.IsNullOrEmpty(text) ? text : null;
		if (logical is null && !string.IsNullOrEmpty(key)) logical = key;

		// Printable characters: the logical key carries Shift/AltGr/layout so RexKeyMap can
		// reconstruct mods + text + unshifted_codepoint (e.g. "A" -> shift, "A", 'a').
		if (!ctrl && !alt && !meta && logical is { Length: 1 } && logical[0] >= ' ')
			return logical == " " ? "space" : logical;

		string name = PhysicalKeyName(physical, logical ?? string.Empty);
		if (!ctrl && !alt && !shift && !meta) return name;

		var sb = new StringBuilder(16);
		if (ctrl) sb.Append("ctrl+");
		if (alt) sb.Append("alt+");
		if (shift) sb.Append("shift+");
		if (meta) sb.Append("super+");
		sb.Append(name);
		return sb.ToString();
	}

	static string PhysicalKeyName(PhysicalKey physical, string logical)
	{
		if (physical is >= PhysicalKey.KeyA and <= PhysicalKey.KeyZ)
			return ((char)('a' + (int)(physical - PhysicalKey.KeyA))).ToString();
		if (physical is >= PhysicalKey.Digit0 and <= PhysicalKey.Digit9)
			return ((char)('0' + (int)(physical - PhysicalKey.Digit0))).ToString();
		if (physical is >= PhysicalKey.F1 and <= PhysicalKey.F12)
			return "f" + (1 + (int)(physical - PhysicalKey.F1));
		if (physical is >= PhysicalKey.F13 and <= PhysicalKey.F24)
			return "f" + (13 + (int)(physical - PhysicalKey.F13));

		return physical switch
		{
			PhysicalKey.Enter or PhysicalKey.NumpadEnter => "enter",
			PhysicalKey.Escape => "escape",
			PhysicalKey.Backspace => "backspace",
			PhysicalKey.Tab => "tab",
			PhysicalKey.Space => "space",
			PhysicalKey.Delete => "delete",
			PhysicalKey.Insert => "insert",
			PhysicalKey.Home => "home",
			PhysicalKey.End => "end",
			PhysicalKey.PageUp => "page_up",
			PhysicalKey.PageDown => "page_down",
			PhysicalKey.ArrowUp => "arrow_up",
			PhysicalKey.ArrowDown => "arrow_down",
			PhysicalKey.ArrowLeft => "arrow_left",
			PhysicalKey.ArrowRight => "arrow_right",
			PhysicalKey.CapsLock => "caps_lock",
			PhysicalKey.NumLock => "num_lock",
			PhysicalKey.ScrollLock => "scroll_lock",
			PhysicalKey.PrintScreen => "print_screen",
			PhysicalKey.Pause => "pause",
			PhysicalKey.ShiftLeft or PhysicalKey.ShiftRight => "shift",
			PhysicalKey.ControlLeft or PhysicalKey.ControlRight => "ctrl",
			PhysicalKey.AltLeft or PhysicalKey.AltRight => "alt",
			PhysicalKey.MetaLeft or PhysicalKey.MetaRight => "super",
			_ => ToSnakeCase(string.IsNullOrEmpty(logical) ? physical.ToString() : logical),
		};
	}

	static string ToSnakeCase(string value)
	{
		var sb = new StringBuilder(value.Length + 4);
		foreach (char c in value)
		{
			if (char.IsUpper(c))
			{
				if (sb.Length > 0 && sb[^1] != '_') sb.Append('_');
				sb.Append(char.ToLowerInvariant(c));
			}
			else sb.Append(c);
		}
		return sb.ToString();
	}

	void OnClientStateChanged(RexConnectionState state, string message) =>
		Enqueue(new WorkItem(null, null, false, () => EmitState(state, message)));

	void OnClientTitleChanged(string title) =>
		Enqueue(new WorkItem(null, null, false, () =>
		{
			SessionTitle = title;
			TitleChanged?.Invoke(title);
		}));

	void OnClientViewChanged(RexSessionInfo info) =>
		Enqueue(new WorkItem(null, null, false, () =>
		{
			if (!string.IsNullOrEmpty(info.SessionId)) CurrentSessionId = info.SessionId;
			ApplySessionView(info);
			ViewChanged?.Invoke(info);
		}));

	void OnClientSessionListChanged(IReadOnlyList<RexSessionEntryInfo> sessions) =>
		Enqueue(new WorkItem(null, null, false, () => SessionListChanged?.Invoke(sessions)));

	void OnClientHostListChanged(IReadOnlyList<RexHostInfo> hosts) =>
		Enqueue(new WorkItem(null, null, false, () => HostListChanged?.Invoke(hosts)));

	void OnClientActivityChanged(RexActivityState state) =>
		Enqueue(new WorkItem(null, null, false, () => ActivityChanged?.Invoke(state)));

	// ── Legacy single-stream events (used only when the client has no per-pane events) ──

	void OnClientGridSizeChanged(RexTerminalGridSize size) =>
		Enqueue(new WorkItem(null, null, false, () =>
		{
			if (_paneEventsSeen) return;
			var pane = FindFocusedPane();
			if (pane is not null)
			{
				ApplyPaneGridSize(pane, size);
				return;
			}
			// Ignore an intermediate resize echo from a fast drag: the local engine already
			// reflowed to _requestedCols/_requestedRows on the latest layout frame.
			if (_requestedCols > 0 && _requestedRows > 0 &&
				(size.Columns != _requestedCols || size.Rows != _requestedRows) &&
				IsResizeActive(string.Empty))
				return;

			Cols = size.Columns;
			Rows = size.Rows;

			try { _primaryEngine?.Resize(size.Columns, size.Rows); } catch { }

			// The server's resize APC is an ECHO of our request. Never issue another
			// ResizeAsync from this handler: doing so would feed back into a new APC
			// and spin the UI dispatcher forever. Resizes originate only from
			// ResizeToViewport (layout) / ResizeToGrid (explicit) / SetDark.
			if (!_themeSent)
			{
				_themeSent = true;
				_ = SafeClientCall(c => c.SetThemeAsync(Dark));
			}
			PaintCurrentFrame();
			GridChanged?.Invoke(Cols, Rows, CellWidthPx, CellHeightPx);
		}));

	void OnClientColorsChanged(RexTerminalColors colors) =>
		Enqueue(new WorkItem(null, null, false, () =>
		{
			if (_paneEventsSeen) return;
			Colors = colors;
			ColorsChanged?.Invoke(colors);
			PaintCurrentFrame();
		}));

	void OnClientSnapshotReceived(byte[] data)
	{
		// RexSessionClient raises BOTH the per-pane event and this legacy event for the
		// active block. Handling both would feed every chunk (including the byte-split
		// ESC / '[' pieces from the APC filter) twice, turning `ESC[` into `ESC ESC [ [`
		// and printing the rest of the escape sequence as literal text.
		if (_paneEventsSeen) return;
		Enqueue(new WorkItem(LegacyTargetBlock(), data, true, null));
	}

	void OnClientVtDataReceived(byte[] data)
	{
		if (_paneEventsSeen) return;
		ScanTerminalAlerts(data);
		Enqueue(new WorkItem(LegacyTargetBlock(), data, false, null));
	}

	void OnClientChildExited(int exitCode) =>
		Enqueue(new WorkItem(null, null, false, () =>
		{
			if (_paneEventsSeen) return;
			EmitState(RexConnectionState.Disconnected, $"远端子进程已退出（代码 {exitCode}）");
		}));

	string? LegacyTargetBlock()
	{
		if (_paneEventsSeen) return null;
		return _paneList.Count > 0 ? _focusedBlockId ?? Client?.ActiveBlockId : null;
	}

	// ── Per-pane stream events ──

	void OnClientPaneSnapshotReceived(string blockId, byte[] data)
	{
		_paneEventsSeen = true;
		Enqueue(new WorkItem(blockId, data, true, null));
	}

	void OnClientPaneVtDataReceived(string blockId, byte[] data)
	{
		_paneEventsSeen = true;
		ScanTerminalAlerts(data);
		Enqueue(new WorkItem(blockId, data, false, null));
	}

	/// <summary>Real wiring for "Terminal Bell" and "Terminal notifications" from the VT stream.</summary>
	void ScanTerminalAlerts(byte[] data)
	{
		if (data is null || data.Length == 0) return;
		var alerts = TerminalAlertParser.Scan(data);
		if (alerts.Bell && NotificationSettings.ShouldPlayTerminalBell())
		{
			long now = Environment.TickCount64;
			if (now - _lastBellAtMs >= 120)
			{
				_lastBellAtMs = now;
				AppServices.PlayNotificationSound?.Invoke("Bell");
			}
		}
		if (alerts.Notifications.Count > 0 && NotificationSettings.ShouldShowTerminalNotifications())
		{
			foreach (var (title, body) in alerts.Notifications)
				AppServices.ShowTerminalNotification?.Invoke(title, body);
		}
	}

	void OnClientPaneGridSizeChanged(string blockId, RexTerminalGridSize size)
	{
		_paneEventsSeen = true;
		Enqueue(new WorkItem(blockId, null, false, () =>
		{
			var pane = FindPane(blockId);
			if (pane is not null) ApplyPaneGridSize(pane, size);
		}));
	}

	void OnClientPaneColorsChanged(string blockId, RexTerminalColors colors)
	{
		_paneEventsSeen = true;
		Enqueue(new WorkItem(blockId, null, false, () =>
		{
			var pane = FindPane(blockId);
			if (pane is null) return;
			pane.Colors = colors;
			if (pane.IsFocused)
			{
				Colors = colors;
				ColorsChanged?.Invoke(colors);
			}
			PaintPane(pane);
		}));
	}

	void OnClientPaneChildExited(string blockId, int exitCode)
	{
		_paneEventsSeen = true;
		Enqueue(new WorkItem(blockId, null, false, () =>
		{
			var pane = FindPane(blockId);
			if (pane is null || !pane.IsFocused) return;
			EmitState(RexConnectionState.Disconnected, $"远端子进程已退出（代码 {exitCode}）");
		}));
	}

	void ApplyPaneGridSize(TerminalPane pane, RexTerminalGridSize size)
	{
		// A stale echo from an earlier drag frame must not reflow the local engine back
		// to an older grid while a newer local layout has already been applied.
		if (pane.RequestedCols > 0 && pane.RequestedRows > 0 &&
			(size.Columns != pane.RequestedCols || size.Rows != pane.RequestedRows) &&
			IsResizeActive(pane.BlockId))
			return;

		pane.Cols = size.Columns;
		pane.Rows = size.Rows;
		try { pane.Engine.Resize(size.Columns, size.Rows); } catch { }
		if (!pane.ThemeSent)
		{
			pane.ThemeSent = true;
			_ = SafeClientCall(c => c.SetBlockThemeAsync(pane.BlockId, Dark));
		}
		PaintPane(pane);
		if (pane.IsFocused)
		{
			Cols = size.Columns;
			Rows = size.Rows;
			GridChanged?.Invoke(Cols, Rows, CellWidthPx, CellHeightPx);
		}
	}

	// ── View → pane model ──

	void ApplySessionView(RexSessionInfo info)
	{
		var windows = info.Windows;
		RexWindowInfo? window = null;
		if (windows is not null)
		{
			if (!string.IsNullOrEmpty(info.ActiveWindowId))
			{
				foreach (var w in windows)
				{
					if (string.Equals(w.Id, info.ActiveWindowId, StringComparison.Ordinal)) { window = w; break; }
				}
			}
			if (window is null && windows.Count > 0) window = windows[0];
		}

		var floats = window?.Floats ?? Array.Empty<RexFloatInfo>();
		_floats = floats;
		var floatBlockIds = new HashSet<string>(StringComparer.Ordinal);
		foreach (var f in floats)
			foreach (var id in f.AllBlockIds)
				if (!string.IsNullOrEmpty(id)) floatBlockIds.Add(id);

		var layout = window?.Layout;
		if (layout is null && window is not null)
		{
			var ids = new List<string>();
			if (window.Panes is not null)
			{
				foreach (var p in window.Panes)
					if (!string.IsNullOrEmpty(p.Id) && !floatBlockIds.Contains(p.Id) &&
						!ids.Contains(p.Id, StringComparer.Ordinal)) ids.Add(p.Id);
			}
			if (ids.Count == 0 && !string.IsNullOrEmpty(window.FocusedBlockId) &&
				!floatBlockIds.Contains(window.FocusedBlockId!))
				ids.Add(window.FocusedBlockId!);
			layout = PaneLayout.BuildFallback(ids);
		}

		string? zoomed = window?.Zoomed == true && !string.IsNullOrEmpty(window.ZoomedBlockId)
			? window.ZoomedBlockId : null;
		if (zoomed is not null && layout is not null &&
			!PaneLayout.BlockIds(layout).Contains(zoomed, StringComparer.Ordinal))
			zoomed = null;

		_layout = layout;
		_zoomedBlockId = zoomed;

		string? focused = window?.FocusedBlockId;
		if (string.IsNullOrEmpty(focused)) focused = Client?.ActiveBlockId;
		_focusedBlockId = string.IsNullOrEmpty(focused) ? null : focused;

		SyncPanes(layout, floats);
		if (_focusedBlockId is null || !_paneById.ContainsKey(_focusedBlockId))
			_focusedBlockId = _paneList.Count > 0 ? _paneList[0].BlockId : null;
		UpdateFocusFlags();

		if (_paneList.Count == 0)
		{
			_dividers = Array.Empty<DividerRect>();
			_frameCache.Clear();
			ClearPrimaryCanvas();
			RaisePanesChanged();
			return;
		}

		if (_viewportWidth > 0 && _viewportHeight > 0)
			_ = ResizePanesCore();
		else
			RaisePanesChanged();
	}

	void SyncPanes(RexLayoutNode? layout, IReadOnlyList<RexFloatInfo> floats)
	{
		var ids = layout is null ? new List<string>() : PaneLayout.BlockIds(layout).ToList();
		var floatByBlock = new Dictionary<string, RexFloatInfo>(StringComparer.Ordinal);
		foreach (var f in floats)
		{
			foreach (var id in f.AllBlockIds)
			{
				if (string.IsNullOrEmpty(id)) continue;
				floatByBlock[id] = f;
				if (!ids.Contains(id, StringComparer.Ordinal)) ids.Add(id);
			}
		}
		var wanted = new HashSet<string>(ids, StringComparer.Ordinal);

		foreach (var existing in _paneList.ToArray())
		{
			if (wanted.Contains(existing.BlockId)) continue;
			_paneById.Remove(existing.BlockId);
			_paneList.Remove(existing);
			DisposePane(existing);
		}

		var ordered = new List<TerminalPane>(ids.Count);
		foreach (var id in ids)
		{
			if (!_paneById.TryGetValue(id, out var pane))
			{
				pane = CreatePane(id);
				if (pane is null) continue;
				_paneById[id] = pane;
			}
			pane.Float = floatByBlock.TryGetValue(id, out var info) ? info : null;
			ordered.Add(pane);
		}
		_paneList.Clear();
		_paneList.AddRange(ordered);
	}

	TerminalPane? CreatePane(string blockId)
	{
		if (string.IsNullOrEmpty(blockId)) return null;
		ITerminalEngine? engine = null;
		ITerminalCanvas? canvas = null;
		bool owns = false;
		bool primary = false;

		if (!_primaryAssigned && _primaryEngine is not null && _primaryCanvas is not null)
		{
			engine = _primaryEngine;
			canvas = _primaryCanvas;
			_primaryAssigned = true;
			primary = true;
		}
		else if (AppServices.PaneTerminalEngineFactory is not null)
		{
			engine = AppServices.PaneTerminalEngineFactory.Invoke();
			if (engine is not null)
			{
				owns = true;
				canvas = AppServices.PaneTerminalCanvasFactory?.Invoke(engine)
					?? AppServices.TerminalCanvasFactory?.Invoke();
			}
		}
		else
		{
			// Host has not provided per-pane factories; fall back to the shared factories.
			engine = AppServices.TerminalEngineFactory?.Invoke();
			canvas = AppServices.TerminalCanvasFactory?.Invoke();
			owns = false;
		}

		if (engine is null || canvas is null)
		{
			if (owns)
			{
				try { engine?.Dispose(); } catch { }
			}
			if (primary) _primaryAssigned = false;
			return null;
		}

		try { canvas.SetFont(FontFamily, FontSizePx, LineHeight); } catch { }
		try { canvas.SetAppearance(Options); } catch { }
		canvas.CellMetricsChanged += OnCanvasCellMetricsChanged;
		var pane = new TerminalPane(blockId, engine, canvas, owns) { IsPrimary = primary };
		if (_frameCache.TryGetValue(blockId, out var cached))
		{
			pane.LastFrame = cached;
			try { canvas.UpdateFrame(cached); } catch { }
		}
		else if (primary)
		{
			try { canvas.UpdateFrame(EmptyFrame); } catch { }
		}
		pane.ThemeSent = true;
		_ = SafeClientCall(c => c.SetBlockThemeAsync(blockId, Dark));
		return pane;
	}

	void DisposePane(TerminalPane pane)
	{
		if (pane.IsPrimary)
		{
			_primaryAssigned = false;
			return;
		}
		pane.Canvas.CellMetricsChanged -= OnCanvasCellMetricsChanged;
		lock (_resizeSendGate)
		{
			_resizePending.Remove(pane.BlockId);
		}
		if (!pane.OwnsEngine) return;
		try { pane.Engine.Dispose(); } catch { }
	}

	TerminalPane? FindPane(string? blockId)
	{
		if (string.IsNullOrEmpty(blockId)) return null;
		return _paneById.TryGetValue(blockId!, out var pane) ? pane : null;
	}

	TerminalPane? FindFocusedPane()
	{
		if (_focusedBlockId is not null && _paneById.TryGetValue(_focusedBlockId, out var pane)) return pane;
		return _paneList.Count > 0 ? _paneList[0] : null;
	}

	void UpdateFocusFlags()
	{
		foreach (var pane in _paneList)
			pane.IsFocused = string.Equals(pane.BlockId, _focusedBlockId, StringComparison.Ordinal);
		UpdateFocusedGridProperties();
	}

	void UpdateFocusedGridProperties()
	{
		var pane = FindFocusedPane();
		if (pane is null) return;
		Cols = pane.Cols > 0 ? pane.Cols : Cols;
		Rows = pane.Rows > 0 ? pane.Rows : Rows;
	}

	void RaisePanesChanged()
	{
		var signature = BuildLayoutSignature();
		if (string.Equals(signature, _lastLayoutSignature, StringComparison.Ordinal)) return;
		_lastLayoutSignature = signature;
		try { PanesChanged?.Invoke(); } catch { }
	}

	string BuildLayoutSignature()
	{
		var sb = new StringBuilder(128);
		sb.Append(_focusedBlockId ?? string.Empty).Append('|');
		sb.Append(_zoomedBlockId ?? string.Empty).Append('|');
		foreach (var pane in _paneList)
		{
			var r = pane.Rect;
			sb.Append(pane.BlockId).Append(':')
			  .Append(pane.IsFocused ? '1' : '0')
			  .Append(pane.Visible ? '1' : '0')
			  .Append(pane.Float is { } fi
				  ? (fi.Minimized ? "m" : "n") + fi.ZIndex.ToString(System.Globalization.CultureInfo.InvariantCulture) + (fi.LayerId ?? "") + ":"
				  : "t:")
			  .Append(':').Append(r.X.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture))
			  .Append(',').Append(r.Y.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture))
			  .Append(',').Append(r.W.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture))
			  .Append(',').Append(r.H.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture))
			  .Append(';');
		}
		sb.Append('|');
		foreach (var d in _dividers)
		{
			sb.Append(d.Index).Append('@')
			  .Append(d.X.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture))
			  .Append(',').Append(d.Y.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture))
			  .Append(';');
		}
		return sb.ToString();
	}

	void EmitState(RexConnectionState state, string message)
	{
		State = state;
		StatusMessage = message ?? string.Empty;
		ServerCatalog.PublishConnection(state, Endpoint, StatusMessage);
		StateChanged?.Invoke(state, StatusMessage);
	}

	void PaintPane(TerminalPane pane)
	{
		try
		{
			var frame = pane.Engine.CaptureFrame();
			pane.LastFrame = frame;
			_frameCache[pane.BlockId] = frame;
			pane.Canvas.UpdateFrame(frame);
		}
		catch { }
		try { TerminalFramePainted?.Invoke(); } catch { }
	}

	void PaintCurrentFrame()
	{
		if (_primaryEngine is null || _primaryCanvas is null) return;
		try
		{
			var frame = _primaryEngine.CaptureFrame();
			var bid = _focusedBlockId ?? Client?.ActiveBlockId;
			if (bid is not null) _frameCache[bid] = frame;
			_primaryCanvas.UpdateFrame(frame);
		}
		catch { }
		try { TerminalFramePainted?.Invoke(); } catch { }
	}

	static readonly TerminalFrame EmptyFrame =
		new(Array.Empty<IReadOnlyList<TerminalCell>>(), 0, 0, false, false, 0, 0, null, null, null);

	void ClearPrimaryCanvas()
	{
		if (_primaryCanvas is null) return;
		try { _primaryCanvas.UpdateFrame(EmptyFrame); } catch { }
	}

	void Enqueue(WorkItem item)
	{
		if (_disposed) return;
		lock (_gate)
		{
			_pending.Enqueue(item);
			if (_flushPosted) return;
			_flushPosted = true;
		}

		if (_postToUi is null) Flush();
		else
		{
			try { _postToUi(Flush); }
			catch { Flush(); }
		}
	}

	void Flush()
	{
		WorkItem[] batch;
		lock (_gate)
		{
			_flushPosted = false;
			if (_pending.Count == 0) return;
			batch = _pending.ToArray();
			_pending.Clear();
		}

		HashSet<TerminalPane>? dirtyPanes = null;
		bool primaryDirty = false;
		bool paintedPane = false;

		foreach (var item in batch)
		{
			if (_disposed) return;
			if (item.Bytes is not null)
			{
				TerminalPane? pane = item.BlockId is null ? FindFocusedPane() : FindPane(item.BlockId);
				ITerminalEngine? engine = pane?.Engine ?? (pane is null && _paneList.Count == 0 ? _primaryEngine : null);
				if (engine is not null)
				{
					try
					{
						bool wrote = false;
						if (item.IsSnapshot)
						{
							if (engine.LoadSnapshot(item.Bytes, out var trailing))
							{
								if (trailing.Length > 0) engine.WriteVt(trailing);
								wrote = true;
							}
						}
						else
						{
							engine.WriteVt(item.Bytes);
							wrote = true;
						}
						if (wrote)
						{
							if (pane is not null)
							{
								(dirtyPanes ??= new HashSet<TerminalPane>()).Add(pane);
								paintedPane = true;
							}
							else
							{
								primaryDirty = true;
							}
						}
					}
					catch
					{
						// A malformed frame must not tear down the UI loop.
					}
				}
			}
			item.Callback?.Invoke();
		}

		if (dirtyPanes is not null)
		{
			foreach (var pane in dirtyPanes) PaintPane(pane);
		}
		if (primaryDirty || (!paintedPane && dirtyPanes is null)) PaintCurrentFrame();
	}

	Task SafeClientCall(Func<IRexSessionClient, Task> call)
	{
		var client = Client;
		if (client is null || _disposed || call is null) return Task.CompletedTask;
		try { return call(client) ?? Task.CompletedTask; }
		catch { return Task.CompletedTask; }
	}

	async Task<T> SafeClientCall<T>(Func<IRexSessionClient, Task<T>> call, T fallback)
	{
		var client = Client;
		if (client is null || _disposed || call is null) return fallback;
		try { return await call(client).ConfigureAwait(false); }
		catch { return fallback; }
	}

	public void Dispose()
	{
		if (_disposed) return;
		_disposed = true;

		if (_primaryCanvas is not null)
			_primaryCanvas.CellMetricsChanged -= OnCanvasCellMetricsChanged;
		lock (_resizeSendGate)
		{
			_resizeInFlight.Clear();
			_resizePending.Clear();
		}

		if (Client is not null)
		{
			Client.StateChanged -= OnClientStateChanged;
			Client.SessionTitleChanged -= OnClientTitleChanged;
			Client.SessionViewChanged -= OnClientViewChanged;
			Client.GridSizeChanged -= OnClientGridSizeChanged;
			Client.ColorsChanged -= OnClientColorsChanged;
			Client.SnapshotReceived -= OnClientSnapshotReceived;
			Client.VtDataReceived -= OnClientVtDataReceived;
			Client.ChildExited -= OnClientChildExited;
			Client.SessionListChanged -= OnClientSessionListChanged;
			Client.HostListChanged -= OnClientHostListChanged;
			Client.ActivityChanged -= OnClientActivityChanged;
			Client.PaneSnapshotReceived -= OnClientPaneSnapshotReceived;
			Client.PaneVtDataReceived -= OnClientPaneVtDataReceived;
			Client.PaneGridSizeChanged -= OnClientPaneGridSizeChanged;
			Client.PaneColorsChanged -= OnClientPaneColorsChanged;
			Client.PaneChildExited -= OnClientPaneChildExited;
		}

		foreach (var pane in _paneList)
		{
			if (pane.IsPrimary) continue;
			pane.Canvas.CellMetricsChanged -= OnCanvasCellMetricsChanged;
			if (pane.OwnsEngine)
			{
				try { pane.Engine.Dispose(); } catch { }
			}
		}
		_paneList.Clear();
		_paneById.Clear();

		lock (_gate)
		{
			_pending.Clear();
			_flushPosted = false;
		}
		// The host owns the primary engine/canvas instances via factories; only the client session is disposed here.
		if (Client is not null) _ = SafeDisposeAsync(Client);
	}

	static async Task SafeDisposeAsync(IRexSessionClient client)
	{
		try { await client.DisposeAsync(); } catch { }
	}

	readonly record struct WorkItem(string? BlockId, byte[]? Bytes, bool IsSnapshot, Action? Callback);
}
