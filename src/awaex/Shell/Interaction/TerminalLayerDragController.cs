using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using AwAUI;
using AwAUI.Platform;
using AwAUI.UI;
using Awaex;
using awaex.Shell.Services;

namespace awaex.Shell.Interaction;

// 浮动层标题条/缩放/停靠把手拖动：状态留在控制器，视图层只转发指针事件。
public sealed class TerminalLayerDragController
{
  const string BlockHandleIdPrefix = "awaex-block-handle-";
  const string LayerHeaderIdPrefix = "awaex-layer-header-";
  const string LayerGripIdPrefix = "awaex-layer-grip-";
  const string LayerMinIdPrefix = "awaex-layer-min-";
  const string LayerCloseIdPrefix = "awaex-layer-close-";
  const string LayerRestoreIdPrefix = "awaex-layer-restore-";

  readonly Ref<Element> _terminalHostRef;
  readonly Ref<Element> _dockGuideRef;
  readonly Func<SessionController?> _controller;
  readonly Func<IReadOnlyList<TerminalBlock>> _getBlocks;
  readonly Func<IReadOnlyList<RexLayerInfo>> _getLayers;
  readonly Func<(double Width, double Height)> _viewportSize;
  readonly Action<Action> _postToUi;

  string? _dockDragBlockId;
  string? _dockTargetBlockId;
  string? _dockZone;

  string? _floatDragLayerId;
  string? _floatDragBlockId;
  string? _floatDragMode;
  double _floatDragStartX;
  double _floatDragStartY;
  double _floatDragOrigX, _floatDragOrigY, _floatDragOrigW, _floatDragOrigH;
  double _floatDragCurX, _floatDragCurY, _floatDragCurW, _floatDragCurH;
  double _floatDragViewportW = 1, _floatDragViewportH = 1;
  List<(Element Element, BlockRect Rect)>? _floatDragElements;
  List<Element>? _floatOverrideElements;

  public TerminalLayerDragController(
    Ref<Element> terminalHostRef,
    Ref<Element> dockGuideRef,
    Func<SessionController?> controller,
    Func<IReadOnlyList<TerminalBlock>> getBlocks,
    Func<IReadOnlyList<RexLayerInfo>> getLayers,
    Func<(double Width, double Height)> viewportSize,
    Action<Action> postToUi)
  {
    _terminalHostRef = terminalHostRef;
    _dockGuideRef = dockGuideRef;
    _controller = controller;
    _getBlocks = getBlocks;
    _getLayers = getLayers;
    _viewportSize = viewportSize;
    _postToUi = postToUi;
  }

  RexLayerInfo? FindLayer(string? blockId)
  {
    if (string.IsNullOrEmpty(blockId)) return null;
    foreach (var f in _getLayers())
    {
      foreach (var id in f.AllBlockIds)
        if (string.Equals(id, blockId, StringComparison.Ordinal)) return f;
    }
    return null;
  }

  public void OnLayerMinimizeClick(PointerEvent e)
  {
    e.StopPropagation();
    var blockId = TerminalSelectionController.StripIdPrefix(e.CurrentTarget?.Id, LayerMinIdPrefix);
    var f = FindLayer(blockId);
    if (f?.LayerId is { Length: > 0 } layerId)
      _ = _controller()?.SetLayerStateAsync(layerId, true);
  }

  public void OnLayerCloseClick(PointerEvent e)
  {
    e.StopPropagation();
    var blockId = TerminalSelectionController.StripIdPrefix(e.CurrentTarget?.Id, LayerCloseIdPrefix);
    var f = FindLayer(blockId);
    if (f?.LayerId is { Length: > 0 } layerId)
      _ = _controller()?.CloseLayerAsync(layerId);
  }

  public void OnLayerRestoreClick(PointerEvent e)
  {
    e.StopPropagation();
    var blockId = TerminalSelectionController.StripIdPrefix(e.CurrentTarget?.Id, LayerRestoreIdPrefix);
    var f = FindLayer(blockId);
    if (f?.LayerId is { Length: > 0 } layerId)
      _ = _controller()?.SetLayerStateAsync(layerId, false, true);
  }

  public void OnLayerHeaderPointerDown(PointerEvent e)
  {
    var blockId = TerminalSelectionController.StripIdPrefix(e.CurrentTarget?.Id, LayerHeaderIdPrefix);
    var f = FindLayer(blockId);
    if (f is null || string.IsNullOrEmpty(f.LayerId)) return;
    e.StopPropagation();
    e.PreventDefault();
    e.CurrentTarget?.SetPointerCapture(e.PointerId);
    BeginLayerDrag(f, blockId!, "move", e);
  }

  public void OnLayerHeaderPointerMove(PointerEvent e)
  {
    if (_floatDragMode != "move") return;
    e.StopPropagation();
    e.PreventDefault();
    double dx = (e.Position.X - _floatDragStartX) / Math.Max(1, _floatDragViewportW);
    double dy = (e.Position.Y - _floatDragStartY) / Math.Max(1, _floatDragViewportH);
    var b = BlockLayout.MoveLayerBounds(_floatDragOrigX, _floatDragOrigY,
        _floatDragOrigW, _floatDragOrigH, dx, dy);
    _floatDragCurX = b.X; _floatDragCurY = b.Y; _floatDragCurW = b.W; _floatDragCurH = b.H;
    ApplyLayerDragVisual();
  }

  public void OnLayerHeaderPointerUp(PointerEvent e)
  {
    if (_floatDragMode != "move") return;
    EndLayerDrag(e, commit: true);
  }

  public void OnLayerHeaderPointerCancel(PointerEvent e)
  {
    if (_floatDragMode != "move") return;
    EndLayerDrag(e, commit: false);
  }

  public void OnLayerGripPointerDown(PointerEvent e)
  {
    var blockId = TerminalSelectionController.StripIdPrefix(e.CurrentTarget?.Id, LayerGripIdPrefix);
    var f = FindLayer(blockId);
    if (f is null || string.IsNullOrEmpty(f.LayerId)) return;
    e.StopPropagation();
    e.PreventDefault();
    e.CurrentTarget?.SetPointerCapture(e.PointerId);
    BeginLayerDrag(f, blockId!, "resize", e);
  }

  public void OnLayerResizePointerMove(PointerEvent e)
  {
    if (_floatDragMode != "resize") return;
    e.StopPropagation();
    e.PreventDefault();
    double dx = (e.Position.X - _floatDragStartX) / Math.Max(1, _floatDragViewportW);
    double dy = (e.Position.Y - _floatDragStartY) / Math.Max(1, _floatDragViewportH);
    var b = BlockLayout.ResizeLayerBounds(_floatDragOrigX, _floatDragOrigY,
        _floatDragOrigW, _floatDragOrigH, dx, dy);
    _floatDragCurX = b.X; _floatDragCurY = b.Y; _floatDragCurW = b.W; _floatDragCurH = b.H;
    ApplyLayerDragVisual();
    _controller()?.PreviewLayerBounds(_floatDragLayerId!, b.X, b.Y, b.W, b.H);
  }

  public void OnLayerResizePointerUp(PointerEvent e)
  {
    if (_floatDragMode != "resize") return;
    EndLayerDrag(e, commit: true);
  }

  public void OnLayerResizePointerCancel(PointerEvent e)
  {
    if (_floatDragMode != "resize") return;
    EndLayerDrag(e, commit: false);
  }

  public static Element? FindElementById(Element? root, string id)
  {
    if (root is null) return null;
    if (string.Equals(root.Id, id, StringComparison.Ordinal)) return root;
    foreach (var child in root.ElementChildren)
    {
      var found = FindElementById(child, id);
      if (found is not null) return found;
    }
    return null;
  }

  public void BeginLayerDrag(RexLayerInfo f, string blockId, string mode, PointerEvent e)
  {
    ClearLayerOverrides();
    var host = _terminalHostRef.Current;
    double hostW = host is not null ? host.BoundingRect.Width : 0;
    double hostH = host is not null ? host.BoundingRect.Height : 0;
    var fallback = _viewportSize();
    _floatDragViewportW = Math.Max(1, hostW > 0 ? hostW : fallback.Width);
    _floatDragViewportH = Math.Max(1, hostH > 0 ? hostH : fallback.Height);
    _floatDragLayerId = f.LayerId;
    _floatDragBlockId = blockId;
    _floatDragMode = mode;
    _floatDragStartX = e.Position.X;
    _floatDragStartY = e.Position.Y;
    _floatDragOrigX = _floatDragCurX = f.X;
    _floatDragOrigY = _floatDragCurY = f.Y;
    _floatDragOrigW = _floatDragCurW = f.W;
    _floatDragOrigH = _floatDragCurH = f.H;
    _floatDragElements = new List<(Element, BlockRect)>();
    _floatOverrideElements = new List<Element>();
    if (host is null) return;
    foreach (var p in _getBlocks())
    {
      if (p.Layer is null || !string.Equals(p.Layer.LayerId, f.LayerId, StringComparison.Ordinal)) continue;
      if (!p.Visible) continue;
      var el = FindElementById(host, TerminalSelectionController.BlockElementId(p.BlockId));
      if (el is null) continue;
      _floatDragElements.Add((el, p.Rect));
      _floatOverrideElements.Add(el);
    }
  }

  public void ApplyLayerDragVisual()
  {
    if (_floatDragElements is null) return;
    double vw = _floatDragViewportW, vh = _floatDragViewportH;
    double origLayerX = _floatDragOrigX * vw, origLayerY = _floatDragOrigY * vh;
    double newLayerX = _floatDragCurX * vw, newLayerY = _floatDragCurY * vh;
    double origLayerW = Math.Max(1, _floatDragOrigW * vw);
    double origLayerH = Math.Max(1, _floatDragOrigH * vh);
    double fx = _floatDragCurW * vw / origLayerW;
    double fy = _floatDragCurH * vh / origLayerH;
    var inv = System.Globalization.CultureInfo.InvariantCulture;
    bool move = _floatDragMode == "move";
    foreach (var (el, rect) in _floatDragElements)
    {
      double lx, ly, lw, lh;
      if (move)
      {
        lx = rect.X + (newLayerX - origLayerX);
        ly = rect.Y + (newLayerY - origLayerY);
        lw = rect.W;
        lh = rect.H;
      }
      else
      {
        lx = newLayerX + (rect.X - origLayerX) * fx;
        ly = newLayerY + (rect.Y - origLayerY) * fy;
        lw = rect.W * fx;
        lh = rect.H * fy;
      }
      el.SetStyleOverride("left", lx.ToString("0.##", inv) + "px");
      el.SetStyleOverride("top", ly.ToString("0.##", inv) + "px");
      el.SetStyleOverride("width", lw.ToString("0.##", inv) + "px");
      el.SetStyleOverride("height", lh.ToString("0.##", inv) + "px");
    }
  }

  public void ClearLayerOverrides()
  {
    var list = _floatOverrideElements;
    _floatOverrideElements = null;
    if (list is null) return;
    foreach (var el in list)
    {
      try
      {
        el.SetStyleOverride("left", null);
        el.SetStyleOverride("top", null);
        el.SetStyleOverride("width", null);
        el.SetStyleOverride("height", null);
      }
      catch { }
    }
  }

  public void EndLayerDrag(PointerEvent e, bool commit)
  {
    e.StopPropagation();
    e.PreventDefault();
    try { e.CurrentTarget?.ReleasePointerCapture(e.PointerId); } catch { }
    var layerId = _floatDragLayerId;
    var blockId = _floatDragBlockId;
    bool changed =
        Math.Abs(_floatDragCurX - _floatDragOrigX) > 1e-6 ||
        Math.Abs(_floatDragCurY - _floatDragOrigY) > 1e-6 ||
        Math.Abs(_floatDragCurW - _floatDragOrigW) > 1e-6 ||
        Math.Abs(_floatDragCurH - _floatDragOrigH) > 1e-6;
    double x = _floatDragCurX, y = _floatDragCurY, w = _floatDragCurW, h = _floatDragCurH;
    _floatDragLayerId = null;
    _floatDragBlockId = null;
    _floatDragMode = null;
    _floatDragElements = null;
    if (!commit || string.IsNullOrEmpty(layerId) || !changed)
    {
      if (!commit && _floatDragMode == "resize" && !string.IsNullOrEmpty(layerId))
        _controller()?.PreviewLayerBounds(layerId!, _floatDragOrigX, _floatDragOrigY,
        _floatDragOrigW, _floatDragOrigH);
      ClearLayerOverrides();
      if (commit && !string.IsNullOrEmpty(blockId))
      {
        var f = FindLayer(blockId);
        _ = _controller()?.FocusLayerBlockAsync(blockId!, f?.LayerId);
      }
      return;
    }
    _ = CommitLayerDragAsync(layerId!, blockId, x, y, w, h);
  }

  public async Task CommitLayerDragAsync(string layerId, string? blockId, double x, double y, double w, double h)
  {
    var c = _controller();
    if (c is not null) await c.ResizeLayerAsync(layerId, x, y, w, h);
    _postToUi(() =>
    {
      ClearLayerOverrides();
      if (!string.IsNullOrEmpty(blockId))
      {
        var f = FindLayer(blockId);
        _ = _controller()?.FocusLayerBlockAsync(blockId!, f?.LayerId);
      }
    });
  }

  // ── Header dock drag for tiled blocks (center = swap, edge = move_block) ──

  public void OnDockHandlePointerDown(PointerEvent e)
  {
    var blockId = TerminalSelectionController.StripIdPrefix(e.CurrentTarget?.Id, BlockHandleIdPrefix);
    if (string.IsNullOrEmpty(blockId)) return;
    e.StopPropagation();
    e.PreventDefault();
    e.CurrentTarget?.SetPointerCapture(e.PointerId);
    _dockDragBlockId = blockId;
    _dockTargetBlockId = null;
    _dockZone = null;
    HideDockGuide();
    _terminalHostRef.Current?.Focus();
  }

  public void OnDockHandlePointerMove(PointerEvent e)
  {
    var source = _dockDragBlockId;
    if (source is null) return;
    e.StopPropagation();
    e.PreventDefault();
    var host = _terminalHostRef.Current;
    if (host is null) return;
    var bounds = host.GetBoundingClientRect();
    double lx = e.Position.X - bounds.X;
    double ly = e.Position.Y - bounds.Y;
    TerminalBlock? target = null;
    string? zone = null;
    foreach (var p in _getBlocks())
    {
      if (p.Layer is not null || !p.Visible) continue;
      if (string.Equals(p.BlockId, source, StringComparison.Ordinal)) continue;
      var r = p.Rect;
      if (r.W <= 0 || r.H <= 0) continue;
      if (lx < r.X || lx > r.X + r.W || ly < r.Y || ly > r.Y + r.H) continue;
      double rx = (lx - r.X) / r.W;
      double ry = (ly - r.Y) / r.H;
      var z = BlockLayout.ClassifyDockZone(rx, ry);
      if (z is null) continue;
      target = p;
      zone = z;
      break;
    }
    if (target is null || zone is null)
    {
      _dockTargetBlockId = null;
      _dockZone = null;
      HideDockGuide();
      return;
    }
    _dockTargetBlockId = target.BlockId;
    _dockZone = zone;
    ShowDockGuide(target.Rect, zone);
  }

  public void OnDockHandlePointerUp(PointerEvent e)
  {
    if (_dockDragBlockId is null) return;
    e.StopPropagation();
    e.PreventDefault();
    try { e.CurrentTarget?.ReleasePointerCapture(e.PointerId); } catch { }
    var source = _dockDragBlockId;
    var target = _dockTargetBlockId;
    var zone = _dockZone;
    _dockDragBlockId = null;
    _dockTargetBlockId = null;
    _dockZone = null;
    HideDockGuide();
    if (source is null || target is null || zone is null) return;
    if (zone == "center")
    {
      _ = _controller()?.SwapBlocksAsync(source, target);
      return;
    }
    string side = zone is "left" or "top" ? "before" : "after";
    string direction = zone is "left" or "right" ? "horizontal" : "vertical";
    _ = _controller()?.MoveBlockAsync(source, target, side, direction);
  }

  public void OnDockHandlePointerCancel(PointerEvent e)
  {
    if (_dockDragBlockId is null) return;
    e.StopPropagation();
    try { e.CurrentTarget?.ReleasePointerCapture(e.PointerId); } catch { }
    _dockDragBlockId = null;
    _dockTargetBlockId = null;
    _dockZone = null;
    HideDockGuide();
  }

  public void ShowDockGuide(BlockRect r, string zone)
  {
    var guide = _dockGuideRef.Current;
    if (guide is null) return;
    double x = r.X, y = r.Y, w = r.W, h = r.H;
    switch (zone)
    {
      case "left": w /= 2; break;
      case "right": x += w / 2; w /= 2; break;
      case "top": h /= 2; break;
      case "bottom": y += h / 2; h /= 2; break;
    }
    var inv = System.Globalization.CultureInfo.InvariantCulture;
    guide.SetStyleOverride("display", "block");
    guide.SetStyleOverride("left", x.ToString("0.##", inv) + "px");
    guide.SetStyleOverride("top", y.ToString("0.##", inv) + "px");
    guide.SetStyleOverride("width", w.ToString("0.##", inv) + "px");
    guide.SetStyleOverride("height", h.ToString("0.##", inv) + "px");
  }

  public void HideDockGuide() => _dockGuideRef.Current?.SetStyleOverride("display", "none");
}
