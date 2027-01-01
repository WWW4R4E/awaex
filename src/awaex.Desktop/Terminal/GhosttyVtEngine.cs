using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using AwAUI.Imaging;
using Ghostty.Vt;
using Ghostty.Vt.Enums;
using Ghostty.Vt.Raw;
using Ghostty.Vt.Types;
using awaex.Settings;
using GhosttyTerminal = Ghostty.Vt.Terminal;

namespace Awaex.Desktop.Terminal;

// 原生 ghostty_search_* ABI 需要 Terminal 的内部句柄；
// 用 UnsafeAccessor 编译期访问，避免反射以兼容 NativeAOT。
internal static class TerminalNativeAccess
{
  [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "get_NativeHandle")]
  internal static extern nint GetNativeHandle(GhosttyTerminal terminal);
}

// 原生 ABI（快照解码器与格式化器）仅用于恢复 GHOSTSNP 快照；
// 日常 VT 输入与渲染走 NativeAOT 安全的 Terminal 封装 API。
public sealed unsafe partial class GhosttyVtEngine : ITerminalEngine, ITerminalThemeEngine
{
  private static ReadOnlySpan<byte> SnapshotMagic => "GHOSTSNP"u8;

  // libghostty-vt only computes Kitty placement geometry when the terminal knows a
  // non-zero cell pixel size. Defaults are used until the canvas reports real font
  // metrics via SetCellPixelSize; the canvas derives the actual destination rect from
  // its own cell metrics.
  private const int DefaultCellWidthPx = 8;
  private const int DefaultCellHeightPx = 16;
  private const int MinCellPx = 1;
  private const int MaxCellPx = 1024;
  private static readonly nuint MaxScrollbackBytes = 50u * 1024u * 1024u;
  private static readonly nuint MaxScrollbackLines = 100_000;

  private static readonly object PngDecoderGate = new();
  private static bool _pngDecoderRegistered;

  private readonly object _gate = new();
  private readonly KittyGraphicsCache _images = new();
  private GhosttyTerminal _terminal;
  private nint _terminalHandle;
  private int _cellWidthPx = DefaultCellWidthPx;
  private int _cellHeightPx = DefaultCellHeightPx;
  private long _nextAnimationTickMs;
  private awaex.Settings.Catalogs.Theme? _customTheme;

  public GhosttyVtEngine(int cols = 80, int rows = 24)
  {
    EnsurePngDecoderRegistered();
    int c = Math.Max(1, cols);
    int r = Math.Max(1, rows);
    _terminal = new GhosttyTerminal(c, r);
    ConfigureScrollback(_terminal);
    _terminal.Resize(c, r, _cellWidthPx, _cellHeightPx);
    _terminalHandle = TerminalNativeAccess.GetNativeHandle(_terminal);
  }

  // 全局 DECODE_PNG 回调只注册一次，向 libghostty 返回非预乘 RGBA8888 像素；
  // 由 libghostty 自行拷贝缓冲区。
  private static void EnsurePngDecoderRegistered()
  {
    lock (PngDecoderGate)
    {
      if (_pngDecoderRegistered) return;
      try
      {
        Sys.SetDecodePng(DecodePngForGhostty);
        _pngDecoderRegistered = true;
      }
      catch
      {
        // PNG Kitty payloads will be rejected by libghostty if registration fails；
        // raw RGB/RGBA/Gray payloads continue to work.
      }
    }
  }

  private static Sys.SysImage? DecodePngForGhostty(ReadOnlySpan<byte> pngData)
  {
    try
    {
      var bitmap = ImageDecoder.Decode(pngData.ToArray());
      try
      {
        if (bitmap.Width <= 0 || bitmap.Height <= 0)
          return null;
        return new Sys.SysImage
        {
          Width = (uint)bitmap.Width,
          Height = (uint)bitmap.Height,
          Data = bitmap.ToRgbaUnpremultiplied(),
        };
      }
      finally
      {
        bitmap.Dispose();
      }
    }
    catch
    {
      return null;
    }
  }

  public int Cols { get { lock (_gate) return _terminal.Cols; } }
  public int Rows { get { lock (_gate) return _terminal.Rows; } }
  public bool IsMouseTrackingEnabled { get { lock (_gate) return _terminal.MouseTracking; } }

  // 下一次 Kitty 动画推进的单调毫秒时间（与 TickCount64 同基准），0 表示无动画。
  // 由 CaptureFrame 更新。
  public long NextAnimationTickMs
  {
    get { lock (_gate) return _nextAnimationTickMs; }
  }

  public void ApplyTheme(awaex.Settings.Catalogs.Theme? theme)
  {
    lock (_gate)
    {
      _customTheme = theme;
      ApplyThemeLocked();
    }
  }

  void ApplyThemeLocked()
  {
    if (_customTheme is null)
    {
      _terminal.SetColorPalette(null);
      _terminal.SetForegroundColor(null);
      _terminal.SetBackgroundColor(null);
      _terminal.SetCursorColor(null);
      return;
    }

    ColorRgb Parse(string hex)
    {
      // ThemeStore 解析时已归一化，这里失败只可能是数据被外部改坏；记日志并回落前景色，不再静默变黑。
      if (!CommonSettings.TryParseHexRgb(hex, out var rgb))
      {
        CommonSettings.TryParseHexRgb(_customTheme.Foreground, out rgb);
      }
      return new ColorRgb { R = (byte)rgb.R, G = (byte)rgb.G, B = (byte)rgb.B };
    }

    // OSC 4 的逐索引覆盖优先于 SetColorPalette 设置的默认调色板，先写 OSC 104 清掉全部覆盖，
    // 否则快照重放/sHELL 写过的覆盖会让主题 16 色失效（表现为只有背景/前景/光标跟随主题）。
    _terminal.VTWrite("\x1b]104\x1b\\"u8);
    var palette = _terminal.ColorPaletteDefault;
    for (int i = 0; i < awaex.Settings.Catalogs.Theme.AnsiCount; i++)
      palette[i] = Parse(_customTheme.Ansi[i]);
    _terminal.SetColorPalette(palette);
    _terminal.SetForegroundColor(Parse(_customTheme.Foreground));
    _terminal.SetBackgroundColor(Parse(_customTheme.Background));
    _terminal.SetCursorColor(Parse(_customTheme.Cursor));
  }

  // 仅接受含 GHOSTSNP 魔数且到 FINISH 标记完整的快照；残缺或拿不到 SOURCE_OFFSET 时直接失败。
  // 快照偏移之后的实时 VT 字节原样交给调用方通过 WriteVt 写入，避免重复处理。
  // 数据流层用它在非活动块没有 resize APC 时也能识别完整快照；与 LoadSnapshot 使用同一解码器。
  public static bool IsCompleteSnapshot(byte[] data)
  {
    if (data.Length < SnapshotMagic.Length ||
      !data.AsSpan(0, SnapshotMagic.Length).SequenceEqual(SnapshotMagic)) return false;

    fixed (byte* source = data)
    {
      GhosttySnapshotDecoderImpl* decoder = null;
      var rc = GhosttyVtNative.ghostty_snapshot_decoder_new_buf(
        null, &decoder, source, (nuint)data.Length);
      if (rc != GhosttyResult.GHOSTTY_SUCCESS || decoder == null) return false;

      IntPtr decoded = IntPtr.Zero;
      try
      {
        rc = GhosttyVtNative.ghostty_snapshot_decoder_decode(decoder, &decoded);
        if (rc != GhosttyResult.GHOSTTY_SUCCESS || decoded == IntPtr.Zero) return false;
        ulong sourceOffset = 0;
        rc = GhosttyVtNative.ghostty_snapshot_decoder_get(
          decoder,
          GhosttySnapshotDecoderData.GHOSTTY_SNAPSHOT_DECODER_DATA_SOURCE_OFFSET,
          &sourceOffset);
        if (rc != GhosttyResult.GHOSTTY_SUCCESS ||
          sourceOffset < (ulong)SnapshotMagic.Length || sourceOffset > (ulong)data.Length)
          return false;
        return FormatDecodedTerminal(decoded) is not null;
      }
      finally
      {
        if (decoded != IntPtr.Zero) GhosttyVtNative.ghostty_terminal_free(decoded);
        GhosttyVtNative.ghostty_snapshot_decoder_free(decoder);
      }
    }
  }

  public bool LoadSnapshot(ReadOnlySpan<byte> snapshotWithMagic, out byte[] trailingVt)
  {
    trailingVt = Array.Empty<byte>();
    if (snapshotWithMagic.Length < SnapshotMagic.Length ||
      !snapshotWithMagic.Slice(0, SnapshotMagic.Length).SequenceEqual(SnapshotMagic))
      return false;

    lock (_gate)
    {
      fixed (byte* source = snapshotWithMagic)
      {
        GhosttySnapshotDecoderImpl* decoder = null;
        var rc = GhosttyVtNative.ghostty_snapshot_decoder_new_buf(
          null, &decoder, source, (nuint)snapshotWithMagic.Length);
        if (rc != GhosttyResult.GHOSTTY_SUCCESS || decoder == null)
          return false;

        IntPtr decoded = IntPtr.Zero;
        try
        {
          rc = GhosttyVtNative.ghostty_snapshot_decoder_decode(decoder, &decoded);
          if (rc != GhosttyResult.GHOSTTY_SUCCESS || decoded == IntPtr.Zero)
            return false;

          // At FINISH this is the first byte after the snapshot; trailing live
          // VT bytes are deliberately left unread by the decoder.
          ulong sourceOffset = 0;
          rc = GhosttyVtNative.ghostty_snapshot_decoder_get(
            decoder,
            GhosttySnapshotDecoderData.GHOSTTY_SNAPSHOT_DECODER_DATA_SOURCE_OFFSET,
            &sourceOffset);
          if (rc != GhosttyResult.GHOSTTY_SUCCESS ||
            sourceOffset < (ulong)SnapshotMagic.Length ||
            sourceOffset > (ulong)snapshotWithMagic.Length)
            return false;

          ushort cols = 0, rows = 0;
          if (GhosttyVtNative.ghostty_terminal_get(
              decoded, GhosttyTerminalData.GHOSTTY_TERMINAL_DATA_COLS, &cols) != GhosttyResult.GHOSTTY_SUCCESS ||
            GhosttyVtNative.ghostty_terminal_get(
              decoded, GhosttyTerminalData.GHOSTTY_TERMINAL_DATA_ROWS, &rows) != GhosttyResult.GHOSTTY_SUCCESS ||
            cols == 0 || rows == 0)
            return false;

          var vtText = FormatDecodedTerminal(decoded);
          if (vtText is null)
            return false;

          var next = new GhosttyTerminal(cols, rows);
          try
          {
            ConfigureScrollback(next);
            next.Resize(cols, rows, _cellWidthPx, _cellHeightPx);
            next.VTWrite(vtText);
            // Trailing live VT bytes are returned to the caller (contract) and
            // must NOT be written here too, otherwise they are processed twice.
            var tail = snapshotWithMagic.Slice((int)sourceOffset).ToArray();

            // The search handle and cached native handle belong to the old
            // terminal: free/reset them BEFORE swapping so no dangling native
            // pointer is ever used (using a freed handle corrupts the VT state
            // and makes escape sequences render as literal text).
            ReleaseSearchLocked();
            _images.Clear();
            _nextAnimationTickMs = 0;
            _terminal.Dispose();
            _terminal = next;
            _terminalHandle = TerminalNativeAccess.GetNativeHandle(next);
            ApplyThemeLocked();
            trailingVt = tail;
            return true;
          }
          catch
          {
            next.Dispose();
            throw;
          }
        }
        finally
        {
          if (decoded != IntPtr.Zero)
            GhosttyVtNative.ghostty_terminal_free(decoded);
          GhosttyVtNative.ghostty_snapshot_decoder_free(decoder);
        }
      }
    }
  }

  public void WriteVt(ReadOnlySpan<byte> bytes)
  {
    if (bytes.IsEmpty) return;
    lock (_gate) _terminal.VTWrite(bytes);
  }

  public void Resize(int cols, int rows)
  {
    if (cols <= 0 || rows <= 0) return;
    lock (_gate)
    {
      // libghostty-vt's search state holds grid references into the active area;
      // resizing while the search handle is alive makes viewport matches
      // unresolvable, so free it first and recreate/re-apply afterwards.
      ReleaseSearchLocked();
      _terminal.Resize(cols, rows, _cellWidthPx, _cellHeightPx);
      ReapplySearchLocked();
    }
  }

  public void SetCellPixelSize(double cellWidthPx, double cellHeightPx)
  {
    if (!double.IsFinite(cellWidthPx) || !double.IsFinite(cellHeightPx)) return;
    int w = Math.Clamp((int)Math.Round(cellWidthPx, MidpointRounding.AwayFromZero), MinCellPx, MaxCellPx);
    int h = Math.Clamp((int)Math.Round(cellHeightPx, MidpointRounding.AwayFromZero), MinCellPx, MaxCellPx);
    lock (_gate)
    {
      if (w == _cellWidthPx && h == _cellHeightPx) return;
      _cellWidthPx = w;
      _cellHeightPx = h;
      ReleaseSearchLocked();
      _terminal.Resize(_terminal.Cols, _terminal.Rows, w, h);
      ReapplySearchLocked();
    }
  }

  public void ScrollBy(int deltaLines)
  {
    if (deltaLines == 0) return;
    lock (_gate) _terminal.ScrollViewportBy(deltaLines);
  }

  public void ScrollToTop()
  {
    lock (_gate) _terminal.ScrollViewportToTop();
  }

  public void ScrollToBottom()
  {
    lock (_gate) _terminal.ScrollViewportToBottom();
  }

  public void ScrollToRow(int row)
  {
    if (row < 0) return;
    lock (_gate)
    {
      var behavior = new GhosttyTerminalScrollViewport
      {
        tag = GhosttyTerminalScrollViewportTag.GHOSTTY_TERMINAL_SCROLL_VIEWPORT_ROW,
      };
      behavior.value.row = (nuint)row;
      var result = GhosttyVtNative.ghostty_terminal_scroll_viewport(_terminalHandle, behavior);
      if (result != GhosttyResult.GHOSTTY_SUCCESS)
        throw new InvalidOperationException($"libghostty viewport row scroll failed: {result}");
    }
  }

  public TerminalFrame CaptureFrame()
  {
    lock (_gate)
    {
      TickAnimationsLocked();
      using var rs = new RenderState();
      rs.Update(_terminal);

      var palette = rs.Colors.Palette ?? _terminal.ColorPalette;
      var defaultPalette = _terminal.ColorPaletteDefault;
      string boldBright = SettingsStore.GetString("terminal.bold_text_bright_colors");
      ColorRgb defaultFg = rs.Colors.Foreground;
      ColorRgb defaultBg = rs.Colors.Background;
      ColorRgb? cursorColor = rs.Colors.CursorHasValue
        ? rs.Colors.Cursor
        : _terminal.ColorCursor ?? _terminal.ColorCursorDefault;

      var scrollbar = default(GhosttyTerminalScrollbar);
      if (GhosttyVtNative.ghostty_terminal_get(
          _terminalHandle,
          GhosttyTerminalData.GHOSTTY_TERMINAL_DATA_SCROLLBAR,
          &scrollbar) != GhosttyResult.GHOSTTY_SUCCESS)
        scrollbar = default;

      // The generated cell enumerator can keep yielding cells when a dirty-row
      // iterator is not bound to its row (libghostty-vt C ABI + generated bindings),
      // so bound both loops by the terminal's actual grid size.
      int colsCap = _terminal.Cols;
      int rowsCap = _terminal.Rows;
      var rows = new List<IReadOnlyList<TerminalCell>>(rowsCap);
      foreach (var row in rs.Rows)
      {
        if (rows.Count >= rowsCap) break;
        var cells = new List<TerminalCell>(colsCap);
        var cellEnumerator = row.Cells.GetEnumerator();
        int cellGuard = 0;
        while (cellGuard++ < colsCap && cellEnumerator.MoveNext())
        {
          var cell = cellEnumerator.Current;
          var fg = cell.Style.FgColor.Resolve(palette, defaultFg);
          // 粗体基础色映射到亮色：只对调色板 0–7 生效；Auto 在亮色槽被程序改写过后不再映射。
          if (cell.Style.Bold && boldBright.Length > 0 && boldBright != "Off" && palette is { Length: >= 16 } &&
              cell.Style.FgColor.Tag == StyleColorTag.Palette && cell.Style.FgColor.PaletteIndex < 8)
          {
            byte bright = (byte)(cell.Style.FgColor.PaletteIndex + 8);
            if (boldBright == "On" || defaultPalette is null || defaultPalette.Length <= bright ||
                !defaultPalette[bright].Equals(palette[bright]))
              fg = palette[bright];
          }
          // BCE：CSI K / CSI X 擦掉的格子没有 style bg，背景色记在 cell content 里
          // （bg_color_rgb / bg_color_palette），只在 cell.BgColor 上可见。
          var bg = cell.BgColor ?? cell.Style.BgColor.Resolve(palette, defaultBg);
          bool isWide = cell.Wide == CellWide.Wide;
          bool isSpacer = cell.Wide is CellWide.SpacerTail or CellWide.SpacerHead;
          // Spacer cells have no grapheme of their own; keep the record non-null.
          string grapheme = isSpacer ? string.Empty : (cell.Grapheme ?? string.Empty);
          cells.Add(new TerminalCell(
            grapheme,
            fg.R, fg.G, fg.B,
            bg.R, bg.G, bg.B,
            cell.Style.Bold,
            cell.Style.Italic,
            cell.Style.Underline != 0,
            cell.Style.Inverse,
            isWide,
            isSpacer));
        }
        rows.Add(cells);
      }

      return new TerminalFrame(
        rows,
        rs.CursorViewportHasValue ? rs.CursorViewportX : _terminal.CursorX,
        rs.CursorViewportHasValue ? rs.CursorViewportY : 0,
        rs.CursorViewportHasValue && rs.CursorVisible,
        rs.CursorBlinking,
        _terminal.ScrollbackRows,
        _terminal.TotalRows,
        ToHex(defaultBg),
        ToHex(defaultFg),
        cursorColor.HasValue ? ToHex(cursorColor.Value) : null,
        ReadViewportMatchesLocked(),
        _images.ReadImages(rs, _terminalHandle),
        ReadSelectionSpansLocked(),
        (ulong)scrollbar.total,
        (ulong)scrollbar.offset,
        (ulong)scrollbar.len,
        // 程序通过 DECSCUSR 请求的光标形状；是否采纳由 canvas 按 cursor_force_style 决定。
        CursorShape: rs.CursorStyle switch
        {
          CursorVisualStyle.Bar => "Beam",
          CursorVisualStyle.Underline => "Underline",
          _ => "Block",
        },
        CursorTextHex: _customTheme?.CursorText ?? ToHex(defaultBg));
    }
  }

  private static void ConfigureScrollback(GhosttyTerminal terminal)
  {
    nint handle = TerminalNativeAccess.GetNativeHandle(terminal);
    nuint maxBytes = MaxScrollbackBytes;
    nuint maxLines = MaxScrollbackLines;
    var bytesResult = GhosttyVtNative.ghostty_terminal_set(
      handle,
      GhosttyTerminalOption.GHOSTTY_TERMINAL_OPT_SCROLLBACK_MAX_BYTES,
      &maxBytes);
    var linesResult = GhosttyVtNative.ghostty_terminal_set(
      handle,
      GhosttyTerminalOption.GHOSTTY_TERMINAL_OPT_SCROLLBACK_MAX_LINES,
      &maxLines);
    if (bytesResult != GhosttyResult.GHOSTTY_SUCCESS || linesResult != GhosttyResult.GHOSTTY_SUCCESS)
      throw new InvalidOperationException("Unable to configure libghostty scrollback limits.");
  }

  public void Dispose()
  {
    lock (_gate)
    {
      ReleaseSearchLocked();
      _images.Clear();
      _nextAnimationTickMs = 0;
      _terminalHandle = IntPtr.Zero;
      _terminal.Dispose();
    }
  }

  // 推进 Kitty 动画并记录下一帧时间；调用方必须持有 _gate。
  private unsafe void TickAnimationsLocked()
  {
    _nextAnimationTickMs = 0;
    if (_terminalHandle == IntPtr.Zero) return;
    try
    {
      nint graphics = IntPtr.Zero;
      if (GhosttyVtNative.ghostty_terminal_get(
          _terminalHandle,
          GhosttyTerminalData.GHOSTTY_TERMINAL_DATA_KITTY_GRAPHICS,
          &graphics) != GhosttyResult.GHOSTTY_SUCCESS ||
        graphics == IntPtr.Zero)
        return;

      long now = Environment.TickCount64;
      nuint nextMs = 0;
      var rc = GhosttyVtNative.ghostty_kitty_graphics_animation_tick(
        graphics, (nuint)Math.Max(0, now), &nextMs);
      if (rc == GhosttyResult.GHOSTTY_SUCCESS)
        _nextAnimationTickMs = (long)nextMs;
    }
    catch
    {
      _nextAnimationTickMs = 0;
    }
  }

  private static string? FormatDecodedTerminal(IntPtr decodedTerminal)
  {
    IntPtr formatter = IntPtr.Zero;
    if (GhosttyVtNative.ghostty_formatter_terminal_new(
        null, &formatter, decodedTerminal) != GhosttyResult.GHOSTTY_SUCCESS ||
      formatter == IntPtr.Zero)
      return null;

    try
    {
      var emit = GhosttyFormatterFormat.GHOSTTY_FORMATTER_FORMAT_VT;
      if (GhosttyVtNative.ghostty_formatter_set(formatter,
          GhosttyFormatterOption.GHOSTTY_FORMATTER_OPT_EMIT, &emit) != GhosttyResult.GHOSTTY_SUCCESS)
        return null;

      byte* vtPtr = null;
      nuint vtLen = 0;
      if (GhosttyVtNative.ghostty_formatter_format_alloc(formatter, null, &vtPtr, &vtLen) != GhosttyResult.GHOSTTY_SUCCESS ||
        vtPtr == null)
        return null;

      try
      {
        return Encoding.UTF8.GetString(vtPtr, checked((int)vtLen));
      }
      finally
      {
        GhosttyVtNative.ghostty_free(null, vtPtr, vtLen);
      }
    }
    finally
    {
      GhosttyVtNative.ghostty_formatter_free(formatter);
    }
  }

  private static string ToHex(ColorRgb c) =>
    $"#{c.R:X2}{c.G:X2}{c.B:X2}";
}
