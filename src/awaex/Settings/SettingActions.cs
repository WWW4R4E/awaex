using System;
using System.Collections.Generic;
using System.Linq;
using AwAUI.UI;
using awaex.I18n;

namespace awaex.Settings;

// 一条可在命令面板里直接执行的设置动作。
// Kind：Toggle（布尔开关，直接翻转）、Cycle（下拉枚举，切到下一个值）、Open（只定位到设置行，由设置窗口处理）。
public sealed record SettingAction(
  string Id,
  string Label,
  string Group,
  string StateText,
  string Kind,
  string[]? Choices,
  int ChoiceIndex,
  string Keywords = "");

// 从设置页的 data-setting-id 行自动生成设置动作：与设置搜索共用 SettingsSearchCatalog 的发现结果，
// 动作执行时操作对应行的真实控件（Switch / Select），副作用沿用各设置页原有的回调。
public static class SettingActionCatalog
{
  public const string IdPrefix = "setting.";
  public const string KindToggle = "toggle";
  public const string KindCycle = "cycle";
  public const string KindOpen = "open";

  static IReadOnlyList<SettingAction>? _actions;
  static string _indexedLanguage = string.Empty;

  public static bool IsSettingAction(string id) => id.StartsWith(IdPrefix, StringComparison.Ordinal);

  public static string SettingIdOf(string id)
    => id.StartsWith(IdPrefix, StringComparison.Ordinal) ? id[IdPrefix.Length..] : id;

  public static string ActionIdFor(string settingId) => IdPrefix + settingId;

  public static IReadOnlyList<SettingAction> All
  {
    get
    {
      string language = LanguageService.Current;
      if (_actions is { } cached && string.Equals(_indexedLanguage, language, StringComparison.Ordinal))
        return cached;
      var built = Build(language);
      _actions = built;
      _indexedLanguage = language;
      return built;
    }
  }

  public static void Invalidate()
  {
    _actions = null;
    _indexedLanguage = string.Empty;
  }

  public static SettingAction? Find(string id)
  {
    foreach (var action in All)
      if (string.Equals(action.Id, id, StringComparison.Ordinal)) return action;
    return null;
  }

  static IReadOnlyList<SettingAction> Build(string language)
  {
    var actions = new List<SettingAction>(SettingsSearchCatalog.Entries.Count);
    foreach (var entry in SettingsSearchCatalog.Entries)
    {
      if (!SettingsVisibility.IsVisible(entry.Id)) continue;
      string title = LanguageService.Translate(entry.Label, language);
      string group = LanguageService.Translate(entry.Section, language);
      if (entry.ControlShape.StartsWith("toggle:", StringComparison.Ordinal))
      {
        bool on = entry.ControlShape.EndsWith(":on", StringComparison.Ordinal);
        actions.Add(new SettingAction(ActionIdFor(entry.Id), title, group,
          on ? "On" : "Off", KindToggle, null, -1, entry.Keywords));
      }
      else if (entry.ControlShape == "select" && entry.ControlChoices is { Count: > 0 } choices)
      {
        int index = entry.ControlChoiceIndex >= 0 && entry.ControlChoiceIndex < choices.Count
          ? entry.ControlChoiceIndex : 0;
        actions.Add(new SettingAction(ActionIdFor(entry.Id), title, group,
          choices[index], KindCycle, choices.ToArray(), index, entry.Keywords));
      }
      else
      {
        actions.Add(new SettingAction(ActionIdFor(entry.Id), title, group, string.Empty, KindOpen, null, -1,
          entry.Keywords));
      }
    }
    return actions;
  }

  // 命令面板 Filter 用：按空格拆词，每个词都要命中标签、分组、别名或 id，返回正分；不命中返回 0。
  public static double SearchScore(string id, string? query, string language)
  {
    var q = (query ?? string.Empty).Trim();
    if (q.Length == 0) return 1;
    var action = Find(id);
    if (action is null) return 0;
    var tokens = q.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    double total = 0;
    foreach (var token in tokens)
    {
      double score = 0;
      if (action.Label.Equals(token, StringComparison.OrdinalIgnoreCase)) score = 100;
      else if (action.Label.StartsWith(token, StringComparison.OrdinalIgnoreCase)) score = 85;
      else if (action.Label.Contains(token, StringComparison.OrdinalIgnoreCase)) score = 70;
      else if (action.Group.Contains(token, StringComparison.OrdinalIgnoreCase)) score = 45;
      else if (action.Keywords.Contains(token, StringComparison.OrdinalIgnoreCase)) score = 55;
      else if (id.Contains(token, StringComparison.OrdinalIgnoreCase)) score = 35;
      if (score <= 0) return 0;
      total += score;
    }
    return total;
  }

  // 对目标设置页执行动作：在离屏 UIRoot 里挂载页面、找到行、模拟点击其真实控件。
  // 这样开关与下拉的写设置 + 副作用全部沿用页面自身的回调，不另写一套。
  public static bool Execute(SettingAction action)
  {
    var settingId = SettingIdOf(action.Id);
    string category = settingId.Split('.')[0];
    var page = SettingsSearchCatalog.CreatePageFor(category);
    if (page is null) return false;
    var root = new UIRoot();
    try
    {
      root.Mount(page);
      root.RunFrame();
      var row = FindRow(root.RootElement, settingId);
      if (row is null) return false;

      if (action.Kind == KindToggle)
      {
        var toggle = FindSlot(row, "switch");
        if (toggle is null) return false;
        root.Input.Click(toggle);
        root.RunFrame();
        return true;
      }

      if (action.Kind == KindCycle && action.Choices is { Length: > 1 })
      {
        int next = (Math.Max(0, action.ChoiceIndex) + 1) % action.Choices.Length;
        string target = action.Choices[next];
        var trigger = FindSlot(row, "select-trigger");
        if (trigger is null) return false;
        root.Input.Click(trigger);
        root.RunFrame();
        root.RunFrame();
        var item = FindSlots(row, "select-item")
          .FirstOrDefault(e => string.Equals(e.TextContent, target, StringComparison.Ordinal));
        // Select 展开后选项在悬浮层里，可能不在 row 子树；回退到整棵树按文本找。
        item ??= FindSlots(root.RootElement, "select-item")
          .FirstOrDefault(e => string.Equals(e.TextContent, target, StringComparison.Ordinal));
        if (item is null) return false;
        root.Input.Click(item);
        root.RunFrame();
        return true;
      }

      return false;
    }
    finally { root.Unmount(); }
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
}
