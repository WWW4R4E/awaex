using System.Text.Json;
using Awaex;

namespace awaex.Shell.Interaction;

public readonly record struct BlockRect(string BlockId, double X, double Y, double W, double H);

public readonly record struct BlockCanvasViewport(double X, double Y, double Width, double Height);

// Path 为从根到该分割的子节点索引路径，Index 是分隔条后紧邻子节点的索引。
public sealed record DividerRect(
  IReadOnlyList<int> Path,
  int Index,
  RexLayoutAxis Axis,
  double X,
  double Y,
  double W,
  double H,
  IReadOnlyList<double> Shares,
  double Length,
  string? BeforeBlockId,
  string? AfterBlockId);

public sealed record BlockLayoutResult(
  IReadOnlyList<BlockRect> Blocks,
  IReadOnlyList<DividerRect> Dividers);

public sealed record BlockBalanceOp(string BeforeBlockId, string AfterBlockId, string Direction, double Ratio);

// 纯分屏计算：输出绝对像素矩形，分隔条命中区至少 6pt，拖动时两侧不小于最小尺寸。
// 同时把 Rex session.view 的布局树解析成同一结构。
public static class BlockLayout
{
  public const double MinBlockSize = 60.0;

  public const double DividerHitSize = 6.0;

  public const double DefaultGap = 1.0;

  public static IReadOnlyList<BlockBalanceOp> ComputeBalance(RexLayoutNode? layout)
  {
    var ops = new List<BlockBalanceOp>();
    if (layout is null) return ops;
    Walk(layout);
    return ops;

    void Walk(RexLayoutNode node)
    {
      if (node is not RexSplitLayout split || split.Children.Count < 2) return;
      int n = split.Children.Count;
      double target = 1.0 / n;
      string direction = split.Axis == RexLayoutAxis.Horizontal ? "horizontal" : "vertical";
      for (int i = 0; i < n - 1; i++)
      {
        var before = FirstBlockId(split.Children[i].Node);
        var after = FirstBlockId(split.Children[i + 1].Node);
        double pairSum = split.Children[i].Share + split.Children[i + 1].Share;
        double current = pairSum > 1e-9 ? split.Children[i].Share / pairSum : 0.5;
        double ratio = 0.5; // equal target shares => 1/n / (2/n)
        if (Math.Abs(current - ratio) > 1e-4 && !string.IsNullOrEmpty(before) && !string.IsNullOrEmpty(after))
          ops.Add(new BlockBalanceOp(before!, after!, direction, ratio));
      }
      foreach (var child in split.Children) Walk(child.Node);
    }
  }

  public static IReadOnlyList<BlockRect> ComputeLayerRects(
    RexLayerInfo? info, double viewportWidth, double viewportHeight, double gap = DefaultGap)
  {
    var list = new List<BlockRect>();
    if (info is null || viewportWidth <= 0 || viewportHeight <= 0) return list;
    double x = info.X * viewportWidth;
    double y = info.Y * viewportHeight;
    double w = info.W * viewportWidth;
    double h = info.H * viewportHeight;
    if (info.Layout is not null)
    {
      var sub = ComputeRects(info.Layout, x, y, w, h, gap);
      if (sub.Blocks.Count > 0) return sub.Blocks;
    }
    foreach (var id in info.AllBlockIds)
      if (!string.IsNullOrEmpty(id)) list.Add(new BlockRect(id, x, y, w, h));
    return list;
  }

  public static (double X, double Y, double W, double H) ClampLayerBounds(
    double x, double y, double w, double h, double minSize = MinLayerSize)
  {
    if (double.IsNaN(w) || double.IsInfinity(w) || w <= 0) w = 0.5;
    if (double.IsNaN(h) || double.IsInfinity(h) || h <= 0) h = 0.5;
    double min = Math.Clamp(minSize, 0.01, 1.0);
    w = Math.Clamp(w, min, 1.0);
    h = Math.Clamp(h, min, 1.0);
    if (double.IsNaN(x) || double.IsInfinity(x)) x = 0;
    if (double.IsNaN(y) || double.IsInfinity(y)) y = 0;
    x = Math.Clamp(x, 0.0, 1.0 - w);
    y = Math.Clamp(y, 0.0, 1.0 - h);
    return (x, y, w, h);
  }

  public static (double X, double Y, double W, double H) MoveLayerBounds(
    double x, double y, double w, double h, double dx, double dy, double minSize = MinLayerSize)
    => ClampLayerBounds(x + dx, y + dy, w, h, minSize);

  public static (double X, double Y, double W, double H) ResizeLayerBounds(
    double x, double y, double w, double h, double dx, double dy, double minSize = MinLayerSize)
  {
    double min = Math.Clamp(minSize, 0.01, 1.0);
    double maxW = Math.Max(min, 1.0 - Math.Clamp(x, 0.0, 1.0));
    double maxH = Math.Max(min, 1.0 - Math.Clamp(y, 0.0, 1.0));
    double nw = Math.Clamp(w + dx, min, maxW);
    double nh = Math.Clamp(h + dy, min, maxH);
    return ClampLayerBounds(x, y, nw, nh, min);
  }

  // 相对坐标 0..1：中心三分之一为交换区，外侧 25% 边缘停靠到前后。
  public static string? ClassifyDockZone(double relX, double relY)
  {
    if (double.IsNaN(relX) || double.IsNaN(relY) || double.IsInfinity(relX) || double.IsInfinity(relY))
      return null;
    if (relX < 0 || relX > 1 || relY < 0 || relY > 1) return null;
    if (relX < 0.25) return "left";
    if (relX > 0.75) return "right";
    if (relY < 0.25) return "top";
    if (relY > 0.75) return "bottom";
    if (relX >= 1.0 / 3.0 && relX <= 2.0 / 3.0 && relY >= 1.0 / 3.0 && relY <= 2.0 / 3.0)
      return "center";
    double left = relX, right = 1.0 - relX, top = relY, bottom = 1.0 - relY;
    double min = Math.Min(Math.Min(left, right), Math.Min(top, bottom));
    if (min == left) return "left";
    if (min == right) return "right";
    if (min == top) return "top";
    return "bottom";
  }

  // 浮动层标题条高度，终端网格从标题条下方开始。
  public const double LayerHeaderHeight = 22.0;

  // 滚动条独占的右侧轨道宽度；文本网格不进入这条区域，避免与终端内容重叠。
  public const double ScrollbarGutter = 10.0;

  public static BlockCanvasViewport ComputeCanvasViewport(
    BlockRect block, bool isLayer, string blockStyle, double paddingX, double paddingY)
  {
    paddingX = Math.Clamp(double.IsFinite(paddingX) ? paddingX : 0, 0, 40);
    paddingY = Math.Clamp(double.IsFinite(paddingY) ? paddingY : 0, 0, 40);
    double headerHeight = !isLayer ? 0 : blockStyle switch
    {
      "Roomy" => 30,
      "Minimal" => 18,
      _ => LayerHeaderHeight,
    };

    return new BlockCanvasViewport(
      block.X + paddingX,
      block.Y + headerHeight + paddingY,
      Math.Max(0, block.W - paddingX * 2 - ScrollbarGutter),
      Math.Max(0, block.H - headerHeight - paddingY * 2));
  }

  public const double MinLayerSize = 0.1;

  // 最后一个子节点吸收取整误差，保证 block 严丝合缝铺满。
  public static BlockLayoutResult ComputeRects(
    RexLayoutNode? layout, double x, double y, double w, double h, double gap)
  {
    var blocks = new List<BlockRect>();
    var dividers = new List<DividerRect>();
    if (layout is null) return new BlockLayoutResult(blocks, dividers);
    if (gap < 0) gap = 0;

    Walk(layout, Array.Empty<int>(), x, y, w, h);
    return new BlockLayoutResult(blocks, dividers);

    void Walk(RexLayoutNode node, IReadOnlyList<int> path, double px, double py, double pw, double ph)
    {
      if (node is RexBlockLayout block)
      {
        blocks.Add(new BlockRect(block.BlockId, px, py, pw, ph));
        return;
      }
      if (node is not RexSplitLayout split || split.Children.Count == 0) return;

      int n = split.Children.Count;
      double total = split.Axis == RexLayoutAxis.Horizontal ? pw : ph;
      double length = Math.Max(0, total - gap * (n - 1));
      var shares = new double[n];
      for (int i = 0; i < n; i++) shares[i] = split.Children[i].Share;

      double offset = 0;
      for (int i = 0; i < n; i++)
      {
        double share = split.Children[i].Share;
        double size = i == n - 1
          ? length - offset
          : Math.Round(length * share, MidpointRounding.AwayFromZero);
        var childPath = Append(path, i);
        if (split.Axis == RexLayoutAxis.Horizontal)
          Walk(split.Children[i].Node, childPath, px + offset + gap * i, py, size, ph);
        else
          Walk(split.Children[i].Node, childPath, px, py + offset + gap * i, pw, size);
        offset += size;

        if (i < n - 1)
        {
          double pos = offset + gap * i;
          double hit = Math.Max(gap, DividerHitSize);
          var before = FirstBlockId(split.Children[i].Node);
          var after = FirstBlockId(split.Children[i + 1].Node);
          if (split.Axis == RexLayoutAxis.Horizontal)
          {
            dividers.Add(new DividerRect(
              path, i, split.Axis,
              px + pos + gap / 2 - hit / 2, py, hit, ph,
              shares, length, before, after));
          }
          else
          {
            dividers.Add(new DividerRect(
              path, i, split.Axis,
              px, py + pos + gap / 2 - hit / 2, pw, hit,
              shares, length, before, after));
          }
        }
      }
    }
  }

  // 拖动后保证相邻两侧都不小于 min 点。
  public static double[] DragShares(
    IReadOnlyList<double> shares, int index, double delta, double length, double min)
  {
    if (shares is null || shares.Count == 0) return Array.Empty<double>();
    var output = new double[shares.Count];
    for (int i = 0; i < shares.Count; i++) output[i] = shares[i];
    if (index < 0 || index >= shares.Count - 1 || length <= 0) return output;

    double sizeA = shares[index] * length;
    double sizeB = shares[index + 1] * length;
    double clamped = Math.Max(min - sizeA, Math.Min(sizeB - min, delta));
    output[index] = (sizeA + clamped) / length;
    output[index + 1] = (sizeB - clamped) / length;
    return output;
  }

  public static RexLayoutNode WithShares(RexLayoutNode layout, IReadOnlyList<int> path, IReadOnlyList<double> shares)
  {
    if (layout is not RexSplitLayout split || split.Children.Count == 0) return layout;
    if (path is null || path.Count == 0)
    {
      var replaced = new List<RexLayoutChild>(split.Children.Count);
      for (int i = 0; i < split.Children.Count; i++)
      {
        double share = i < shares.Count ? shares[i] : split.Children[i].Share;
        replaced.Add(new RexLayoutChild(share, split.Children[i].Node));
      }
      return new RexSplitLayout(split.Axis, replaced, split.SplitId);
    }

    int head = path[0];
    var rest = path.Count > 1 ? path.Skip(1).ToArray() : Array.Empty<int>();
    var children = new List<RexLayoutChild>(split.Children.Count);
    for (int i = 0; i < split.Children.Count; i++)
    {
      var child = split.Children[i];
      children.Add(i == head
        ? new RexLayoutChild(child.Share, WithShares(child.Node, rest, shares))
        : child);
    }
    return new RexSplitLayout(split.Axis, children, split.SplitId);
  }

  public static string? FirstBlockId(RexLayoutNode? node)
  {
    if (node is null) return null;
    if (node is RexBlockLayout block) return block.BlockId;
    if (node is RexSplitLayout split)
    {
      foreach (var child in split.Children)
      {
        var id = FirstBlockId(child.Node);
        if (!string.IsNullOrEmpty(id)) return id;
      }
    }
    return null;
  }

  public static IReadOnlyList<string> BlockIds(RexLayoutNode? node)
  {
    var list = new List<string>();
    Collect(node, list);
    return list;

    static void Collect(RexLayoutNode? n, List<string> ids)
    {
      if (n is RexBlockLayout block)
      {
        if (!string.IsNullOrEmpty(block.BlockId)) ids.Add(block.BlockId);
        return;
      }
      if (n is RexSplitLayout split)
      {
        foreach (var child in split.Children) Collect(child.Node, ids);
      }
    }
  }

  // 解析 block_id 或 split（direction/ratio/before/after/split_id）节点。
  // 未知方向按水平处理，非法节点返回 null。
  public static RexLayoutNode? ParseLayout(JsonElement? element)
  {
    if (element is not JsonElement el || el.ValueKind != JsonValueKind.Object) return null;

    if (el.TryGetProperty("block_id", out var blockId) &&
      blockId.ValueKind == JsonValueKind.String &&
      !string.IsNullOrWhiteSpace(blockId.GetString()))
    {
      return new RexBlockLayout(blockId.GetString()!);
    }

    if (!el.TryGetProperty("split", out var split) || split.ValueKind != JsonValueKind.Object)
      return null;

    var axis = RexLayoutAxis.Horizontal;
    if (split.TryGetProperty("direction", out var dir) &&
      dir.ValueKind == JsonValueKind.String &&
      string.Equals(dir.GetString(), "vertical", StringComparison.OrdinalIgnoreCase))
      axis = RexLayoutAxis.Vertical;

    double ratio = 0.5;
    if (split.TryGetProperty("ratio", out var ratioEl) &&
      ratioEl.ValueKind == JsonValueKind.Number &&
      ratioEl.TryGetDouble(out var parsedRatio) &&
      !double.IsNaN(parsedRatio) && !double.IsInfinity(parsedRatio))
      ratio = Math.Clamp(parsedRatio, 0.01, 0.99);

    if (!split.TryGetProperty("before", out var beforeEl) ||
      !split.TryGetProperty("after", out var afterEl))
      return null;
    var before = ParseLayout(beforeEl);
    var after = ParseLayout(afterEl);
    if (before is null || after is null) return null;

    string? splitId = null;
    if (split.TryGetProperty("split_id", out var sid) && sid.ValueKind == JsonValueKind.String)
      splitId = sid.GetString();

    return new RexSplitLayout(
      axis,
      new[]
      {
        new RexLayoutChild(ratio, before),
        new RexLayoutChild(1.0 - ratio, after),
      },
      splitId);
  }

  public static RexLayoutNode? ParseLayoutJson(string? json)
  {
    if (string.IsNullOrWhiteSpace(json)) return null;
    try
    {
      using var doc = JsonDocument.Parse(json);
      return ParseLayout(doc.RootElement);
    }
    catch (JsonException)
    {
      return null;
    }
  }

  // 服务端只给 block 列表而无布局树时兜底：单块用 block，多块按序等分水平分割。
  public static RexLayoutNode? BuildFallback(IReadOnlyList<string>? blockIds)
  {
    if (blockIds is null || blockIds.Count == 0) return null;
    var ids = new List<string>(blockIds.Count);
    foreach (var id in blockIds)
      if (!string.IsNullOrWhiteSpace(id) && !ids.Contains(id, StringComparer.Ordinal))
        ids.Add(id);
    if (ids.Count == 0) return null;
    return Build(ids, 0, ids.Count);

    static RexLayoutNode Build(List<string> ids, int start, int count)
    {
      if (count == 1) return new RexBlockLayout(ids[start]);
      double ratio = 1.0 / count;
      return new RexSplitLayout(
        RexLayoutAxis.Horizontal,
        new[]
        {
          new RexLayoutChild(ratio, new RexBlockLayout(ids[start])),
          new RexLayoutChild(1.0 - ratio, Build(ids, start + 1, count - 1)),
        });
    }
  }

  static int[] Append(IReadOnlyList<int> path, int value)
  {
    var result = new int[path.Count + 1];
    for (int i = 0; i < path.Count; i++) result[i] = path[i];
    result[path.Count] = value;
    return result;
  }
}
