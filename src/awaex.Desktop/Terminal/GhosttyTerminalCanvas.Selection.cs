using System.Collections.Generic;
using AwAUI;
using AwAUI.Graphics;

namespace Awaex.Desktop.Terminal;

public sealed partial class GhosttyTerminalCanvas
{
  // Selection highlight painting. Hooked after cell backgrounds and before glyphs/search
  // highlights, so selection sits behind text and does not obscure the find highlight.
  private void PaintSelection(DrawingContext dc, TerminalFrame frame, Rect box, float cellW, float cellH, Color? selectionBackground)
  {
    if (frame.Selection is not { Count: > 0 } spans) return;
    if (frame.Rows.Count == 0 || cellW <= 0f || cellH <= 0f) return;

    int rows = frame.Rows.Count;
    int cols = 0;
    for (int r = 0; r < rows; r++)
    {
      if (frame.Rows[r] is { } row && row.Count > cols) cols = row.Count;
    }
    if (cols <= 0) return;

    var selectionColor = selectionBackground ?? Color.FromRgb(96, 165, 250).WithAlpha(0.35f);
    float flash = CopyFlashStrength();
    if (flash > 0f)
      selectionColor = Color.Lerp(selectionColor, Color.FromRgb(255, 255, 255).WithAlpha(0.62f), flash);
    bool clipped = false;
    try
    {
      foreach (var span in spans)
      {
        if (span is null) continue;
        if (span.Row < 0 || span.Row >= rows) continue;
        int startCol = System.Math.Clamp(span.StartCol, 0, cols);
        int endCol = System.Math.Clamp(span.EndCol, startCol, cols);
        if (endCol <= startCol) continue;

        if (!clipped)
        {
          dc.Save();
          dc.ClipRect(box);
          clipped = true;
        }
        dc.FillRect(new Rect(
          box.Left + startCol * cellW,
          box.Top + span.Row * cellH,
          (endCol - startCol) * cellW,
          cellH), selectionColor);
      }
    }
    catch
    {
      // Selection painting must never break terminal rendering.
    }
    finally
    {
      if (clipped)
      {
        try { dc.Restore(); } catch { }
      }
    }
  }

  private static bool IsInSelection(IReadOnlyList<TerminalSelectionSpan>? spans, int row, int col)
  {
    if (spans is null) return false;
    for (int i = 0; i < spans.Count; i++)
    {
      var span = spans[i];
      if (span.Row > row) break;
      if (span.Row == row && col >= span.StartCol && col < span.EndCol) return true;
    }
    return false;
  }
}
