using System.Text.Json.Nodes;
using AwAUI.Platform;
using Awaex.Protocol;
using awaex.Pages;
using Xunit;

namespace awaex.Tests;

/// <summary>
/// Regression tests for the keyboard pipeline: AwAUI desktop keydown events carry no
/// KeyEvent.Text, so the layout-aware logical key must survive all the way to client.key.
/// </summary>
public sealed class KeyboardTests
{
	private static string Str(JsonObject key, string name) => key[name]!.GetValue<string>();
	private static int Num(JsonObject key, string name) => key[name]!.GetValue<int>();

	[Theory]
	[InlineData("A", "key_a", "shift", "A", 'a', "shift")]
	[InlineData("a", "key_a", "", "a", 'a', "")]
	[InlineData("!", "digit_1", "shift", "!", '1', "shift")]
	[InlineData("+", "equal", "shift", "+", '=', "shift")]
	[InlineData("ctrl+c", "key_c", "ctrl", "", 'c', "")]
	[InlineData("ctrl+shift+a", "key_a", "shift+ctrl", "", 'a', "")]
	[InlineData("arrow_up", "arrow_up", "", "", 0, "")]
	[InlineData("space", "space", "", " ", ' ', "")]
	public void RexKeyMap_encodes_key_objects(string descriptor, string physical, string mods,
		string text, int unshifted, string consumed)
	{
		var key = RexKeyMap.Parse(descriptor);
		Assert.Equal(physical, Str(key, "key"));
		Assert.Equal(mods, Str(key, "mods"));
		Assert.Equal(text, Str(key, "text"));
		Assert.Equal(unshifted, Num(key, "unshifted_codepoint"));
		Assert.Equal(consumed, Str(key, "consumed_mods"));
		Assert.Equal("press", Str(key, "action"));
		Assert.False(key["composing"]!.GetValue<bool>());
	}

	[Theory]
	// Real desktop events: e.Text is null, e.Key is the layout-aware logical key.
	[InlineData("A", null, PhysicalKey.KeyA, KeyModifiers.Shift, "A")]
	[InlineData("a", null, PhysicalKey.KeyA, KeyModifiers.None, "a")]
	[InlineData("!", null, PhysicalKey.Digit1, KeyModifiers.Shift, "!")]
	[InlineData(" ", null, PhysicalKey.Space, KeyModifiers.None, "space")]
	// Control chords must use the physical key name (layout-independent binding).
	[InlineData("A", null, PhysicalKey.KeyA, KeyModifiers.Control | KeyModifiers.Shift, "ctrl+shift+a")]
	[InlineData("c", null, PhysicalKey.KeyC, KeyModifiers.Control, "ctrl+c")]
	[InlineData("ArrowUp", null, PhysicalKey.ArrowUp, KeyModifiers.None, "arrow_up")]
	[InlineData("Escape", null, PhysicalKey.Escape, KeyModifiers.None, "escape")]
	// Headless / synthesized events that do carry Text still work.
	[InlineData("A", "A", PhysicalKey.KeyA, KeyModifiers.Shift, "A")]
	public void FormatKey_uses_logical_key_instead_of_lowercasing_physical_key(
		string? key, string? text, PhysicalKey physical, KeyModifiers mods, string expected)
	{
		Assert.Equal(expected, SessionController.FormatKey(key, text, physical, mods));
	}

	[Fact]
	public void Shift_A_survives_the_whole_pipeline_as_uppercase()
	{
		var descriptor = SessionController.FormatKey("A", null, PhysicalKey.KeyA, KeyModifiers.Shift);
		var key = RexKeyMap.Parse(descriptor);
		Assert.Equal("A", Str(key, "text"));
		Assert.Equal("key_a", Str(key, "key"));
		Assert.Equal("shift", Str(key, "mods"));
		Assert.Equal('a', Num(key, "unshifted_codepoint"));
		Assert.Equal("shift", Str(key, "consumed_mods"));
	}

	[Fact]
	public void FormatKey_ignores_composition_and_empty_events()
	{
		Assert.Equal(string.Empty, SessionController.FormatKey(null, null, (PhysicalKey)0, KeyModifiers.None));
		Assert.Equal(string.Empty, SessionController.FormatKey("A", null, PhysicalKey.KeyA, KeyModifiers.Shift, true));
	}
}
