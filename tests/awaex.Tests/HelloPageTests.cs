using System;
using System.Linq;
using AwAUI.UI;
using awaex.Pages;
using awaex.Settings;
using Xunit;

namespace awaex.Tests;

/// <summary>First-run full-page onboarding and persisted completion flag.</summary>
public sealed class HelloPageTests
{
	[Fact]
	public void HelloPage_renders_welcome_step_without_modal_or_server_input()
	{
		var root = new UIRoot();
		root.Mount(new HelloPage());
		root.RunFrame();

		var text = root.RootElement.TextContent;
		Assert.Contains("Get Started with awaex", text);
		Assert.Contains("Continue →", text);
		Assert.Contains("Skip for now", text);
		Assert.DoesNotContain("Rex 服务器地址", text);
		Assert.DoesNotContain("连接已断开", text);
		Assert.NotNull(Find(root.RootElement, e => e.Classes.Contains("awaex-hello-page")));
	}

	[Fact]
	public void HelloPage_renders_customize_step_without_migration_or_integrations()
	{
		var root = new UIRoot();
		root.Mount(new HelloPage { InitialStep = 1 });
		root.RunFrame();

		var text = root.RootElement.TextContent;
		Assert.Contains("Customize the look and feel of awaex", text);
		Assert.Contains("Color scheme", text);
		Assert.Contains("Toolbar layout", text);
		Assert.Contains("Dark theme", text);
		Assert.Contains("Light theme", text);
		Assert.Contains("Default Dark", text);
		Assert.Contains("Default Light", text);
		Assert.DoesNotContain("Theme presets are not available yet", text);
		Assert.DoesNotContain("Migrate your config to Rex", text);
		Assert.DoesNotContain("Rex Agent Skill", text);
		Assert.Contains("Continue →", text);
	}

	[Fact]
	public void HelloPage_theme_options_match_the_settings_catalog()
	{
		var root = new UIRoot();
		root.Mount(new HelloPage { InitialStep = 1 });
		root.RunFrame();

		var text = root.RootElement.TextContent;
		foreach (var card in ThemePalette.Cards)
		{
			Assert.Contains(card.Name, text);
			Assert.NotNull(Find(root.RootElement, e => e.InlineStyle?.Contains(card.Background, StringComparison.OrdinalIgnoreCase) == true));
		}
	}

	[Fact]
	public void RexThemeCatalog_register_and_apply_capability_works_without_shipped_presets()
	{
		var previous = RexThemeCatalog.Selected;
		var notified = string.Empty;
		Action<string> handler = id => notified = id;
		RexThemeCatalog.Changed += handler;
		try
		{
			Assert.Empty(RexThemeCatalog.Available);
			RexThemeCatalog.Register([new AppThemeOption("test-dark", "Test Dark", true, "awaex-hello-preview-dark")]);
			Assert.True(RexThemeCatalog.Apply("test-dark"));
			Assert.Equal("test-dark", RexThemeCatalog.Selected);
			Assert.Equal("test-dark", notified);
			Assert.False(RexThemeCatalog.Apply("missing"));
		}
		finally
		{
			RexThemeCatalog.Changed -= handler;
			RexThemeCatalog.Register([]);
			SettingsStore.SetString("themes.selected", previous);
		}
	}

	[Fact]
	public void Onboarding_completion_flag_round_trips()
	{
		var wasCompleted = HelloPage.IsCompleted();
		try
		{
			HelloPage.MarkCompleted();
			Assert.True(HelloPage.IsCompleted());
		}
		finally
		{
			SettingsStore.SetBool(HelloPage.OnboardingCompletedKey, wasCompleted);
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
}
