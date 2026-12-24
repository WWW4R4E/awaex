using System;
using System.Collections.Generic;
using System.Text;
using AwAUI.UI;
using awaex.I18n;
using awaex.Pages;

namespace awaex.Settings;

/// <summary>One searchable settings row. <see cref="Id"/> matches the visibility ID in settings-visibility.json.</summary>
public sealed record SettingSearchEntry(string CategoryId, string Section, string Label, string Id, string Keywords = "");

/// <summary>
/// Full-text index over every setting row in the settings window (plus command shortcuts).
///
/// Rows are auto-discovered from the rendered <c>.awaui</c> settings pages via the
/// <c>data-setting-id</c> / <c>awaex-set-section-title</c> / <c>awaex-set-label</c> contract,
/// so the catalog cannot drift from what the settings window actually renders. Search matches
/// both English source strings and localized UI copy (including composite Chinese queries).
/// </summary>
public static class SettingsSearchCatalog
{
	/// <summary>Single contract linking each settings page component to its navigation category.</summary>
	static readonly (string CategoryId, Func<Component> Factory)[] PageFactories =
	[
		("language", static () => new LanguageSettings()),
		("general", static () => new GeneralSettings()),
		("remote-hosts", static () => new RemoteHostsSettings()),
		("interface", static () => new InterfaceWindowSettings()),
		("interface", static () => new InterfacePaneSettings()),
		("interface", static () => new InterfaceAppSettings()),
		("themes", static () => new ThemesSettings()),
		("terminal", static () => new TerminalTypographySettings()),
		("terminal", static () => new TerminalBehaviorSettings()),
		("shells", static () => new ShellsSettings()),
		("shortcuts", static () => new ShortcutsSettings()),
		("notifications", static () => new NotificationsSettings()),
		("plugins", static () => new PluginsSettings()),
		("server", static () => new ServerSettings()),
	];

	static readonly (string Needle, string Aliases)[] ChineseAliases =
	[
		("language", "语言 国际化 多语言"),
		("font", "字体 字形 字族"),
		("size", "大小 字号"),
		("line height", "行高"),
		("theme", "主题 配色 外观"),
		("appearance", "外观 主题"),
		("dark", "深色 暗色"),
		("transparent", "透明 背景"),
		("backdrop", "背景 材质 毛玻璃 亚克力 云母"),
		("titlebar", "标题栏"),
		("cursor", "光标"),
		("scroll", "滚动"),
		("copy", "复制"),
		("paste", "粘贴"),
		("selection", "选择 选中 前景色 背景色 颜色"),
		("selection colors", "选择颜色 选中颜色 前景色 背景色"),
		("shortcut", "快捷键 按键"),
		("key", "快捷键 按键"),
		("notification", "通知 提示"),
		("toast", "通知 提示"),
		("bell", "响铃 铃声"),
		("badge", "角标 徽标"),
		("idle", "空闲"),
		("status", "状态"),
		("plugin", "插件"),
		("host", "主机 远程"),
		("ssh", "远程 代理"),
		("log", "日志"),
		("animation", "动画"),
		("scale", "缩放"),
		("sidebar", "侧栏"),
		("pane", "分屏 面板"),
		("split", "分屏"),
		("tab", "标签"),
		("sound", "声音 音效"),
		("tray", "托盘"),
		("gpu", "显卡 渲染"),
		("vsync", "垂直同步"),
		("fps", "帧率"),
		("login", "开机 自启"),
		("update", "更新"),
		("blink", "闪烁"),
		("ligature", "连字"),
		("opacity", "透明度"),
		("folder", "目录 文件夹"),
		("toolbar", "工具栏"),
		("shell", "Shell 终端 解释器"),
		("powershell", "PowerShell 终端 解释器"),
	];

	static IReadOnlyList<SettingSearchEntry>? _entries;
	static string _indexedLanguage = string.Empty;

	/// <summary>Discovered entries for the current language plus live command shortcuts.</summary>
	public static IReadOnlyList<SettingSearchEntry> Entries
	{
		get
		{
			string language = LanguageService.Current;
			var cached = _entries;
			if (cached is not null && string.Equals(_indexedLanguage, language, StringComparison.Ordinal))
				return cached;
			var built = Build(language);
			_entries = built;
			_indexedLanguage = language;
			return built;
		}
	}

	/// <summary>Drop the cached index (e.g. after changing the visibility manifest in tests).</summary>
	public static void Invalidate()
	{
		_entries = null;
		_indexedLanguage = string.Empty;
	}

	static IReadOnlyList<SettingSearchEntry> Build(string language)
	{
		var entries = new List<SettingSearchEntry>(260);
		var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

		// Silence live bridges while mounting pages for discovery: no server/host refresh should
		// be triggered just because the user typed in the settings search box.
		var hostRefresh = HostBridge.Refresh;
		var serverRefresh = ServerBridge.Refresh;
		var setSystemService = ServerBridge.SetSystemService;
		string pendingFocus = SettingsBridge.PendingSettingFocusId;
		try
		{
			HostBridge.Refresh = null;
			ServerBridge.Refresh = null;
			ServerBridge.SetSystemService = null;
			SettingsBridge.PendingSettingFocusId = string.Empty;

			foreach (var (categoryId, factory) in PageFactories)
			{
				var root = new UIRoot();
				try
				{
					root.Mount(factory());
					root.RunFrame();
					string section = string.Empty;
					Discover(categoryId, root.RootElement, ref section, entries, seen);
				}
				finally { root.Unmount(); }
			}
		}
		finally
		{
			HostBridge.Refresh = hostRefresh;
			ServerBridge.Refresh = serverRefresh;
			ServerBridge.SetSystemService = setSystemService;
			SettingsBridge.PendingSettingFocusId = pendingFocus;
		}

		for (int i = 0; i < entries.Count; i++)
		{
			var e = entries[i];
			entries[i] = e with { Keywords = KeywordsFor(e.Label, e.Section, e.Keywords, e.CategoryId) };
		}

		return entries;
	}

	static void Discover(string categoryId, Element element, ref string section,
		List<SettingSearchEntry> into, HashSet<string> seen)
	{
		if (element.Classes.Contains("awaex-set-section-title"))
			section = LanguageService.SourceText(Clean(element.TextContent));

		string? rawId = element.GetAttribute("data-setting-id");
		if (!string.IsNullOrWhiteSpace(rawId))
		{
			string id = rawId.Trim();
			if (seen.Add(id))
			{
				string labelText = FindLabel(element) ?? section;
				if (labelText.Length > 0)
					into.Add(new SettingSearchEntry(categoryId, section,
						LanguageService.SourceText(labelText), id));
			}
		}

		foreach (var child in element.ElementChildren)
			Discover(categoryId, child, ref section, into, seen);
	}

	static string? FindLabel(Element element)
	{
		if (element.Classes.Contains("awaex-set-label")) return Clean(element.TextContent);
		foreach (var child in element.ElementChildren)
		{
			if (child.Tag == "button" && !string.IsNullOrWhiteSpace(child.TextContent))
				return Clean(child.TextContent);
			if (FindLabel(child) is { Length: > 0 } label) return label;
		}
		return null;
	}

	static string Clean(string text)
	{
		var sb = new StringBuilder(text.Length);
		bool whitespace = false;
		foreach (char ch in text)
		{
			if (char.IsWhiteSpace(ch)) { whitespace = true; continue; }
			if (whitespace && sb.Length > 0) sb.Append(' ');
			sb.Append(ch);
			whitespace = false;
		}
		return sb.ToString().Trim();
	}

	static string KeywordsFor(string label, string section, string extra, string categoryId)
	{
		var text = (label + " " + section + " " + extra).ToLowerInvariant();
		var aliases = new List<string> { CategoryKeywords(categoryId) };
		foreach (var (needle, words) in ChineseAliases)
			if (text.Contains(needle, StringComparison.Ordinal))
				aliases.Add(words);
		return string.Join(' ', aliases) + (extra.Length > 0 ? " " + extra : string.Empty);
	}

	/// <summary>Returns matching rows ranked by relevance, or all rows when the query is empty.</summary>
	public static IReadOnlyList<SettingSearchEntry> Search(string? query)
	{
		var tokens = (query ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
		if (tokens.Length == 0) return Entries;

		string language = LanguageService.Current;
		var results = new List<(int Score, int Index, SettingSearchEntry Entry)>();
		var entries = Entries;
		for (int i = 0; i < entries.Count; i++)
		{
			var entry = entries[i];
			if (!SettingsVisibility.IsVisible(entry.Id)) continue;
			int score = 0;
			bool allMatched = true;
			foreach (var token in tokens)
			{
				int tokenScore = ScoreToken(entry, language, token);
				if (tokenScore == 0) { allMatched = false; break; }
				score += tokenScore;
			}
			if (allMatched) results.Add((score, i, entry));
		}

		results.Sort((a, b) =>
		{
			int cmp = b.Score.CompareTo(a.Score);
			return cmp != 0 ? cmp : a.Index.CompareTo(b.Index);
		});
		return results.Select(r => r.Entry).ToArray();
	}

	static int ScoreToken(SettingSearchEntry e, string language, string token)
	{
		string label = LanguageService.Translate(e.Label, language);
		string section = LanguageService.Translate(e.Section, language);
		string categoryLabel = LanguageService.Translate(CategoryTitle(e.CategoryId), language);

		if (Eq(e.Label, token) || Eq(label, token)) return 100;
		if (Contains(e.Label, token) || Contains(label, token)) return 80;
		// Compact haystack matches composite Chinese queries such as "侧栏文字大小" against the
		// localized label/section/category without manually maintaining every phrase alias.
		if (Contains(Compact(label + section + categoryLabel + " " + e.Keywords + " " + e.Id),
				Compact(token))) return 70;
		if (Contains(section, token) || Contains(e.Section, token)) return 40;
		if (Contains(categoryLabel, token) || Contains(e.CategoryId, token)) return 30;
		if (ContainsToken(e.Keywords, token)) return 20;
		if (FuzzyContains(e.Label, token) || FuzzyContains(label, token)) return 45;
		return 0;
	}

	static bool Eq(string source, string token) => source.Equals(token, StringComparison.OrdinalIgnoreCase);

	static bool Contains(string source, string token) =>
		source.Contains(token, StringComparison.OrdinalIgnoreCase);

	static string Compact(string source)
	{
		var sb = new StringBuilder(source.Length);
		foreach (char ch in source)
			if (!char.IsWhiteSpace(ch)) sb.Append(char.ToLowerInvariant(ch));
		return sb.ToString();
	}

	static string CategoryTitle(string categoryId)
	{
		foreach (var c in SettingsIcons.Categories)
			if (c.Id == categoryId) return c.Label;
		return categoryId;
	}

	static bool ContainsToken(string keywords, string token)
	{
		if (string.IsNullOrEmpty(keywords)) return false;
		foreach (var word in keywords.Split(' ', StringSplitOptions.RemoveEmptyEntries))
			if (word.Contains(token, StringComparison.OrdinalIgnoreCase)) return true;
		return false;
	}

	static bool FuzzyContains(string source, string token)
	{
		if (string.IsNullOrEmpty(source) || token.Length < 2) return false;
		int i = 0;
		foreach (var ch in source)
		{
			if (i < token.Length && char.ToLowerInvariant(ch) == char.ToLowerInvariant(token[i])) i++;
			if (i == token.Length) return true;
		}
		return false;
	}

	static string CategoryKeywords(string categoryId) => categoryId switch
	{
		"language" => "语言 国际化 多语言",
		"general" => "常规 安装 更新 连接",
		"interface" => "界面 外观 窗口 标签 分屏",
		"themes" => "主题 配色 外观 深色 浅色",
		"terminal" => "终端 字体 光标 滚动 复制 粘贴",
		"shortcuts" => "快捷键 按键 命令",
		"notifications" => "通知 提醒 提示",
		"plugins" => "插件 脚本 扩展",
		"remote-hosts" => "远程 主机 服务器 ssh",
		"developer" => "开发者 诊断 日志 调试",
		"server" => "服务器 状态 本机",
		"shells" => "shell 终端 解释器",
		"integrations" => "集成 扩展 外部工具",
		_ => string.Empty,
	};
}
