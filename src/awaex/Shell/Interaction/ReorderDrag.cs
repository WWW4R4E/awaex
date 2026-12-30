using System;
using System.Collections.Generic;
using AwAUI.UI;

namespace awaex.Shell.Interaction;

// 列表行拖动排序：按 data-reorder-group 读取行矩形，松手时给出要插到哪一行之前。
// 拖动状态留在视图层，只调用 ViewModel 命令提交顺序。
public sealed class ReorderDrag
{
  public enum Axis { Vertical, Horizontal }

  const int ThresholdPx = 5;

  string _group = string.Empty;
  string _id = string.Empty;
  Axis _axis;
  double _start;
  long _pointerId = -1;
  bool _active;
  bool _suppressClick;
  Element? _capture;
  List<(string Id, double Mid)> _rows = [];

  public bool IsDragging => _active;

  public void Begin(PointerEvent e, Axis axis, string group, string id)
  {
    Cancel();
    if (e.Button != 0) return;
    _axis = axis;
    _group = group;
    _id = id;
    _start = Position(e);
    _pointerId = e.PointerId;
    _capture = e.CurrentTarget;
    // 拖动期间布局不变，开始时快照一次行矩形，避免 OnPointerMove 反复遍历整棵树。
    _rows = CollectRows(_capture?.Root?.RootElement);
    _rows.Sort((a, b) => a.Mid.CompareTo(b.Mid));
  }

  public bool Move(PointerEvent e)
  {
    if (_pointerId < 0 || e.PointerId != _pointerId) return false;
    if (!_active)
    {
      if (Math.Abs(Position(e) - _start) < ThresholdPx) return false;
      // 只有真正开始拖动才抓取指针，避免普通点击被捕获后丢失 @onclick。
      _active = true;
      try { _capture?.SetPointerCapture(e.PointerId); } catch { }
    }
    e.StopPropagation();
    e.PreventDefault();
    return true;
  }

  public bool End(PointerEvent e, out (string Id, string? BeforeId)? drop)
  {
    drop = null;
    if (_pointerId < 0 || e.PointerId != _pointerId) return false;
    if (_active)
    {
      e.StopPropagation();
      e.PreventDefault();
      drop = (_id, FindBeforeId(Position(e)));
      _suppressClick = true;
    }
    Cancel();
    return true;
  }

  public void Cancel()
  {
    if (_pointerId >= 0 && _capture is not null)
    {
      try { _capture.ReleasePointerCapture(_pointerId); } catch { }
    }
    _pointerId = -1;
    _active = false;
    _capture = null;
    _rows = [];
  }

  public bool ConsumeClick()
  {
    if (!_suppressClick) return false;
    _suppressClick = false;
    return true;
  }

  double Position(PointerEvent e) => _axis == Axis.Horizontal ? e.Position.X : e.Position.Y;

  string? FindBeforeId(double pos)
  {
    foreach (var row in _rows)
      if (pos < row.Mid) return row.Id;
    return null;
  }

  List<(string Id, double Mid)> CollectRows(Element? element)
  {
    var rows = new List<(string Id, double Mid)>();
    if (element is not null) Collect(element, rows);
    return rows;
  }

  void Collect(Element element, List<(string Id, double Mid)> rows)
  {
    if (string.Equals(element.GetAttribute("data-reorder-group"), _group, StringComparison.Ordinal))
    {
      var id = element.GetAttribute("data-reorder-id");
      if (!string.IsNullOrEmpty(id) && element.BoundingRect is { } rect)
      {
        double mid = _axis == Axis.Horizontal ? rect.X + rect.Width / 2 : rect.Y + rect.Height / 2;
        rows.Add((id!, mid));
      }
    }
    foreach (var child in element.ElementChildren) Collect(child, rows);
  }
}
