using System.Text.Json;
using Awaex;

namespace awaex.Pages;

/// <summary>A pane placed by the layout: absolute pixels relative to the terminal host.</summary>
public readonly record struct PaneRect(string BlockId, double X, double Y, double W, double H);

/// <summary>
/// A draggable divider between two panes. <see cref="Path"/> is the split's child-index path
/// from the root; <see cref="Index"/> is the divider after child <c>Index</c>.
/// </summary>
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

/// <summary>Result of <see cref="PaneLayout.ComputeRects"/>.</summary>
public sealed record PaneLayoutResult(
	IReadOnlyList<PaneRect> Panes,
	IReadOnlyList<DividerRect> Dividers);

/// <summary>One <c>session.resize_pane</c> call needed to balance a split.</summary>
public sealed record PaneBalanceOp(string BeforeBlockId, string AfterBlockId, string Direction, double Ratio);

/// <summary>
/// Pure split-layout math: rects in absolute pixels, divider hit areas at least 6 pt,
/// and share dragging that keeps each side at least a minimum size. Also parses Rex's
/// <c>session.view</c> binary layout (<c>block_id</c> / <c>split.before/after/ratio/direction</c>)
/// into the same tree.
/// </summary>
public static class PaneLayout
{
	/// <summary>Minimum pane size in points when dragging a divider.</summary>
	public const double MinPaneSize = 60.0;

	/// <summary>Minimum divider hit area in points.</summary>
	public const double DividerHitSize = 6.0;

	/// <summary>Default gap between panes (compact).</summary>
	public const double DefaultGap = 1.0;

	/// <summary>
	/// Recursively computes <c>session.resize_pane</c> calls that make every split give its
	/// children equal shares. Already-balanced splits are skipped.
	/// </summary>
	public static IReadOnlyList<PaneBalanceOp> ComputeBalance(RexLayoutNode? layout)
	{
		var ops = new List<PaneBalanceOp>();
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
					ops.Add(new PaneBalanceOp(before!, after!, direction, ratio));
			}
			foreach (var child in split.Children) Walk(child.Node);
		}
	}

	/// <summary>Computes absolute pixel rects for every block in a floating layer.</summary>
	public static IReadOnlyList<PaneRect> ComputeFloatRects(
		RexFloatInfo? info, double viewportWidth, double viewportHeight, double gap = DefaultGap)
	{
		var list = new List<PaneRect>();
		if (info is null || viewportWidth <= 0 || viewportHeight <= 0) return list;
		double x = info.X * viewportWidth;
		double y = info.Y * viewportHeight;
		double w = info.W * viewportWidth;
		double h = info.H * viewportHeight;
		if (info.Layout is not null)
		{
			var sub = ComputeRects(info.Layout, x, y, w, h, gap);
			if (sub.Panes.Count > 0) return sub.Panes;
		}
		foreach (var id in info.AllBlockIds)
			if (!string.IsNullOrEmpty(id)) list.Add(new PaneRect(id, x, y, w, h));
		return list;
	}

	/// <summary>Clamps floating layer bounds inside the window with a minimum usable size.</summary>
	public static (double X, double Y, double W, double H) ClampFloatBounds(
		double x, double y, double w, double h, double minSize = MinFloatSize)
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

	/// <summary>Moves floating bounds by a fraction delta, clamped inside the window.</summary>
	public static (double X, double Y, double W, double H) MoveFloatBounds(
		double x, double y, double w, double h, double dx, double dy, double minSize = MinFloatSize)
		=> ClampFloatBounds(x + dx, y + dy, w, h, minSize);

	/// <summary>Resizes floating bounds by a fraction delta, clamped inside the window.</summary>
	public static (double X, double Y, double W, double H) ResizeFloatBounds(
		double x, double y, double w, double h, double dx, double dy, double minSize = MinFloatSize)
	{
		double min = Math.Clamp(minSize, 0.01, 1.0);
		double maxW = Math.Max(min, 1.0 - Math.Clamp(x, 0.0, 1.0));
		double maxH = Math.Max(min, 1.0 - Math.Clamp(y, 0.0, 1.0));
		double nw = Math.Clamp(w + dx, min, maxW);
		double nh = Math.Clamp(h + dy, min, maxH);
		return ClampFloatBounds(x, y, nw, nh, min);
	}

	/// <summary>
	/// Classifies a pointer position (relative 0..1 inside a pane) into a dock zone:
	/// the center third swaps panes, the outer 25% edges dock before/after.
	/// </summary>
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

	/// <summary>Height of a floating layer's header strip (terminal grid sits below it).</summary>
	public const double FloatHeaderHeight = 22.0;

	/// <summary>Minimum floating layer width/height as a fraction of the window.</summary>
	public const double MinFloatSize = 0.1;

	/// <summary>
	/// Walks <paramref name="layout"/> and returns every pane's rectangle and every divider
	/// between children. A split's last child absorbs rounding error so panes tile exactly.
	/// </summary>
	public static PaneLayoutResult ComputeRects(
		RexLayoutNode? layout, double x, double y, double w, double h, double gap)
	{
		var panes = new List<PaneRect>();
		var dividers = new List<DividerRect>();
		if (layout is null) return new PaneLayoutResult(panes, dividers);
		if (gap < 0) gap = 0;

		Walk(layout, Array.Empty<int>(), x, y, w, h);
		return new PaneLayoutResult(panes, dividers);

		void Walk(RexLayoutNode node, IReadOnlyList<int> path, double px, double py, double pw, double ph)
		{
			if (node is RexPaneLayout pane)
			{
				panes.Add(new PaneRect(pane.BlockId, px, py, pw, ph));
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

	/// <summary>
	/// Moves the divider after <paramref name="index"/> by <paramref name="delta"/> points,
	/// keeping both neighbours at least <paramref name="min"/> points. Returns new shares.
	/// </summary>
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

	/// <summary>Returns <paramref name="layout"/> with the split at <paramref name="path"/> given new shares.</summary>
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

	/// <summary>First block id in layout order under <paramref name="node"/>, or null.</summary>
	public static string? FirstBlockId(RexLayoutNode? node)
	{
		if (node is null) return null;
		if (node is RexPaneLayout pane) return pane.BlockId;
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

	/// <summary>Every block id under <paramref name="node"/>, in layout order.</summary>
	public static IReadOnlyList<string> BlockIds(RexLayoutNode? node)
	{
		var list = new List<string>();
		Collect(node, list);
		return list;

		static void Collect(RexLayoutNode? n, List<string> ids)
		{
			if (n is RexPaneLayout pane)
			{
				if (!string.IsNullOrEmpty(pane.BlockId)) ids.Add(pane.BlockId);
				return;
			}
			if (n is RexSplitLayout split)
			{
				foreach (var child in split.Children) Collect(child.Node, ids);
			}
		}
	}

	/// <summary>
	/// Parses one Rex layout node:
	/// <c>{ "block_id": "..." }</c> or
	/// <c>{ "split": { "direction": "horizontal|vertical", "ratio": 0.5, "before": {...}, "after": {...}, "split_id": "..." } }</c>.
	/// Unknown directions fall back to horizontal; invalid nodes return null.
	/// </summary>
	public static RexLayoutNode? ParseLayout(JsonElement? element)
	{
		if (element is not JsonElement el || el.ValueKind != JsonValueKind.Object) return null;

		if (el.TryGetProperty("block_id", out var blockId) &&
			blockId.ValueKind == JsonValueKind.String &&
			!string.IsNullOrWhiteSpace(blockId.GetString()))
		{
			return new RexPaneLayout(blockId.GetString()!);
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

	/// <summary>Parses a JSON string containing one Rex layout node (test / debug helper).</summary>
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

	/// <summary>
	/// Synthesizes a layout when the server view has blocks but no layout tree: one pane for
	/// a single block, otherwise equal horizontal splits in block order.
	/// </summary>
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
			if (count == 1) return new RexPaneLayout(ids[start]);
			double ratio = 1.0 / count;
			return new RexSplitLayout(
				RexLayoutAxis.Horizontal,
				new[]
				{
					new RexLayoutChild(ratio, new RexPaneLayout(ids[start])),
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
