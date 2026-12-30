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
    if (!TryBlockCell(e, block, out int row, out int col)) return;

    bool shift = (e.Modifiers & KeyModifiers.Shift) != 0;
    string mods = RexMouseMap.FormatModifiers(e.Modifiers);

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
    double contentX = block.Rect.X;
    double contentY = block.Rect.Y + (block.Layer is not null ? BlockLayout.LayerHeaderHeight : 0);
    int cols = block.Cols > 0 ? block.Cols : (_controller()?.Cols ?? 80);
    int rows = block.Rows > 0 ? block.Rows : (_controller()?.Rows ?? 24);
    if (cols <= 0) cols = 1;
    if (rows <= 0) rows = 1;
    col = (int)Math.Floor((lx - contentX) / cellW);
    row = (int)Math.Floor((ly - contentY) / cellH);
    col = Math.Clamp(col, 0, cols - 1);
    row = Math.Clamp(row, 0, rows - 1);
    return true;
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
