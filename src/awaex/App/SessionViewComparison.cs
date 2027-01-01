using System;
using System.Collections.Generic;
using Awaex;

namespace Awaex.Protocol;

// 心跳会周期性重读 session.view，记录字段里的列表是引用比较（新解析每次引用都不同）。
// 视图广播前用这里做一次结构化比较，内容没变就不触发 SessionViewChanged，避免整页重渲染与列表闪烁。
public static class SessionViewComparison
{
  public static bool Same(RexSessionInfo? a, RexSessionInfo? b)
  {
    if (ReferenceEquals(a, b)) return true;
    if (a is null || b is null) return false;
    return string.Equals(a.Label, b.Label, StringComparison.Ordinal)
        && string.Equals(a.ActiveWindowId, b.ActiveWindowId, StringComparison.Ordinal)
        && string.Equals(a.SessionId, b.SessionId, StringComparison.Ordinal)
        && SameWindows(a.Windows, b.Windows)
        && SameSessions(a.Sessions, b.Sessions);
  }

  public static bool SameSessions(IReadOnlyList<RexSessionEntryInfo>? a, IReadOnlyList<RexSessionEntryInfo>? b)
  {
    if (ReferenceEquals(a, b)) return true;
    if (a is null || b is null) return false;
    if (a.Count != b.Count) return false;
    for (int i = 0; i < a.Count; i++)
    {
      var x = a[i];
      var y = b[i];
      if (ReferenceEquals(x, y)) continue;
      if (x is null || y is null) return false;
      if (!string.Equals(x.Id, y.Id, StringComparison.Ordinal)) return false;
      if (!string.Equals(x.Label, y.Label, StringComparison.Ordinal)) return false;
      if (!string.Equals(x.ActiveWindowId, y.ActiveWindowId, StringComparison.Ordinal)) return false;
      if (!SameWindows(x.Windows, y.Windows)) return false;
    }
    return true;
  }

  public static bool SameWindows(IReadOnlyList<RexWindowInfo>? a, IReadOnlyList<RexWindowInfo>? b)
  {
    if (ReferenceEquals(a, b)) return true;
    if (a is null || b is null) return false;
    if (a.Count != b.Count) return false;
    for (int i = 0; i < a.Count; i++)
    {
      var x = a[i];
      var y = b[i];
      if (ReferenceEquals(x, y)) continue;
      if (x is null || y is null) return false;
      if (!SameWindow(x, y)) return false;
    }
    return true;
  }

  static bool SameWindow(RexWindowInfo a, RexWindowInfo b)
    => string.Equals(a.Id, b.Id, StringComparison.Ordinal)
        && string.Equals(a.Label, b.Label, StringComparison.Ordinal)
        && string.Equals(a.FocusedBlockId, b.FocusedBlockId, StringComparison.Ordinal)
        && string.Equals(a.Title, b.Title, StringComparison.Ordinal)
        && string.Equals(a.Cwd, b.Cwd, StringComparison.Ordinal)
        && string.Equals(a.Process, b.Process, StringComparison.Ordinal)
        && SameStrings(a.AncestorProcesses, b.AncestorProcesses)
        && string.Equals(a.Status, b.Status, StringComparison.Ordinal)
        && string.Equals(a.CreatorName, b.CreatorName, StringComparison.Ordinal)
        && string.Equals(a.Flavor, b.Flavor, StringComparison.Ordinal)
        && string.Equals(a.HostId, b.HostId, StringComparison.Ordinal)
        && a.BlockCount == b.BlockCount
        && a.IsRemote == b.IsRemote
        && string.Equals(a.ZoomedBlockId, b.ZoomedBlockId, StringComparison.Ordinal)
        && a.Zoomed == b.Zoomed
        && SameBlocks(a.Blocks, b.Blocks)
        && SameLayout(a.Layout, b.Layout)
        && SameLayers(a.Layers, b.Layers)
        && SameProgramStatus(a.ProgramStatus, b.ProgramStatus);

  static bool SameBlocks(IReadOnlyList<RexWindowBlock>? a, IReadOnlyList<RexWindowBlock>? b)
  {
    if (ReferenceEquals(a, b)) return true;
    if (a is null || b is null) return false;
    if (a.Count != b.Count) return false;
    for (int i = 0; i < a.Count; i++)
    {
      var x = a[i];
      var y = b[i];
      if (ReferenceEquals(x, y)) continue;
      if (x is null || y is null) return false;
      if (!string.Equals(x.Id, y.Id, StringComparison.Ordinal)
        || !string.Equals(x.Label, y.Label, StringComparison.Ordinal)
        || !string.Equals(x.Process, y.Process, StringComparison.Ordinal)
        || !string.Equals(x.Cwd, y.Cwd, StringComparison.Ordinal)
        || !string.Equals(x.Title, y.Title, StringComparison.Ordinal)
        || !string.Equals(x.Status, y.Status, StringComparison.Ordinal)
        || !string.Equals(x.CreatorName, y.CreatorName, StringComparison.Ordinal)
        || !string.Equals(x.Flavor, y.Flavor, StringComparison.Ordinal)) return false;
    }
    return true;
  }

  static bool SameLayout(RexLayoutNode? a, RexLayoutNode? b)
  {
    if (ReferenceEquals(a, b)) return true;
    if (a is null || b is null) return false;
    switch (a)
    {
      case RexBlockLayout pa when b is RexBlockLayout pb:
        return string.Equals(pa.BlockId, pb.BlockId, StringComparison.Ordinal);
      case RexSplitLayout sa when b is RexSplitLayout sb:
        if (sa.Axis != sb.Axis) return false;
        if (!string.Equals(sa.SplitId, sb.SplitId, StringComparison.Ordinal)) return false;
        if (sa.Children is null || sb.Children is null) return sa.Children is null && sb.Children is null;
        if (sa.Children.Count != sb.Children.Count) return false;
        for (int i = 0; i < sa.Children.Count; i++)
        {
          var ca = sa.Children[i];
          var cb = sb.Children[i];
          if (Math.Abs(ca.Share - cb.Share) > 1e-6) return false;
          if (!SameLayout(ca.Node, cb.Node)) return false;
        }
        return true;
      default:
        return false;
    }
  }

  static bool SameLayers(IReadOnlyList<RexLayerInfo>? a, IReadOnlyList<RexLayerInfo>? b)
  {
    if (ReferenceEquals(a, b)) return true;
    if (a is null || b is null) return false;
    if (a.Count != b.Count) return false;
    for (int i = 0; i < a.Count; i++)
    {
      var x = a[i];
      var y = b[i];
      if (ReferenceEquals(x, y)) continue;
      if (x is null || y is null) return false;
      if (!string.Equals(x.LayerId, y.LayerId, StringComparison.Ordinal)
        || !string.Equals(x.BlockId, y.BlockId, StringComparison.Ordinal)
        || Math.Abs(x.X - y.X) > 1e-6 || Math.Abs(x.Y - y.Y) > 1e-6
        || Math.Abs(x.W - y.W) > 1e-6 || Math.Abs(x.H - y.H) > 1e-6
        || x.Minimized != y.Minimized || x.ZIndex != y.ZIndex
        || !SameLayout(x.Layout, y.Layout)) return false;
      if (!SameStrings(x.BlockIds, y.BlockIds)) return false;
    }
    return true;
  }

  static bool SameStrings(IReadOnlyList<string>? a, IReadOnlyList<string>? b)
  {
    if (ReferenceEquals(a, b)) return true;
    if (a is null || b is null) return false;
    if (a.Count != b.Count) return false;
    for (int i = 0; i < a.Count; i++)
      if (!string.Equals(a[i], b[i], StringComparison.Ordinal)) return false;
    return true;
  }

  static bool SameProgramStatus(IReadOnlyList<RexProgramStatusRecord>? a, IReadOnlyList<RexProgramStatusRecord>? b)
  {
    if (ReferenceEquals(a, b)) return true;
    if (a is null || b is null) return false;
    if (a.Count != b.Count) return false;
    for (int i = 0; i < a.Count; i++)
    {
      var x = a[i];
      var y = b[i];
      if (ReferenceEquals(x, y)) continue;
      if (x is null || y is null) return false;
      if (!string.Equals(x.Id, y.Id, StringComparison.Ordinal)
        || !string.Equals(x.App, y.App, StringComparison.Ordinal)
        || !string.Equals(x.EffectiveApp, y.EffectiveApp, StringComparison.Ordinal)
        || !string.Equals(x.State, y.State, StringComparison.Ordinal)
        || !string.Equals(x.Kind, y.Kind, StringComparison.Ordinal)
        || !string.Equals(x.Title, y.Title, StringComparison.Ordinal)
        || !string.Equals(x.Msg, y.Msg, StringComparison.Ordinal)
        || x.Progress != y.Progress
        || !string.Equals(x.UpdatedAt, y.UpdatedAt, StringComparison.Ordinal)) return false;
    }
    return true;
  }
}
