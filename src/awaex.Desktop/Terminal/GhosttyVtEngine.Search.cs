using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using Ghostty.Vt.Raw;

namespace Awaex.Desktop.Terminal;

public sealed unsafe partial class GhosttyVtEngine
{
  private nint _search;
  private string? _searchNeedle;

  // ── Search mode: always search the plain text of screen + scrollback and map character
  // offsets to display columns via libghostty's own width table. Native ghostty_search_*
  // returns character positions rather than grid columns for CJK wide glyphs, which shifts
  // highlight rectangles away from the matched text.
  private bool _searchRegex;
  private bool _searchCaseSensitive;
  private readonly List<GhosttySelection> _clientMatches = new();
  private int _clientSelected = -1;
  private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(100);
  private readonly bool _useClientSearch = true;

  private bool UseClientSearch => _useClientSearch;

  // Cached terminal display widths for BMP codepoints (0 = combining, 1 = narrow, 2 = wide).
  static readonly byte[] BmpWidths = BuildBmpWidths();

  static byte[] BuildBmpWidths()
  {
    var widths = new byte[0x10000];
    for (uint cp = 0; cp < widths.Length; cp++)
      widths[cp] = (byte)GhosttyVtNative.ghostty_unicode_codepoint_width(cp);
    return widths;
  }

  static int DisplayColumn(string line, int charIndex)
  {
    int col = 0;
    for (int i = 0; i < charIndex && i < line.Length; i++)
    {
      int cp = char.IsHighSurrogate(line[i]) && i + 1 < line.Length && char.IsLowSurrogate(line[i + 1])
        ? char.ConvertToUtf32(line[i], line[i + 1])
        : line[i];
      col += cp <= 0xFFFF ? BmpWidths[cp] : GhosttyVtNative.ghostty_unicode_codepoint_width((uint)cp);
      if (cp > 0xFFFF) i++;
    }
    return col;
  }

  // ── Find Bar search: thin wrapper over libghostty-vt ghostty_search_* ──

  private unsafe void ReleaseSearchLocked()
  {
    if (_search != IntPtr.Zero)
    {
      try { GhosttyVtNative.ghostty_search_free((GhosttySearchImpl*)_search); } catch { }
      _search = IntPtr.Zero;
    }
    _clientMatches.Clear();
    _clientSelected = -1;
    // Selection grid refs may point into the grid being resized/replaced; drop them.
    ClearSelectionStateLocked();
  }

  private unsafe void EnsureSearchLocked()
  {
    if (_search != IntPtr.Zero) return;
    if (_terminalHandle == IntPtr.Zero) return;
    try
    {
      nint search = IntPtr.Zero;
      var rc = GhosttyVtNative.ghostty_search_new(null, (GhosttySearchImpl**)&search, _terminalHandle);
      if (rc == GhosttyResult.GHOSTTY_SUCCESS) _search = search;
    }
    catch
    {
      _search = IntPtr.Zero;
    }
  }

  public void SetSearchMode(bool regex, bool caseSensitive)
  {
    lock (_gate)
    {
      if (_searchRegex == regex && _searchCaseSensitive == caseSensitive) return;
      _searchRegex = regex;
      _searchCaseSensitive = caseSensitive;
      _clientMatches.Clear();
      _clientSelected = -1;

      if (string.IsNullOrEmpty(_searchNeedle)) return;
      if (UseClientSearch)
      {
        RunClientSearchLocked();
      }
      else
      {
        EnsureSearchLocked();
        if (_search == IntPtr.Zero) return;
        ApplyNeedleLocked(_searchNeedle);
        GhosttyVtNative.ghostty_search_run((GhosttySearchImpl*)_search);
      }
    }
  }

  public void SetSearchNeedle(string? needle)
  {
    lock (_gate)
    {
      _searchNeedle = string.IsNullOrEmpty(needle) ? null : needle;
      _clientMatches.Clear();
      _clientSelected = -1;
      if (UseClientSearch)
      {
        return;
      }
      EnsureSearchLocked();
      if (_search == IntPtr.Zero) return;
      ApplyNeedleLocked(_searchNeedle);
    }
  }

  private unsafe void ApplyNeedleLocked(string? needle)
  {
    if (_search == IntPtr.Zero) return;
    var search = (GhosttySearchImpl*)_search;
    if (string.IsNullOrEmpty(needle))
    {
      GhosttyVtNative.ghostty_search_set(search, GhosttySearchOption.GHOSTTY_SEARCH_OPT_NEEDLE, null);
      return;
    }
    var bytes = Encoding.UTF8.GetBytes(needle);
    fixed (byte* p = bytes)
    {
      var value = new Ghostty.Vt.Raw.GhosttyString { ptr = p, len = (nuint)bytes.Length };
      GhosttyVtNative.ghostty_search_set(search, GhosttySearchOption.GHOSTTY_SEARCH_OPT_NEEDLE, &value);
    }
  }

  public void RunSearch()
  {
    lock (_gate)
    {
      if (UseClientSearch)
      {
        RunClientSearchLocked();
        return;
      }
      EnsureSearchLocked();
      if (_search == IntPtr.Zero) return;
      GhosttyVtNative.ghostty_search_run((GhosttySearchImpl*)_search);
    }
  }

  public bool SearchSelect(bool previous)
  {
    lock (_gate)
    {
      if (UseClientSearch)
      {
        if (_clientMatches.Count == 0) return false;
        int count = _clientMatches.Count;
        if (_clientSelected < 0)
          _clientSelected = previous ? count - 1 : 0;
        else
          _clientSelected = previous
            ? (_clientSelected - 1 + count) % count
            : (_clientSelected + 1) % count;
        ScrollToClientMatchLocked(_clientMatches[_clientSelected]);
        return true;
      }
      EnsureSearchLocked();
      if (_search == IntPtr.Zero) return false;
      var option = previous
        ? GhosttySearchOption.GHOSTTY_SEARCH_OPT_SELECT_PREV
        : GhosttySearchOption.GHOSTTY_SEARCH_OPT_SELECT_NEXT;
      var rc = GhosttyVtNative.ghostty_search_set((GhosttySearchImpl*)_search, option, null);
      return rc == GhosttyResult.GHOSTTY_SUCCESS;
    }
  }

  public int SearchTotalMatches
  {
    get
    {
      lock (_gate)
      {
        if (UseClientSearch) return _clientMatches.Count;
        if (_search == IntPtr.Zero) return 0;
        nuint total = 0;
        var rc = GhosttyVtNative.ghostty_search_get((GhosttySearchImpl*)_search,
          GhosttySearchData.GHOSTTY_SEARCH_DATA_TOTAL_MATCHES, &total);
        return rc == GhosttyResult.GHOSTTY_SUCCESS ? (int)total : 0;
      }
    }
  }

  public int SearchSelectedIndex
  {
    get
    {
      lock (_gate)
      {
        if (UseClientSearch) return _clientSelected;
        if (_search == IntPtr.Zero) return -1;
        nuint index = 0;
        var rc = GhosttyVtNative.ghostty_search_get((GhosttySearchImpl*)_search,
          GhosttySearchData.GHOSTTY_SEARCH_DATA_SELECTED_INDEX, &index);
        return rc == GhosttyResult.GHOSTTY_SUCCESS ? (int)index : -1;
      }
    }
  }

  // ── Client-side search (regex / case-sensitive) ──

  private void RunClientSearchLocked(bool preserveSelection = false)
  {
    int previousSelected = _clientSelected;
    _clientMatches.Clear();
    _clientSelected = -1;
    if (string.IsNullOrEmpty(_searchNeedle) || _terminalHandle == IntPtr.Zero) return;

    var text = FormatAllTextLocked();
    if (text is null || text.Length == 0) return;

    Regex? regex = null;
    if (_searchRegex)
    {
      try
      {
        var options = RegexOptions.CultureInvariant;
        if (!_searchCaseSensitive) options |= RegexOptions.IgnoreCase;
        regex = new Regex(_searchNeedle!, options, RegexTimeout);
      }
      catch (ArgumentException)
      {
        // Invalid regex: show 0 matches without disturbing the needle/mode state.
        return;
      }
    }

    // Plain formatter emits one line per grid row (unwrap=0). Line index maps directly to
    // the terminal's absolute SCREEN row (0 = top of scrollback).
    var lines = text.Split('\n');
    int totalRows = _terminal.TotalRows;
    int cols = _terminal.Cols;
    var comparison = _searchCaseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
    for (int row = 0; row < lines.Length && row < totalRows; row++)
    {
      string line = lines[row];
      if (line.Length > 0 && line[^1] == '\r')
        line = line[..^1];
      if (line.Length == 0) continue;

      if (regex is not null)
      {
        try
        {
          foreach (Match m in regex.Matches(line))
          {
            if (!m.Success || m.Length <= 0) continue;
            AddClientMatchLocked(row,
              DisplayColumn(line, m.Index),
              DisplayColumn(line, m.Index + m.Length), cols);
          }
        }
        catch (RegexMatchTimeoutException)
        {
          // Stop scanning this line on pathological patterns.
        }
      }
      else
      {
        string needle = _searchNeedle!;
        int searchFrom = 0;
        while (searchFrom <= line.Length - needle.Length)
        {
          int idx = line.IndexOf(needle, searchFrom, comparison);
          if (idx < 0) break;
          AddClientMatchLocked(row,
            DisplayColumn(line, idx),
            DisplayColumn(line, idx + needle.Length), cols);
          searchFrom = idx + Math.Max(1, needle.Length);
        }
      }
    }

    // Native search indexes newest→oldest (index 0 = bottom-most/newest match).
    // Matches were collected top→bottom, left→right; reverse for the same ordering.
    _clientMatches.Reverse();
    if (preserveSelection && previousSelected >= 0 && _clientMatches.Count > 0)
      _clientSelected = Math.Min(previousSelected, _clientMatches.Count - 1);
  }

  private void AddClientMatchLocked(int screenRow, int startCol, int endColExclusive, int cols)
  {
    if (endColExclusive <= startCol) return;
    int start = Math.Clamp(startCol, 0, cols - 1);
    int endInclusive = Math.Clamp(endColExclusive - 1, 0, cols - 1);
    if (endInclusive < start) return;
    if (!TryGridRefLocked(GhosttyPointTag.GHOSTTY_POINT_TAG_SCREEN, start, screenRow, out var startRef) ||
      !TryGridRefLocked(GhosttyPointTag.GHOSTTY_POINT_TAG_SCREEN, endInclusive, screenRow, out var endRef))
      return;
    var selection = new GhosttySelection
    {
      size = (nuint)sizeof(GhosttySelection),
      start = startRef,
      end = endRef,
      rectangle = 0,
    };
    _clientMatches.Add(selection);
  }

  private void ScrollToClientMatchLocked(GhosttySelection selection)
  {
    if (_terminalHandle == IntPtr.Zero) return;
    var start = selection.start;
    GhosttyPointCoordinate startScreen;
    if (GhosttyVtNative.ghostty_terminal_point_from_grid_ref(_terminalHandle, &start,
        GhosttyPointTag.GHOSTTY_POINT_TAG_SCREEN, &startScreen) != GhosttyResult.GHOSTTY_SUCCESS)
      return;

    if (!TryGridRefLocked(GhosttyPointTag.GHOSTTY_POINT_TAG_VIEWPORT, 0, 0, out var topRef))
      return;
    GhosttyPointCoordinate topScreen;
    if (GhosttyVtNative.ghostty_terminal_point_from_grid_ref(_terminalHandle, &topRef,
        GhosttyPointTag.GHOSTTY_POINT_TAG_SCREEN, &topScreen) != GhosttyResult.GHOSTTY_SUCCESS)
      return;

    int rows = Math.Max(1, _terminal.Rows);
    int top = (int)topScreen.y;
    int target = (int)startScreen.y;
    int delta = 0;
    if (target < top) delta = target - top;
    else if (target >= top + rows) delta = target - (top + rows - 1);
    if (delta == 0) return;

    var scroll = new GhosttyTerminalScrollViewport
    {
      tag = GhosttyTerminalScrollViewportTag.GHOSTTY_SCROLL_VIEWPORT_DELTA,
    };
    scroll.value.delta = (nint)delta;
    GhosttyVtNative.ghostty_terminal_scroll_viewport(_terminalHandle, scroll);
  }

  private IReadOnlyList<TerminalSearchMatch> ReadClientViewportMatchesLocked()
  {
    if (_clientMatches.Count == 0 || _terminalHandle == IntPtr.Zero)
      return Array.Empty<TerminalSearchMatch>();
    int rows = _terminal.Rows;
    int cols = _terminal.Cols;
    var list = new List<TerminalSearchMatch>(_clientMatches.Count);
    for (int i = 0; i < _clientMatches.Count; i++)
    {
      var selection = _clientMatches[i];
      GhosttyPointCoordinate start;
      GhosttyPointCoordinate end;
      if (GhosttyVtNative.ghostty_terminal_point_from_grid_ref(_terminalHandle, &selection.start,
          GhosttyPointTag.GHOSTTY_POINT_TAG_VIEWPORT, &start) != GhosttyResult.GHOSTTY_SUCCESS)
        continue;
      if (GhosttyVtNative.ghostty_terminal_point_from_grid_ref(_terminalHandle, &selection.end,
          GhosttyPointTag.GHOSTTY_POINT_TAG_VIEWPORT, &end) != GhosttyResult.GHOSTTY_SUCCESS)
        continue;
      if (start.y >= (uint)rows) continue;
      int startCol = Math.Clamp((int)start.x, 0, cols);
      int endCol = Math.Clamp((int)end.x + 1, 0, cols);
      if (endCol <= startCol) continue;
      list.Add(new TerminalSearchMatch((int)start.y, startCol, endCol, i == _clientSelected));
    }
    return list;
  }

  private unsafe IReadOnlyList<TerminalSearchMatch> ReadViewportMatchesLocked()
  {
    if (UseClientSearch)
      return ReadClientViewportMatchesLocked();

    if (_search == IntPtr.Zero || _terminalHandle == IntPtr.Zero)
      return Array.Empty<TerminalSearchMatch>();
    var search = (GhosttySearchImpl*)_search;
    var buffer = new GhosttySelectionBuffer();
    var rc = GhosttyVtNative.ghostty_search_get(search,
      GhosttySearchData.GHOSTTY_SEARCH_DATA_VIEWPORT_MATCHES, &buffer);
    if (rc != GhosttyResult.GHOSTTY_OUT_OF_SPACE || buffer.len == 0)
      return Array.Empty<TerminalSearchMatch>();

    var selections = new GhosttySelection[buffer.len];
    fixed (GhosttySelection* ptr = selections)
    {
      buffer.ptr = ptr;
      buffer.cap = buffer.len;
      rc = GhosttyVtNative.ghostty_search_get(search,
        GhosttySearchData.GHOSTTY_SEARCH_DATA_VIEWPORT_MATCHES, &buffer);
    }
    if (rc != GhosttyResult.GHOSTTY_SUCCESS)
      return Array.Empty<TerminalSearchMatch>();

    int rows = _terminal.Rows;
    int cols = _terminal.Cols;
    int selRow = -1, selStartCol = -1, selEndCol = -1;
    var selected = new GhosttySelection();
    selected.size = (nuint)sizeof(GhosttySelection);
    if (GhosttyVtNative.ghostty_search_get(search,
        GhosttySearchData.GHOSTTY_SEARCH_DATA_SELECTED_MATCH, &selected) == GhosttyResult.GHOSTTY_SUCCESS)
    {
      GhosttyPointCoordinate sp;
      GhosttyPointCoordinate ep;
      if (GhosttyVtNative.ghostty_terminal_point_from_grid_ref(_terminalHandle, &selected.start,
          GhosttyPointTag.GHOSTTY_POINT_TAG_VIEWPORT, &sp) == GhosttyResult.GHOSTTY_SUCCESS &&
        GhosttyVtNative.ghostty_terminal_point_from_grid_ref(_terminalHandle, &selected.end,
          GhosttyPointTag.GHOSTTY_POINT_TAG_VIEWPORT, &ep) == GhosttyResult.GHOSTTY_SUCCESS)
      {
        selRow = (int)sp.y;
        selStartCol = (int)sp.x;
        // libghostty selection end columns are inclusive; TerminalSearchMatch.EndCol
        // is exclusive (the canvas highlights [StartCol, EndCol)).
        selEndCol = Math.Clamp((int)ep.x + 1, 0, cols);
      }
    }

    var list = new List<TerminalSearchMatch>((int)buffer.len);
    for (nuint i = 0; i < buffer.len; i++)
    {
      var selection = selections[i];
      GhosttyPointCoordinate start;
      GhosttyPointCoordinate end;
      if (GhosttyVtNative.ghostty_terminal_point_from_grid_ref(_terminalHandle, &selection.start,
          GhosttyPointTag.GHOSTTY_POINT_TAG_VIEWPORT, &start) != GhosttyResult.GHOSTTY_SUCCESS)
        continue;
      if (GhosttyVtNative.ghostty_terminal_point_from_grid_ref(_terminalHandle, &selection.end,
          GhosttyPointTag.GHOSTTY_POINT_TAG_VIEWPORT, &end) != GhosttyResult.GHOSTTY_SUCCESS)
        continue;
      if (start.y >= (uint)rows) continue;
      int startCol = Math.Clamp((int)start.x, 0, cols);
      int endCol = Math.Clamp((int)end.x + 1, 0, cols);
      if (endCol <= startCol) continue;
      bool isCurrent = selRow == (int)start.y && selStartCol == startCol && selEndCol == endCol;
      list.Add(new TerminalSearchMatch((int)start.y, startCol, endCol, isCurrent));
    }
    return list;
  }

  private void ReapplySearchLocked()
  {
    if (string.IsNullOrEmpty(_searchNeedle)) return;
    if (UseClientSearch)
    {
      RunClientSearchLocked();
      return;
    }
    EnsureSearchLocked();
    if (_search == IntPtr.Zero) return;
    ApplyNeedleLocked(_searchNeedle);
    GhosttyVtNative.ghostty_search_run((GhosttySearchImpl*)_search);
  }
}
