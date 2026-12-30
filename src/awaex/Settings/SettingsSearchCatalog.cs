using System;
using System.Collections.Generic;
using awaex.I18n;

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
  int ControlChoiceIndex = -1,
  double ControlMin = 0,
  double ControlMax = 0,
  double ControlValue = 0,
  double ControlStep = 0);

// 组合设置页发现、别名与打分，提供按当前语言缓存的设置搜索入口。
public static class SettingsSearchCatalog
{
  static IReadOnlyList<SettingSearchEntry>? _entries;
  static string _indexedLanguage = string.Empty;

  // 按当前语言缓存发现结果（含实时命令快捷键），切换语言时重建。
  public static IReadOnlyList<SettingSearchEntry> Entries
  {
    get
    {
      string language = LanguageService.Current;
      var cached = _entries;
      if (cached is not null && string.Equals(_indexedLanguage, language, StringComparison.Ordinal))
        return cached;
      _entries = Build();
      _indexedLanguage = language;
      return _entries;
    }
  }

  // 清空缓存索引（例如测试中修改可见性清单后）。
  public static void Invalidate()
  {
    _entries = null;
    _indexedLanguage = string.Empty;
  }

  static IReadOnlyList<SettingSearchEntry> Build()
  {
    var entries = new List<SettingSearchEntry>(SettingsPageIndex.DiscoverEntries());
    for (int i = 0; i < entries.Count; i++)
    {
      var e = entries[i];
      entries[i] = e with { Keywords = SettingsSearchAliases.KeywordsFor(e.Label, e.Section, e.Keywords, e.CategoryId) };
    }
    return entries;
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
    string categoryLabel = LanguageService.Translate(SettingsSearchAliases.CategoryTitle(e.CategoryId), language);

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
}
