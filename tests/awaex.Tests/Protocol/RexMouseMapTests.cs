using System.Collections.Generic;
using System.Text.Json.Nodes;
using AwAUI.Platform;
using Awaex.Protocol;
using Xunit;

namespace awaex.Tests;

public sealed class RexMouseMapTests
{
	[Fact]
	public void Mouse_press_builds_rex_payload_with_zero_based_cell()
	{
		var payload = RexMouseMap.BuildMousePayload("press", "left", new[] { "left" },
			"shift+ctrl", 2, 3);

		Assert.Equal("press", payload["action"]!.GetValue<string>());
		Assert.Equal("left", payload["button"]!.GetValue<string>());
		Assert.Equal("shift+ctrl", payload["mods"]!.GetValue<string>());
		Assert.Equal(2, payload["x"]!.GetValue<int>());
		Assert.Equal(3, payload["y"]!.GetValue<int>());
		Assert.True(payload["buttons"]!["left"]!.GetValue<bool>());
	}

	[Fact]
	public void Motion_uses_buttons_map_and_omits_button()
	{
		var payload = RexMouseMap.BuildMousePayload("motion", null,
			RexMouseMap.HeldButtonNames(PointerButtons.Left | PointerButtons.Middle),
			string.Empty, 5, 6);

		Assert.Equal("motion", payload["action"]!.GetValue<string>());
		Assert.Null(payload["button"]);
		Assert.True(payload["buttons"]!["left"]!.GetValue<bool>());
		Assert.True(payload["buttons"]!["middle"]!.GetValue<bool>());
		Assert.False(payload.ContainsKey("mods"));
	}

	[Fact]
	public void Wheel_builds_delta_payload()
	{
		var payload = RexMouseMap.BuildWheelPayload(0, 120, "pixel", "ctrl", 4, 7);

		Assert.Equal("pixel", payload["delta_mode"]!.GetValue<string>());
		Assert.Equal(0, payload["delta_x"]!.GetValue<double>());
		Assert.Equal(120, payload["delta_y"]!.GetValue<double>());
		Assert.Equal("ctrl", payload["mods"]!.GetValue<string>());
		Assert.Equal(4, payload["x"]!.GetValue<int>());
		Assert.Equal(7, payload["y"]!.GetValue<int>());
	}

	[Fact]
	public void Modifiers_follow_canonical_order_and_ignore_alt_graph()
	{
		var mods = KeyModifiers.Meta | KeyModifiers.Alt | KeyModifiers.Control | KeyModifiers.Shift | KeyModifiers.AltGraph;
		Assert.Equal("shift+ctrl+alt+super", RexMouseMap.FormatModifiers(mods));
	}

	[Theory]
	[InlineData(PointerButtons.Left, "left")]
	[InlineData(PointerButtons.Right, "right")]
	[InlineData(PointerButtons.Middle, "middle")]
	[InlineData(PointerButtons.X1, "four")]
	[InlineData(PointerButtons.X2, "five")]
	public void Pointer_buttons_map_to_rex_names(PointerButtons button, string expected)
	{
		Assert.Equal(expected, RexMouseMap.PointerButtonName(button));
	}
}
