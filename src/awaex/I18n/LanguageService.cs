using System;
using System.Collections.Generic;
using System.Globalization;
using awaex.Settings;

namespace awaex.I18n;

public sealed record LanguageOption(string Id, string DisplayName, string Culture);

// 进程级显示语言服务：选择持久化到 language.current，首次运行跟随系统 UI 语言，
// 变更后触发 Changed 通知已挂载页面刷新。
public static class LanguageService
{
  public const string DefaultId = "en";
  public const string SettingsKey = "language.current";

  public static readonly IReadOnlyList<LanguageOption> Supported =
  [
    new(DefaultId, "English", "en-US"),
    new("zh-CN", "简体中文", "zh-CN"),
  ];

  static readonly Dictionary<string, IReadOnlyDictionary<string, string>> Catalogs = new(StringComparer.Ordinal)
  {
    [DefaultId] = LocalizedStrings.English,
    ["zh-CN"] = LocalizedStrings.SimplifiedChinese,
  };

  // 英文源文案 → 各语言译文，用于设置行和界面内联文案。
  static readonly Dictionary<string, IReadOnlyDictionary<string, string>> TextCatalogs = new(StringComparer.Ordinal)
  {
    ["zh-CN"] = LocalizedStrings.SimplifiedChineseText,
  };

  // 译文 → 唯一英文源文案的反向索引。
  static readonly Dictionary<string, string> SourceTextByTranslation = BuildSourceTextMap();

  static Dictionary<string, string> BuildSourceTextMap()
  {
    var map = new Dictionary<string, string>(StringComparer.Ordinal);
    var ambiguous = new HashSet<string>(StringComparer.Ordinal);
    foreach (var pair in LocalizedStrings.SimplifiedChineseText)
    {
      if (string.IsNullOrEmpty(pair.Value)) continue;
      if (map.TryGetValue(pair.Value, out var existing))
      {
        if (!string.Equals(existing, pair.Key, StringComparison.Ordinal))
          ambiguous.Add(pair.Value);
      }
      else map[pair.Value] = pair.Key;
    }
    foreach (var key in ambiguous) map.Remove(key);
    return map;
  }

  public static event Action<string>? Changed;

  public static string Current
  {
    get
    {
      string saved = SettingsStore.GetString(SettingsKey);
      return IsSupported(saved) ? saved : DetectSystemLanguage();
    }
  }

  public static string DetectSystemLanguage()
  {
    string twoLetter = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
    return twoLetter.Equals("zh", StringComparison.OrdinalIgnoreCase) ? "zh-CN" : DefaultId;
  }

  public static bool IsSupported(string? id)
  {
    if (string.IsNullOrEmpty(id)) return false;
    foreach (var option in Supported)
      if (option.Id == id) return true;
    return false;
  }

  public static LanguageOption GetOption(string id)
  {
    foreach (var option in Supported)
      if (option.Id == id) return option;
    return Supported[0];
  }

  // 不支持的语言 ID 直接忽略。
  public static void SetLanguage(string id)
  {
    if (!IsSupported(id)) return;
    string previous = Current;
    string saved = SettingsStore.GetString(SettingsKey);
    SettingsStore.SetString(SettingsKey, id);

    try
    {
      CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(GetOption(id).Culture);
    }
    catch (CultureNotFoundException) { }

    if (!string.Equals(previous, id, StringComparison.Ordinal) ||
      !string.Equals(saved, id, StringComparison.Ordinal))
      Changed?.Invoke(id);
  }

  // 依次回退：当前语言 → 英文 → key 本身。
  public static string T(string key, string? language = null)
  {
    string lang = language ?? Current;
    if (Catalogs.TryGetValue(lang, out var strings) && strings.TryGetValue(key, out var value))
      return value;
    if (Catalogs.TryGetValue(DefaultId, out var english) && english.TryGetValue(key, out var fallback))
      return fallback;
    return key;
  }

  public static string Format(string key, params object[] args) =>
    string.Format(CultureInfo.CurrentCulture, T(key), args);

  // 设置页的源英文文案同时作为搜索键，无译文时原样返回。
  public static string Translate(string source, string? language = null)
  {
    if (string.IsNullOrEmpty(source)) return source;
    string lang = language ?? Current;
    if (lang == DefaultId) return source;
    return TextCatalogs.TryGetValue(lang, out var map) && map.TryGetValue(source, out var value)
      ? value : source;
  }

  // 译文唯一时反查英文源文案，否则原样返回；供设置搜索跨语言匹配。
  public static string SourceText(string localized)
  {
    if (string.IsNullOrWhiteSpace(localized)) return localized;
    return SourceTextByTranslation.TryGetValue(localized.Trim(), out var source)
      ? source : localized;
  }

  public static string TranslateFormat(string source, params object[] args) =>
    string.Format(CultureInfo.CurrentCulture, Translate(source), args);

  public static string CategoryLabel(string id) => T("settings.category." + id);

  public static string CategoryDescription(string id) => T("settings.description." + id);
}
