using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using AwAUI.UI;
using awaex.Plugins;
using awaex.Settings.Catalogs;
using awaex;

namespace Awaex;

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

/// <summary>窗口内的单个块（Rex block），供侧栏标签展示。</summary>
public sealed record RexWindowBlock(
  string Id,
  string? Label,
  string? Process,
  string? Cwd,
  string? Title,
  string? Status,
  string? CreatorName = null,
  string? Flavor = null);

/// <summary>分屏方向：Horizontal 为左右（before 在左 / after 在右），Vertical 为上下（before 在上 / after 在下）。</summary>
public enum RexLayoutAxis
{
  Horizontal,
  Vertical,
}

public abstract record RexLayoutNode;
public sealed record RexBlockLayout(string BlockId) : RexLayoutNode;
public sealed record RexLayoutChild(double Share, RexLayoutNode Node);
public sealed record RexSplitLayout(
  RexLayoutAxis Axis,
  IReadOnlyList<RexLayoutChild> Children,
  string? SplitId = null) : RexLayoutNode;
public sealed record RexLayerInfo(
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
  IReadOnlyList<string>? AncestorProcesses = null,
  string? Status = null,
  string? CreatorName = null,
  string? Flavor = null,
  string? HostId = null,
  int BlockCount = 0,
  bool IsRemote = false,
  IReadOnlyList<RexWindowBlock>? Blocks = null,
  RexLayoutNode? Layout = null,
  string? ZoomedBlockId = null,
  bool Zoomed = false,
  IReadOnlyList<RexLayerInfo>? Layers = null,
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
/// 终端视口上的一次 Kitty 图形放置（当前动画帧）。
/// Layer：0 在单元格背景之下，1 在文字之下，2 在文字之上。
/// Format 与 libghostty 图像格式枚举一致：0 RGB、1 RGBA、2 PNG、3 GrayAlpha、4 Gray。
/// CellOffsetX/Y 为相对首个单元格左上角的亚单元格像素偏移，目标区域尾端相应收缩。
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
  IReadOnlyList<TerminalSelectionSpan>? Selection = null,
  ulong ScrollbarTotal = 0,
  ulong ScrollbarOffset = 0,
  ulong ScrollbarViewportRows = 0,
  string? CursorShape = null,
  string? CursorTextHex = null);

// 切回后台设备时重建活动窗口数据流，让服务端重发 GHOSTSNP 快照而不是只补增量 VT。
public interface IRexStreamRefresh
{
  Task RefreshActiveStreamsAsync(CancellationToken ct = default);
}

// 协议层与 UI 之间的会话控制与数据通道，由平台宿主注入实现。
public interface IRexSessionClient : IAsyncDisposable
{
  // 当前 attach 的会话，供切 tab 前按协议判断是否需要 session.attach。
  string? SessionId { get; }
  event Action<RexConnectionState, string>? StateChanged;
  event Action<string>? SessionTitleChanged;
  event Action<RexSessionInfo>? SessionViewChanged;
  event Action<RexTerminalGridSize>? GridSizeChanged;
  event Action<RexTerminalColors>? ColorsChanged;
  event Action<byte[]>? SnapshotReceived;
  event Action<byte[]>? VtDataReceived;
  event Action<int>? ChildExited;
  /// <summary>服务端会话列表变化（session_created / destroyed / moved、attach_all）。</summary>
  event Action<IReadOnlyList<RexSessionEntryInfo>>? SessionListChanged;
  /// <summary>服务端主机列表变化（hosts.list / put / remove）。</summary>
  event Action<IReadOnlyList<RexHostInfo>>? HostListChanged;
  /// <summary>OSC 7501 程序状态变化（对应某个 block 或窗口）。</summary>
  event Action<RexActivityState>? ActivityChanged;

  // ── Per-block terminal streams (multi-block) ──
  /// <summary>收到指定 block 的 GHOSTSNP 终端快照。</summary>
  event Action<string, byte[]>? BlockSnapshotReceived;
  /// <summary>收到指定 block 的实时 VT 字节流。</summary>
  event Action<string, byte[]>? BlockVtDataReceived;
  /// <summary>收到指定 block 的网格尺寸 APC。</summary>
  event Action<string, RexTerminalGridSize>? BlockGridSizeChanged;
  /// <summary>收到指定 block 的主题颜色 APC。</summary>
  event Action<string, RexTerminalColors>? BlockColorsChanged;
  /// <summary>指定 block 的子进程退出。</summary>
  event Action<string, int>? BlockChildExited;

  // 当前绑定终端数据流的 block，用于帧缓存。
  string? ActiveBlockId { get; }

  // endpoint 支持 unix:///path、ws://host:port 或 wss://host:port。
  Task ConnectAsync(string endpoint, CancellationToken ct = default);

  // 经 client.key 发送，让服务端 Lua 绑定先看到；键名如 "enter"、"ctrl+c"、"arrow_up"、"A"。
  Task SendKeyAsync(string key, CancellationToken ct = default);

  // 来自系统输入法通道的真实输入：单字符走 client.key 以触发 Lua 绑定，
  // 较长提交改走 block.write。
  Task SendTextAsync(string text, CancellationToken ct = default);

  // 经 block.event 发送带括号标记的粘贴。
  Task SendPasteAsync(string text, CancellationToken ct = default);

  // 向指定 block 粘贴（右键非聚焦分屏时使用）。
  Task SendPasteToBlockAsync(string blockId, string text, CancellationToken ct = default) => SendPasteAsync(text, ct);

  // 经 block.event 转发终端鼠标事件给 block 内程序。
  Task SendMouseAsync(string blockId, string action, string? button, IReadOnlyList<string>? buttons,
    string mods, int col, int row, CancellationToken ct = default) => Task.CompletedTask;

  // 经 block.event 转发终端滚轮事件给 block 内程序。
  Task SendWheelAsync(string blockId, double deltaX, double deltaY, string deltaMode,
    string mods, int col, int row, CancellationToken ct = default) => Task.CompletedTask;

  // 激活窗口并把终端数据流切到其聚焦 block。
  Task<bool> FocusWindowAsync(string windowId, CancellationToken ct = default);

  // 对应 session.focus_next_window / session.focus_previous_window。
  Task<bool> CycleWindowAsync(bool next, CancellationToken ct = default);

  // 在配对服务上创建带一个 shell 窗口的会话并附着。
  Task<string?> CreateSessionAsync(CancellationToken ct = default);

  Task<string?> NewWindowAsync(CancellationToken ct = default);

  // shellPath 为 null 时使用默认 shell。
  Task<string?> NewWindowAsync(string? shellPath, CancellationToken ct = default) => NewWindowAsync(ct);

  // destroyEmptySession 决定关掉最后标签后是否销毁空 session；keepUndo 关闭最后标签时保留撤销期。
  Task CloseWindowAsync(string windowId, bool destroyEmptySession = true, bool keepUndo = true, CancellationToken ct = default);

  Task NewSplitAsync(string direction, CancellationToken ct = default);

  Task FocusDirectionAsync(string direction, CancellationToken ct = default);

  // 对应 session.focus_next_block / session.focus_previous_block。
  Task<bool> FocusNextBlockAsync(bool previous = false, CancellationToken ct = default);

  // 对应 block.close；undoable 为 true 时保留 block 供 client.undo_close 恢复。
  Task CloseBlockAsync(string blockId, bool undoable = true, CancellationToken ct = default);

  // 对应 com.superlogical.terminal.clear，同时清空屏幕与 scrollback。
  Task ClearTerminalAsync(string blockId, CancellationToken ct = default);

  // 对应 com.superlogical.terminal.reset。
  Task ResetTerminalAsync(string blockId, CancellationToken ct = default);

  // 对应 session.focus_block：激活所属窗口并将输入路由到该 block。
  Task<bool> FocusBlockAsync(string blockId, CancellationToken ct = default);

  // 对应 session.resize_block。
  Task<bool> ResizeBlockAsync(string sessionId, string beforeBlockId, string afterBlockId, string direction, double ratio, CancellationToken ct = default);

  // 对应 session.zoom_block；zoom 为 null 时切换。
  Task<bool> ZoomBlockAsync(string? blockId = null, bool? zoom = null, CancellationToken ct = default);

  Task<bool> SwapBlocksAsync(string blockId, string otherBlockId, CancellationToken ct = default);

  // 对应 session.move_block，把 block 移到锚点 block 旁的新分屏。
  Task<bool> MoveBlockAsync(string blockId, string anchorBlockId, string side, string direction, double ratio = 0.5, CancellationToken ct = default);

  // ── Floating layers (session.new_layer / float_block / resize_layer / set_layer_state / close_layer / raise_layer / lower_layer) ──
  // 创建带一个 shell block 的浮动层，返回新 layer id。
  Task<string?> NewLayerAsync(double x, double y, double w, double h, string? flavor = null, bool focus = true, CancellationToken ct = default);
  // 把平铺 block 移入新浮动层，返回新 layer id。
  Task<string?> LayerBlockAsync(string blockId, double x, double y, double w, double h, CancellationToken ct = default);
  // 边界参数为窗口尺寸的比例值。
  Task<bool> ResizeLayerAsync(string layerId, double x, double y, double w, double h, CancellationToken ct = default);
  // focus 为 true 时在同一次变更里置顶并聚焦。
  Task<bool> SetLayerStateAsync(string layerId, bool minimized, bool focus = false, CancellationToken ct = default);
  // 连同层内所有 block 一起关闭。
  Task<bool> CloseLayerAsync(string layerId, CancellationToken ct = default);
  // relativeLayerId 指定只抬到某个浮动层之上。
  Task<bool> RaiseLayerAsync(string layerId, string? relativeLayerId = null, CancellationToken ct = default);
  // relativeLayerId 指定只压到某个浮动层之下。
  Task<bool> LowerLayerAsync(string layerId, string? relativeLayerId = null, CancellationToken ct = default);

  Task UndoCloseAsync(CancellationToken ct = default);

  // 重新读取 session.view 并发布补充后的窗口列表。
  Task RefreshViewAsync(CancellationToken ct = default);
  // 新订阅者（如切换活动设备）接入时补发当前快照；客户端自身的去重缓存不会重复广播。
  void PublishCurrentState();

  Task SendFocusAsync(bool focused, CancellationToken ct = default);

  // 先声明 block 所有权，再请求终端网格尺寸。
  Task ResizeAsync(int cols, int rows, int cellWidthPx, int cellHeightPx, CancellationToken ct = default);

  // 同 ResizeAsync，但针对指定 block（多分屏）。
  Task ResizeBlockAsync(string blockId, int cols, int rows, int cellWidthPx, int cellHeightPx, CancellationToken ct = default);

  Task SetThemeAsync(bool dark, CancellationToken ct = default);

  Task SetBlockThemeAsync(string blockId, bool dark, CancellationToken ct = default);

  // ── Sessions (objects on the connected service) ──
  Task<IReadOnlyList<RexSessionEntryInfo>> ListSessionsAsync(CancellationToken ct = default);
  Task<bool> SelectSessionAsync(string sessionId, CancellationToken ct = default);
  Task<bool> RenameSessionAsync(string sessionId, string label, CancellationToken ct = default);
  Task<bool> CloseSessionAsync(string sessionId, CancellationToken ct = default, bool keepUndo = true);

  // ── Hosts (multi-host management) ──
  Task<IReadOnlyList<RexHostInfo>> ListHostsAsync(CancellationToken ct = default);
  Task<bool> PutHostAsync(string? id, string label, IReadOnlyList<string> endpoints, CancellationToken ct = default);
  Task<bool> RemoveHostAsync(string id, CancellationToken ct = default);

  // ── Sessions / tabs / windows (multi-tab editing) ──
  Task<bool> MoveSessionAsync(string sessionId, string? beforeSessionId, CancellationToken ct = default);
  Task<bool> RenameWindowAsync(string windowId, string label, CancellationToken ct = default);
  Task<bool> MoveWindowAsync(string windowId, string? beforeWindowId, CancellationToken ct = default);
  Task<bool> MoveWindowAsync(string sessionId, string windowId, string? beforeWindowId, CancellationToken ct = default);
  Task<bool> CloseOtherWindowsAsync(string keepWindowId, CancellationToken ct = default);

  // ── OSC 7501 program status ──
  Task<IReadOnlyList<RexProgramStatusRecord>> GetProgramStatusAsync(string blockId, CancellationToken ct = default);
  Task SubscribeActivityAsync(CancellationToken ct = default);

  // ── Client Lua / plugins (Rex server-side Lua) ──
  // 对应 client.set_script；空列表表示卸载全部脚本。
  Task<ClientScriptResult> SetScriptAsync(IReadOnlyList<ClientScript> scripts, CancellationToken ct = default);
  // 对应 client.keymap，返回合并后的绑定与动作。
  Task<ClientKeymapInfo> GetKeymapAsync(IReadOnlyList<ClientAction>? clientActions = null, CancellationToken ct = default);
  // 对应 server.config_reload，让服务器重读原生配置（rexpkg 插件安装后调用）。
  Task<IReadOnlyList<ClientDiagnostic>> ServerConfigReloadAsync(CancellationToken ct = default);
  // 对应 client.action，以当前客户端身份执行配置或 block 动作。
  Task PerformClientActionAsync(string action, string? sessionId = null, string? blockId = null, JsonObject? args = null, string? origin = null, CancellationToken ct = default);
  // 回应 client_call_requested / client_perform_requested / client_prompt_requested 事件。
  Task ReplyClientCallAsync(string callId, JsonElement? result = null, string? errorCode = null, string? errorMessage = null, CancellationToken ct = default);
}

/// <summary>本地终端仿真器契约，桌面端由 libghostty-vt 实现。</summary>
public interface ITerminalEngine : IDisposable
{
  // 解析带 magic 的 GHOSTSNP 快照；尾部剩余字节属于实时 VT 流，需继续写入。
  bool LoadSnapshot(ReadOnlySpan<byte> snapshotWithMagic, out byte[] trailingVt);

  void WriteVt(ReadOnlySpan<byte> bytes);
  void Resize(int cols, int rows);
  void ScrollBy(int deltaLines);
  void ScrollToTop();
  void ScrollToBottom();
  void ScrollToRow(int row) { }
  int Cols { get; }
  int Rows { get; }
  TerminalFrame CaptureFrame();

  // ── Find Bar search (libghostty-vt ghostty_search_*; covers scrollback) ──
  // 设置查找词；null 或空串表示清除。
  void SetSearchNeedle(string? needle);
  void RunSearch();
  // 必要时滚动视口以显示选中的匹配项。
  bool SearchSelect(bool previous);
  int SearchTotalMatches { get; }
  // 选中匹配的下标（新→旧），未选中为 -1。
  int SearchSelectedIndex { get; }

  // ── Search mode (regex / case-sensitive); default native behavior when both false ──
  void SetSearchMode(bool regex, bool caseSensitive) { }

  // ── Selection / copy ──
  void SelectAll() { }
  void ClearSelection() { }
  bool HasSelection => false;
  // 起止单元格坐标均为闭区间（row, col）。
  void SetSelection(int startRow, int startCol, int endRow, int endCol, bool rectangle = false) { }
  // 返回屏幕与 scrollback 中选中的文本，无选中时为 null。
  string? GetSelectedText() => null;

  // ── Cell pixel metrics (for Kitty placement geometry) ──
  void SetCellPixelSize(double cellWidthPx, double cellHeightPx) { }

  // ── Terminal input modes (used to decide whether mouse events go to the app or local UI) ──
  // 程序启用 xterm 鼠标追踪模式（9/1000/1002/1003）时为 true，用于决定鼠标事件归属。
  bool IsMouseTrackingEnabled => false;
}

public interface ITerminalThemeEngine
{
  void ApplyTheme(Theme? theme);
}

/// <summary>由平台宿主提供的自绘终端视图。</summary>
public interface ITerminalCanvas
{
  Node Element { get; }
  void UpdateFrame(TerminalFrame frame);
  void SetFont(string fontFamily, double fontSizePx, double lineHeightFactor);
  // 应用与平台无关的终端外观选项；默认空实现以兼容无头/测试宿主。
  void SetAppearance(awaex.Settings.CommonSettings.TerminalOptions options) { }
  // 仅触发重绘（如背景或透明度变化）。
  void InvalidatePaint() { }
  // 滚动条拖动期间保持加粗态。
  void SetScrollbarActive(bool active) { }
  // 复制后短暂高亮选区作为反馈。
  void FlashSelection() { }
  // 实际单元格宽度（px），未测量时为 0。
  double CellWidthPx => 0;
  // 实际单元格高度（px），未测量时为 0。
  double CellHeightPx => 0;
  // 首次绘制、字体或 DPI 变化导致单元格尺寸改变时触发。
  event Action<double, double>? CellMetricsChanged
  {
    add { }
    remove { }
  }
}

/// <summary>平台宿主注入的工厂与回调集合。</summary>
public static class AppServices
{
  public static Func<IRexSessionClient>? RexClientFactory { get; set; }
  public static Func<ITerminalEngine>? TerminalEngineFactory { get; set; }
  public static Func<ITerminalCanvas>? TerminalCanvasFactory { get; set; }

  /// <summary>
  /// 每个 block 独立的终端引擎工厂；为 null 时回退到 TerminalEngineFactory。
  /// 共用单引擎的宿主必须提供此工厂，才能正确渲染多个 block。
  /// </summary>
  public static Func<ITerminalEngine>? BlockTerminalEngineFactory { get; set; }

  public static Func<ITerminalEngine, ITerminalCanvas>? BlockTerminalCanvasFactory { get; set; }

  // 宿主提供的 GHOSTSNP 完整性探测；为 null 时数据流层回退到 resize APC 边界。
  public static Func<byte[], bool>? SnapshotCompleteProbe { get; set; }

  // 宿主系统提示音回调，名称取 "Bell"、"Loading"、"Attention"、"Error"、"Success"。
  public static Action<string>? PlayNotificationSound { get; set; }

  // 处理终端发出的 OSC 9 / OSC 777 通知。
  public static Action<string, string>? ShowTerminalNotification { get; set; }
}
