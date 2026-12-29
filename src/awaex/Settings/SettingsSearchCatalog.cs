using awaex.Settings.Pages;
using System;
using System.Collections.Generic;
using System.Text;
using AwAUI.UI;
using awaex.I18n;
using awaex.Settings.Catalogs;
using awaex.Windowing;

namespace awaex.Settings;

// 可搜索的设置行；Id 与 settings-visibility.json 中的可见性 ID 一致。
// ControlShape / ControlChoices / ControlChoiceIndex 是发现设置页时顺手读到的控件形态，
// 供 SettingActionCatalog 生成“命令面板里直接切换设置”的动作，避免再挂载一次设置页。
public sealed record SettingSearchEntry(
  string CategoryId,
  string Section,
  string Label,
  string Id,
  string Keywords = "",
  string ControlShape = "",
  IReadOnlyList<string>? ControlChoices = null,
  int ControlChoiceIndex = -1);

// 从已渲染的 .awaui 设置页按 data-setting-id / awaex-set-section-title / awaex-set-label 契约自动发现条目，避免目录与实际界面脱节。
// 同时匹配英文源文案与本地化文案（含中文组合查询）。
public static class SettingsSearchCatalog
{
  static readonly (string CategoryId, Func<Component> Factory)[] PageFactories =
  [
    ("language", static () => new LanguageSettings()),
    ("general", static () => new GeneralSettings()),
    ("remote-hosts", static () => new RemoteHostsSettings()),
    ("interface", static () => new InterfaceWindowSettings()),
    ("interface", static () => new InterfaceBlockSettings()),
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
    ("block", "块 分屏 面板"),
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

  // 命令搜索别名：搜索框输入“命令面板”“打开设置”这类指令文案时，也能定位到对应快捷键行。
  static readonly (string Needle, string Aliases)[] CommandAliases =
  [
    ("command palette", "命令面板 指令面板 搜索命令"),
    ("settings", "设置 偏好设置"),
    ("new window", "新建窗口 新窗口 新标签"),
    ("new session", "新建会话 新会话"),
    ("close window", "关闭窗口"),
    ("change session", "切换会话 会话切换"),
    ("toggle sidebar", "切换侧栏 侧栏"),
    ("find", "查找 搜索"),
    ("copy", "复制"),
    ("paste", "粘贴"),
    ("split", "分屏"),
    ("zoom block", "缩放面板 最大化面板"),
    ("font", "字体 字号"),
    ("full screen", "全屏"),
    ("theme", "主题 配色"),
    ("rename", "重命名"),
    ("diagnostics", "诊断 开发者"),
    ("reload plugins", "重载插件 刷新插件"),
    ("refresh", "刷新"),
    ("undo", "撤销 恢复关闭"),
    ("move", "移动 交换"),
    ("balance", "平衡 均分"),
    ("float", "浮动层 浮层 浮窗"),
    ("scroll", "滚动"),
    ("select all", "全选"),
    ("activity", "活动 代理活动"),
    ("appearance", "外观 深浅色"),
    ("toolbar layout", "工具栏布局 侧栏布局"),
    ("window", "窗口"),
  ];

  static IReadOnlyList<SettingSearchEntry>? _entries;
  static string _indexedLanguage = string.Empty;

  // 供 SettingActions 在离屏 UIRoot 里挂载并点击真实控件；分类 → 设置页组件的唯一映射。
  public static Component? CreatePageFor(string categoryId)
  {
    foreach (var (id, factory) in PageFactories)
      if (string.Equals(id, categoryId, StringComparison.Ordinal)) return factory();
    return null;
  }

  // 按当前语言缓存发现结果（含实时命令快捷键），切换语言时重建。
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

  // 清空缓存索引（例如测试中修改可见性清单后）。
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
        {
          ReadControlShape(element, out string shape, out var choices, out int choiceIndex);
          into.Add(new SettingSearchEntry(categoryId, section,
            LanguageService.SourceText(labelText), id,
            ControlShape: shape, ControlChoices: choices, ControlChoiceIndex: choiceIndex));
        }
      }
    }

    foreach (var child in element.ElementChildren)
      Discover(categoryId, child, ref section, into, seen);
  }

  // 行内控件形态：Shadcn Switch 渲染成 data-slot="switch" 的按钮，Select 的选项是 data-slot="select-item"。
  static void ReadControlShape(Element row, out string shape, out IReadOnlyList<string>? choices, out int choiceIndex)
  {
    shape = string.Empty;
    choices = null;
    choiceIndex = -1;
    var toggle = FindSlot(row, "switch");
    if (toggle is not null)
    {
      shape = string.Equals(toggle.GetAttribute("data-state"), "checked", StringComparison.Ordinal)
        ? "toggle:on" : "toggle:off";
      return;
    }
    var list = new List<string>();
    foreach (var item in FindSlots(row, "select-item"))
    {
      string text = Clean(item.TextContent);
      if (text.Length == 0) continue;
      list.Add(text);
      if (string.Equals(item.GetAttribute("data-state"), "checked", StringComparison.Ordinal))
        choiceIndex = list.Count - 1;
    }
    if (list.Count > 0)
    {
      shape = "select";
      choices = list;
    }
  }

  static Element? FindSlot(Element element, string slot)
  {
    if (string.Equals(element.GetAttribute("data-slot"), slot, StringComparison.Ordinal)) return element;
    foreach (var child in element.ElementChildren)
    {
      var found = FindSlot(child, slot);
      if (found is not null) return found;
    }
    return null;
  }

  static IEnumerable<Element> FindSlots(Element element, string slot)
  {
    if (string.Equals(element.GetAttribute("data-slot"), slot, StringComparison.Ordinal)) yield return element;
    foreach (var child in element.ElementChildren)
      foreach (var found in FindSlots(child, slot)) yield return found;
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
    var sb = new System.Text.StringBuilder(text.Length);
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
    // shortcuts.commands.* 行的标签是命令标题，补充命令侧的中文别名（不依赖英文原文）。
    if (categoryId == "shortcuts" && label.StartsWith("shortcuts.commands.", StringComparison.Ordinal))
      foreach (var (needle, words) in CommandAliases)
        if (text.Contains(needle, StringComparison.Ordinal))
          aliases.Add(words);
    return string.Join(' ', aliases) + (extra.Length > 0 ? " " + extra : string.Empty);
  }

  // 空查询返回全部可见条目，否则按相关度排序。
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
    var sb = new System.Text.StringBuilder(source.Length);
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
