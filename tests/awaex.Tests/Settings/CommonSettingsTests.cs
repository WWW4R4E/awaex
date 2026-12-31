using System;
using AwAUI.UI;
using awaex.Settings;
using Xunit;

namespace awaex.Tests;

public sealed class CommonSettingsTests
{
	[Fact]
	public void Apply_sets_shared_css_variables_and_layout_attributes()
	{
		var root = new UIRoot();
		var el = root.RootElement;
		var originalScale = SettingsStore.GetDouble("interface.ui_scale_factor");
		var originalBoomer = SettingsStore.GetBool("interface.boomer_mode");
		var originalHighlight = SettingsStore.GetString("interface.highlight_color");
		var originalBlockStyle = SettingsStore.GetString("interface.block_style");
		try
		{
			SettingsStore.SetBool("interface.boomer_mode", false);
			SettingsStore.SetDouble("interface.ui_scale_factor", 1.25);
			SettingsStore.SetString("interface.highlight_color", "Blue");
			SettingsStore.SetString("interface.block_style", "Roomy");

			CommonSettings.Apply(root);

			Assert.Equal("1.25", el.GetStyleOverride(CommonSettings.VarUiScale));
			Assert.Equal("#3b82f6", el.GetStyleOverride(CommonSettings.VarBlockHighlightColor));
			Assert.Equal("true", el.GetAttributeOverride("data-awaex-settings"));
			Assert.Equal("Roomy", el.GetAttributeOverride("data-awaex-block-style"));
			Assert.False(string.IsNullOrEmpty(el.GetStyleOverride(CommonSettings.VarAnimationDuration)));
		}
		finally
		{
			SettingsStore.SetDouble("interface.ui_scale_factor", originalScale);
			SettingsStore.SetBool("interface.boomer_mode", originalBoomer);
			SettingsStore.SetString("interface.highlight_color", originalHighlight);
			SettingsStore.SetString("interface.block_style", originalBlockStyle);
			CommonSettings.Unregister(root);
		}
	}

	[Fact]
	public void ApplyAll_reaches_every_registered_root()
	{
		var main = new UIRoot();
		var settings = new UIRoot();
		var original = SettingsStore.GetDouble("interface.padding_x");
		try
		{
			CommonSettings.Register(main);
			CommonSettings.Register(settings);

			SettingsStore.SetDouble("interface.padding_x", 24);
			CommonSettings.ApplyAll();

			Assert.Equal("24px", main.RootElement.GetStyleOverride(CommonSettings.VarBlockPaddingX));
			Assert.Equal("24px", settings.RootElement.GetStyleOverride(CommonSettings.VarBlockPaddingX));

			CommonSettings.Unregister(settings);
			SettingsStore.SetDouble("interface.padding_x", 32);
			CommonSettings.ApplyAll();

			Assert.Equal("32px", main.RootElement.GetStyleOverride(CommonSettings.VarBlockPaddingX));
			Assert.Equal("24px", settings.RootElement.GetStyleOverride(CommonSettings.VarBlockPaddingX));
		}
		finally
		{
			SettingsStore.SetDouble("interface.padding_x", original);
			CommonSettings.Unregister(main);
			CommonSettings.Unregister(settings);
		}
	}

	[Fact]
	public void ResolveDark_honors_explicit_light_and_dark()
	{
		var original = SettingsStore.GetString("themes.appearance");
		try
		{
			SettingsStore.SetString("themes.appearance", "Dark");
			Assert.True(CommonSettings.ResolveDark());
			SettingsStore.SetString("themes.appearance", "Light");
			Assert.False(CommonSettings.ResolveDark());
		}
		finally
		{
			SettingsStore.SetString("themes.appearance", original);
		}
	}

	[Fact]
	public void ReadTerminalOptions_returns_clamped_defaults()
	{
		// SettingsStore mirrors to the real user config file in local runs; pin the keys
		// asserted here so persisted app preferences cannot alter default expectations.
		var originalForeground = SettingsStore.GetString("terminal.selection_foreground");
		var originalBackground = SettingsStore.GetString("terminal.selection_background");
		var originalIconFallbackFont = SettingsStore.GetString("terminal.icon_fallback_font");
		var originalPreferGeneratedTitles = SettingsStore.GetBool("terminal.prefer_generated_titles");
		var originalUseClearType = SettingsStore.GetBool("terminal.use_cleartype");
		var originalClearTypeGamma = SettingsStore.GetDouble("terminal.cleartype_gamma");
		var originalClearTypeContrast = SettingsStore.GetDouble("terminal.cleartype_contrast");
		var originalBoldBrightColors = SettingsStore.GetString("terminal.bold_text_bright_colors");
		var originalForceCursorStyle = SettingsStore.GetBool("terminal.cursor_force_style");
		var originalHideMouseWhileTyping = SettingsStore.GetBool("terminal.hide_mouse_while_typing");
		var originalSmoothScrolling = SettingsStore.GetBool("terminal.smooth_scrolling");
		var originalScrollWithWheelClick = SettingsStore.GetBool("terminal.scroll_with_wheel_click");
		try
		{
			SettingsStore.SetString("terminal.selection_foreground", "Theme");
			SettingsStore.SetString("terminal.selection_background", "Theme");
			SettingsStore.SetString("terminal.icon_fallback_font", "Noto Color Emoji");
			SettingsStore.SetBool("terminal.prefer_generated_titles", true);
			SettingsStore.SetBool("terminal.use_cleartype", true);
			SettingsStore.SetDouble("terminal.cleartype_gamma", 2.1);
			SettingsStore.SetDouble("terminal.cleartype_contrast", 0.75);
			SettingsStore.SetString("terminal.bold_text_bright_colors", "Auto");
			SettingsStore.SetBool("terminal.cursor_force_style", true);
			SettingsStore.SetBool("terminal.hide_mouse_while_typing", false);
			SettingsStore.SetBool("terminal.smooth_scrolling", false);
			SettingsStore.SetBool("terminal.scroll_with_wheel_click", false);
			var options = CommonSettings.ReadTerminalOptions();
			Assert.Equal("Block", options.CursorStyle);
			Assert.Equal(500, options.BlinkInterval);
			Assert.Equal(1.0, options.ScrollSpeedMultiplier);
			Assert.True(options.CopyOnSelection);
			Assert.Equal("Theme", options.SelectionForeground);
			Assert.Equal("Theme", options.SelectionBackground);
			Assert.True(options.PreferGeneratedTitles);
			Assert.Equal("Noto Color Emoji", options.IconFallbackFont);
			Assert.True(options.UseClearType);
			Assert.Equal(2.1, options.ClearTypeGamma);
			Assert.Equal(0.75, options.ClearTypeContrast);
			Assert.Equal("Auto", options.BoldTextBrightColors);
			Assert.True(options.ForceCursorStyle);
			Assert.False(options.HideMouseWhileTyping);
			Assert.False(options.SmoothScrolling);
			Assert.False(options.ScrollWithWheelClick);
		}
		finally
		{
			SettingsStore.SetString("terminal.selection_foreground", originalForeground);
			SettingsStore.SetString("terminal.selection_background", originalBackground);
			SettingsStore.SetString("terminal.icon_fallback_font", originalIconFallbackFont);
			SettingsStore.SetBool("terminal.prefer_generated_titles", originalPreferGeneratedTitles);
			SettingsStore.SetBool("terminal.use_cleartype", originalUseClearType);
			SettingsStore.SetDouble("terminal.cleartype_gamma", originalClearTypeGamma);
			SettingsStore.SetDouble("terminal.cleartype_contrast", originalClearTypeContrast);
			SettingsStore.SetString("terminal.bold_text_bright_colors", originalBoldBrightColors);
			SettingsStore.SetBool("terminal.cursor_force_style", originalForceCursorStyle);
			SettingsStore.SetBool("terminal.hide_mouse_while_typing", originalHideMouseWhileTyping);
			SettingsStore.SetBool("terminal.smooth_scrolling", originalSmoothScrolling);
			SettingsStore.SetBool("terminal.scroll_with_wheel_click", originalScrollWithWheelClick);
		}
	}

	[Fact]
	public void ReadTerminalOptions_includes_selection_color_overrides()
	{
		var originalForeground = SettingsStore.GetString("terminal.selection_foreground");
		var originalBackground = SettingsStore.GetString("terminal.selection_background");
		try
		{
			SettingsStore.SetString("terminal.selection_foreground", "#FFFFFF");
			SettingsStore.SetString("terminal.selection_background", "#60A5FA");
			var options = CommonSettings.ReadTerminalOptions();
			Assert.Equal("#FFFFFF", options.SelectionForeground);
			Assert.Equal("#60A5FA", options.SelectionBackground);
		}
		finally
		{
			SettingsStore.SetString("terminal.selection_foreground", originalForeground);
			SettingsStore.SetString("terminal.selection_background", originalBackground);
		}
	}

	[Theory]
	[InlineData("#60A5FA", 96, 165, 250)]
	[InlineData("60a5fa", 96, 165, 250)]
	[InlineData("#fff", 255, 255, 255)]
	public void TryParseHexRgb_accepts_shorthand_and_case(string input, byte r, byte g, byte b)
	{
		Assert.True(CommonSettings.TryParseHexRgb(input, out var rgb));
		Assert.Equal((r, g, b), rgb);
		Assert.Equal($"#{r:X2}{g:X2}{b:X2}", CommonSettings.NormalizeHexRgb(input));
	}

	[Theory]
	[InlineData("Theme")]
	[InlineData("#12")]
	[InlineData("#GGGGGG")]
	[InlineData("")]
	public void TryParseHexRgb_rejects_non_colors(string input)
	{
		Assert.False(CommonSettings.TryParseHexRgb(input, out _));
		Assert.Equal("Theme", CommonSettings.NormalizeHexRgb(input));
	}

	[Fact]
	public void Default_client_label_is_the_current_user_name()
	{
		var expected = string.IsNullOrWhiteSpace(Environment.UserName) ? "awaex" : Environment.UserName.Trim();
		Assert.Equal(expected, CommonSettings.DefaultClientLabel);
	}

	[Fact]
	public void SelectionColorCss_uses_theme_defaults_and_custom_hex()
	{
		Assert.Equal("var(--foreground)", CommonSettings.SelectionColorCss("Theme", true));
		Assert.Equal("rgba(96, 165, 250, 0.35)", CommonSettings.SelectionColorCss("Theme", false));
		Assert.Equal("#123456", CommonSettings.SelectionColorCss("#123456", false));
	}
}
