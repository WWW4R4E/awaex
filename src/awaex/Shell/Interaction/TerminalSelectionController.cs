using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Awaex.Protocol;
using AwAUI;
using AwAUI.Platform;
using AwAUI.UI;
using awaex.Shell.Services;
using awaex.Settings;

namespace awaex.Shell.Interaction;

// 终端块指针交互：鼠标上报、文本选区与自动复制；视图层只把事件转发进来。
public sealed class TerminalSelectionController
{
  public const string BlockIdPrefix = "awaex-block-";

  readonly Ref<Element> _terminalHostRef;
  readonly Func<SessionController?> _controller;
  readonly Func<IReadOnlyList<TerminalBlock>> _getBlocks;
  readonly Func<string> _getFocusedBlockId;
  readonly Func<string> _getComposeBlockId;
  readonly Func<CommonSettings.TerminalOptions> _getTerminalOptions;
  readonly Action _clearActionHint;
  readonly Action _closeCompose;
  readonly Func<string, Task> _pasteFromClipboard;
  readonly Func<string, Task> _setClipboardText;

  string? _selectionBlockId;
  long _selectionPointerId;
  int _selectionAnchorRow;
  int _selectionAnchorCol;
  int _selectionLastRow = -1;
  int _selectionLastCol = -1;
  bool _selectionMoved;

  string? _terminalMouseBlockId;
  long _terminalMousePointerId;
  string? _terminalMouseButton;
  string? _middleScrollBlockId;
  long _middleScrollPointerId;
  Element? _middleScrollTarget;
  double _middleScrollStartY;
  double _middleScrollLastY;
  double _middleScrollRemainder;
  bool _middleScrollDragging;
  string? _scrollbarBlockId;
  long _scrollbarPointerId;
  double _scrollbarGrabOffset;

  public TerminalSelectionController(
    Ref<Element> terminalHostRef,
    Func<SessionController?> controller,
    Func<IReadOnlyList<TerminalBlock>> getBlocks,
    Func<string> getFocusedBlockId,
    Func<string> getComposeBlockId,
    Func<CommonSettings.TerminalOptions> getTerminalOptions,
    Action clearActionHint,
    Action closeCompose,
    Func<string, Task> pasteFromClipboard,
    Func<string, Task> setClipboardText)
  {
    _terminalHostRef = terminalHostRef;
    _controller = controller;
    _getBlocks = getBlocks;
    _getFocusedBlockId = getFocusedBlockId;
    _getComposeBlockId = getComposeBlockId;
    _getTerminalOptions = getTerminalOptions;
    _clearActionHint = clearActionHint;
    _closeCompose = closeCompose;
    _pasteFromClipboard = pasteFromClipboard;
    _setClipboardText = setClipboardText;
  }

  public static string BlockElementId(string blockId) => BlockIdPrefix + blockId;

  public static string? StripIdPrefix(string? id, string prefix) =>
    id is not null && id.StartsWith(prefix, StringComparison.Ordinal)
    ? id.Substring(prefix.Length)
    : null;

  public static string? BlockIdFromElementId(string? id) => StripIdPrefix(id, BlockIdPrefix);

  public void OnBlockPointerDown(PointerEvent e)
  {
    if (_getComposeBlockId().Length > 0) _closeCompose();
    _clearActionHint();
    // 右键菜单的锚点由终端宿主上的 ContextMenuTrigger 从冒泡上来的事件里取，这类点击不能在这里截断；
    // 右键粘贴时则要拦下默认行为，否则 Trigger 仍然会弹菜单。
    if (e.Button == PointerButtons.Right && !UiPresentation.OpensContextMenu(e)) e.PreventDefault();
    if (!UiPresentation.OpensContextMenu(e)) e.StopPropagation();
    var blockId = BlockIdFromElementId(e.CurrentTarget?.Id);
    TerminalBlock? block = null;
    if (!string.IsNullOrEmpty(blockId))
    {
      block = _controller()?.GetBlock(blockId!);
      if (block?.Layer is { } f)
        _ = _controller()?.FocusLayerBlockAsync(blockId!, f.LayerId);
      else
        _ = _controller()?.FocusBlockAsync(blockId!);
    }
    _terminalHostRef.Current?.Focus();
    _ = _controller()?.SendFocusAsync(true);

    if (block is null || blockId is null) return;
    if ((e.Button & PointerButtons.Left) != 0 && TryBeginScrollbarDrag(e, block)) return;
    if (!TryBlockCell(e, block, out int row, out int col)) return;

    bool shift = (e.Modifiers & KeyModifiers.Shift) != 0;
    string mods = RexMouseMap.FormatModifiers(e.Modifiers);

    if ((e.Button & PointerButtons.Middle) != 0 && _getTerminalOptions().ScrollWithWheelClick)
    {
      _middleScrollBlockId = blockId;
      _middleScrollPointerId = e.PointerId;
      _middleScrollTarget = e.CurrentTarget;
      _middleScrollStartY = e.Position.Y;
      _middleScrollLastY = e.Position.Y;
      _middleScrollRemainder = 0;
      _middleScrollDragging = false;
      try { e.CurrentTarget?.SetPointerCapture(e.PointerId); } catch { }
      return;
    }

    // Right-click stays terminal-local: paste (default) or the context menu, even when
    // the running TUI has enabled mouse reporting (e.g. opencode).
    if ((e.Button & PointerButtons.Right) != 0)
    {
      if (!UiPresentation.OpensContextMenu(e))
        _ = _pasteFromClipboard(blockId);
      return;
    }

    // Middle-click paste is an explicit local preference; otherwise let the app see it.
    if ((e.Button & PointerButtons.Middle) != 0 &&
        SettingsStore.GetBool("terminal.paste_on_middle_click"))
    {
      _ = _pasteFromClipboard(blockId);
      return;
    }

    if (block.Engine.IsMouseTrackingEnabled && !shift)
    {
      string? button = RexMouseMap.PointerButtonName(e.Button);
      if (button is null) return;
      _terminalMouseBlockId = blockId;
      _terminalMousePointerId = e.PointerId;
      _terminalMouseButton = button;
      try { e.CurrentTarget?.SetPointerCapture(e.PointerId); } catch { }
      var held = e.Buttons != PointerButtons.None ? e.Buttons : e.Button;
      _ = _controller()?.SendMouseAsync(blockId, "press", button,
          RexMouseMap.HeldButtonNames(held), mods, col, row);
      return;
    }

    // Only the primary mouse button starts a local text selection.
    if ((e.Button & PointerButtons.Left) == 0) return;

    _selectionBlockId = blockId;
    _selectionPointerId = e.PointerId;
    _selectionAnchorRow = row;
    _selectionAnchorCol = col;
    _selectionLastRow = row;
    _selectionLastCol = col;
    _selectionMoved = false;
    try { e.CurrentTarget?.SetPointerCapture(e.PointerId); } catch { }
    _controller()?.SetSelection(row, col, row, col);
  }

  public void OnBlockPointerMove(PointerEvent e)
  {
    if (_scrollbarBlockId is { } scrollbarBlockId && e.PointerId == _scrollbarPointerId)
    {
      var scrollbarBlock = _controller()?.GetBlock(scrollbarBlockId);
      if (scrollbarBlock is not null) UpdateScrollbarDrag(e.Position, scrollbarBlock);
      return;
    }
    if (_middleScrollBlockId is { } middleBlockId && e.PointerId == _middleScrollPointerId)
    {
      var middleBlock = _controller()?.GetBlock(middleBlockId);
      if (middleBlock is null) return;
      double y = e.Position.Y;
      if (!_middleScrollDragging && Math.Abs(y - _middleScrollStartY) < 4) return;
      _middleScrollDragging = true;
      e.PreventDefault();
      e.StopPropagation();
      _middleScrollRemainder += y - _middleScrollLastY;
      _middleScrollLastY = y;
      double cellHeight = middleBlock.Canvas.CellHeightPx;
      if (cellHeight <= 0) cellHeight = _controller()?.CellHeightPx ?? 16;
      int rows = (int)(_middleScrollRemainder / cellHeight);
      if (rows != 0)
      {
        _middleScrollRemainder -= rows * cellHeight;
        _controller()?.ScrollBy(rows);
      }
      return;
    }
    if (_terminalMouseBlockId is { } mouseBlockId && e.PointerId == _terminalMousePointerId)
    {
      var dragBlock = _controller()?.GetBlock(mouseBlockId);
      if (dragBlock is not null && TryBlockCell(e, dragBlock, out int mRow, out int mCol))
      {
        _ = _controller()?.SendMouseAsync(mouseBlockId, "motion", null,
            RexMouseMap.HeldButtonNames(e.Buttons),
            RexMouseMap.FormatModifiers(e.Modifiers), mCol, mRow);
      }
      return;
    }
    var blockId = _selectionBlockId;
    if (blockId is null || e.PointerId != _selectionPointerId) return;
    var block = _controller()?.GetBlock(blockId);
    if (block is null) return;
    if (!TryBlockCell(e, block, out int row, out int col)) return;
    if (row == _selectionLastRow && col == _selectionLastCol) return;
    _selectionLastRow = row;
    _selectionLastCol = col;
    if (row != _selectionAnchorRow || col != _selectionAnchorCol)
      _selectionMoved = true;
    _controller()?.SetSelection(_selectionAnchorRow, _selectionAnchorCol, row, col);
  }

  public void OnBlockPointerUp(PointerEvent e)
  {
    if (_scrollbarBlockId is not null && e.PointerId == _scrollbarPointerId)
    {
      try { e.CurrentTarget?.ReleasePointerCapture(e.PointerId); } catch { }
      _controller()?.GetBlock(_scrollbarBlockId)?.Canvas.SetScrollbarActive(false);
      _scrollbarBlockId = null;
      return;
    }
    if (_middleScrollBlockId is { } middleBlockId && e.PointerId == _middleScrollPointerId)
    {
      var middleBlock = _controller()?.GetBlock(middleBlockId);
      bool dragged = _middleScrollDragging;
      try { _middleScrollTarget?.ReleasePointerCapture(e.PointerId); } catch { }
      ResetMiddleScrollDrag();
      if (!dragged && middleBlock is not null && TryBlockCell(e, middleBlock, out int row, out int col))
      {
        if (SettingsStore.GetBool("terminal.paste_on_middle_click"))
        {
          _ = _pasteFromClipboard(middleBlockId);
        }
        else if (middleBlock.Engine.IsMouseTrackingEnabled)
        {
          string mods = RexMouseMap.FormatModifiers(e.Modifiers);
          _ = _controller()?.SendMouseAsync(middleBlockId, "press", "middle", ["middle"], mods, col, row);
          _ = _controller()?.SendMouseAsync(middleBlockId, "release", "middle", null, mods, col, row);
        }
      }
      return;
    }
    if (_terminalMouseBlockId is { } mouseBlockId && e.PointerId == _terminalMousePointerId)
    {
      var dragBlock = _controller()?.GetBlock(mouseBlockId);
      string? button = RexMouseMap.PointerButtonName(e.Button) ?? _terminalMouseButton;
      try { e.CurrentTarget?.ReleasePointerCapture(e.PointerId); } catch { }
      _terminalMouseBlockId = null;
      _terminalMouseButton = null;
      if (dragBlock is not null && button is not null && TryBlockCell(e, dragBlock, out int mRow, out int mCol))
      {
        _ = _controller()?.SendMouseAsync(mouseBlockId, "release", button,
            RexMouseMap.HeldButtonNames(e.Buttons),
            RexMouseMap.FormatModifiers(e.Modifiers), mCol, mRow);
      }
      return;
    }
    if (_selectionBlockId is null || e.PointerId != _selectionPointerId) return;
    bool moved = _selectionMoved;
    try { e.CurrentTarget?.ReleasePointerCapture(e.PointerId); } catch { }
    ResetSelectionDrag();
    if (!moved) _controller()?.ClearSelection();
    else if (_getTerminalOptions().CopyOnSelection) _ = AutoCopySelectionAsync();
  }

  public async Task AutoCopySelectionAsync()
  {
    var selected = _controller()?.GetSelectedText();
    if (string.IsNullOrEmpty(selected)) return;
    try
    {
      await _setClipboardText(selected);
      _controller()?.FlashSelection();
    }
    catch { }
  }

  public void OnBlockPointerCancel(PointerEvent e)
  {
    if (_scrollbarBlockId is not null && e.PointerId == _scrollbarPointerId)
    {
      try { e.CurrentTarget?.ReleasePointerCapture(e.PointerId); } catch { }
      _controller()?.GetBlock(_scrollbarBlockId)?.Canvas.SetScrollbarActive(false);
      _scrollbarBlockId = null;
      return;
    }
    if (_middleScrollBlockId is not null && e.PointerId == _middleScrollPointerId)
    {
      try { _middleScrollTarget?.ReleasePointerCapture(e.PointerId); } catch { }
      ResetMiddleScrollDrag();
      return;
    }
    if (_terminalMouseBlockId is { } mouseBlockId && e.PointerId == _terminalMousePointerId)
    {
      string? button = _terminalMouseButton;
      try { e.CurrentTarget?.ReleasePointerCapture(e.PointerId); } catch { }
      _terminalMouseBlockId = null;
      _terminalMouseButton = null;
      if (button is not null)
      {
        var dragBlock = _controller()?.GetBlock(mouseBlockId);
        if (dragBlock is not null && TryBlockCell(e, dragBlock, out int mRow, out int mCol))
        {
          _ = _controller()?.SendMouseAsync(mouseBlockId, "release", button, null,
              RexMouseMap.FormatModifiers(e.Modifiers), mCol, mRow);
        }
      }
      return;
    }
    if (_selectionBlockId is null || e.PointerId != _selectionPointerId) return;
    bool moved = _selectionMoved;
    try { e.CurrentTarget?.ReleasePointerCapture(e.PointerId); } catch { }
    ResetSelectionDrag();
    if (!moved) _controller()?.ClearSelection();
  }

  public void ResetSelectionDrag()
  {
    _selectionBlockId = null;
    _selectionLastRow = -1;
    _selectionLastCol = -1;
    _selectionMoved = false;
  }

  void ResetMiddleScrollDrag()
  {
    _middleScrollBlockId = null;
    _middleScrollTarget = null;
    _middleScrollDragging = false;
    _middleScrollRemainder = 0;
  }

  public bool TryBlockCell(PointerEvent e, TerminalBlock block, out int row, out int col) =>
    TryBlockCell(e.Position, block, out row, out col);

  public bool TryBlockCell(Point position, TerminalBlock block, out int row, out int col)
  {
    row = 0;
    col = 0;
    var host = _terminalHostRef.Current;
    var bounds = host?.GetBoundingClientRect();
    double lx = position.X - (bounds?.X ?? 0);
    double ly = position.Y - (bounds?.Y ?? 0);
    double cellW = block.Canvas.CellWidthPx > 0 ? block.Canvas.CellWidthPx : (_controller()?.CellWidthPx ?? 8);
    double cellH = block.Canvas.CellHeightPx > 0 ? block.Canvas.CellHeightPx : (_controller()?.CellHeightPx ?? 16);
    if (cellW <= 0) cellW = 8;
    if (cellH <= 0) cellH = 16;
    var viewport = _controller()?.GetCanvasViewport(block)
      ?? BlockLayout.ComputeCanvasViewport(
        block.Rect,
        block.Layer is not null,
        SettingsStore.GetString("interface.block_style"),
        SettingsStore.GetDouble("interface.padding_x"),
        SettingsStore.GetDouble("interface.padding_y"));
    int cols = block.Cols > 0 ? block.Cols : (_controller()?.Cols ?? 80);
    int rows = block.Rows > 0 ? block.Rows : (_controller()?.Rows ?? 24);
    if (cols <= 0) cols = 1;
    if (rows <= 0) rows = 1;
    col = (int)Math.Floor((lx - viewport.X) / cellW);
    row = (int)Math.Floor((ly - viewport.Y) / cellH);
    col = Math.Clamp(col, 0, cols - 1);
    row = Math.Clamp(row, 0, rows - 1);
    return true;
  }

  bool TryBeginScrollbarDrag(PointerEvent e, TerminalBlock block)
  {
    var frame = block.LastFrame;
    if (frame is null || frame.ScrollbarTotal <= frame.ScrollbarViewportRows || frame.ScrollbarViewportRows == 0)
      return false;
    var host = _terminalHostRef.Current;
    var bounds = host?.GetBoundingClientRect();
    double lx = e.Position.X - (bounds?.X ?? 0);
    double ly = e.Position.Y - (bounds?.Y ?? 0);
    var viewport = _controller()?.GetCanvasViewport(block)
      ?? BlockLayout.ComputeCanvasViewport(block.Rect, block.Layer is not null, "Compact", 0, 0);
    double gutter = BlockLayout.ScrollbarGutter;
    double trackX = viewport.X + viewport.Width;
    double trackRight = trackX + gutter + 2;
    if (lx < trackX || lx > trackRight || ly < viewport.Y || ly > viewport.Y + viewport.Height)
      return false;

    // 与 GhosttyTerminalCanvas.PaintScrollbar 的 4px 上下留白保持一致。
    float trackHeight = (float)Math.Max(1, viewport.Height - 8);
    float thumbHeight = Math.Clamp(trackHeight * (float)viewportRowsRatio(frame), 18f, trackHeight);
    double travel = Math.Max(0, trackHeight - thumbHeight);
    double maxOffset = frame.ScrollbarTotal - frame.ScrollbarViewportRows;
    double thumbTop = maxOffset <= 0 ? 0 : travel * frame.ScrollbarOffset / maxOffset;
    bool onThumb = ly >= viewport.Y + 4 + thumbTop && ly <= viewport.Y + 4 + thumbTop + thumbHeight;
    _scrollbarBlockId = block.BlockId;
    _scrollbarPointerId = e.PointerId;
    _scrollbarGrabOffset = onThumb ? ly - (viewport.Y + 4 + thumbTop) : thumbHeight / 2.0;
    block.Canvas.SetScrollbarActive(true);
    if (!onThumb) UpdateScrollbarDrag(e.Position, block);
    e.StopPropagation();
    e.PreventDefault();
    try { e.CurrentTarget?.SetPointerCapture(e.PointerId); } catch { }
    return true;
  }

  static double viewportRowsRatio(Awaex.TerminalFrame frame) =>
    frame.ScrollbarViewportRows == 0 ? 1 : (double)frame.ScrollbarViewportRows / frame.ScrollbarTotal;

  void UpdateScrollbarDrag(Point position, TerminalBlock block)
  {
    var frame = block.LastFrame;
    if (frame is null || frame.ScrollbarTotal <= frame.ScrollbarViewportRows) return;
    var host = _terminalHostRef.Current;
    var bounds = host?.GetBoundingClientRect();
    double ly = position.Y - (bounds?.Y ?? 0);
    var viewport = _controller()?.GetCanvasViewport(block)
      ?? BlockLayout.ComputeCanvasViewport(block.Rect, block.Layer is not null, "Compact", 0, 0);
    float trackHeight = (float)Math.Max(1, viewport.Height - 8);
    float thumbHeight = Math.Clamp(trackHeight * (float)viewportRowsRatio(frame), 18f, trackHeight);
    double travel = Math.Max(0, trackHeight - thumbHeight);
    double maxOffset = frame.ScrollbarTotal - frame.ScrollbarViewportRows;
    if (travel <= 0 || maxOffset <= 0) return;
    double thumbTop = Math.Clamp(ly - viewport.Y - 4 - _scrollbarGrabOffset, 0, travel);
    int row = (int)Math.Round(maxOffset * thumbTop / travel, MidpointRounding.AwayFromZero);
    _controller()?.ScrollToRow(block.BlockId, row);
  }

  public TerminalBlock? FindBlockAt(Point position)
  {
    var host = _terminalHostRef.Current;
    var bounds = host?.GetBoundingClientRect();
    double lx = position.X - (bounds?.X ?? 0);
    double ly = position.Y - (bounds?.Y ?? 0);
    var blocks = _getBlocks();
    for (int i = blocks.Count - 1; i >= 0; i--)
    {
      var p = blocks[i];
      if (!p.Visible) continue;
      double top = p.Rect.Y + (p.Layer is not null ? BlockLayout.LayerHeaderHeight : 0);
      if (lx >= p.Rect.X && lx < p.Rect.X + p.Rect.W &&
          ly >= top && ly < p.Rect.Y + p.Rect.H)
        return p;
    }
    return _controller()?.GetBlock(_getFocusedBlockId())
        ?? (blocks.Count > 0 ? blocks[0] : null);
  }
}
