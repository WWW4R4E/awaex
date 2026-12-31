using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Awaex;
using Awaex.Protocol;
using AwAUI;
using AwAUI.Platform;
using AwAUI.UI;
using awaex.Shell.Services;
using awaex.Settings;

namespace awaex.Shell.Interaction;

// 分隔条拖动与终端滚轮：与选区控制器共享单元格命中计算，不持有组件类型。
public sealed class TerminalDividerDragController
{
  const string DividerIdPrefix = "awaex-divider-";

  readonly Ref<Element> _terminalHostRef;
  readonly Ref<Element> _dragGuideRef;
  readonly TerminalSelectionController _selection;
  readonly Func<SessionController?> _controller;
  readonly Func<IReadOnlyList<DividerRect>> _getDividers;
  readonly Func<bool> _getWelcomeSelected;
  readonly Func<string> _getComposeBlockId;
  readonly Func<CommonSettings.TerminalOptions> _getTerminalOptions;
  readonly Action<double> _applyFontDelta;
  IDisposable? _smoothScrollTimer;
  int _smoothScrollRemaining;

  DividerRect? _dragDivider;
  double _dragStart;
  double[]? _dragShares;

  public TerminalDividerDragController(
    Ref<Element> terminalHostRef,
    Ref<Element> dragGuideRef,
    TerminalSelectionController selection,
    Func<SessionController?> controller,
    Func<IReadOnlyList<DividerRect>> getDividers,
    Func<bool> getWelcomeSelected,
    Func<string> getComposeBlockId,
    Func<CommonSettings.TerminalOptions> getTerminalOptions,
    Action<double> applyFontDelta)
  {
    _terminalHostRef = terminalHostRef;
    _dragGuideRef = dragGuideRef;
    _selection = selection;
    _controller = controller;
    _getDividers = getDividers;
    _getWelcomeSelected = getWelcomeSelected;
    _getComposeBlockId = getComposeBlockId;
    _getTerminalOptions = getTerminalOptions;
    _applyFontDelta = applyFontDelta;
  }

  DividerRect? FindDivider(string? elementId)
  {
    if (elementId is null || !elementId.StartsWith(DividerIdPrefix, StringComparison.Ordinal)) return null;
    var key = elementId.Substring(DividerIdPrefix.Length);
    foreach (var d in _getDividers())
      if (UiPresentation.DividerKey(d) == key) return d;
    return null;
  }

  public void OnDividerPointerDown(PointerEvent e)
  {
    var d = FindDivider(e.CurrentTarget?.Id);
    if (d is null) return;
    e.StopPropagation();
    e.PreventDefault();
    e.CurrentTarget?.SetPointerCapture(e.PointerId);
    _dragDivider = d;
    _dragStart = d.Axis == RexLayoutAxis.Horizontal ? e.Position.X : e.Position.Y;
    _dragShares = d.Shares.ToArray();
  }

  public void OnDividerPointerMove(PointerEvent e)
  {
    var d = _dragDivider;
    if (d is null) return;
    e.StopPropagation();
    e.PreventDefault();
    double pos = d.Axis == RexLayoutAxis.Horizontal ? e.Position.X : e.Position.Y;
    var shares = BlockLayout.DragShares(d.Shares, d.Index, pos - _dragStart, d.Length, BlockLayout.MinBlockSize);
    _dragShares = shares;
    _controller()?.PreviewLayoutShares(d.Path, shares);
  }

  public void OnDividerPointerUp(PointerEvent e)
  {
    var d = _dragDivider;
    if (d is null) return;
    e.StopPropagation();
    e.PreventDefault();
    var shares = _dragShares ?? d.Shares.ToArray();
    double ratio = shares.Length > d.Index ? shares[d.Index] : 0.5;
    var before = d.BeforeBlockId;
    var after = d.AfterBlockId;
    EndDividerDrag(e);
    if (!string.IsNullOrEmpty(before) && !string.IsNullOrEmpty(after))
    {
      string direction = d.Axis == RexLayoutAxis.Horizontal ? "horizontal" : "vertical";
      _ = CommitDividerDragAsync(d.Path, d.Shares, before!, after!, direction, ratio);
    }
  }

  public async Task CommitDividerDragAsync(IReadOnlyList<int> path, IReadOnlyList<double> originalShares,
      string before, string after, string direction, double ratio)
  {
    var c = _controller();
    if (c is null) return;
    bool ok = await c.ResizeBlockAsync(before, after, direction, ratio);
    if (!ok)
    {
      c.PreviewLayoutShares(path, originalShares);
      _ = c.RefreshViewAsync();
    }
  }

  public void OnDividerPointerCancel(PointerEvent e)
  {
    var d = _dragDivider;
    if (d is null) return;
    e.StopPropagation();
    _controller()?.PreviewLayoutShares(d.Path, d.Shares);
    EndDividerDrag(e);
  }

  public void EndDividerDrag(PointerEvent e)
  {
    try { e.CurrentTarget?.ReleasePointerCapture(e.PointerId); } catch { }
    _dragDivider = null;
    _dragShares = null;
    _dragGuideRef.Current?.SetStyleOverride("display", "none");
  }

  public void OnWheel(WheelEvent e)
  {
    // Welcome tab and the block compose buffer scroll natively; never turn their wheel into terminal scrollback.
    if (_getWelcomeSelected()) return;
    if (_getComposeBlockId().Length > 0 && UiPresentation.IsComposeEvent(e.Target)) return;
    if (!UiPresentation.IsTerminalEvent(e.Target, _terminalHostRef.Current)) return;
    if (Math.Abs(e.DeltaY) < 0.01f && Math.Abs(e.DeltaX) < 0.01f) return;
    e.PreventDefault();
    var options = _getTerminalOptions();
    if ((e.Modifiers & KeyModifiers.Control) != 0 && options.CtrlScrollFontSize)
    {
      _applyFontDelta(e.DeltaY);
      return;
    }
    var block = _selection.FindBlockAt(e.Position);
    if (block is not null && block.Engine.IsMouseTrackingEnabled &&
        (e.Modifiers & KeyModifiers.Shift) == 0 &&
        _selection.TryBlockCell(e.Position, block, out int row, out int col))
    {
      string mode = e.DeltaMode switch
      {
        WheelDeltaMode.Line => "line",
        WheelDeltaMode.Page => "page",
        _ => "pixel",
      };
      _ = _controller()?.SendWheelAsync(block.BlockId, e.DeltaX, e.DeltaY, mode,
          RexMouseMap.FormatModifiers(e.Modifiers), col, row);
      return;
    }
    if (Math.Abs(e.DeltaY) < 0.01f) return;
    double speed = Math.Clamp(options.ScrollSpeedMultiplier, 0.1, 10.0);
    int lines = (int)Math.Sign(e.DeltaY) * Math.Max(1, (int)(Math.Abs(e.DeltaY) * speed / 24f));
    if (!options.SmoothScrolling || SettingsStore.GetBool("interface.disable_animations"))
    {
      _controller()?.ScrollBy(lines);
      return;
    }
    var clock = _terminalHostRef.Current?.Root?.Clock;
    if (clock is null)
    {
      _controller()?.ScrollBy(lines);
      return;
    }
    _smoothScrollRemaining = Math.Clamp(_smoothScrollRemaining + lines, -80, 80);
    ScheduleSmoothScroll(clock);
  }

  void ScheduleSmoothScroll(UIClock clock)
  {
    if (_smoothScrollTimer is not null || _smoothScrollRemaining == 0) return;
    _smoothScrollTimer = clock.Schedule(TimeSpan.FromMilliseconds(12), () =>
    {
      _smoothScrollTimer = null;
      int step = Math.Sign(_smoothScrollRemaining);
      _smoothScrollRemaining -= step;
      _controller()?.ScrollBy(step);
      ScheduleSmoothScroll(clock);
    });
  }
}
