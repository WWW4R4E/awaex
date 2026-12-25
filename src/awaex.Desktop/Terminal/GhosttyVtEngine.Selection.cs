using System;
using System.Collections.Generic;
using System.Text;
using Awaex;
using Ghostty.Vt.Raw;

namespace Awaex.Desktop.Terminal;

public sealed unsafe partial class GhosttyVtEngine
{
  // Active terminal selection. Grid refs point into the terminal's screen grid (which
  // includes scrollback), so selection can span scrollback rows. The selection is
  // invalidated whenever the terminal grid is replaced/resized (see ReleaseSearchLocked).
  private bool _hasSelection;
  private GhosttySelection _selection;

  private void ClearSelectionStateLocked()
  {
    _hasSelection = false;
    _selection = default;
  }

  private void EnsureTerminalHandleLocked()
  {
    // The native handle is set at construction and after snapshot load. Zero means the
    // engine has been disposed, so selection operations become safe no-ops.
  }

  private GhosttyPoint ScreenPoint(int col, int row)
  {
    var point = new GhosttyPoint { tag = GhosttyPointTag.GHOSTTY_POINT_TAG_SCREEN };
    point.value.coordinate = new GhosttyPointCoordinate { x = (ushort)col, y = (uint)row };
    return point;
  }

  private bool TryGridRefLocked(GhosttyPointTag tag, int col, int row, out GhosttyGridRef reference)
  {
    reference = new GhosttyGridRef { size = (nuint)sizeof(GhosttyGridRef) };
    if (_terminalHandle == IntPtr.Zero) return false;
    var point = new GhosttyPoint { tag = tag };
    point.value.coordinate = new GhosttyPointCoordinate { x = (ushort)col, y = (uint)row };
    var local = new GhosttyGridRef { size = (nuint)sizeof(GhosttyGridRef) };
    bool ok = GhosttyVtNative.ghostty_terminal_grid_ref(_terminalHandle, point, &local) == GhosttyResult.GHOSTTY_SUCCESS;
    if (ok) reference = local;
    return ok;
  }

  // unwrap=1 会把折行拼回一行，便于复制连续文本。
  private string? FormatSelectionLocked(GhosttySelection selection, byte unwrap)
  {
    if (_terminalHandle == IntPtr.Zero) return null;
    var local = selection;
    var options = new GhosttyTerminalSelectionFormatOptions
    {
      size = (nuint)sizeof(GhosttyTerminalSelectionFormatOptions),
      emit = GhosttyFormatterFormat.GHOSTTY_FORMATTER_FORMAT_PLAIN,
      unwrap = unwrap,
      trim = 0,
      selection = &local,
    };
    byte* ptr = null;
    nuint len = 0;
    var rc = GhosttyVtNative.ghostty_terminal_selection_format_alloc(
      _terminalHandle, null, options, &ptr, &len);
    if (rc != GhosttyResult.GHOSTTY_SUCCESS || ptr == null)
      return null;
    try
    {
      return len == 0 ? string.Empty : Encoding.UTF8.GetString(ptr, checked((int)len));
    }
    finally
    {
      GhosttyVtNative.ghostty_free(null, ptr, len);
    }
  }

  // 取屏幕与 scrollback 的纯文本供客户端查找使用。
  private string? FormatAllTextLocked()
  {
    EnsureTerminalHandleLocked();
    if (_terminalHandle == IntPtr.Zero) return null;
    var selection = new GhosttySelection { size = (nuint)sizeof(GhosttySelection) };
    if (GhosttyVtNative.ghostty_terminal_select_all(_terminalHandle, &selection) != GhosttyResult.GHOSTTY_SUCCESS)
      return null;
    return FormatSelectionLocked(selection, 0);
  }

  private IReadOnlyList<TerminalSelectionSpan>? ReadSelectionSpansLocked()
  {
    if (!_hasSelection || _terminalHandle == IntPtr.Zero) return null;

    var localSelection = _selection;
    GhosttyPointCoordinate startScreen;
    GhosttyPointCoordinate endScreen;
    if (GhosttyVtNative.ghostty_terminal_point_from_grid_ref(_terminalHandle, &localSelection.start,
        GhosttyPointTag.GHOSTTY_POINT_TAG_SCREEN, &startScreen) != GhosttyResult.GHOSTTY_SUCCESS ||
      GhosttyVtNative.ghostty_terminal_point_from_grid_ref(_terminalHandle, &localSelection.end,
        GhosttyPointTag.GHOSTTY_POINT_TAG_SCREEN, &endScreen) != GhosttyResult.GHOSTTY_SUCCESS)
    {
      // Grid refs became stale (e.g. terminal was replaced); drop the selection safely.
      ClearSelectionStateLocked();
      return null;
    }

    int rows = _terminal.Rows;
    int cols = _terminal.Cols;
    if (rows <= 0 || cols <= 0) return null;

    // Top visible screen row (scrollback-aware).
    if (!TryGridRefLocked(GhosttyPointTag.GHOSTTY_POINT_TAG_VIEWPORT, 0, 0, out var topRef))
      return null;
    GhosttyPointCoordinate topScreen;
    if (GhosttyVtNative.ghostty_terminal_point_from_grid_ref(_terminalHandle, &topRef,
        GhosttyPointTag.GHOSTTY_POINT_TAG_SCREEN, &topScreen) != GhosttyResult.GHOSTTY_SUCCESS)
      return null;

    int topRow = (int)topScreen.y;
    int startRow = (int)startScreen.y;
    int endRow = (int)endScreen.y;
    int startColRaw = (int)startScreen.x;
    int endColRaw = (int)endScreen.x;
    if (startRow > endRow || (startRow == endRow && startColRaw > endColRaw))
    {
      (startRow, endRow) = (endRow, startRow);
      (startColRaw, endColRaw) = (endColRaw, startColRaw);
    }

    bool rectangle = _selection.rectangle != 0;
    var spans = new List<TerminalSelectionSpan>(Math.Min(rows, endRow - startRow + 1));
    for (int r = 0; r < rows; r++)
    {
      int screenRow = topRow + r;
      int startCol;
      int endColInclusive;
      if (rectangle)
      {
        if (screenRow < startRow || screenRow > endRow) continue;
        startCol = Math.Min(startColRaw, endColRaw);
        endColInclusive = Math.Max(startColRaw, endColRaw);
      }
      else
      {
        if (screenRow < startRow || screenRow > endRow) continue;
        startCol = screenRow == startRow ? startColRaw : 0;
        endColInclusive = screenRow == endRow ? endColRaw : cols - 1;
      }

      startCol = Math.Clamp(startCol, 0, cols - 1);
      endColInclusive = Math.Clamp(endColInclusive, 0, cols - 1);
      int endColExclusive = endColInclusive + 1;
      if (endColExclusive <= startCol) continue;
      spans.Add(new TerminalSelectionSpan(r, startCol, endColExclusive));
    }

    return spans.Count == 0 ? null : spans;
  }

  public void SelectAll()
  {
    lock (_gate)
    {
      EnsureTerminalHandleLocked();
      if (_terminalHandle == IntPtr.Zero) return;
      var selection = new GhosttySelection { size = (nuint)sizeof(GhosttySelection) };
      if (GhosttyVtNative.ghostty_terminal_select_all(_terminalHandle, &selection) != GhosttyResult.GHOSTTY_SUCCESS)
        return;
      _selection = selection;
      _hasSelection = true;
    }
  }

  public void ClearSelection()
  {
    lock (_gate) ClearSelectionStateLocked();
  }

  public bool HasSelection
  {
    get { lock (_gate) return _hasSelection && _terminalHandle != IntPtr.Zero; }
  }

  public void SetSelection(int startRow, int startCol, int endRow, int endCol, bool rectangle = false)
  {
    lock (_gate)
    {
      EnsureTerminalHandleLocked();
      if (_terminalHandle == IntPtr.Zero) return;
      int rows = _terminal.Rows;
      int cols = _terminal.Cols;
      if (rows <= 0 || cols <= 0) return;
      // Inclusive viewport cell coordinates; reject anything out of range.
      if (startRow < 0 || startRow >= rows || endRow < 0 || endRow >= rows ||
        startCol < 0 || startCol >= cols || endCol < 0 || endCol >= cols)
        return;

      if (!TryGridRefLocked(GhosttyPointTag.GHOSTTY_POINT_TAG_VIEWPORT, startCol, startRow, out var startRef) ||
        !TryGridRefLocked(GhosttyPointTag.GHOSTTY_POINT_TAG_VIEWPORT, endCol, endRow, out var endRef))
        return;

      var selection = new GhosttySelection
      {
        size = (nuint)sizeof(GhosttySelection),
        start = startRef,
        end = endRef,
        rectangle = (byte)(rectangle ? 1 : 0),
      };

      var ordered = new GhosttySelection { size = (nuint)sizeof(GhosttySelection) };
      var rc = GhosttyVtNative.ghostty_terminal_selection_ordered(
        _terminalHandle, &selection, GhosttySelectionOrder.GHOSTTY_SELECTION_ORDER_FORWARD, &ordered);
      _selection = rc == GhosttyResult.GHOSTTY_SUCCESS ? ordered : selection;
      _hasSelection = true;
    }
  }

  public string? GetSelectedText()
  {
    lock (_gate)
    {
      if (!_hasSelection || _terminalHandle == IntPtr.Zero) return null;
      var selection = _selection;
      var text = FormatSelectionLocked(selection, 1);
      return string.IsNullOrEmpty(text) ? null : text;
    }
  }
}
