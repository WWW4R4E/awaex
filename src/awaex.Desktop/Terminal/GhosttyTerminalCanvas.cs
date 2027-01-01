using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text.Json;
using AwAUI;
using AwAUI.Graphics;
using AwAUI.Graphics.Text;
using AwAUI.Imaging;
using AwAUI.Text;
using AwAUI.UI;
using awaex.Settings;
using awaex.Settings.Catalogs;
using awaex.Windowing;

namespace Awaex.Desktop.Terminal;

// 基于 DrawingSurface 自绘终端；帧通过 UpdateFrame 直接推送并重绘，
// 热路径不写 State<T>、不触发 VDOM 重建。
public sealed partial class GhosttyTerminalCanvas : ITerminalCanvas
{
  private readonly ITerminalEngine _engine;
  private readonly Ref<Element> _surfaceRef = new();
  private readonly object _gate = new();

  public event Action<double, double>? CellMetricsChanged;

  private TerminalFrame? _frame;
  private string _fontFamily = SystemFontCatalog.DefaultFamily;
  private double _fontSizePx = 14.0;
  private double _lineHeightFactor = 1.25;

  private string? _resolvedCellFontFamily;
  private FontWeight _resolvedWeight;
  private FontStyle _resolvedStyle;
  private float _resolvedCellWidth;
  private bool _cellMetricsValid;
  private double _cellWidthPx;
  private double _cellHeightPx;

  private IDisposable? _animationTimer;
  private long _animationDueMs;
  private IDisposable? _blinkTimer;
  private int _blinkDueMs;
  private IDisposable? _copyFlashTimer;
  private long _copyFlashStartMs;

  private const long CopyFlashDurationMs = 180;
  private const int CopyFlashStepMs = 30;

  private CommonSettings.TerminalOptions? _options;
  private AppearanceSnapshot _appearance = AppearanceSnapshot.Default;

  private readonly Dictionary<StyleKey, ParagraphStyle> _paragraphStyles = [];
  private readonly Dictionary<GlyphKey, TextLayout> _glyphLayouts = [];

  private readonly object _imageGate = new();
  private readonly Dictionary<ImageBitmapKey, ImageCacheEntry> _imageBitmaps = [];
  private readonly Queue<ImageBitmapKey> _imageBitmapOrder = new();
  private long _imageTotalBytes;
  private const int MaxCachedBitmaps = 32;
  private const long MaxCachedImageBytes = 128L * 1024 * 1024;

  public GhosttyTerminalCanvas(ITerminalEngine engine)
  {
    _engine = engine ?? throw new ArgumentNullException(nameof(engine));
    Element = new DrawingSurface
    {
      Ref = _surfaceRef,
      Style = "width: 100%; height: 100%; display: block;",
      AlwaysRepaint = false,
      ClipToBounds = true,
      Measure = MeasureSurface,
      Draw = Paint,
      OnPointerMove = OnSurfacePointerMove,
      OnPointerLeave = OnSurfacePointerLeave,
    };
  }

  // 鼠标移到滚动条轨道上才把细条加粗；状态变化只触发重绘，不写 State<T>。
  private bool _scrollbarHovered;
  private bool _scrollbarDragging;
  private const double ScrollbarGutter = awaex.Shell.Interaction.BlockLayout.ScrollbarGutter;

  public void SetScrollbarActive(bool active)
  {
    if (_scrollbarDragging == active) return;
    _scrollbarDragging = active;
    if (_surfaceRef.Current is DrawingSurfaceElement surface) surface.InvalidatePaint();
  }

  private void OnSurfacePointerMove(PointerEvent e)
  {
    if (_surfaceRef.Current is not DrawingSurfaceElement surface) return;
    double localX = e.Position.X - surface.BoundingRect.X;
    bool hovered = localX >= surface.BoundingRect.Width - ScrollbarGutter - 2;
    if (hovered == _scrollbarHovered) return;
    _scrollbarHovered = hovered;
    surface.InvalidatePaint();
  }

  private void OnSurfacePointerLeave(PointerEvent e)
  {
    if (!_scrollbarHovered) return;
    _scrollbarHovered = false;
    if (_surfaceRef.Current is DrawingSurfaceElement surface) surface.InvalidatePaint();
  }

  public Node Element { get; }

  // 首次绘制解析出字体度量前为 0。
  public double CellWidthPx
  {
    get { lock (_gate) return _cellWidthPx; }
  }

  // 首次绘制解析出字体度量前为 0。
  public double CellHeightPx
  {
    get { lock (_gate) return _cellHeightPx; }
  }

  public void UpdateFrame(TerminalFrame frame)
  {
    if (frame is null) return;
    lock (_gate) _frame = frame;
    // Paint-only invalidation: 0 VDOM rebuilds, 0 State<T> writes.
    if (_surfaceRef.Current is DrawingSurfaceElement surface)
      surface.InvalidatePaint();
    ScheduleAnimationTimer();
    ScheduleBlinkTimer();
  }

  private void UpdateCellPixelMetrics(float cellW, float cellH)
  {
    bool changed;
    lock (_gate)
    {
      changed = Math.Abs(_cellWidthPx - cellW) > 0.01 || Math.Abs(_cellHeightPx - cellH) > 0.01;
      _cellWidthPx = cellW;
      _cellHeightPx = cellH;
    }
    if (changed)
    {
      try { _engine.SetCellPixelSize(cellW, cellH); }
      catch { }
      CellMetricsChanged?.Invoke(cellW, cellH);
    }
  }

  private void ScheduleAnimationTimer()
  {
    if (_engine is not GhosttyVtEngine engine) return;
    long next = engine.NextAnimationTickMs;
    if (next <= 0)
    {
      IDisposable? stop = null;
      lock (_gate)
      {
        stop = _animationTimer;
        _animationTimer = null;
        _animationDueMs = 0;
      }
      try { stop?.Dispose(); } catch { }
      return;
    }

    if (_surfaceRef.Current is not DrawingSurfaceElement surface) return;
    var clock = surface.Root?.Clock;
    if (clock is null) return;

    IDisposable? old = null;
    lock (_gate)
    {
      if (_animationTimer is not null && _animationDueMs == next) return;
      old = _animationTimer;
      long delayMs = Math.Max(1, next - Environment.TickCount64);
      _animationTimer = clock.Schedule(TimeSpan.FromMilliseconds(delayMs), OnAnimationTimer);
      _animationDueMs = next;
    }
    try { old?.Dispose(); } catch { }
  }

  private void OnAnimationTimer()
  {
    lock (_gate)
    {
      _animationTimer = null;
      _animationDueMs = 0;
    }

    if (_surfaceRef.Current is not DrawingSurfaceElement surface || !surface.IsAttached)
      return;
    if (_engine is not GhosttyVtEngine engine)
      return;

    try
    {
      var frame = engine.CaptureFrame();
      UpdateFrame(frame);
    }
    catch
    {
    }
  }

  // 光标闪烁不依赖新 VT 帧，需终端报告闪烁且公共设置允许时启用。
  private void ScheduleBlinkTimer()
  {
    IDisposable? stop = null;
    int halfPeriod;
    bool needBlink;
    lock (_gate)
    {
      halfPeriod = _appearance.BlinkHalfPeriodMs;
      needBlink = halfPeriod > 0 && _frame?.CursorVisible == true && _frame.CursorBlinking;
      if (!needBlink)
      {
        stop = _blinkTimer;
        _blinkTimer = null;
        _blinkDueMs = 0;
      }
      else if (_blinkTimer is not null && _blinkDueMs == halfPeriod)
      {
        return;
      }
      else
      {
        stop = _blinkTimer;
      }
    }
    try { stop?.Dispose(); } catch { }
    if (!needBlink) return;

    if (_surfaceRef.Current is not DrawingSurfaceElement surface) return;
    var clock = surface.Root?.Clock;
    if (clock is null) return;

    lock (_gate)
    {
      if (_blinkTimer is not null && _blinkDueMs == halfPeriod) return;
      _blinkDueMs = halfPeriod;
      _blinkTimer = clock.Schedule(TimeSpan.FromMilliseconds(halfPeriod), OnBlinkTimer);
    }
  }

  private void OnBlinkTimer()
  {
    lock (_gate)
    {
      _blinkTimer = null;
      _blinkDueMs = 0;
    }
    if (_surfaceRef.Current is DrawingSurfaceElement { IsAttached: true } surface)
      surface.InvalidatePaint();
    ScheduleBlinkTimer();
  }

  public void InvalidatePaint()
  {
    if (_surfaceRef.Current is DrawingSurfaceElement surface)
      surface.InvalidatePaint();
  }

  // 受「复制时播放动画」开关控制，仅重绘不触发 VDOM 重建。
  public void FlashSelection()
  {
    lock (_gate)
    {
      if (_options is { PlayAnimationOnCopy: false } or { DisableAnimations: true }) return;
      _copyFlashStartMs = Environment.TickCount64;
    }
    InvalidatePaint();
    ScheduleCopyFlashTimer();
  }

  private void ScheduleCopyFlashTimer()
  {
    IDisposable? stop;
    lock (_gate)
    {
      if (_copyFlashStartMs <= 0) return;
      stop = _copyFlashTimer;
      _copyFlashTimer = null;
    }
    try { stop?.Dispose(); } catch { }

    if (_surfaceRef.Current is not DrawingSurfaceElement surface) return;
    var clock = surface.Root?.Clock;
    if (clock is null) return;

    lock (_gate)
    {
      if (_copyFlashStartMs <= 0) return;
      _copyFlashTimer = clock.Schedule(TimeSpan.FromMilliseconds(CopyFlashStepMs), OnCopyFlashTimer);
    }
  }

  private void OnCopyFlashTimer()
  {
    lock (_gate)
    {
      _copyFlashTimer = null;
      long elapsed = _copyFlashStartMs > 0 ? Environment.TickCount64 - _copyFlashStartMs : CopyFlashDurationMs;
      if (elapsed >= CopyFlashDurationMs) _copyFlashStartMs = 0;
    }
    if (_surfaceRef.Current is DrawingSurfaceElement { IsAttached: true } surface)
      surface.InvalidatePaint();
    // Reschedule until the flash ends; the final paint restores the normal selection color.
    ScheduleCopyFlashTimer();
  }

  private float CopyFlashStrength()
  {
    long start;
    lock (_gate) start = _copyFlashStartMs;
    if (start <= 0) return 0f;
    long elapsed = Environment.TickCount64 - start;
    if (elapsed < 0 || elapsed >= CopyFlashDurationMs) return 0f;
    float t = (float)elapsed / CopyFlashDurationMs;
    return 1f - t * t;
  }

  public void SetAppearance(CommonSettings.TerminalOptions options)
  {
    if (options is null) return;
    var appearance = CreateAppearance(options);
    lock (_gate)
    {
      if (ReferenceEquals(_options, options)) return;
      _options = options;
      _appearance = appearance;
      _cellMetricsValid = false;
      if (!options.PlayAnimationOnCopy || options.DisableAnimations) _copyFlashStartMs = 0;
      _paragraphStyles.Clear();
      _glyphLayouts.Clear();
    }

    // Paint-only invalidation so live settings changes repaint immediately (no VDOM rebuild).
    if (_surfaceRef.Current is DrawingSurfaceElement surface)
      surface.InvalidatePaint();
    ScheduleBlinkTimer();
  }

  private static AppearanceSnapshot CreateAppearance(CommonSettings.TerminalOptions o)
  {
    string cursorStyle = o.CursorStyle switch
    {
      "Beam" => "Beam",
      "Underline" => "Underline",
      _ => "Block",
    };

    // BlinkInterval is the half-period (on/off duration). BlinkSpeed acts as a
    // multiplier, and BlinkSpeed=Off / BlinkCursor=false disables blinking entirely.
    double speedFactor = o.BlinkSpeed switch
    {
      "Fast" => 0.6,
      "Slow" => 1.6,
      "Off" => 0,
      _ => 1.0,
    };
    int blinkHalfPeriodMs = o.BlinkCursor && speedFactor > 0
      ? (int)Math.Clamp(o.BlinkInterval * speedFactor, 50, 5000)
      : 0;

    int weight = (int)Math.Clamp(o.FontWeight, 100, 900);
    // The named font style selects a default weight when the weight slider is left at
    // its 900 default; any explicit slider value takes precedence.
    if (Math.Abs(weight - 900) < 1)
    {
      weight = o.FontStyle switch
      {
        "Regular" => 400,
        "Bold" => 700,
        "ExtraBold" => 900,
        _ => weight,
      };
    }

    bool renderBold = o.RenderBoldItalic is "Both" or "Bold Only";
    bool renderItalic = o.RenderBoldItalic is "Both" or "Italic Only";
    // When forced, bold SGR cells get a distinct heavier weight even on already-bold faces.
    int boldWeight = o.ForceBoldItalicStyles
      ? Math.Min(900, Math.Max(700, weight + 200))
      : 700;

    Color? selectionForeground = CommonSettings.TryParseHexRgb(o.SelectionForeground, out var sfg)
      ? Color.FromRgb(sfg.R, sfg.G, sfg.B)
      : null;
    Color? selectionBackground = CommonSettings.TryParseHexRgb(o.SelectionBackground, out var sbg)
      ? Color.FromRgb(sbg.R, sbg.G, sbg.B)
      : null;

    return new AppearanceSnapshot(
      CursorStyle: cursorStyle,
      ForceCursorStyle: o.ForceCursorStyle,
      BlinkHalfPeriodMs: blinkHalfPeriodMs,
      CursorThickness: (float)Math.Clamp(o.CursorThickness, 0.5, 4.0),
      RoundedCorners: o.RoundedCorners,
      CursorShader: o.CursorShader is "Glow" or "Blur" ? o.CursorShader : "Off",
      BaseWeight: new FontWeight(weight),
      BaseStyle: o.FontStyle == "Italic" ? FontStyle.Italic : FontStyle.Normal,
      BoldWeight: new FontWeight(boldWeight),
      RenderBold: renderBold,
      RenderItalic: renderItalic,
      CharacterSpacingPx: (float)Math.Clamp(o.CharacterSpacing, -4.0, 16.0),
      Features: BuildFontFeatures(o.Ligatures, o.FontFeatures),
      FallbackFamilies: BuildFallbackFamilies(o.FallbackFonts, o.IconFallbackFont),
      SelectionForeground: selectionForeground,
      SelectionBackground: selectionBackground);
  }

  // fallback_fonts 存的是 Ghostty JSON 字符串数组，格式异常时忽略。
  private static string[] ParseFallbackFamilies(string? fallbackFonts)
  {
    if (string.IsNullOrWhiteSpace(fallbackFonts)) return [];
    try
    {
      using var doc = JsonDocument.Parse(fallbackFonts);
      if (doc.RootElement.ValueKind != JsonValueKind.Array) return [];
      var families = new List<string>();
      foreach (var item in doc.RootElement.EnumerateArray())
      {
        if (item.ValueKind != JsonValueKind.String) continue;
        var name = item.GetString();
        if (!string.IsNullOrWhiteSpace(name)) families.Add(name.Trim());
      }
      return families.ToArray();
    }
    catch (JsonException)
    {
      return [];
    }
  }

  private static string[] BuildFallbackFamilies(string? fallbackFonts, string? iconFallbackFont)
  {
    var families = ParseFallbackFamilies(fallbackFonts);
    if (string.IsNullOrWhiteSpace(iconFallbackFont) || iconFallbackFont == "Default") return families;
    foreach (var family in families)
      if (string.Equals(family, iconFallbackFont, StringComparison.OrdinalIgnoreCase)) return families;
    var combined = new string[families.Length + 1];
    Array.Copy(families, combined, families.Length);
    combined[^1] = iconFallbackFont.Trim();
    return combined;
  }

  // font_features 支持 JSON 数组（如 ["ss01", "+liga", "-calt", "cv02=1"]）或对象（{"ss01": 1}）。
  // 未显式指定 liga/calt 时由 ligatures 开关补齐。
  private static FontFeature[] BuildFontFeatures(bool ligatures, string? fontFeatures)
  {
    var features = new List<FontFeature>(6);
    bool ligaSet = false, caltSet = false;

    if (!string.IsNullOrWhiteSpace(fontFeatures))
    {
      try
      {
        using var doc = JsonDocument.Parse(fontFeatures);
        if (doc.RootElement.ValueKind == JsonValueKind.Array)
        {
          foreach (var item in doc.RootElement.EnumerateArray())
          {
            if (item.ValueKind != JsonValueKind.String) continue;
            var text = item.GetString();
            if (string.IsNullOrWhiteSpace(text)) continue;
            if (TryParseFeature(text, out var feature))
            {
              uint tag = feature.Tag;
              if (tag == OpenTypeTagLiga) ligaSet = true;
              if (tag == OpenTypeTagCalt) caltSet = true;
              features.Add(feature);
            }
          }
        }
        else if (doc.RootElement.ValueKind == JsonValueKind.Object)
        {
          foreach (var prop in doc.RootElement.EnumerateObject())
          {
            uint value = prop.Value.ValueKind == JsonValueKind.Number
              ? prop.Value.TryGetUInt32(out uint n) ? n : 0u
              : prop.Value.ValueKind == JsonValueKind.True ? 1u : 0u;
            if (TryMakeFeature(prop.Name, value, out var feature))
            {
              uint tag = feature.Tag;
              if (tag == OpenTypeTagLiga) ligaSet = true;
              if (tag == OpenTypeTagCalt) caltSet = true;
              features.Add(feature);
            }
          }
        }
      }
      catch (JsonException)
      {
        // Malformed font_features JSON is ignored; keep defaults.
      }
    }

    if (!ligaSet) features.Add(new FontFeature("liga", ligatures ? 1u : 0u, 0, int.MaxValue));
    if (!caltSet) features.Add(new FontFeature("calt", ligatures ? 1u : 0u, 0, int.MaxValue));
    return features.ToArray();
  }

  private const uint OpenTypeTagLiga = 0x6C696761; // "liga"
  private const uint OpenTypeTagCalt = 0x63616C74; // "calt"

  private static bool TryParseFeature(string text, out FontFeature feature)
  {
    text = text.Trim();
    bool enable = true;
    if (text.StartsWith('+')) text = text[1..];
    else if (text.StartsWith('-')) { enable = false; text = text[1..]; }

    int eq = text.IndexOf('=');
    if (eq >= 0)
    {
      string tag = text[..eq].Trim();
      string val = text[(eq + 1)..].Trim();
      if (uint.TryParse(val, out uint n))
        return TryMakeFeature(tag, n, out feature);
      return TryMakeFeature(tag, enable ? 1u : 0u, out feature);
    }
    return TryMakeFeature(text, enable ? 1u : 0u, out feature);
  }

  private static bool TryMakeFeature(string tag, uint value, out FontFeature feature)
  {
    tag = tag.Trim();
    if (tag.Length != 4)
    {
      feature = default;
      return false;
    }
    try { feature = new FontFeature(tag, value, 0, int.MaxValue); return true; }
    catch { feature = default; return false; }
  }

  public void SetFont(string fontFamily, double fontSizePx, double lineHeightFactor)
  {
    if (string.IsNullOrWhiteSpace(fontFamily)) return;
    fontSizePx = Math.Clamp(fontSizePx, 6.0, 96.0);
    lineHeightFactor = Math.Clamp(lineHeightFactor, 0.9, 3.0);

    lock (_gate)
    {
      if (_fontFamily == fontFamily &&
        Math.Abs(_fontSizePx - fontSizePx) < 0.01 &&
        Math.Abs(_lineHeightFactor - lineHeightFactor) < 0.001)
        return;

      _fontFamily = fontFamily;
      _fontSizePx = fontSizePx;
      _lineHeightFactor = lineHeightFactor;
      _cellMetricsValid = false;
      _paragraphStyles.Clear();
      _glyphLayouts.Clear();
    }

    if (_surfaceRef.Current is DrawingSurfaceElement surface)
      surface.InvalidatePaint();
  }

  private static Size MeasureSurface(DrawingSurfaceMeasureContext ctx)
  {
    float w = float.IsFinite(ctx.AvailableWidth) && ctx.AvailableWidth > 0 ? ctx.AvailableWidth : 800f;
    float h = float.IsFinite(ctx.AvailableHeight) && ctx.AvailableHeight > 0 ? ctx.AvailableHeight : 600f;
    return new Size(w, h);
  }

  private void Paint(DrawingSurfacePaintContext ctx)
  {
    TerminalFrame? frame;
    string fontFamily;
    float fontSize;
    float lineHeight;
    AppearanceSnapshot appearance;
    lock (_gate)
    {
      frame = _frame;
      fontFamily = _fontFamily;
      fontSize = (float)_fontSizePx;
      lineHeight = (float)(_fontSizePx * _lineHeightFactor);
      appearance = _appearance;
    }

    var dc = ctx.DrawingContext;
    var fullBox = ctx.ContentBox;
    float gutter = (float)Math.Min(ScrollbarGutter, fullBox.Width * 0.25);
    var box = new Rect(fullBox.Left, fullBox.Top, Math.Max(0, fullBox.Width - gutter), fullBox.Height);
    var bg = ParseColor(frame?.DefaultBackgroundHex, Color.FromRgb(17, 20, 24));
    var fillBg = bg;
    float baseAlpha = 1f;
    bool transparentTerminal = WindowAppearance.HasSystemBackdrop &&
      (_options?.UseTransparentTerminalBackground
        ?? SettingsStore.GetBool("terminal.use_transparent_terminal_background"));
    if (transparentTerminal)
    {
      double opacity = Math.Clamp(SettingsStore.GetDouble("themes.background_opacity"), 0, 1);
      baseAlpha = (float)opacity;
      fillBg = bg.WithAlpha(baseAlpha);
    }
    // 网格外的区域（滚动条槽、右侧/行下余量）铺默认底色；网格内按格铺。
    if (gutter > 0f)
      dc.FillRect(new Rect(box.Right, fullBox.Top, gutter, fullBox.Height), fillBg);
    if (frame is null || frame.Rows.Count == 0)
    {
      dc.FillRect(box, fillBg);
      return;
    }

    TextEngine textEngine = ctx.TextEngine;
    // Cells are placed manually at c * cellW, so character spacing widens the cell advance.
    float cellW = Math.Max(2f,
      EnsureCellWidth(textEngine, fontFamily, fontSize, appearance.BaseWeight, appearance.BaseStyle)
      + appearance.CharacterSpacingPx);
    float cellH = Math.Max(4f, lineHeight);
    float cursorColorAlpha = 1f;
    UpdateCellPixelMetrics(cellW, cellH);

    int rows = frame.Rows.Count;
    int cols = 0;
    for (int r = 0; r < rows; r++)
      if (frame.Rows[r] is { } row && row.Count > cols) cols = row.Count;
    if (cols == 0)
    {
      dc.FillRect(box, fillBg);
      return;
    }

    // 每个像素只画一次（默认底与显式块互斥），避免显式格叠在默认底上做 α+α(1−α) 混合。
    float canvasRight = box.Left + cols * cellW;
    for (int r = 0; r < rows; r++)
    {
      var row = frame.Rows[r];
      float y = box.Top + r * cellH;
      int c = 0;
      if (row is null)
      {
        dc.FillRect(new Rect(box.Left, y, box.Width, cellH), fillBg);
      }
      else
      {
        while (c < cols)
        {
          Color runColor = c < row.Count ? CellRunColor(row[c], bg, fillBg, baseAlpha) : fillBg;
          int start = c;
          c++;
          while (c < cols && (c < row.Count ? CellRunColor(row[c], bg, fillBg, baseAlpha) : fillBg) == runColor)
            c++;
          dc.FillRect(new Rect(box.Left + start * cellW, y, (c - start) * cellW, cellH), runColor);
        }
      }
      if (canvasRight < box.Right)
        dc.FillRect(new Rect(canvasRight, y, box.Right - canvasRight, cellH), fillBg);
    }
    if (rows * cellH < box.Height)
      dc.FillRect(new Rect(box.Left, box.Top + rows * cellH, box.Width, box.Height - rows * cellH), fillBg);

    // Selection background, then Kitty graphics below text (layer 0/1),
    // then search highlights/cursor/glyphs.
    PaintSelection(dc, frame, box, cellW, cellH, appearance.SelectionBackground);
    DrawImages(dc, frame.Images, box, cellW, cellH, aboveText: false);

    // Find Bar highlights: every viewport match, with the selected one brighter.
    if (frame.SearchMatches is { Count: > 0 })
    {
      var matchColor = Color.FromRgb(250, 204, 21);
      bool clipped = false;
      try
      {
        foreach (var match in frame.SearchMatches)
        {
          if (match.Row < 0 || match.Row >= rows) continue;
          int startCol = Math.Max(0, Math.Min(match.StartCol, cols));
          int endCol = Math.Max(startCol, Math.Min(match.EndCol, cols));
          if (endCol <= startCol) continue;
          if (!clipped)
          {
            dc.Save();
            dc.ClipRect(box);
            clipped = true;
          }
          var highlight = match.IsCurrent
            ? matchColor.WithAlpha(0.55f)
            : matchColor.WithAlpha(0.25f);
          dc.FillRect(new Rect(
            box.Left + startCol * cellW,
            box.Top + match.Row * cellH,
            (endCol - startCol) * cellW,
            cellH), highlight);
        }
      }
      finally
      {
        if (clipped)
        {
          try { dc.Restore(); } catch { }
        }
      }
    }

    // Cursor behind the glyph at the cursor cell (Block / Beam / Underline).
    if (frame.CursorVisible &&
      frame.CursorX >= 0 && frame.CursorX < cols &&
      frame.CursorY >= 0 && frame.CursorY < rows)
    {
      var cursorColor = ParseColor(frame.CursorColorHex, ParseColor(frame.DefaultForegroundHex, Color.FromRgb(220, 224, 232)));
      if (frame.CursorBlinking && appearance.BlinkHalfPeriodMs > 0 &&
        (Environment.TickCount64 / appearance.BlinkHalfPeriodMs) % 2 == 1)
        cursorColorAlpha = 0.35f;

      var cursorRect = ComputeCursorRect(appearance, box, frame.CursorX, frame.CursorY, cellW, cellH,
        frame.CursorShape);
      float radius = Math.Min(cursorRect.Width, cursorRect.Height) * 0.22f;
      var cursorShape = new RoundRect(cursorRect, appearance.RoundedCorners ? radius : 0f);
      PaintCursor(dc, cursorShape, cursorColor.WithAlpha(cursorColorAlpha), appearance.CursorShader, box);
    }

    // Glyphs.
    dc.Save();
    dc.ClipRect(box);
    try
    {
      for (int r = 0; r < rows; r++)
      {
        var row = frame.Rows[r];
        if (row is null) continue;
        float y = box.Top + r * cellH;
        int limit = Math.Min(row.Count, cols);
        for (int c = 0; c < limit; c++)
        {
          var cell = row[c];
          if (cell is null || cell.Spacer || string.IsNullOrEmpty(cell.Grapheme)) continue;
          if (cell.Grapheme.Length == 1 && cell.Grapheme[0] == ' ') continue;

          bool onCursor = frame.CursorVisible && r == frame.CursorY && c == frame.CursorX;
          Color fg = CellForeground(cell, ParseColor(frame.DefaultForegroundHex, Color.FromRgb(220, 224, 232)));
          if (onCursor && cursorColorAlpha > 0.5f)
            fg = ParseColor(frame.CursorTextHex, bg);
          else if (appearance.SelectionForeground is { } selectionFg &&
            IsInSelection(frame.Selection, r, c))
            fg = selectionFg;

          var layout = GetOrCreateLayout(textEngine, fontFamily, fontSize, cellH, fg, cell, appearance);
          layout.Paint(dc, new Point(box.Left + c * cellW, y), null);
        }
      }
    }
    finally
    {
      try { dc.Restore(); } catch { }
    }

    // Kitty graphics above text (layer 2).
    DrawImages(dc, frame.Images, box, cellW, cellH, aboveText: true);
    PaintScrollbar(dc, frame, fullBox, gutter);
    // Ensure a running Kitty animation keeps repainting even if the first frame was
    // delivered before the surface attached.
    ScheduleAnimationTimer();
  }

  private void PaintScrollbar(DrawingContext dc, TerminalFrame frame, Rect box, float gutter)
  {
    ulong total = frame.ScrollbarTotal;
    ulong viewportRows = frame.ScrollbarViewportRows;
    if (total <= viewportRows || viewportRows == 0 || box.Height <= 0 || gutter <= 0) return;

    bool hovered = _scrollbarHovered || _scrollbarDragging;
    float width = hovered ? 6f : 2f;
    float trackHeight = box.Height - 8f;
    float thumbHeight = Math.Clamp(trackHeight * (float)viewportRows / total, 18f, trackHeight);
    float travel = Math.Max(0f, trackHeight - thumbHeight);
    ulong maxOffset = total - viewportRows;
    float thumbTop = maxOffset == 0
      ? 0f
      : travel * (float)Math.Clamp((double)frame.ScrollbarOffset / maxOffset, 0, 1);
    float x = box.Right - gutter + (gutter - width) / 2f;
    float y = box.Top + 4f;

    if (hovered)
      dc.FillRoundRect(new RoundRect(new Rect(x, y, width, trackHeight), width / 2f),
        Color.FromRgb(140, 148, 160).WithAlpha(0.14f));
    dc.FillRoundRect(new RoundRect(new Rect(x, y + thumbTop, width, thumbHeight), width / 2f),
      (hovered ? Color.FromRgb(190, 198, 210).WithAlpha(0.82f)
               : Color.FromRgb(150, 158, 170).WithAlpha(0.42f)));
  }

  private void DrawImages(
    DrawingContext dc,
    IReadOnlyList<TerminalImage>? images,
    Rect box,
    float cellW,
    float cellH,
    bool aboveText)
  {
    if (images is null || images.Count == 0) return;
    bool clipped = false;
    try
    {
      foreach (var img in images)
      {
        if (img is null) continue;
        bool isAbove = img.Layer >= 2;
        if (isAbove != aboveText) continue;
        if (img.GridCols <= 0 || img.GridRows <= 0) continue;

        float offsetX = float.IsFinite(img.CellOffsetX) ? Math.Max(0f, img.CellOffsetX) : 0f;
        float offsetY = float.IsFinite(img.CellOffsetY) ? Math.Max(0f, img.CellOffsetY) : 0f;
        float dstX = box.Left + img.ViewportCol * cellW + offsetX;
        float dstY = box.Top + img.ViewportRow * cellH + offsetY;
        float dstW = img.GridCols * cellW - offsetX;
        float dstH = img.GridRows * cellH - offsetY;
        if (!float.IsFinite(dstX) || !float.IsFinite(dstY) || !float.IsFinite(dstW) || !float.IsFinite(dstH))
          continue;
        if (dstW <= 0f || dstH <= 0f) continue;
        if (dstX >= box.Right || dstY >= box.Bottom || dstX + dstW <= box.Left || dstY + dstH <= box.Top)
          continue;

        var bitmap = GetOrCreateBitmap(img);
        if (bitmap is null || bitmap.IsDisposed) continue;

        float srcX = Math.Clamp(img.SourceX, 0, bitmap.Width);
        float srcY = Math.Clamp(img.SourceY, 0, bitmap.Height);
        float srcW = img.SourceWidth > 0
          ? Math.Min(img.SourceWidth, bitmap.Width - srcX)
          : bitmap.Width - srcX;
        float srcH = img.SourceHeight > 0
          ? Math.Min(img.SourceHeight, bitmap.Height - srcY)
          : bitmap.Height - srcY;
        if (srcW <= 0f || srcH <= 0f)
        {
          srcX = 0f;
          srcY = 0f;
          srcW = bitmap.Width;
          srcH = bitmap.Height;
        }

        if (!clipped)
        {
          dc.Save();
          dc.ClipRect(box);
          clipped = true;
        }
        dc.DrawImage(bitmap, new Rect(srcX, srcY, srcW, srcH), new Rect(dstX, dstY, dstW, dstH),
          ImageSampling.Linear, 1f);
      }
    }
    catch
    {
      // A malformed image must never break terminal painting.
    }
    finally
    {
      if (clipped)
      {
        try { dc.Restore(); } catch { }
      }
    }
  }

  private Bitmap? GetOrCreateBitmap(TerminalImage img)
  {
    if (img.Pixels is null || img.Pixels.Length == 0) return null;
    if (img.PixelWidth <= 0 || img.PixelHeight <= 0) return null;

    var key = new ImageBitmapKey(
      img.ImageId, img.Generation, img.Format,
      img.PixelWidth, img.PixelHeight, img.Compressed, img.Pixels.Length);
    lock (_imageGate)
    {
      if (_imageBitmaps.TryGetValue(key, out var cached))
        return cached.Bitmap;
    }

    var decoded = DecodeBitmap(img);
    if (decoded is null) return null;

    lock (_imageGate)
    {
      if (_imageBitmaps.TryGetValue(key, out var existing))
      {
        decoded.Dispose();
        return existing.Bitmap;
      }

      long bytes = (long)decoded.Width * decoded.Height * 4;
      _imageBitmaps[key] = new ImageCacheEntry(decoded, bytes);
      _imageBitmapOrder.Enqueue(key);
      _imageTotalBytes += bytes;

      while (_imageBitmaps.Count > 1 &&
           (_imageBitmaps.Count > MaxCachedBitmaps || _imageTotalBytes > MaxCachedImageBytes))
      {
        var oldKey = _imageBitmapOrder.Dequeue();
        if (_imageBitmaps.Remove(oldKey, out var old))
        {
          _imageTotalBytes -= old.Bytes;
          old.Bitmap.Dispose();
        }
      }
      return decoded;
    }
  }

  private static Bitmap? DecodeBitmap(TerminalImage img)
  {
    try
    {
      int w = img.PixelWidth;
      int h = img.PixelHeight;
      byte[] pixels = img.Pixels;
      if (img.Compressed)
        pixels = Decompress(pixels);
      if (pixels.Length == 0) return null;

      switch (img.Format)
      {
        case 1: // RGBA
          {
            long needed = (long)w * h * 4;
            if (needed <= 0 || needed > pixels.Length) return null;
            return Bitmap.FromRgbaUnpremultiplied(
              pixels.AsSpan(0, (int)needed), new PixelSize(w, h), PixelFormat.Rgba8888);
          }
        case 0: // RGB
          {
            long needed = (long)w * h * 3;
            if (needed <= 0 || needed > pixels.Length) return null;
            var rgba = new byte[(long)w * h * 4];
            int src = 0, dst = 0;
            for (int i = 0; i < w * h; i++)
            {
              rgba[dst++] = pixels[src++];
              rgba[dst++] = pixels[src++];
              rgba[dst++] = pixels[src++];
              rgba[dst++] = 255;
            }
            return Bitmap.FromRgbaUnpremultiplied(
              rgba, new PixelSize(w, h), PixelFormat.Rgba8888);
          }
        case 3: // Gray + Alpha
          {
            long needed = (long)w * h * 2;
            if (needed <= 0 || needed > pixels.Length) return null;
            var rgba = new byte[(long)w * h * 4];
            int src = 0, dst = 0;
            for (int i = 0; i < w * h; i++)
            {
              byte g = pixels[src++];
              byte a = pixels[src++];
              rgba[dst++] = g;
              rgba[dst++] = g;
              rgba[dst++] = g;
              rgba[dst++] = a;
            }
            return Bitmap.FromRgbaUnpremultiplied(
              rgba, new PixelSize(w, h), PixelFormat.Rgba8888);
          }
        case 4: // Gray
          {
            long needed = (long)w * h;
            if (needed <= 0 || needed > pixels.Length) return null;
            var rgba = new byte[(long)w * h * 4];
            int src = 0, dst = 0;
            for (int i = 0; i < w * h; i++)
            {
              byte g = pixels[src++];
              rgba[dst++] = g;
              rgba[dst++] = g;
              rgba[dst++] = g;
              rgba[dst++] = 255;
            }
            return Bitmap.FromRgbaUnpremultiplied(
              rgba, new PixelSize(w, h), PixelFormat.Rgba8888);
          }
        case 2: // PNG (or any image format the AwAUI decoder recognizes)
          {
            var decoded = ImageDecoder.Decode(pixels);
            if (decoded.Width <= 0 || decoded.Height <= 0)
            {
              decoded.Dispose();
              return null;
            }
            return decoded;
          }
        default:
          return null;
      }
    }
    catch
    {
      return null;
    }
  }

  private static byte[] Decompress(byte[] data)
  {
    try
    {
      using var input = new MemoryStream(data, writable: false);
      using var zlib = new ZLibStream(input, CompressionMode.Decompress);
      using var output = new MemoryStream();
      zlib.CopyTo(output);
      return output.ToArray();
    }
    catch
    {
      return data;
    }
  }

  private static Rect ComputeCursorRect(AppearanceSnapshot appearance, Rect box,
    int cursorX, int cursorY, float cellW, float cellH, string? frameShape)
  {
    float x = box.Left + cursorX * cellW;
    float y = box.Top + cursorY * cellH;
    // 未强制时跟随程序请求的形状（DECSCUSR），强制则始终用设置里的样式。
    string shape = !appearance.ForceCursorStyle && frameShape is not null ? frameShape : appearance.CursorStyle;
    return shape switch
    {
      // adjust_thickness scales the beam width (roughly 1.5px at 1.0x).
      "Beam" => new Rect(x, y,
        Math.Clamp(1.5f * appearance.CursorThickness, 1f, cellW * 0.5f), cellH),
      // Underline height scales with both cell height and adjust_thickness.
      "Underline" => new Rect(x, y + cellH - Math.Clamp(cellH * 0.12f * appearance.CursorThickness, 1f, cellH * 0.5f),
        cellW, Math.Clamp(cellH * 0.12f * appearance.CursorThickness, 1f, cellH * 0.5f)),
      _ => new Rect(x, y, cellW, cellH),
    };
  }

  private static void PaintCursor(DrawingContext dc, RoundRect shape, Color color, string shader, Rect bounds)
  {
    if (shader == "Off")
    {
      dc.FillRoundRect(shape, color);
      return;
    }

    try
    {
      if (shader == "Glow")
      {
        dc.DrawBoxShadow(shape, new BoxShadow(0f, 0f, 7f, 0.5f, color.WithAlpha(0.55f), false));
        dc.FillRoundRect(shape, color);
        return;
      }

      // Blur: render the cursor through a small Gaussian blur layer.
      bool pushed = false;
      try
      {
        var filter = new Filter([new BlurFilterOperation(2.5f, 2.5f)]);
        dc.PushLayer(new LayerOptions(1f, BlendMode.SrcOver, bounds, filter));
        pushed = true;
        dc.FillRoundRect(shape, color);
      }
      finally
      {
        if (pushed) dc.PopLayer();
      }
    }
    catch
    {
      // Fall back to a plain cursor if the renderer cannot apply the shader.
      dc.FillRoundRect(shape, color);
    }
  }

  private float EnsureCellWidth(TextEngine engine, string fontFamily, float fontSize,
    FontWeight weight, FontStyle style)
  {
    lock (_gate)
    {
      if (_cellMetricsValid && _resolvedCellFontFamily == fontFamily &&
        _resolvedWeight == weight && _resolvedStyle == style)
        return _resolvedCellWidth;

      float width = fontSize * 0.6f;
      try
      {
        var query = new FontQuery(new[] { fontFamily }, weight, style, FontStretch.Normal);
        var face = engine.Fonts.Match(query);
        if (face is not null &&
          face.TryGetGlyph('0', out ushort glyph) &&
          face.Metrics.UnitsPerEm > 0)
        {
          float advance = face.GetAdvance(glyph) * fontSize / face.Metrics.UnitsPerEm;
          if (advance > 1f) width = advance;
        }
      }
      catch
      {
        // Keep monospace fallback if font matching fails (e.g. headless test host).
      }

      _resolvedCellFontFamily = fontFamily;
      _resolvedWeight = weight;
      _resolvedStyle = style;
      _resolvedCellWidth = width;
      _cellMetricsValid = true;
      return width;
    }
  }

  private TextLayout GetOrCreateLayout(
    TextEngine engine, string fontFamily, float fontSize, float cellHeight,
    Color fg, TerminalCell cell, AppearanceSnapshot appearance)
  {
    int fgPacked = ((int)(fg.R * 255f + 0.5f) << 16) |
             ((int)(fg.G * 255f + 0.5f) << 8) |
             (int)(fg.B * 255f + 0.5f);
    // ForceBoldItalicStyles and RenderBoldItalic are resolved into the weight/style
    // below; AwAUI 0.3.14's FontQuery/TextStyle resolves the nearest face without a
    // separate synthetic-bold switch, so no additional shaper API is needed.
    bool bold = appearance.RenderBold && cell.Bold;
    bool italic = appearance.RenderItalic && cell.Italic;
    var styleKey = new StyleKey(
      fgPacked,
      bold,
      italic,
      cell.Underline,
      fontFamily,
      fontSize,
      cellHeight,
      appearance.BaseWeight.Value,
      appearance.BaseStyle,
      appearance.BoldWeight.Value,
      appearance.CharacterSpacingPx,
      appearance.Features);

    lock (_gate)
    {
      if (!_paragraphStyles.TryGetValue(styleKey, out var paragraphStyle))
      {
        var families = new string[1 + appearance.FallbackFamilies.Length];
        families[0] = fontFamily;
        Array.Copy(appearance.FallbackFamilies, 0, families, 1, appearance.FallbackFamilies.Length);
        var textStyle = new TextStyle
        {
          FontFamilies = families,
          FontSize = fontSize,
          FontWeight = bold ? appearance.BoldWeight : appearance.BaseWeight,
          FontStyle = appearance.BaseStyle == FontStyle.Italic || italic
            ? FontStyle.Italic : FontStyle.Normal,
          Color = fg,
          Decoration = cell.Underline ? TextDecorationLine.Underline : TextDecorationLine.None,
          Features = appearance.Features,
          // LetterSpacing is intentionally left at 0: cell advance already includes
          // CharacterSpacingPx, so setting both would double-space every glyph.
        };
        paragraphStyle = new ParagraphStyle
        {
          TextStyle = textStyle,
          WhiteSpace = WhiteSpace.Pre,
          Direction = ParagraphDirection.LeftToRight,
        };
        _paragraphStyles[styleKey] = paragraphStyle;
      }

      var glyphKey = new GlyphKey(styleKey, cell.Grapheme);
      if (_glyphLayouts.TryGetValue(glyphKey, out var cached))
        return cached;

      if (_glyphLayouts.Count > 4096)
        _glyphLayouts.Clear();

      var layout = engine.CreateLayout(cell.Grapheme, paragraphStyle, float.MaxValue);
      _glyphLayouts[glyphKey] = layout;
      return layout;
    }
  }

  private static Color CellBackground(TerminalCell cell, Color defaultBg)
  {
    var c = Color.FromRgb(cell.BgR, cell.BgG, cell.BgB);
    return cell.Inverse ? Color.FromRgb(cell.FgR, cell.FgG, cell.FgB) : c;
  }

  // 高饱和显式色块（状态栏胶囊等）保持不透明，避免与不透明字形（如 powerline 分隔符）
  // 产生明暗接缝；低饱和界面底色跟随 baseAlpha 透出。
  private static float CellBackgroundAlpha(Color c, float baseAlpha)
  {
    if (baseAlpha >= 1f) return 1f;
    float max = Math.Max(c.R, Math.Max(c.G, c.B));
    float min = Math.Min(c.R, Math.Min(c.G, c.B));
    return max - min >= 40f / 255f ? 1f : baseAlpha;
  }

  private static Color CellRunColor(TerminalCell cell, Color defaultBg, Color fillBg, float baseAlpha)
  {
    var cellBg = CellBackground(cell, defaultBg);
    return cellBg == defaultBg ? fillBg : cellBg.WithAlpha(CellBackgroundAlpha(cellBg, baseAlpha));
  }

  private static Color CellForeground(TerminalCell cell, Color defaultFg)
  {
    var c = Color.FromRgb(cell.FgR, cell.FgG, cell.FgB);
    return cell.Inverse ? Color.FromRgb(cell.BgR, cell.BgG, cell.BgB) : c;
  }

  private static Color ParseColor(string? hex, Color fallback) =>
    hex is not null && Color.TryParse(hex, out var c) ? c : fallback;

  private readonly record struct StyleKey(
    int FgPacked, bool Bold, bool Italic, bool Underline,
    string FontFamily, float FontSize, float CellHeight,
    int BaseWeight, FontStyle BaseStyle, int BoldWeight,
    float CharacterSpacingPx, FontFeature[] Features);

  private readonly record struct GlyphKey(StyleKey Style, string Grapheme);

  // 每次绘制在 _gate 下快照外观参数，避免绘制中途被设置变更撕裂。
  private readonly record struct AppearanceSnapshot(
    string CursorStyle,
    bool ForceCursorStyle,
    int BlinkHalfPeriodMs,
    float CursorThickness,
    bool RoundedCorners,
    string CursorShader,
    FontWeight BaseWeight,
    FontStyle BaseStyle,
    FontWeight BoldWeight,
    bool RenderBold,
    bool RenderItalic,
    float CharacterSpacingPx,
    FontFeature[] Features,
    string[] FallbackFamilies,
    Color? SelectionForeground,
    Color? SelectionBackground)
  {
    public static AppearanceSnapshot Default => new(
      "Block", false, 530, 1f, false, "Off",
      FontWeight.Normal, FontStyle.Normal, FontWeight.Bold,
      true, true, 0f, [], [], null, null);
  }

  private readonly record struct ImageBitmapKey(
    uint ImageId, int Generation, int Format, int Width, int Height, bool Compressed, int ByteLength);

  private sealed class ImageCacheEntry
  {
    public ImageCacheEntry(Bitmap bitmap, long bytes)
    {
      Bitmap = bitmap;
      Bytes = bytes;
    }

    public Bitmap Bitmap { get; }
    public long Bytes { get; }
  }
}
