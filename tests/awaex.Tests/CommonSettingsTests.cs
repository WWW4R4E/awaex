using System;
using AwAUI.UI;
using awaex.Settings;
using Xunit;

namespace awaex.Tests;

/// <summary>Shared (platform-independent) settings application to UIRoot.</summary>
public sealed class CommonSettingsTests
{
	[Fact]
	public void Apply_sets_shared_css_variables_and_layout_attributes()
	{
		var root = new UIRoot();
		var el = root.RootElement;
		var originalScale = SettingsStore.GetDouble("interface.ui_scale_factor", 1.00);
		var originalBoomer = SettingsStore.GetBool("interface.boomer_mode", false);
		var originalHighlight = SettingsStore.GetString("interface.highlight_color", "System Accent");
		var originalPaneStyle = SettingsStore.GetString("interface.pane_style", "Compact");
		try
		{
			SettingsStore.SetBool("interface.boomer_mode", false);
			SettingsStore.SetDouble("interface.ui_scale_factor", 1.25);
			SettingsStore.SetString("interface.highlight_color", "Blue");
			SettingsStore.SetString("interface.pane_style", "Roomy");

			CommonSettings.Apply(root);

			Assert.Equal("1.25", el.GetStyleOverride(CommonSettings.VarUiScale));
			Assert.Equal("#3b82f6", el.GetStyleOverride(CommonSettings.VarPaneHighlightColor));
			Assert.Equal("true", el.GetAttributeOverride("data-awaex-settings"));
			Assert.Equal("Roomy", el.GetAttributeOverride("data-awaex-pane-style"));
			Assert.False(string.IsNullOrEmpty(el.GetStyleOverride(CommonSettings.VarAnimationDuration)));
		}
		finally
		{
			SettingsStore.SetDouble("interface.ui_scale_factor", originalScale);
			SettingsStore.SetBool("interface.boomer_mode", originalBoomer);
			SettingsStore.SetString("interface.highlight_color", originalHighlight);
			SettingsStore.SetString("interface.pane_style", originalPaneStyle);
			CommonSettings.Unregister(root);
		}
	}

	[Fact]
	public void Apply_derives_translucent_surface_colors_from_background_opacity()
	{
		var root = new UIRoot();
		var el = root.RootElement;
		var original = SettingsStore.GetDouble("themes.background_opacity", 0.70);
		var originalAppearance = SettingsStore.GetString("themes.appearance", "Auto");
		try
		{
			SettingsStore.SetString("themes.appearance", "Dark");
			SettingsStore.SetDouble("themes.background_opacity", 0.40);
			CommonSettings.Apply(root);
			Assert.Equal("0.4", el.GetStyleOverride(CommonSettings.VarBackgroundOpacity));
			Assert.Equal("rgba(10, 10, 16, 0.26)", el.GetStyleOverride(CommonSettings.VarRootBackground));
			Assert.Equal("rgba(18, 18, 24, 0.51)", el.GetStyleOverride(CommonSettings.VarMenuBackground));
			Assert.Equal("rgba(255, 255, 255, 0.26)", el.GetStyleOverride(CommonSettings.VarSurfaceBackgroundLight));
			Assert.Equal("rgba(10, 10, 16, 0.26)", el.GetStyleOverride(CommonSettings.VarSurfaceBackgroundDark));

			SettingsStore.SetDouble("themes.background_opacity", 0.80);
			CommonSettings.Apply(root);
			Assert.Equal("rgba(255, 255, 255, 0.52)", el.GetStyleOverride(CommonSettings.VarSurfaceBackgroundLight));
			Assert.Equal("rgba(10, 10, 16, 0.52)", el.GetStyleOverride(CommonSettings.VarSurfaceBackgroundDark));

			// Never fully transparent: alpha-0 surfaces can break DWM / screenshot capture.
			Assert.Equal(0.08, CommonSettings.SurfaceAlpha(0));
			Assert.Equal(0.65, CommonSettings.SurfaceAlpha(1));
		}
		finally
		{
			SettingsStore.SetString("themes.appearance", originalAppearance);
			SettingsStore.SetDouble("themes.background_opacity", original);
			CommonSettings.Unregister(root);
		}
	}

	[Fact]
	public void ApplyAll_reaches_every_registered_root()
	{
		var main = new UIRoot();
		var settings = new UIRoot();
		var original = SettingsStore.GetDouble("interface.padding_x", 10);
		try
		{
			CommonSettings.Register(main);
			CommonSettings.Register(settings);

			SettingsStore.SetDouble("interface.padding_x", 24);
			CommonSettings.ApplyAll();

			Assert.Equal("24px", main.RootElement.GetStyleOverride(CommonSettings.VarPanePaddingX));
			Assert.Equal("24px", settings.RootElement.GetStyleOverride(CommonSettings.VarPanePaddingX));

			CommonSettings.Unregister(settings);
			SettingsStore.SetDouble("interface.padding_x", 32);
			CommonSettings.ApplyAll();

			Assert.Equal("32px", main.RootElement.GetStyleOverride(CommonSettings.VarPanePaddingX));
			Assert.Equal("24px", settings.RootElement.GetStyleOverride(CommonSettings.VarPanePaddingX));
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
		var original = SettingsStore.GetString("themes.appearance", "Auto");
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
		var originalForeground = SettingsStore.GetString("terminal.selection_foreground", "Theme");
		var originalBackground = SettingsStore.GetString("terminal.selection_background", "Theme");
		try
		{
			SettingsStore.SetString("terminal.selection_foreground", "Theme");
			SettingsStore.SetString("terminal.selection_background", "Theme");
			var options = CommonSettings.ReadTerminalOptions();
			Assert.Equal("Block", options.CursorStyle);
			Assert.Equal(500, options.BlinkInterval);
			Assert.Equal(1.0, options.ScrollSpeedMultiplier);
			Assert.True(options.CopyOnSelection);
			Assert.Equal("Theme", options.SelectionForeground);
			Assert.Equal("Theme", options.SelectionBackground);
		}
		finally
		{
			SettingsStore.SetString("terminal.selection_foreground", originalForeground);
			SettingsStore.SetString("terminal.selection_background", originalBackground);
		}
	}

	[Fact]
	public void ReadTerminalOptions_includes_selection_color_overrides()
	{
		var originalForeground = SettingsStore.GetString("terminal.selection_foreground", "Theme");
		var originalBackground = SettingsStore.GetString("terminal.selection_background", "Theme");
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
