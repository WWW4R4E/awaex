using System;
using System.Collections.Generic;
using System.Linq;
using AwAUI.Platform;
using AwAUI.UI;
using awaex.Pages;
using awaex.Settings;
using Xunit;

namespace awaex.Tests;

/// <summary>Extended title bar and system backdrop wiring.</summary>
public sealed class WindowAppearanceTests
{
	[Theory]
	[InlineData("Mica", WindowBackdrop.Mica)]
	[InlineData("MicaAlt", WindowBackdrop.MicaAlt)]
	[InlineData("Acrylic", WindowBackdrop.Acrylic)]
	[InlineData("Glass", WindowBackdrop.Glass)]
	[InlineData("Auto", WindowBackdrop.Auto)]
	[InlineData("None", WindowBackdrop.None)]
	[InlineData("Solid", WindowBackdrop.None)]
	public void BackdropFromSetting_maps_settings_values(string value, WindowBackdrop expected)
		=> Assert.Equal(expected, WindowAppearance.BackdropFromSetting(value));

	[Fact]
	public void Configure_uses_extended_client_area_and_system_backdrop()
	{
		var original = SettingsStore.GetString("themes.window_backdrop", WindowAppearance.DefaultBackdrop);
		try
		{
			SettingsStore.SetString("themes.window_backdrop", "Acrylic");
			var options = new WindowOptions();
			WindowAppearance.Configure(options);

			Assert.Equal(WindowDecorations.ExtendClientArea, options.Decorations);
			Assert.Equal(WindowBackdrop.Acrylic, options.Backdrop);
			Assert.Equal(WindowCornerPreference.Round, options.CornerPreference);
			Assert.True(options.TransparentBackground);
			Assert.True(options.MinWidth <= 330);
		}
		finally
		{
			SettingsStore.SetString("themes.window_backdrop", original);
		}
	}

	[Theory]
	[InlineData("Light", WindowTheme.Light)]
	[InlineData("Dark", WindowTheme.Dark)]
	public void Configure_syncs_native_theme_with_effective_appearance(string appearance, WindowTheme expected)
	{
		var original = SettingsStore.GetString("themes.appearance", "Auto");
		try
		{
			SettingsStore.SetString("themes.appearance", appearance);
			var options = new WindowOptions();
			WindowAppearance.Configure(options);

			Assert.Equal(expected, options.Theme);
		}
		finally
		{
			SettingsStore.SetString("themes.appearance", original);
		}
	}

	[Theory]
	[InlineData("Mica", true)]
	[InlineData("Acrylic", true)]
	[InlineData("None", false)]
	[InlineData("Solid", false)]
	public void HasSystemBackdrop_reflects_setting(string value, bool expected)
	{
		var originalBackdrop = SettingsStore.GetString("themes.window_backdrop", WindowAppearance.DefaultBackdrop);
		var originalTransparent = SettingsStore.GetBool("themes.use_transparent_background", true);
		try
		{
			SettingsStore.SetBool("themes.use_transparent_background", false);
			SettingsStore.SetString("themes.window_backdrop", value);
			Assert.Equal(expected, WindowAppearance.HasSystemBackdrop);
			Assert.Equal(expected, WindowAppearance.TransparentRoot);
		}
		finally
		{
			SettingsStore.SetString("themes.window_backdrop", originalBackdrop);
			SettingsStore.SetBool("themes.use_transparent_background", originalTransparent);
		}
	}

	static Element? Find(Element element, Func<Element, bool> predicate)
	{
		if (predicate(element)) return element;
		foreach (var child in element.ElementChildren)
		{
			var found = Find(child, predicate);
			if (found is not null) return found;
		}
		return null;
	}

	static bool HasRegion(Element root, string region) =>
		Find(root, e => e.Attributes.Any(a => a.Key == "data-window-region" && a.Value == region)) is not null;

	[Fact]
	public void AppTitleBar_renders_native_caption_regions()
	{
		var root = new UIRoot();
		root.Mount(new AppTitleBar { Mode = "Expanded", Title = "pwsh ~\\Desktop\\awaex - Rex" });
		root.RunFrame();

		var text = root.RootElement.TextContent;
		Assert.Contains("pwsh ~\\Desktop\\awaex - Rex", text);
		Assert.True(HasRegion(root.RootElement, "caption"));
		Assert.True(HasRegion(root.RootElement, "sysmenu"));
		Assert.True(HasRegion(root.RootElement, "minimize"));
		Assert.True(HasRegion(root.RootElement, "maximize"));
		Assert.True(HasRegion(root.RootElement, "close"));
		if (OperatingSystem.IsWindows())
		{
			Assert.Contains("\uE921", root.RootElement.TextContent); // ChromeMinimize
			Assert.Contains("\uE8BB", root.RootElement.TextContent); // ChromeClose
		}
	}

	[Fact]
	public void AppTitleBar_hides_caption_buttons_when_disabled_and_title_when_hidden()
	{
		var root = new UIRoot();
		root.Mount(new AppTitleBar { ShowControls = false, Mode = "Hidden" });
		root.RunFrame();

		Assert.False(HasRegion(root.RootElement, "minimize"));
		Assert.False(HasRegion(root.RootElement, "close"));
		Assert.DoesNotContain("awaex · Rex", root.RootElement.TextContent);
	}

	[Fact]
	public void AppTitleBar_default_mode_hides_expanded_title()
	{
		var root = new UIRoot();
		root.Mount(new AppTitleBar { Title = "pwsh ~\\Desktop\\awaex - Rex" });
		root.RunFrame();

		Assert.True(HasRegion(root.RootElement, "sysmenu"));
		Assert.True(HasRegion(root.RootElement, "maximize"));
		Assert.DoesNotContain("pwsh ~\\Desktop\\awaex - Rex", root.RootElement.TextContent);
		Assert.NotNull(Find(root.RootElement, e => e.Classes.Contains("awaex-titlebar-palette")));
	}

	[Fact]
	public void MainPage_mounts_extended_title_bar()
	{
		var root = new UIRoot();
		root.Mount(new MainPage());
		root.RunFrame();

		Assert.True(HasRegion(root.RootElement, "caption"));
		Assert.Contains("flex-col", root.RootElement.ElementChildren.First().Classes);
		Assert.NotNull(Find(root.RootElement, e => e.Classes.Contains("awaex-titlebar")));
		Assert.Null(Find(root.RootElement, e => e.Classes.Contains("awaex-topbar"))); // no duplicate toolbar
		Assert.NotNull(Find(root.RootElement, e => e.Classes.Contains("awaex-terminal-host")));
	}
}
