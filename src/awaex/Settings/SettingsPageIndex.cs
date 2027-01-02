using System;
using System.Collections.Generic;
using AwAUI.UI;
using awaex.I18n;
using awaex.Settings.Catalogs;
using awaex.Views.Settings.Pages;

namespace awaex.Settings;

// 设置页目录与离屏发现：挂载真实设置页并按 data-setting-id 契约读取条目，避免目录与实际界面脱节。
public static class SettingsPageIndex
{
  static readonly List<(string CategoryId, Func<Component> Factory)> PageFactories = new()
  {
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
    ("developer", static () => new DeveloperSettings()),
    ("server", static () => new ServerSettings()),
  };

  // 插件页依赖 rexpkg（不支持 Windows），Windows 下不注册。
  static SettingsPageIndex()
  {
    if (!OperatingSystem.IsWindows())
      PageFactories.Add(("plugins", static () => new PluginsSettings()));
  }

  // 供 SettingActions 在离屏 UIRoot 里挂载并点击真实控件；分类 → 设置页组件的唯一映射。
  public static Component? CreatePageFor(string categoryId)
  {
    foreach (var (id, factory) in PageFactories)
      if (string.Equals(id, categoryId, StringComparison.Ordinal)) return factory();
    return null;
  }

  // 设置 id 所属页（interface 下有多个页，必须按 id 找到真正含有该行的那一页）。
  // 复用 DiscoverEntries 的同一套离屏挂载，避免再写一份页面工厂遍历。
  public static Component? CreatePageForSetting(string settingId)
  {
    foreach (var (categoryId, factory) in PageFactories)
    {
      var page = factory();
      var root = new UIRoot();
      try
      {
        root.Mount(page);
        root.RunFrame();
        if (FindRow(root.RootElement, settingId) is not null) return page;
      }
      finally { root.Unmount(); }
    }
    return null;
  }

  static Element? FindRow(Element element, string settingId)
  {
    if (string.Equals(element.GetAttribute("data-setting-id"), settingId, StringComparison.Ordinal)) return element;
    foreach (var child in element.ElementChildren)
    {
      var found = FindRow(child, settingId);
      if (found is not null) return found;
    }
    return null;
  }

  public static IReadOnlyList<SettingSearchEntry> DiscoverEntries()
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
          ReadControlShape(element, out string shape, out var choices, out int choiceIndex,
            out double min, out double max, out double value, out double step);
          into.Add(new SettingSearchEntry(categoryId, section,
            LanguageService.SourceText(labelText), id,
            ControlShape: shape, ControlChoices: choices, ControlChoiceIndex: choiceIndex,
            ControlMin: min, ControlMax: max, ControlValue: value, ControlStep: step));
        }
      }
    }

    foreach (var child in element.ElementChildren)
      Discover(categoryId, child, ref section, into, seen);
  }

  // 行内控件形态：Shadcn Switch/Select/Slider 的 data-slot 与 aria-value 属性直接取自真实设置行。
  static void ReadControlShape(Element row, out string shape, out IReadOnlyList<string>? choices, out int choiceIndex,
    out double min, out double max, out double value, out double step)
  {
    shape = string.Empty;
    choices = null;
    choiceIndex = -1;
    min = 0;
    max = 0;
    value = 0;
    step = 0;
    // 设置页离散数值步进器：范围/步长由行或步进器上的 data-* 声明，当前值取行首读数。
    var stepper = FindClass(row, "awaex-set-stepper");
    if (stepper is not null)
    {
      shape = "stepper";
      value = ParseDouble(stepper.GetAttribute("data-value"), 0);
      min = ParseDouble(stepper.GetAttribute("data-min"), value);
      max = ParseDouble(stepper.GetAttribute("data-max"), value);
      step = ParseDouble(stepper.GetAttribute("data-step"), 1);
      return;
    }
    var toggle = FindSlot(row, "switch");
    if (toggle is not null)
    {
      shape = string.Equals(toggle.GetAttribute("data-state"), "checked", StringComparison.Ordinal)
        ? "toggle:on" : "toggle:off";
      return;
    }
    var slider = FindSlot(row, "slider");
    if (slider is not null)
    {
      shape = "slider";
      min = ParseDouble(slider.GetAttribute("aria-valuemin"), 0);
      max = ParseDouble(slider.GetAttribute("aria-valuemax"), 1);
      value = ParseDouble(slider.GetAttribute("aria-valuenow"), min);
      step = ParseDouble(slider.GetAttribute("data-step"), 0);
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

  static double ParseDouble(string? raw, double fallback) =>
    double.TryParse(raw, System.Globalization.NumberStyles.Float,
      System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : fallback;

  static Element? FindClass(Element element, string className)
  {
    if (element.Classes.Contains(className)) return element;
    foreach (var child in element.ElementChildren)
    {
      var found = FindClass(child, className);
      if (found is not null) return found;
    }
    return null;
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
}
