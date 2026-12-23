using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using AwAUI;
using AwAUI.UI;
using awaex.I18n;
using awaex.Pages;
using awaex.Settings;
using Xunit;

namespace awaex.Tests;

/// <summary>Display language catalog, persistence, reactive refresh and UI entry points.</summary>
public sealed class LanguageServiceTests
{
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

	static void SetSettingsCategory(SettingsPage page, string category)
	{
		var prop = typeof(SettingsPage).GetProperty("SettingsCategory",
			BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
		Assert.NotNull(prop);
		prop!.SetValue(page, category);
	}

	[Fact]
	public void Catalogs_cover_all_supported_languages_with_fallback()
	{
		Assert.Equal("Get Started with awaex", LanguageService.T("hello.title", "en"));
		Assert.Equal("开始使用 awaex", LanguageService.T("hello.title", "zh-CN"));
		Assert.Equal("Display Language", LanguageService.T("settings.language.display", "en"));
		Assert.Equal("界面语言", LanguageService.T("settings.language.display", "zh-CN"));
		Assert.Equal("Server", LanguageService.T("settings.category.server", "en"));
		Assert.Equal("服务器", LanguageService.T("settings.category.server", "zh-CN"));
		Assert.Equal("missing.key", LanguageService.T("missing.key", "zh-CN"));
		Assert.Equal("Get Started with awaex", LanguageService.T("hello.title", "fr-FR"));
		Assert.Equal("Search results: 3 for “foo”",
			string.Format(CultureInfo.InvariantCulture,
				LanguageService.T("settings.window.searchResults", "en"), 3, "foo"));
		foreach (var key in LocalizedStrings.SimplifiedChinese.Keys)
			Assert.True(LocalizedStrings.English.ContainsKey(key), "orphan zh-CN key: " + key);
	}

	[Fact]
	public void All_theme_cards_translate_to_chinese_without_truncation_ellipsis()
	{
		foreach (var card in ThemePalette.Cards)
		{
			Assert.DoesNotContain("…", card.Name);
			var zh = LanguageService.Translate(card.Name, "zh-CN");
			Assert.NotEqual(card.Name, zh);
			Assert.DoesNotContain("…", zh);
		}
		foreach (var key in LocalizedStrings.SimplifiedChinese.Keys.Where(k => k.StartsWith("hello.", StringComparison.Ordinal)))
			Assert.True(LocalizedStrings.English.ContainsKey(key), "orphan zh-CN hello key: " + key);
	}

	[Fact]
	public void DetectSystemLanguage_maps_chinese_and_other_cultures()
	{
		var previous = CultureInfo.CurrentUICulture;
		try
		{
			CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("zh-CN");
			Assert.Equal("zh-CN", LanguageService.DetectSystemLanguage());
			CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("zh-TW");
			Assert.Equal("zh-CN", LanguageService.DetectSystemLanguage());
			CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
			Assert.Equal("en", LanguageService.DetectSystemLanguage());
		}
		finally
		{
			CultureInfo.CurrentUICulture = previous;
		}
	}

	[Fact]
	public void SetLanguage_persists_updates_culture_and_notifies()
	{
		string saved = SettingsStore.GetString(LanguageService.SettingsKey, string.Empty);
		var previousCulture = CultureInfo.CurrentUICulture;
		var notified = new List<string>();
		Action<string> handler = id => notified.Add(id);
		LanguageService.Changed += handler;
		try
		{
			LanguageService.SetLanguage("zh-CN");
			Assert.Equal("zh-CN", LanguageService.Current);
			Assert.Equal("zh-CN", SettingsStore.GetString(LanguageService.SettingsKey, string.Empty));
			Assert.Equal("开始使用 awaex", LanguageService.T("hello.title"));
			Assert.Equal("搜索结果：3 条，“foo”",
				LanguageService.Format("settings.window.searchResults", 3, "foo"));
			Assert.Contains("zh-CN", notified);

			LanguageService.SetLanguage("unsupported");
			Assert.Equal("zh-CN", LanguageService.Current);
		}
		finally
		{
			LanguageService.Changed -= handler;
			SettingsStore.SetString(LanguageService.SettingsKey, saved);
			CultureInfo.CurrentUICulture = previousCulture;
		}
	}

	[Fact]
	public void HelloPage_offers_language_selector_at_start_and_switches_locale()
	{
		string saved = SettingsStore.GetString(LanguageService.SettingsKey, string.Empty);
		var previousCulture = CultureInfo.CurrentUICulture;
		try
		{
			LanguageService.SetLanguage("en");
			var root = new UIRoot();
			root.Mount(new HelloPage());
			root.RunFrame();

			var text = root.RootElement.TextContent;
			Assert.Contains("Language", text);
			Assert.Contains("Get Started with awaex", text);
			Assert.NotNull(Find(root.RootElement, e => e.Id == "hello-language-en"));
			Assert.NotNull(Find(root.RootElement, e => e.Id == "hello-language-zh-CN"));

			LanguageService.SetLanguage("zh-CN");
			root.RunFrame();

			text = root.RootElement.TextContent;
			Assert.Contains("开始使用 awaex", text);
			Assert.Contains("语言", text);
			Assert.Contains("继续 →", text);
			Assert.Contains("暂时跳过", text);
			var active = Find(root.RootElement, e => e.Id == "hello-language-zh-CN");
			Assert.NotNull(active);
			Assert.Contains("awaex-hello-language-option-active", active!.Classes);
		}
		finally
		{
			SettingsStore.SetString(LanguageService.SettingsKey, saved);
			CultureInfo.CurrentUICulture = previousCulture;
		}
	}

	[Fact]
	public void Settings_language_category_renders_and_switches_locale()
	{
		string saved = SettingsStore.GetString(LanguageService.SettingsKey, string.Empty);
		var previousCulture = CultureInfo.CurrentUICulture;
		try
		{
			LanguageService.SetLanguage("en");
			var page = new SettingsPage();
			var root = new UIRoot();
			root.Mount(page);
			root.RunFrame();

			Assert.Contains("Language", root.RootElement.TextContent);
			Assert.Contains("Display Language", SettingsSearchCatalog.Search("language").Select(e => e.Label).ToArray());
			Assert.Contains(SettingsSearchCatalog.Search("语言"), e => e.CategoryId == "language");

			SetSettingsCategory(page, "language");
			root.RunFrame();
			Assert.Contains("Display Language", root.RootElement.TextContent);
			Assert.Contains("Detected system language", root.RootElement.TextContent);

			LanguageService.SetLanguage("zh-CN");
			root.RunFrame();

			var text = root.RootElement.TextContent;
			Assert.Contains("界面语言", text);
			Assert.Contains("检测到的系统语言", text);
			Assert.Contains("语言", text);
		}
		finally
		{
			SettingsStore.SetString(LanguageService.SettingsKey, saved);
			CultureInfo.CurrentUICulture = previousCulture;
		}
	}

	static Component CreateSettingsDetailPage(string key) => key switch
	{
		"general" => new GeneralSettings(),
		"interface-window" => new InterfaceWindowSettings(),
		"interface-pane" => new InterfacePaneSettings(),
		"interface-app" => new InterfaceAppSettings(),
		"themes" => new ThemesSettings(),
		"terminal-typography" => new TerminalTypographySettings(),
		"terminal-behavior" => new TerminalBehaviorSettings(),
		"shortcuts" => new ShortcutsSettings(),
		"notifications" => new NotificationsSettings(),
		"plugins" => new PluginsSettings(),
		"remote-hosts" => new RemoteHostsSettings(),
		"server" => new ServerSettings(),
		"developer" => new DeveloperSettings(),
		_ => throw new ArgumentOutOfRangeException(nameof(key)),
	};

	[Theory]
	[InlineData("general", "Installation", "安装", "登录时启动 awaex")]
	[InlineData("interface-window", "Window", "窗口", "标题栏模式")]
	[InlineData("interface-pane", "Panes", "分屏", "活动分屏")]
	[InlineData("interface-app", "Animation", "动画", "快速终端")]
	[InlineData("themes", "Appearance", "外观", "窗口背景材质")]
	[InlineData("terminal-typography", "Typography", "排版", "字号")]
	[InlineData("terminal-behavior", "Selection", "选择", "组合输入")]
	[InlineData("shortcuts", "Window", "窗口", "重置所有快捷键")]
	[InlineData("notifications", "General", "常规", "启用通知")]
	[InlineData("plugins", "Installed", "已安装", "更新策略")]
	[InlineData("remote-hosts", "Hosts", "主机列表", "添加主机")]
	[InlineData("server", "Rex Server", "Rex 服务器", "重启服务器")]
	[InlineData("developer", "Diagnostics", "诊断", "帧预算（毫秒）")]
	public void Every_settings_detail_page_translates_reactively(
		string key, string englishSection, string chineseSection, string chineseRow)
	{
		string saved = SettingsStore.GetString(LanguageService.SettingsKey, string.Empty);
		var previousCulture = CultureInfo.CurrentUICulture;
		SettingsVisibility.Load("""{"hidden":{}}""");
		try
		{
			LanguageService.SetLanguage("en");
			var root = new UIRoot();
			root.Mount(CreateSettingsDetailPage(key));
			root.RunFrame();
			Assert.Contains(englishSection, root.RootElement.TextContent);

			LanguageService.SetLanguage("zh-CN");
			root.RunFrame();
			var text = root.RootElement.TextContent;
			Assert.Contains(chineseSection, text);
			Assert.Contains(chineseRow, text);
		}
		finally
		{
			SettingsVisibility.LoadEmbedded();
			SettingsStore.SetString(LanguageService.SettingsKey, saved);
			CultureInfo.CurrentUICulture = previousCulture;
		}
	}

	[Fact]
	public void Client_facing_copy_uses_awaex_while_rex_server_mentions_are_kept()
	{
		Assert.Equal("Get Started with awaex", LanguageService.T("hello.title", "en"));
		Assert.Equal("开始使用 awaex", LanguageService.T("hello.title", "zh-CN"));
		Assert.Equal("Customize the look and feel of awaex", LanguageService.T("hello.customize.title", "en"));

		string general = SettingsIcons.Categories.First(c => c.Id == "general").Description;
		Assert.Contains("awaex starts", general);
		Assert.Contains("Rex servers", general);
		Assert.Contains("how awaex works", SettingsIcons.Categories.First(c => c.Id == "interface").Description);
		Assert.Contains("when awaex notifies", SettingsIcons.Categories.First(c => c.Id == "notifications").Description);
		Assert.Contains("Extend awaex", SettingsIcons.Categories.First(c => c.Id == "plugins").Description);

		Assert.Equal("登录时启动 awaex", LanguageService.Translate("Start awaex at Login", "zh-CN"));
		Assert.Equal("打开 Rex 安装程序…", LanguageService.Translate("Open Rex Setup…", "zh-CN"));
		Assert.Equal("Unknown Label", LanguageService.Translate("Unknown Label", "zh-CN"));
	}
}
