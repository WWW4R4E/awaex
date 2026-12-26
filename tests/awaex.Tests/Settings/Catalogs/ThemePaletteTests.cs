using System;
using System.Linq;
using AwAUI.UI;
using awaex.Settings;
using awaex.Settings.Catalogs;
using Xunit;

namespace awaex.Tests;

public sealed class ThemePaletteTests
{
	[Fact]
	public void Theme_cards_cover_dark_and_light_base16_schemes()
	{
		Assert.NotEmpty(ThemePalette.DarkCards);
		Assert.NotEmpty(ThemePalette.LightCards);
		Assert.All(ThemePalette.DarkCards, c => Assert.True(c.IsDark));
		Assert.All(ThemePalette.LightCards, c => Assert.False(c.IsDark));
		Assert.True(ThemePalette.IsDarkTheme("midnight")); // legacy alias
		Assert.False(ThemePalette.IsDarkTheme("buttercream-diner")); // legacy alias
		Assert.Equal("tokyo-night-dark", ThemePalette.Card("midnight")!.Id);
	}

	[Fact]
	public void Card_preview_colors_match_applied_theme_tokens()
	{
		var root = new UIRoot();
		var el = root.RootElement;
		var previous = Snapshot();
		var previousPlatform = SettingsStore.Platform;
		try
		{
			SettingsStore.Platform = null;
			SettingsStore.SetBool("themes.use_system_accent_color", false);
			SettingsStore.SetString(ThemePalette.KeyAccentDark, ThemePalette.AccentAutoValue);
			SettingsStore.SetString(ThemePalette.KeyAccentLight, ThemePalette.AccentAutoValue);

			foreach (var card in ThemePalette.Cards)
			{
				SettingsStore.SetString("themes.appearance", card.IsDark ? "Dark" : "Light");
				SettingsStore.SetString(card.IsDark ? ThemePalette.KeyDarkTheme : ThemePalette.KeyLightTheme, card.Id);
				ThemePalette.Apply(root);

				Assert.Equal(card.Id, el.GetAttributeOverride(ThemePalette.AttrThemeId));
				Assert.Equal(card.Background, el.GetStyleOverride("--background"));
				Assert.Equal(card.Primary, el.GetStyleOverride("--primary"));
				Assert.Equal(card.Primary, el.GetStyleOverride("--ring"));
				Assert.Equal(card.Primary, ThemePalette.ThemeAccentCss(card.Id));
				Assert.Contains(card.Primary, card.AccentStyle);
			}
		}
		finally
		{
			SettingsStore.Platform = previousPlatform;
			Restore(previous);
			CommonSettings.Unregister(root);
		}
	}

	[Fact]
	public void Apply_tints_root_background_from_the_selected_theme()
	{
		var root = new UIRoot();
		var previous = Snapshot();
		var previousPlatform = SettingsStore.Platform;
		try
		{
			SettingsStore.Platform = null;
			SettingsStore.SetString("themes.appearance", "Dark");
			SettingsStore.SetString(ThemePalette.KeyDarkTheme, "nord");
			ThemePalette.Apply(root);
			var nord = root.RootElement.GetStyleOverride(ThemePalette.VarTintRgb);

			SettingsStore.SetString(ThemePalette.KeyDarkTheme, "dracula");
			ThemePalette.Apply(root);
			var dracula = root.RootElement.GetStyleOverride(ThemePalette.VarTintRgb);

			Assert.False(string.IsNullOrEmpty(nord));
			Assert.False(string.IsNullOrEmpty(dracula));
			Assert.NotEqual(nord, dracula);
		}
		finally
		{
			SettingsStore.Platform = previousPlatform;
			Restore(previous);
		}
	}

	[Fact]
	public void Apply_sets_theme_id_dark_attribute_and_opacity()
	{
		var root = new UIRoot();
		var el = root.RootElement;
		var previous = Snapshot();
		var previousPlatform = SettingsStore.Platform;
		try
		{
			SettingsStore.Platform = null;
			SettingsStore.SetString(ThemePalette.KeyDarkTheme, "nord");
			SettingsStore.SetString("themes.appearance", "Dark");
			SettingsStore.SetDouble("themes.background_opacity", 0.45);
			SettingsStore.SetBool("themes.use_system_accent_color", false);
			SettingsStore.SetString(ThemePalette.KeyAccentDark, ThemePalette.AccentAutoValue);
			SettingsStore.SetString(ThemePalette.KeyAccentLight, ThemePalette.AccentAutoValue);
			SettingsStore.SetBool("themes.adaptive_color_palette", true);
			SettingsStore.SetBool("themes.tint_with_theme", true);

			ThemePalette.Apply(root);

			Assert.Equal("nord", el.GetAttributeOverride(ThemePalette.AttrThemeId));
			Assert.Equal("dark", el.GetAttributeOverride("data-aw-theme"));
			Assert.Equal("#88C0D0", el.GetStyleOverride("--primary"));
			Assert.Equal("0.45", el.GetStyleOverride(ThemePalette.VarBackgroundOpacity));
			Assert.Equal("true", el.GetAttributeOverride(ThemePalette.AttrTint));
			Assert.Equal("true", el.GetAttributeOverride(ThemePalette.AttrAdaptive));
			Assert.Equal("false", el.GetAttributeOverride(ThemePalette.AttrSystemAccent));
			Assert.False(string.IsNullOrEmpty(el.GetStyleOverride(ThemePalette.VarTintRgb)));
		}
		finally
		{
			SettingsStore.Platform = previousPlatform;
			Restore(previous);
			CommonSettings.Unregister(root);
		}
	}

	[Fact]
	public void Apply_changes_tokens_for_light_and_dark_cards()
	{
		var root = new UIRoot();
		var el = root.RootElement;
		var previous = Snapshot();
		var previousPlatform = SettingsStore.Platform;
		try
		{
			SettingsStore.Platform = null;
			SettingsStore.SetBool("themes.use_system_accent_color", false);
			SettingsStore.SetString(ThemePalette.KeyAccentDark, ThemePalette.AccentAutoValue);
			SettingsStore.SetString(ThemePalette.KeyAccentLight, ThemePalette.AccentAutoValue);

			SettingsStore.SetString(ThemePalette.KeyDarkTheme, "dracula");
			SettingsStore.SetString("themes.appearance", "Dark");
			ThemePalette.Apply(root);
			Assert.Equal("dracula", el.GetAttributeOverride(ThemePalette.AttrThemeId));
			Assert.Equal("dark", el.GetAttributeOverride("data-aw-theme"));
			Assert.Equal("#BD93F9", el.GetStyleOverride("--primary"));

			SettingsStore.SetString(ThemePalette.KeyLightTheme, "buttercream-diner");
			SettingsStore.SetString("themes.appearance", "Light");
			ThemePalette.Apply(root);
			Assert.Equal("flexoki-light", el.GetAttributeOverride(ThemePalette.AttrThemeId));
			Assert.Null(el.GetAttributeOverride("data-aw-theme"));
			Assert.Equal(ThemePalette.ThemeAccentCss("flexoki-light"), el.GetStyleOverride("--primary"));
		}
		finally
		{
			SettingsStore.Platform = previousPlatform;
			Restore(previous);
			CommonSettings.Unregister(root);
		}
	}

	[Fact]
	public void Apply_tolerates_null_root_and_unknown_theme_id()
	{
		var root = new UIRoot();
		var previous = Snapshot();
		var previousPlatform = SettingsStore.Platform;
		try
		{
			SettingsStore.Platform = null;
			ThemePalette.Apply(null);
			SettingsStore.SetString("themes.appearance", "Dark");
			SettingsStore.SetString(ThemePalette.KeyDarkTheme, "not-a-real-theme");
			Assert.False(ThemePalette.Select("not-a-real-theme"));
			ThemePalette.Apply(root);
			Assert.Equal("default-dark", root.RootElement.GetAttributeOverride(ThemePalette.AttrThemeId));
		}
		finally
		{
			SettingsStore.Platform = previousPlatform;
			Restore(previous);
			CommonSettings.Unregister(root);
		}
	}

	[Fact]
	public void Status_colors_follow_theme_hue_instead_of_base16_slots()
	{
		// Rosé Pine 的 Base08 是粉色、Base0B 是暗青：error 取粉色，done 没有绿可挑就回落默认。
		var rose = Base16Schemes.All.First(s => s.Id == "rose-pine");
		Assert.Equal("#EB6F92", ThemePalette.PickStatusColor(rose.Colors, rose.Base00, ThemePalette.HueStatusError));
		Assert.Null(ThemePalette.PickStatusColor(rose.Colors, rose.Base00, ThemePalette.HueStatusDone));

		// Tokyo Night 的 Base08 是淡紫、红色在 Base0F：按色相取到 Base0F，而不是槽位上的淡紫。
		var tokyo = Base16Schemes.All.First(s => s.Id == "tokyo-night-dark");
		Assert.Equal("#F7768E", ThemePalette.PickStatusColor(tokyo.Colors, tokyo.Base00, ThemePalette.HueStatusError));
	}

	[Fact]
	public void Select_configures_light_and_dark_independently_of_appearance()
	{
		var previous = Snapshot();
		var previousPlatform = SettingsStore.Platform;
		try
		{
			SettingsStore.Platform = null;
			SettingsStore.SetString("themes.appearance", "Auto");
			SettingsStore.SetString(ThemePalette.KeyDarkTheme, "default-dark");
			SettingsStore.SetString(ThemePalette.KeyLightTheme, "default-light");

			Assert.True(ThemePalette.Select("nord"));
			Assert.Equal("nord", SettingsStore.GetString(ThemePalette.KeyDarkTheme));
			Assert.Equal("default-light", SettingsStore.GetString(ThemePalette.KeyLightTheme));
			Assert.Equal("Auto", SettingsStore.GetString(ThemePalette.KeyAppearance));

			Assert.True(ThemePalette.Select("one-light"));
			Assert.Equal("one-light", SettingsStore.GetString(ThemePalette.KeyLightTheme));
			Assert.Equal("nord", SettingsStore.GetString(ThemePalette.KeyDarkTheme));
			Assert.Equal("Auto", SettingsStore.GetString(ThemePalette.KeyAppearance));

			ThemePalette.SetAppearance("Dark");
			Assert.Equal("nord", ThemePalette.Effective());
			ThemePalette.SetAppearance("Light");
			Assert.Equal("one-light", ThemePalette.Effective());
			ThemePalette.SetAppearance("Auto");
			Assert.Equal("nord", ThemePalette.ForMode(true));
			Assert.Equal("one-light", ThemePalette.ForMode(false));
		}
		finally
		{
			SettingsStore.Platform = previousPlatform;
			Restore(previous);
		}
	}

	[Fact]
	public void ForMode_migrates_legacy_single_theme_selection()
	{
		var previous = Snapshot();
		var previousPlatform = SettingsStore.Platform;
		try
		{
			SettingsStore.Platform = null;
			SettingsStore.SetString(ThemePalette.KeyDarkTheme, string.Empty);
			SettingsStore.SetString(ThemePalette.KeyLightTheme, string.Empty);
			SettingsStore.SetString("themes.selected", "dracula");

			Assert.Equal("dracula", ThemePalette.ForMode(true));
			Assert.Equal("default-light", ThemePalette.ForMode(false));
		}
		finally
		{
			SettingsStore.Platform = previousPlatform;
			Restore(previous);
		}
	}

	static (string Selected, string Appearance, string DarkTheme, string LightTheme,
		double Opacity, bool SystemAccent, bool Adaptive, bool Tint) Snapshot()
		=> (
			SettingsStore.GetString("themes.selected"),
			SettingsStore.GetString("themes.appearance"),
			SettingsStore.GetString(ThemePalette.KeyDarkTheme),
			SettingsStore.GetString(ThemePalette.KeyLightTheme),
			SettingsStore.GetDouble("themes.background_opacity"),
			SettingsStore.GetBool("themes.use_system_accent_color"),
			SettingsStore.GetBool("themes.adaptive_color_palette"),
			SettingsStore.GetBool("themes.tint_with_theme"));

	static void Restore((string Selected, string Appearance, string DarkTheme, string LightTheme,
		double Opacity, bool SystemAccent, bool Adaptive, bool Tint) s)
	{
		SettingsStore.SetString("themes.selected", s.Selected);
		SettingsStore.SetString("themes.appearance", s.Appearance);
		SettingsStore.SetString(ThemePalette.KeyDarkTheme, s.DarkTheme);
		SettingsStore.SetString(ThemePalette.KeyLightTheme, s.LightTheme);
		SettingsStore.SetDouble("themes.background_opacity", s.Opacity);
		SettingsStore.SetBool("themes.use_system_accent_color", s.SystemAccent);
		SettingsStore.SetBool("themes.adaptive_color_palette", s.Adaptive);
		SettingsStore.SetBool("themes.tint_with_theme", s.Tint);
	}
}
