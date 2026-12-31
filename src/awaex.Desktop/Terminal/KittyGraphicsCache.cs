using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Awaex;
using Ghostty.Vt;
using Ghostty.Vt.Raw;

namespace Awaex.Desktop.Terminal;

// 按 (imageId, generation) 缓存原始像素，避免每帧重复复制未变化的 Kitty 图像；
// 所有调用均在 GhosttyVtEngine 的原生锁内进行。
internal sealed class KittyGraphicsCache
{
  private sealed class Entry
  {
    public ulong Generation;
    public int Format;
    public int Width;
    public int Height;
    public bool Compressed;
    public byte[] Pixels = Array.Empty<byte>();
    public long LastUsedFrame;
  }

  private struct Placement
  {
    public int Layer;
    public int Z;
    public uint ImageId;
    public uint PlacementId;
    public int ViewportCol;
    public int ViewportRow;
    public int GridCols;
    public int GridRows;
    public int SourceX;
    public int SourceY;
    public int SourceWidth;
    public int SourceHeight;
    public uint CellOffsetX;
    public uint CellOffsetY;
    public ulong Generation;
    public bool Visible;
  }

  private readonly Dictionary<uint, Entry> _entries = [];
  private long _frame;
  private long _totalBytes;

  private const int MaxEntries = 64;
  private const long MaxTotalBytes = 128L * 1024 * 1024;

  public void Clear()
  {
    _entries.Clear();
    _totalBytes = 0;
  }

  public unsafe IReadOnlyList<TerminalImage> ReadImages(RenderState renderState, nint terminalHandle)
  {
    if (terminalHandle == IntPtr.Zero || renderState is null)
      return Array.Empty<TerminalImage>();

    try
    {
      nint graphics = IntPtr.Zero;
      if (GhosttyVtNative.ghostty_terminal_get(
          terminalHandle,
          GhosttyTerminalData.GHOSTTY_TERMINAL_DATA_KITTY_GRAPHICS,
          &graphics) != GhosttyResult.GHOSTTY_SUCCESS ||
        graphics == IntPtr.Zero)
      {
        Clear();
        return Array.Empty<TerminalImage>();
      }

      nint rsHandle = RenderStateNativeAccess.GetNativeHandle(renderState);
      if (rsHandle == IntPtr.Zero)
        return Array.Empty<TerminalImage>();

      nint iterator = IntPtr.Zero;
      if (GhosttyVtNative.ghostty_render_state_image_iterator_new(
          null, (GhosttyRenderStateImageIteratorImpl**)&iterator) != GhosttyResult.GHOSTTY_SUCCESS ||
        iterator == IntPtr.Zero)
        return Array.Empty<TerminalImage>();

      var placements = new List<Placement>();
      var seenImages = new HashSet<uint>();
      try
      {
        if (GhosttyVtNative.ghostty_render_state_get(
            rsHandle,
            GhosttyRenderStateData.GHOSTTY_RENDER_STATE_DATA_IMAGE_ITERATOR,
            &iterator) != GhosttyResult.GHOSTTY_SUCCESS)
          return Array.Empty<TerminalImage>();

        while (GhosttyVtNative.ghostty_render_state_image_iterator_next(
               (GhosttyRenderStateImageIteratorImpl*)iterator) != 0)
        {
          var p = new Placement
          {
            ImageId = GetImageU32(iterator, GhosttyRenderStateImageData.GHOSTTY_RENDER_STATE_IMAGE_DATA_IMAGE_ID),
            Generation = GetImageU64(iterator, GhosttyRenderStateImageData.GHOSTTY_RENDER_STATE_IMAGE_DATA_IMAGE_GENERATION),
            Layer = (int)GetImageU32(iterator, GhosttyRenderStateImageData.GHOSTTY_RENDER_STATE_IMAGE_DATA_LAYER),
            Z = GetImageI32(iterator, GhosttyRenderStateImageData.GHOSTTY_RENDER_STATE_IMAGE_DATA_Z),
            ViewportCol = GetImageI32(iterator, GhosttyRenderStateImageData.GHOSTTY_RENDER_STATE_IMAGE_DATA_VIEWPORT_COL),
            ViewportRow = GetImageI32(iterator, GhosttyRenderStateImageData.GHOSTTY_RENDER_STATE_IMAGE_DATA_VIEWPORT_ROW),
            GridCols = (int)GetImageU32(iterator, GhosttyRenderStateImageData.GHOSTTY_RENDER_STATE_IMAGE_DATA_GRID_COLS),
            GridRows = (int)GetImageU32(iterator, GhosttyRenderStateImageData.GHOSTTY_RENDER_STATE_IMAGE_DATA_GRID_ROWS),
            SourceX = (int)GetImageU32(iterator, GhosttyRenderStateImageData.GHOSTTY_RENDER_STATE_IMAGE_DATA_SOURCE_X),
            SourceY = (int)GetImageU32(iterator, GhosttyRenderStateImageData.GHOSTTY_RENDER_STATE_IMAGE_DATA_SOURCE_Y),
            SourceWidth = (int)GetImageU32(iterator, GhosttyRenderStateImageData.GHOSTTY_RENDER_STATE_IMAGE_DATA_SOURCE_WIDTH),
            SourceHeight = (int)GetImageU32(iterator, GhosttyRenderStateImageData.GHOSTTY_RENDER_STATE_IMAGE_DATA_SOURCE_HEIGHT),
            PlacementId = GetImageU32(iterator, GhosttyRenderStateImageData.GHOSTTY_RENDER_STATE_IMAGE_DATA_KITTY_PLACEMENT_ID),
            CellOffsetX = GetImageU32(iterator, GhosttyRenderStateImageData.GHOSTTY_RENDER_STATE_IMAGE_DATA_CELL_OFFSET_X),
            CellOffsetY = GetImageU32(iterator, GhosttyRenderStateImageData.GHOSTTY_RENDER_STATE_IMAGE_DATA_CELL_OFFSET_Y),
          };
          // The render-state iterator only yields placements relevant to the
          // current render state; keep partially-visible ones (negative viewport
          // coordinates are clipped by the canvas) and drop empty records.
          p.Visible = p.ImageId != 0 && p.GridCols > 0 && p.GridRows > 0;
          if (p.ImageId != 0)
            seenImages.Add(p.ImageId);
          if (p.Visible)
            placements.Add(p);
        }
      }
      finally
      {
        GhosttyVtNative.ghostty_render_state_image_iterator_free(
          (GhosttyRenderStateImageIteratorImpl*)iterator);
      }

      _frame++;
      PruneMissing(seenImages);

      if (placements.Count == 0)
        return Array.Empty<TerminalImage>();

      placements.Sort(static (a, b) =>
      {
        int c = a.Layer.CompareTo(b.Layer);
        if (c != 0) return c;
        c = a.Z.CompareTo(b.Z);
        if (c != 0) return c;
        c = a.PlacementId.CompareTo(b.PlacementId);
        if (c != 0) return c;
        return a.ImageId.CompareTo(b.ImageId);
      });

      var result = new List<TerminalImage>(placements.Count);
      foreach (var p in placements)
      {
        var entry = GetOrLoadEntry(graphics, p.ImageId, p.Generation);
        if (entry is null || entry.Pixels.Length == 0 || entry.Width <= 0 || entry.Height <= 0)
          continue;

        int srcX = Math.Clamp(p.SourceX, 0, entry.Width);
        int srcY = Math.Clamp(p.SourceY, 0, entry.Height);
        int srcW = p.SourceWidth > 0 ? Math.Min(p.SourceWidth, entry.Width - srcX) : entry.Width - srcX;
        int srcH = p.SourceHeight > 0 ? Math.Min(p.SourceHeight, entry.Height - srcY) : entry.Height - srcY;
        if (srcW <= 0 || srcH <= 0)
          continue;

        result.Add(new TerminalImage(
          Math.Clamp(p.Layer, 0, 2),
          p.ViewportCol,
          p.ViewportRow,
          p.GridCols,
          p.GridRows,
          entry.Width,
          entry.Height,
          srcX,
          srcY,
          srcW,
          srcH,
          p.ImageId,
          entry.Format,
          entry.Pixels,
          unchecked((int)entry.Generation),
          entry.Compressed,
          p.PlacementId,
          p.CellOffsetX,
          p.CellOffsetY));
      }

      EnforceLimits();
      return result.Count == 0 ? Array.Empty<TerminalImage>() : result;
    }
    catch
    {
      return Array.Empty<TerminalImage>();
    }
  }

  private unsafe Entry? GetOrLoadEntry(nint graphics, uint imageId, ulong generation)
  {
    if (_entries.TryGetValue(imageId, out var existing))
    {
      if (existing.Generation == generation)
      {
        existing.LastUsedFrame = _frame;
        return existing;
      }
      _totalBytes -= existing.Pixels.Length;
      _entries.Remove(imageId);
    }

    nint image = GhosttyVtNative.ghostty_kitty_graphics_image(graphics, imageId);
    if (image == IntPtr.Zero)
      return null;

    ulong rawGeneration = 0;
    GhosttyVtNative.ghostty_kitty_graphics_image_get(
      image, GhosttyKittyGraphicsImageData.GHOSTTY_KITTY_GRAPHICS_IMAGE_DATA_GENERATION, &rawGeneration);
    // Prefer the native generation if the render state reported zero.
    ulong effectiveGeneration = generation != 0 ? generation : rawGeneration;

    int format = 0;
    int compression = 0;
    uint width = 0, height = 0;
    nuint len = 0;
    void* dataPtr = null;
    GhosttyVtNative.ghostty_kitty_graphics_image_get(
      image, GhosttyKittyGraphicsImageData.GHOSTTY_KITTY_GRAPHICS_IMAGE_DATA_FORMAT, &format);
    GhosttyVtNative.ghostty_kitty_graphics_image_get(
      image, GhosttyKittyGraphicsImageData.GHOSTTY_KITTY_GRAPHICS_IMAGE_DATA_COMPRESSION, &compression);
    GhosttyVtNative.ghostty_kitty_graphics_image_get(
      image, GhosttyKittyGraphicsImageData.GHOSTTY_KITTY_GRAPHICS_IMAGE_DATA_WIDTH, &width);
    GhosttyVtNative.ghostty_kitty_graphics_image_get(
      image, GhosttyKittyGraphicsImageData.GHOSTTY_KITTY_GRAPHICS_IMAGE_DATA_HEIGHT, &height);
    GhosttyVtNative.ghostty_kitty_graphics_image_get(
      image, GhosttyKittyGraphicsImageData.GHOSTTY_KITTY_GRAPHICS_IMAGE_DATA_PIXELS, &dataPtr);
    GhosttyVtNative.ghostty_kitty_graphics_image_get(
      image, GhosttyKittyGraphicsImageData.GHOSTTY_KITTY_GRAPHICS_IMAGE_DATA_EXPECTED_LEN, &len);

    if (dataPtr == null || len == 0 || len > int.MaxValue || width == 0 || height == 0)
      return null;

    var pixels = new byte[(int)len];
    new ReadOnlySpan<byte>(dataPtr, (int)len).CopyTo(pixels);

    var entry = new Entry
    {
      Generation = effectiveGeneration,
      Format = format,
      Width = (int)width,
      Height = (int)height,
      Compressed = compression == (int)GhosttyKittyImageCompression.GHOSTTY_KITTY_IMAGE_COMPRESSION_ZLIB_DEFLATE,
      Pixels = pixels,
      LastUsedFrame = _frame,
    };
    _entries[imageId] = entry;
    _totalBytes += pixels.Length;
    return entry;
  }

  private void PruneMissing(HashSet<uint> seen)
  {
    if (_entries.Count == 0) return;
    List<uint>? remove = null;
    foreach (var kv in _entries)
    {
      if (!seen.Contains(kv.Key))
        (remove ??= []).Add(kv.Key);
    }
    if (remove is null) return;
    foreach (var id in remove)
    {
      _totalBytes -= _entries[id].Pixels.Length;
      _entries.Remove(id);
    }
  }

  private void EnforceLimits()
  {
    while (_entries.Count > 1 && (_entries.Count > MaxEntries || _totalBytes > MaxTotalBytes))
    {
      uint oldestId = 0;
      long oldestFrame = long.MaxValue;
      foreach (var kv in _entries)
      {
        if (kv.Value.LastUsedFrame < oldestFrame)
        {
          oldestFrame = kv.Value.LastUsedFrame;
          oldestId = kv.Key;
        }
      }
      if (oldestId == 0 && !_entries.ContainsKey(0))
        break;
      if (_entries.Remove(oldestId, out var removed))
        _totalBytes -= removed.Pixels.Length;
      else
        break;
    }
  }

  private static unsafe uint GetImageU32(nint iterator, GhosttyRenderStateImageData data)
  {
    uint value = 0;
    GhosttyVtNative.ghostty_render_state_image_get(
      (GhosttyRenderStateImageIteratorImpl*)iterator, data, &value);
    return value;
  }

  private static unsafe int GetImageI32(nint iterator, GhosttyRenderStateImageData data)
  {
    int value = 0;
    GhosttyVtNative.ghostty_render_state_image_get(
      (GhosttyRenderStateImageIteratorImpl*)iterator, data, &value);
    return value;
  }

  private static unsafe ulong GetImageU64(nint iterator, GhosttyRenderStateImageData data)
  {
    ulong value = 0;
    GhosttyVtNative.ghostty_render_state_image_get(
      (GhosttyRenderStateImageIteratorImpl*)iterator, data, &value);
    return value;
  }
}

internal static class RenderStateNativeAccess
{
  [System.Runtime.CompilerServices.UnsafeAccessor(
    System.Runtime.CompilerServices.UnsafeAccessorKind.Method, Name = "get_NativeHandle")]
  internal static extern nint GetNativeHandle(RenderState state);
}
