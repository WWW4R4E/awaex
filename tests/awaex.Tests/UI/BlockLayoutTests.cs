using System;
using System.Linq;
using System.Text.Json;
using Awaex;
using Awaex.Protocol;
using awaex.Commands;
using Xunit;
using awaex.Shell.Interaction;

namespace awaex.Tests;

public sealed class BlockLayoutTests
{
	[Fact]
	public void Single_block_fills_the_area_with_no_dividers()
	{
		var layout = new RexBlockLayout("b1");
		var result = BlockLayout.ComputeRects(layout, 0, 0, 800, 600, 4);

		var block = Assert.Single(result.Blocks);
		Assert.Equal("b1", block.BlockId);
		Assert.Equal(0, block.X);
		Assert.Equal(0, block.Y);
		Assert.Equal(800, block.W);
		Assert.Equal(600, block.H);
		Assert.Empty(result.Dividers);
	}

	[Fact]
	public void Horizontal_split_places_blocks_and_divider_with_gap()
	{
		var layout = new RexSplitLayout(RexLayoutAxis.Horizontal, new[]
		{
			new RexLayoutChild(0.5, new RexBlockLayout("b1")),
			new RexLayoutChild(0.5, new RexBlockLayout("b2")),
		});
		var result = BlockLayout.ComputeRects(layout, 0, 0, 800, 600, 4);

		Assert.Equal(2, result.Blocks.Count);
		var left = result.Blocks[0];
		var right = result.Blocks[1];
		// length = 800 - 4 = 796; each half = 398
		Assert.Equal(("b1", 0.0, 0.0, 398.0, 600.0),
			(left.BlockId, left.X, left.Y, left.W, left.H));
		Assert.Equal(("b2", 402.0, 0.0, 398.0, 600.0),
			(right.BlockId, right.X, right.Y, right.W, right.H));

		var divider = Assert.Single(result.Dividers);
		Assert.Equal(RexLayoutAxis.Horizontal, divider.Axis);
		Assert.Equal(0, divider.Index);
		Assert.Equal(796.0, divider.Length); // split's length along the axis, gaps excluded
		Assert.Equal(0, divider.Y);
		Assert.Equal(600.0, divider.H);
		Assert.Equal(6.0, divider.W); // hit area is at least 6 pt
		Assert.Equal(397.0, divider.X); // centered on the 4 pt gap
		Assert.Equal("b1", divider.BeforeBlockId);
		Assert.Equal("b2", divider.AfterBlockId);
		Assert.Equal(new[] { 0.5, 0.5 }, divider.Shares);
		Assert.Empty(divider.Path);
	}

	[Fact]
	public void Vertical_nested_split_uses_path_and_shares()
	{
		var layout = new RexSplitLayout(RexLayoutAxis.Vertical, new[]
		{
			new RexLayoutChild(0.25, new RexBlockLayout("top")),
			new RexLayoutChild(0.75, new RexSplitLayout(RexLayoutAxis.Horizontal, new[]
			{
				new RexLayoutChild(0.5, new RexBlockLayout("bottom-left")),
				new RexLayoutChild(0.5, new RexBlockLayout("bottom-right")),
			})),
		});
		var result = BlockLayout.ComputeRects(layout, 10, 20, 400, 200, 0);

		Assert.Equal(3, result.Blocks.Count);
		var top = result.Blocks.Single(p => p.BlockId == "top");
		Assert.Equal((10.0, 20.0, 400.0, 50.0), (top.X, top.Y, top.W, top.H));

		var bl = result.Blocks.Single(p => p.BlockId == "bottom-left");
		var br = result.Blocks.Single(p => p.BlockId == "bottom-right");
		Assert.Equal((10.0, 70.0, 200.0, 150.0), (bl.X, bl.Y, bl.W, bl.H));
		Assert.Equal((210.0, 70.0, 200.0, 150.0), (br.X, br.Y, br.W, br.H));

		Assert.Equal(2, result.Dividers.Count);
		var root = result.Dividers.Single(d => d.Path.Count == 0);
		Assert.Equal(RexLayoutAxis.Vertical, root.Axis);
		Assert.Equal("top", root.BeforeBlockId);
		Assert.Equal("bottom-left", root.AfterBlockId);

		var nested = result.Dividers.Single(d => d.Path.Count == 1);
		Assert.Equal(new[] { 1 }, nested.Path);
		Assert.Equal(RexLayoutAxis.Horizontal, nested.Axis);
		Assert.Equal("bottom-left", nested.BeforeBlockId);
		Assert.Equal("bottom-right", nested.AfterBlockId);
	}

	[Fact]
	public void DragShares_moves_both_sides_and_clamps_to_minimum()
	{
		double[] shares = [0.5, 0.5];
		var moved = BlockLayout.DragShares(shares, 0, 100, 800, 60);
		Assert.Equal(0.625, moved[0], 6);
		Assert.Equal(0.375, moved[1], 6);

		var rightClamp = BlockLayout.DragShares(shares, 0, 10000, 800, 60);
		Assert.Equal(1 - 60.0 / 800.0, rightClamp[0], 6);
		Assert.Equal(60.0 / 800.0, rightClamp[1], 6);

		var leftClamp = BlockLayout.DragShares(shares, 0, -10000, 800, 60);
		Assert.Equal(60.0 / 800.0, leftClamp[0], 6);
		Assert.Equal(1 - 60.0 / 800.0, leftClamp[1], 6);

		// Only the two neighbours of the dragged divider change.
		double[] three = [0.25, 0.25, 0.5];
		var partial = BlockLayout.DragShares(three, 1, 80, 800, 60);
		Assert.Equal(0.25, partial[0], 6);
		Assert.Equal(0.35, partial[1], 6);
		Assert.Equal(0.4, partial[2], 6);
		Assert.Equal(new[] { 0.5, 0.5 }, shares); // input not mutated
	}

	[Fact]
	public void WithShares_replaces_the_split_at_path()
	{
		var layout = new RexSplitLayout(RexLayoutAxis.Vertical, new[]
		{
			new RexLayoutChild(0.25, new RexBlockLayout("top")),
			new RexLayoutChild(0.75, new RexSplitLayout(RexLayoutAxis.Horizontal, new[]
			{
				new RexLayoutChild(0.5, new RexBlockLayout("bl")),
				new RexLayoutChild(0.5, new RexBlockLayout("br")),
			})),
		});

		var updated = BlockLayout.WithShares(layout, new[] { 1 }, new[] { 0.3, 0.7 });
		var root = Assert.IsType<RexSplitLayout>(updated);
		Assert.Equal(0.25, root.Children[0].Share);
		var nested = Assert.IsType<RexSplitLayout>(root.Children[1].Node);
		Assert.Equal(0.3, nested.Children[0].Share);
		Assert.Equal(0.7, nested.Children[1].Share);
	}

	[Fact]
	public void Parses_rex_layout_json_with_binary_splits()
	{
		const string json = """
        {
          "rect": [0, 0, 1, 1],
          "split": {
            "split_id": "split:1",
            "direction": "horizontal",
            "ratio": 0.4,
            "before": { "rect": [0, 0, 0.4, 1], "block_id": "block:a" },
            "after": {
              "rect": [0.4, 0, 0.6, 1],
              "split": {
                "split_id": "split:2",
                "direction": "vertical",
                "ratio": 0.25,
                "before": { "rect": [0.4, 0, 0.6, 0.25], "block_id": "block:b" },
                "after": { "rect": [0.4, 0.25, 0.6, 0.75], "block_id": "block:c" }
              }
            }
          }
        }
        """;
		var layout = BlockLayout.ParseLayoutJson(json);
		var root = Assert.IsType<RexSplitLayout>(layout);
		Assert.Equal(RexLayoutAxis.Horizontal, root.Axis);
		Assert.Equal("split:1", root.SplitId);
		Assert.Equal(0.4, root.Children[0].Share);
		Assert.Equal(0.6, root.Children[1].Share);
		Assert.Equal(new[] { "block:a", "block:b", "block:c" }, BlockLayout.BlockIds(root));

		var nested = Assert.IsType<RexSplitLayout>(root.Children[1].Node);
		Assert.Equal(RexLayoutAxis.Vertical, nested.Axis);
		Assert.Equal(0.25, nested.Children[0].Share);
		Assert.Equal(0.75, nested.Children[1].Share);

		var result = BlockLayout.ComputeRects(root, 0, 0, 1000, 500, 0);
		Assert.Equal(3, result.Blocks.Count);
		Assert.Equal(400, result.Blocks.Single(p => p.BlockId == "block:a").W);
		Assert.Equal(125, result.Blocks.Single(p => p.BlockId == "block:b").H);
		Assert.Equal(375, result.Blocks.Single(p => p.BlockId == "block:c").H);
	}

	[Fact]
	public void ParseLayout_tolerates_unknown_direction_and_rejects_invalid_nodes()
	{
		Assert.Null(BlockLayout.ParseLayoutJson(null));
		Assert.Null(BlockLayout.ParseLayoutJson("{}"));
		Assert.Null(BlockLayout.ParseLayoutJson("{\"split\":{\"direction\":\"horizontal\"}}"));
		Assert.Null(BlockLayout.ParseLayoutJson("not json"));

		const string json = """
        { "split": {
            "direction": "diagonal",
            "ratio": 0.5,
            "before": { "block_id": "b1" },
            "after": { "block_id": "b2" }
        } }
        """;
		var root = Assert.IsType<RexSplitLayout>(BlockLayout.ParseLayoutJson(json));
		Assert.Equal(RexLayoutAxis.Horizontal, root.Axis); // unknown directions draw horizontally
	}

	[Fact]
	public void BuildFallback_creates_even_blocks_in_order()
	{
		Assert.Null(BlockLayout.BuildFallback(Array.Empty<string>()));
		var single = Assert.IsType<RexBlockLayout>(BlockLayout.BuildFallback(new[] { "a" }));
		Assert.Equal("a", single.BlockId);

		var layout = BlockLayout.BuildFallback(new[] { "a", "b", "c" });
		Assert.Equal(new[] { "a", "b", "c" }, BlockLayout.BlockIds(layout));
		var result = BlockLayout.ComputeRects(layout, 0, 0, 900, 100, 0);
		Assert.Equal(3, result.Blocks.Count);
		Assert.Equal(300, result.Blocks.Single(p => p.BlockId == "a").W, 6);
		Assert.Equal(300, result.Blocks.Single(p => p.BlockId == "b").W, 6);
		Assert.Equal(300, result.Blocks.Single(p => p.BlockId == "c").W, 6);
	}

	[Fact]
	public void Block_zoom_command_exists_and_does_not_conflict()
	{
		var zoom = CommandCatalog.Find("block.zoom");
		Assert.NotNull(zoom);
		Assert.Equal("Block", zoom!.Group);
		Assert.NotNull(CommandCatalog.Find("block.swapNext"));
		Assert.NotNull(CommandCatalog.Find("block.moveRight"));
		Assert.NotNull(CommandCatalog.Find("block.moveDown"));
		var zoomKeys = CommandCatalog.KeysFor(zoom);
		Assert.NotEmpty(zoomKeys);
		var otherKeys = CommandCatalog.All
			.Where(c => c.Id != "block.zoom")
			.SelectMany(CommandCatalog.KeysFor)
			.ToArray();
		foreach (var key in zoomKeys)
			Assert.DoesNotContain(key, otherKeys);
	}

	[Fact]
	public void ComputeBalance_equalizes_each_split_and_skips_balanced_ones()
	{
		var layout = new RexSplitLayout(RexLayoutAxis.Vertical, new[]
		{
			new RexLayoutChild(0.25, new RexBlockLayout("top")),
			new RexLayoutChild(0.75, new RexSplitLayout(RexLayoutAxis.Horizontal, new[]
			{
				new RexLayoutChild(0.2, new RexBlockLayout("bl")),
				new RexLayoutChild(0.8, new RexBlockLayout("br")),
			})),
		});

		var ops = BlockLayout.ComputeBalance(layout);
		Assert.Equal(2, ops.Count);
		var root = ops.Single(o => o.Direction == "vertical");
		Assert.Equal(("top", "bl", 0.5), (root.BeforeBlockId, root.AfterBlockId, root.Ratio));
		var nested = ops.Single(o => o.Direction == "horizontal");
		Assert.Equal(("bl", "br", 0.5), (nested.BeforeBlockId, nested.AfterBlockId, nested.Ratio));

		var balanced = new RexSplitLayout(RexLayoutAxis.Horizontal, new[]
		{
			new RexLayoutChild(0.5, new RexBlockLayout("a")),
			new RexLayoutChild(0.5, new RexBlockLayout("b")),
		});
		Assert.Empty(BlockLayout.ComputeBalance(balanced));
		Assert.Empty(BlockLayout.ComputeBalance(null));
		Assert.Empty(BlockLayout.ComputeBalance(new RexBlockLayout("a")));
	}

	[Theory]
	[InlineData(0.5, 0.5, "center")]
	[InlineData(0.1, 0.5, "left")]
	[InlineData(0.9, 0.5, "right")]
	[InlineData(0.5, 0.1, "top")]
	[InlineData(0.5, 0.9, "bottom")]
	[InlineData(-0.1, 0.5, null)]
	public void ClassifyDockZone_matches_center_and_edge_zones(double x, double y, string? expected)
		=> Assert.Equal(expected, BlockLayout.ClassifyDockZone(x, y));

	[Fact]
	public void Layer_bounds_clamp_move_and_resize_inside_window()
	{
		var clamped = BlockLayout.ClampLayerBounds(-0.2, 0.9, 0.5, 0.5);
		Assert.Equal(0.0, clamped.X);
		Assert.Equal(0.5, clamped.Y);
		Assert.Equal(0.5, clamped.W);
		Assert.Equal(0.5, clamped.H);

		var tiny = BlockLayout.ResizeLayerBounds(0.5, 0.5, 0.3, 0.3, -10, -10);
		Assert.Equal(BlockLayout.MinLayerSize, tiny.W, 6);
		Assert.Equal(BlockLayout.MinLayerSize, tiny.H, 6);

		var moved = BlockLayout.MoveLayerBounds(0.2, 0.2, 0.4, 0.4, 10, -10);
		Assert.Equal(0.6, moved.X, 6);
		Assert.Equal(0.0, moved.Y, 6);
		Assert.Equal(0.4, moved.W, 6);
	}

	[Fact]
	public void ComputeLayerRects_scales_bounds_and_sub_layout()
	{
		var single = new RexLayerInfo("layer:1", "b1", 0.25, 0.5, 0.5, 0.25, ZIndex: 1);
		var rects = BlockLayout.ComputeLayerRects(single, 800, 600, 0);
		var r = Assert.Single(rects);
		Assert.Equal(("b1", 200.0, 300.0, 400.0, 150.0), (r.BlockId, r.X, r.Y, r.W, r.H));

		var split = new RexLayerInfo("layer:2", "a", 0, 0, 0.5, 0.5,
			Layout: new RexSplitLayout(RexLayoutAxis.Horizontal, new[]
			{
				new RexLayoutChild(0.5, new RexBlockLayout("a")),
				new RexLayoutChild(0.5, new RexBlockLayout("b")),
			}));
		var sub = BlockLayout.ComputeLayerRects(split, 800, 600, 0);
		Assert.Equal(2, sub.Count);
		Assert.Equal(200, sub.Single(p => p.BlockId == "a").W);
		Assert.Equal(200, sub.Single(p => p.BlockId == "b").X);
	}

	[Fact]
	public void ComputeCanvasViewport_appliesPaddingAndStyledLayerHeader()
	{
		var block = new BlockRect("b1", 10, 20, 400, 200);

		var pane = BlockLayout.ComputeCanvasViewport(block, false, "Compact", 10, 6);
		Assert.Equal(new BlockCanvasViewport(20, 26, 380 - BlockLayout.ScrollbarGutter, 188), pane);

		var layer = BlockLayout.ComputeCanvasViewport(block, true, "Roomy", 10, 6);
		Assert.Equal(new BlockCanvasViewport(20, 56, 380 - BlockLayout.ScrollbarGutter, 158), layer);
	}

	[Fact]
	public void ParseLayerInfo_reads_bounds_state_blocks_and_z()
	{
		using var doc = JsonDocument.Parse("""
        {
          "layer_id": "layer:float",
          "kind": "floating",
          "state": "minimized",
          "bounds": [0.2, 0.3, 0.5, 0.4],
          "layout": { "block_id": "block:f1", "rect": [0.2, 0.3, 0.5, 0.4] },
          "blocks": [ { "block_id": "block:f1", "label": "shell" } ]
        }
        """);
		var root = doc.RootElement;
		var layer = new RexLayerView
		{
			LayerId = "layer:float",
			Kind = "floating",
			State = "minimized",
			Bounds = root.GetProperty("bounds").Clone(),
			Layout = root.GetProperty("layout").Clone(),
			Blocks = new System.Collections.Generic.List<RexBlockView>
			{
				new() { BlockId = "block:f1", Label = "shell" },
			},
		};
		var info = RexSessionClient.ParseLayerInfo(layer, 2);
		Assert.NotNull(info);
		Assert.Equal("layer:float", info!.LayerId);
		Assert.Equal("block:f1", info.BlockId);
		Assert.Equal(0.2, info.X, 6);
		Assert.Equal(0.3, info.Y, 6);
		Assert.Equal(0.5, info.W, 6);
		Assert.Equal(0.4, info.H, 6);
		Assert.True(info.Minimized);
		Assert.Equal(2, info.ZIndex);
		Assert.Equal(new[] { "block:f1" }, info.AllBlockIds);
	}

	[Fact]
	public void Balance_float_and_close_block_commands_exist_without_chords()
	{
		Assert.NotNull(CommandCatalog.Find("block.balance"));
		Assert.NotNull(CommandCatalog.Find("block.float"));
		Assert.NotNull(CommandCatalog.Find("block.close"));
		Assert.Empty(CommandCatalog.KeysFor(CommandCatalog.Find("block.float")!));
		Assert.Empty(CommandCatalog.KeysFor(CommandCatalog.Find("block.close")!));
	}
}
