using System;
using System.Linq;
using System.Reflection;
using AwAUI;
using AwAUI.Headless;
using AwAUI.Platform;
using AwAUI.Render;
using AwAUI.Text;
using AwAUI.UI;
using awaex.I18n;
using awaex.Pages;
using awaex.Settings;
using Xunit;

namespace awaex.Tests;

/// <summary>Full-text search over all settings rows and the settings window results view.</summary>
public sealed class SettingsSearchTests
{
	[Fact]
	public void Catalog_covers_every_settings_category_and_commands()
	{
		Assert.True(SettingsSearchCatalog.Entries.Count >= 150);
		foreach (var category in SettingsIcons.Categories)
			if (SettingsVisibility.IsVisible(category.Id))
				Assert.Contains(SettingsSearchCatalog.Entries, e => e.CategoryId == category.Id);
		Assert.Contains(SettingsSearchCatalog.Entries, e => e.CategoryId == "shortcuts" && e.Id.StartsWith("shortcuts.commands."));
	}

	[Fact]
	public void Hidden_plugins_category_is_excluded_from_nav_and_search()
	{
		Assert.False(SettingsIcons.IsCategoryVisible("plugins"));
		Assert.DoesNotContain(SettingsIcons.Categories, c => c.Id == "plugins" && SettingsIcons.IsCategoryVisible(c.Id));
		Assert.DoesNotContain(SettingsSearchCatalog.Search("plugins"), e => e.CategoryId == "plugins");
		Assert.DoesNotContain(SettingsSearchCatalog.Search("init.lua"), e => e.CategoryId == "plugins");
	}

	[Fact]
	public void Search_finds_setting_labels_case_insensitively()
	{
		var hits = SettingsSearchCatalog.Search("font");
		Assert.Contains(hits, e => e.Label == "Terminal font family");
		Assert.Contains(hits, e => e.Label == "UI Font Family");
		Assert.Contains(hits, e => e.Label == "Font size");
		Assert.Contains(hits, e => e.Label == "Font weight");
	}

	[Fact]
	public void Search_supports_chinese_keywords()
	{
		Assert.Contains(SettingsSearchCatalog.Search("字体"), e => e.Label == "Terminal font family");
		Assert.Contains(SettingsSearchCatalog.Search("透明"), e => e.Label == "Use Transparent Background");
		Assert.Contains(SettingsSearchCatalog.Search("标题栏"), e => e.Label == "Titlebar Mode");
		Assert.Contains(SettingsSearchCatalog.Search("快捷键"), e => e.CategoryId == "shortcuts");
		Assert.Contains(SettingsSearchCatalog.Search("选择颜色"), e => e.Id == "terminal.selection-colors.selection_foreground");
		Assert.Contains(SettingsSearchCatalog.Search("选择颜色"), e => e.Id == "terminal.selection-colors.selection_background");
	}

	[Fact]
	public void Search_finds_selection_colors_rows()
	{
		var hits = SettingsSearchCatalog.Search("Selection Colors");
		Assert.Contains(hits, e => e.Label == "Selection Foreground" && e.Id == "terminal.selection-colors.selection_foreground");
		Assert.Contains(hits, e => e.Label == "Selection Background" && e.Id == "terminal.selection-colors.selection_background");
	}

	[Fact]
	public void Search_ranks_exact_match_first_and_handles_multiple_tokens()
	{
		var hits = SettingsSearchCatalog.Search("Window Backdrop");
		Assert.Equal("Window Backdrop", hits[0].Label);
		Assert.Contains(SettingsSearchCatalog.Search("terminal font"), e => e.Label == "Terminal font family");
		Assert.Empty(SettingsSearchCatalog.Search("zzz-no-such-setting"));
	}

	[Fact]
	public void SettingsPage_shows_matching_results_and_opens_target_category()
	{
		var page = new SettingsPage();
		var root = new UIRoot();
		root.Mount(page);
		root.RunFrame();

		var prop = typeof(SettingsPage).GetProperty("SettingsSearch",
			BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
		Assert.NotNull(prop);
		prop!.SetValue(page, "透明");
		root.RunFrame();

		var text = root.RootElement.TextContent;
		Assert.Contains("Search results", text);
		Assert.Contains("Use Transparent Background", text);
		Assert.Contains("Use Transparent Terminal Background", text);
		Assert.DoesNotContain("Installed Version", text);

		prop.SetValue(page, string.Empty);
		root.RunFrame();
		Assert.DoesNotContain("Search results", root.RootElement.TextContent);
		Assert.Contains("Installation", root.RootElement.TextContent);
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

	[Fact]
	public void Opening_result_scrolls_to_and_highlights_target_row()
	{
		var platform = new HeadlessPlatform();
		var options = new WindowOptions { Size = new Size(900, 700) };
		var window = (HeadlessWindow)platform.CreateWindow(options);
		using var host = new UIHost(window, new SoftwareRenderBackend(),
			new DefaultTextEngine(new FontCollection()),
			platform.Dispatcher, platform.HeadlessSettings, options);
		window.Show();
		var page = new SettingsPage();
		host.Mount(page);
		host.RunFrame();

		var entry = SettingsSearchCatalog.Entries.First(e =>
			e.Id == "terminal.advanced.use_transparent_terminal_background");
		var open = typeof(SettingsPage).GetMethod("OpenResult",
			BindingFlags.Instance | BindingFlags.NonPublic);
		Assert.NotNull(open);
		open!.Invoke(page, new object[] { entry });
		host.RunFrame();
		host.RunFrame();

		var target = Find(host.Root.RootElement, e =>
			e.GetAttribute("data-setting-id") == entry.Id);
		Assert.NotNull(target);
		Assert.Equal("true", target!.GetAttributeOverride("data-settings-focus"));
		var scroller = target.GetScrollContainer();
		Assert.NotNull(scroller);
		Assert.True(scroller!.OffsetY > 0, $"expected the settings page to scroll, offset={scroller.OffsetY}");
	}

	[Fact]
	public void Every_visible_search_entry_maps_to_a_settings_row()
	{
		var page = new SettingsPage();
		var root = new UIRoot();
		root.Mount(page);
		root.RunFrame();
		var open = typeof(SettingsPage).GetMethod("OpenResult",
			BindingFlags.Instance | BindingFlags.NonPublic);
		Assert.NotNull(open);

		foreach (var entry in SettingsSearchCatalog.Entries.Where(e =>
			SettingsVisibility.IsVisible(e.Id) && SettingsIcons.IsCategoryVisible(e.CategoryId)))
		{
			open!.Invoke(page, new object[] { entry });
			root.RunFrame();
			root.RunFrame();
			var target = Find(root.RootElement, e =>
				e.GetAttribute("data-setting-id") == entry.Id);
			Assert.True(target is not null, $"{entry.Id} ({entry.Label}) has no data-setting-id row");
		}
	}

	[Fact]
	public void Search_results_are_translated_in_chinese()
	{
		string saved = SettingsStore.GetString(LanguageService.SettingsKey, string.Empty);
		var previousCulture = System.Globalization.CultureInfo.CurrentUICulture;
		try
		{
			LanguageService.SetLanguage("zh-CN");
			var page = new SettingsPage();
			var root = new UIRoot();
			root.Mount(page);
			root.RunFrame();

			var prop = typeof(SettingsPage).GetProperty("SettingsSearch",
				BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
			Assert.NotNull(prop);
			prop!.SetValue(page, "字体");
			root.RunFrame();

			var text = root.RootElement.TextContent;
			Assert.Contains("终端字体", text);
			Assert.DoesNotContain("Terminal font family", text);
			Assert.Contains("排版", text);
			Assert.Contains("搜索结果", text);
		}
		finally
		{
			SettingsStore.SetString(LanguageService.SettingsKey, saved);
			System.Globalization.CultureInfo.CurrentUICulture = previousCulture;
		}
	}

	[Fact]
	public void Context_menu_copy_uses_literal_text_translations()
	{
		Assert.Equal("复制", LanguageService.Translate("Copy", "zh-CN"));
		Assert.Equal("粘贴", LanguageService.Translate("Paste", "zh-CN"));
		Assert.Equal("全选分屏内容", LanguageService.Translate("Select All in Pane", "zh-CN"));
		Assert.Equal("查找…", LanguageService.Translate("Find…", "zh-CN"));
		Assert.Equal("清空终端", LanguageService.Translate("Clear Terminal", "zh-CN"));
		Assert.Equal("重置终端", LanguageService.Translate("Reset Terminal", "zh-CN"));
	}

	[Fact]
	public void Typing_in_search_input_updates_results()
	{
		var root = new UIRoot();
		root.Mount(new SettingsPage());
		root.RunFrame();

		var input = Find(root.RootElement, e => e.Tag == "input" &&
			e.GetAttribute("placeholder") == "Search Settings");
		Assert.NotNull(input);
		Assert.True(root.FocusManager.Focus(input!));
		root.Input.DispatchTextInput("font");
		root.RunFrame();

		Assert.Contains("Search results", root.RootElement.TextContent);
		Assert.Contains("Terminal font family", root.RootElement.TextContent);
		Assert.Contains("UI Font Family", root.RootElement.TextContent);
	}

	[Fact]
	public void Search_finds_sidebar_text_size_by_chinese_label()
	{
		string saved = SettingsStore.GetString(LanguageService.SettingsKey, string.Empty);
		var previousCulture = System.Globalization.CultureInfo.CurrentUICulture;
		try
		{
			LanguageService.SetLanguage("zh-CN");
			var hits = SettingsSearchCatalog.Search("侧栏文字大小");
			Assert.Contains(hits, e => e.Id == "interface.window.sidebar_text_size");
			Assert.Equal("interface.window.sidebar_text_size", hits[0].Id);
			Assert.Contains(SettingsSearchCatalog.Search("侧栏"),
				e => e.Id == "interface.window.sidebar_text_size");
		}
		finally
		{
			SettingsStore.SetString(LanguageService.SettingsKey, saved);
			System.Globalization.CultureInfo.CurrentUICulture = previousCulture;
		}
	}
}
