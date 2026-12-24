using System;
using System.Collections.Generic;
using System.Globalization;
using awaex.Settings;

namespace awaex.I18n;

/// <summary>One selectable UI language.</summary>
public sealed record LanguageOption(string Id, string DisplayName, string Culture);

/// <summary>
/// Process-wide display language service — the foundation for awaex i18n.
///
/// Language choice is persisted in <see cref="SettingsStore"/> (key <c>language.current</c>),
/// defaults to the OS UI language on first run, and raises <see cref="Changed"/> so mounted
/// components can refresh their localized strings. String lookup is a plain dictionary keyed
/// by ID (no reflection / ResourceManager), keeping NativeAOT trimming safe.
/// </summary>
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

	/// <summary>Source-English → localized text for settings rows and inline UI copy.</summary>
	static readonly Dictionary<string, IReadOnlyDictionary<string, string>> TextCatalogs = new(StringComparer.Ordinal)
	{
		["zh-CN"] = LocalizedStrings.SimplifiedChineseText,
	};

	/// <summary>Reverse lookup from a localized string to its unique English source string.</summary>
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

	/// <summary>Raised after <see cref="SetLanguage"/> persists a different language.</summary>
	public static event Action<string>? Changed;

	/// <summary>Effective display language: persisted choice, or detected OS language.</summary>
	public static string Current
	{
		get
		{
			string saved = SettingsStore.GetString(SettingsKey, string.Empty);
			return IsSupported(saved) ? saved : DetectSystemLanguage();
		}
	}

	/// <summary>Best supported language for the current OS UI culture.</summary>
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

	/// <summary>
	/// Switch the display language, persist it, update the UI culture and notify listeners.
	/// Unsupported IDs are ignored.
	/// </summary>
	public static void SetLanguage(string id)
	{
		if (!IsSupported(id)) return;
		string previous = Current;
		string saved = SettingsStore.GetString(SettingsKey, string.Empty);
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

	/// <summary>Look up a localized string, falling back to English then the key itself.</summary>
	public static string T(string key, string? language = null)
	{
		string lang = language ?? Current;
		if (Catalogs.TryGetValue(lang, out var strings) && strings.TryGetValue(key, out var value))
			return value;
		if (Catalogs.TryGetValue(DefaultId, out var english) && english.TryGetValue(key, out var fallback))
			return fallback;
		return key;
	}

	/// <summary>Formatted lookup for strings with placeholders such as {0}, {1}.</summary>
	public static string Format(string key, params object[] args) =>
		string.Format(CultureInfo.CurrentCulture, T(key), args);

	/// <summary>
	/// Translate literal source (English) copy into the active language, falling back to the
	/// source text when no translation exists. Used by settings pages whose source strings are
	/// also their search keys.
	/// </summary>
	public static string Translate(string source, string? language = null)
	{
		if (string.IsNullOrEmpty(source)) return source;
		string lang = language ?? Current;
		if (lang == DefaultId) return source;
		return TextCatalogs.TryGetValue(lang, out var map) && map.TryGetValue(source, out var value)
			? value : source;
	}

	/// <summary>Resolve a localized label back to its canonical English source string when the
	/// translation is unique; otherwise return the input unchanged.</summary>
	public static string SourceText(string localized)
	{
		if (string.IsNullOrWhiteSpace(localized)) return localized;
		return SourceTextByTranslation.TryGetValue(localized.Trim(), out var source)
			? source : localized;
	}

	/// <summary>Formatted <see cref="Translate"/> for strings with placeholders.</summary>
	public static string TranslateFormat(string source, params object[] args) =>
		string.Format(CultureInfo.CurrentCulture, Translate(source), args);

	/// <summary>Localized settings navigation label for a category ID.</summary>
	public static string CategoryLabel(string id) => T("settings.category." + id);

	/// <summary>Localized settings description for a category ID.</summary>
	public static string CategoryDescription(string id) => T("settings.description." + id);
}
