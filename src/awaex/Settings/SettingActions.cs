using System;
using System.Collections.Generic;
using System.Linq;
using AwAUI.Platform;
using AwAUI.UI;
using awaex.I18n;

namespace awaex.Settings;

// 一条可在命令面板里直接执行的设置动作。
// Kind：Toggle（布尔开关）、Cycle（下拉枚举）、Slider（滑块）、Open（只定位到设置行）。
public sealed record SettingAction(
  string Id,
  string Label,
  string Group,
  string StateText,
  string Kind,
  string[]? Choices,
  int ChoiceIndex,
  string Keywords = "",
  double SliderMin = 0,
  double SliderMax = 0,
  double SliderValue = 0,
  double SliderStep = 0);

// 从设置页的 data-setting-id 行自动生成设置动作：与设置搜索共用 SettingsSearchCatalog 的发现结果，
// 动作执行时操作对应行的真实控件（Switch / Select），副作用沿用各设置页原有的回调。
public static class SettingActionCatalog
{
  // 缩放/字重类滑块改动会触发全局重排与字体度量，统一改为松手提交
  public static bool IsDeferredSlider(string id) => id switch
  {
    "setting.interface.window.ui_scale_factor" => true,
    "setting.interface.window.ui_font_weight" => true,
    _ => false,
  };

  public const string IdPrefix = "setting.";
  public const string KindToggle = "toggle";
  public const string KindCycle = "cycle";
  public const string KindSlider = "slider";
  public const string KindStepper = "stepper";
  public const string KindOpen = "open";

  static List<SettingAction>? _actions;
  static string _indexedLanguage = string.Empty;
  static int _applying;

  // 命令面板自己写入期间抑制重建，避免 Select 弹出层还开着时重挂载全部设置页。
  public static bool IsApplying => Volatile.Read(ref _applying) > 0;

  // 任何设置项变动都让发现缓存失效：StateText/ChoiceIndex/SliderValue 等状态是挂载真实设置页读出来的，
  // 不做 SettingsStore key → settingId 的猜测映射（两者普遍不一致，还有非 store 驱动的控件）。
  static SettingActionCatalog() => SettingsStore.Changed += _ => Invalidate();

  static T Applying<T>(Func<T> write)
  {
    Interlocked.Increment(ref _applying);
    try { return write(); }
    finally { Interlocked.Decrement(ref _applying); }
  }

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
    // action 由 SettingsSearchCatalog.Entries 构建，不清它则会一直显示首次发现时的旧值
    SettingsSearchCatalog.Invalidate();
  }

  // 命令面板筛选设置动作时直接拿设置页搜索的结果顺序：返回命中动作 id 列表（有序），面板据此打分/过滤。
  public static List<string> RankBySettingsSearch(string query, string language)
  {
    _ = language;
    var results = SettingsSearchCatalog.Search(query);
    var ranked = new List<string>(results.Count);
    foreach (var entry in results)
    {
      if (entry.Id.StartsWith("shells.shells.", StringComparison.Ordinal) ||
          entry.Id.StartsWith("shortcuts.", StringComparison.Ordinal)) continue;
      ranked.Add(ActionIdFor(entry.Id));
    }
    return ranked;
  }

  public static SettingAction? Find(string id)
  {
    foreach (var action in All)
      if (string.Equals(action.Id, id, StringComparison.Ordinal)) return action;
    return null;
  }

  static List<SettingAction> Build(string language)
  {
    var actions = new List<SettingAction>(SettingsSearchCatalog.Entries.Count);
    foreach (var entry in SettingsSearchCatalog.Entries)
    {
      if (!SettingsVisibility.IsVisible(entry.Id)) continue;
      // 命令、shell 行与快捷键行已由目录提供，不再列仅定位设置的重复项
      if (entry.Id.StartsWith("shells.shells.", StringComparison.Ordinal) ||
          entry.Id.StartsWith("shortcuts.", StringComparison.Ordinal)) continue;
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
      else if (entry.ControlShape == "slider" && entry.ControlMax > entry.ControlMin)
      {
        actions.Add(new SettingAction(ActionIdFor(entry.Id), title, group,
          entry.ControlValue.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture),
          KindSlider, null, -1, entry.Keywords,
          entry.ControlMin, entry.ControlMax, entry.ControlValue, entry.ControlStep));
      }
      else if (entry.ControlShape == "stepper" && entry.ControlMax > entry.ControlMin)
      {
        actions.Add(new SettingAction(ActionIdFor(entry.Id), title, group,
          entry.ControlValue.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture),
          KindStepper, null, -1, entry.Keywords,
          entry.ControlMin, entry.ControlMax, entry.ControlValue, entry.ControlStep));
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

  // 对目标设置页执行动作：优先走页面登记的 SetXxx，没登记时才回退到离屏挂载模拟。
  public static bool Execute(SettingAction action) => Applying(() => ExecuteCore(action));

  static bool ExecuteCore(SettingAction action)
  {
    if (action.Kind == KindCycle && action.Choices is { Length: > 1 })
    {
      int next = (Math.Max(0, action.ChoiceIndex) + 1) % action.Choices.Length;
      return SetChoice(action, action.Choices[next]);
    }
    if (action.Kind == KindToggle)
    {
      var settingId = SettingIdOf(action.Id);
      if (SettingWriters.TryInvokeBool(settingId, !string.Equals(action.StateText, "On", StringComparison.Ordinal))) return true;
    }
    var settingIdFallback = SettingIdOf(action.Id);
    var page = SettingsPageIndex.CreatePageForSetting(settingIdFallback);
    if (page is null) return false;
    var root = new UIRoot();
    try
    {
      root.Mount(page);
      root.RunFrame();
      var row = FindRow(root.RootElement, settingIdFallback);
      if (row is null) return false;
      if (action.Kind != KindToggle) return false;
      var toggle = FindSlot(row, "switch");
      if (toggle is null) return false;
      root.Input.Click(toggle);
      root.RunFrame();
      return true;
    }
    finally { root.Unmount(); }
  }

  // 下拉选定指定项：优先走页面登记的 SetXxx，没登记时才回退到离屏模拟 Select。
  public static bool SetChoice(SettingAction action, string target) => Applying(() => SetChoiceCore(action, target));

  static bool SetChoiceCore(SettingAction action, string target)
  {
    var settingId = SettingIdOf(action.Id);
    if (SettingWriters.TryInvokeString(settingId, target)) return true;
    var page = SettingsPageIndex.CreatePageForSetting(settingId);
    if (page is null) return false;
    var root = new UIRoot();
    try
    {
      root.Mount(page);
      root.RunFrame();
      var row = FindRow(root.RootElement, settingId);
      if (row is null) return false;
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
    finally { root.Unmount(); }
  }

  // 面板行内步进器 +1/-1：优先走页面登记的 SetXxx；没有登记的页面（如字号走 AppPreferences）走离屏挂载点击上下按钮。
  public static bool StepValue(SettingAction action, int delta) => Applying(() => StepValueCore(action, delta));

  static bool StepValueCore(SettingAction action, int delta)
  {
    double next = Math.Clamp(action.SliderValue + delta * (action.SliderStep > 0 ? action.SliderStep : 1),
      action.SliderMin, action.SliderMax);
    if (Math.Abs(next - action.SliderValue) < 0.0001) return false;
    if (SettingWriters.TryInvokeDouble(SettingIdOf(action.Id), next)) return true;
    var page = SettingsPageIndex.CreatePageForSetting(SettingIdOf(action.Id));
    if (page is null) return false;
    var root = new UIRoot();
    try
    {
      root.Mount(page);
      root.RunFrame();
      var row = FindRow(root.RootElement, SettingIdOf(action.Id));
      var stepper = row is null ? null : FindClass(row, "awaex-set-stepper");
      if (stepper is null) return false;
      var buttons = stepper.ElementChildren.ToList();
      Element? target = null;
      foreach (var button in buttons)
      {
        if (!button.Classes.Contains("awaex-set-stepper-btn")) continue;
        var label = button.GetAttribute("aria-label") ?? string.Empty;
        if (delta > 0 && label.Contains("Increase", StringComparison.OrdinalIgnoreCase)) { target = button; break; }
        if (delta < 0 && label.Contains("Decrease", StringComparison.OrdinalIgnoreCase)) { target = button; break; }
      }
      target ??= buttons[delta > 0 ? 0 : Math.Max(0, buttons.Count - 1)];
      root.Input.Click(target);
      root.RunFrame();
      return true;
    }
    finally { root.Unmount(); }
  }

  // 面板行内滑块调到目标值：优先走页面登记的 SetXxx，没登记时才回退到离屏模拟。
  public static bool SetSlider(SettingAction action, double target) => Applying(() => SetSliderCore(action, target));

  static bool SetSliderCore(SettingAction action, double target)
  {
    var settingId = SettingIdOf(action.Id);
    if (SettingWriters.TryInvokeDouble(settingId, target)) return true;
    var page = SettingsPageIndex.CreatePageForSetting(settingId);
    if (page is null) return false;
    var root = new UIRoot();
    try
    {
      root.Mount(page);
      root.RunFrame();
      var row = FindRow(root.RootElement, settingId);
      var slider = row is null ? null : FindSlot(row, "slider");
      if (slider is null) return false;
      // 设置页重新挂载后的当前值才是权威值；面板行只是旧快照
      double current = ParseDouble(slider.GetAttribute("aria-valuenow"), action.SliderValue);
      if (Math.Abs(target - current) < 0.0001) return true;
      root.Input.Click(slider);
      root.RunFrame();
      double step = MeasureStep(root, slider, current, action.SliderValue);
      if (step <= 0) return false;
      int steps = (int)Math.Round((target - current) / step);
      if (steps == 0) return false;
      var key = steps > 0 ? PhysicalKey.ArrowRight : PhysicalKey.ArrowLeft;
      for (int i = 0; i < Math.Min(Math.Abs(steps), 128); i++)
      {
        root.Input.DispatchKey(new RawKeyEvent(RawKeyEventType.Down, key, KeyModifiers.None, false, 0, TimeSpan.Zero));
        root.RunFrame();
      }
      return true;
    }
    finally { root.Unmount(); }
  }

  // 方向键步长可能在到达边界时变 0，先往可移动方向测
  static double MeasureStep(UIRoot root, Element slider, double current, double fallback)
  {
    var forward = current < fallback;
    var key = forward ? PhysicalKey.ArrowRight : PhysicalKey.ArrowLeft;
    root.Input.DispatchKey(new RawKeyEvent(RawKeyEventType.Down, key, KeyModifiers.None, false, 0, TimeSpan.Zero));
    root.RunFrame();
    double moved = Math.Abs(ParseDouble(slider.GetAttribute("aria-valuenow"), current) - current);
    if (moved > 0)
    {
      var back = forward ? PhysicalKey.ArrowLeft : PhysicalKey.ArrowRight;
      root.Input.DispatchKey(new RawKeyEvent(RawKeyEventType.Down, back, KeyModifiers.None, false, 0, TimeSpan.Zero));
      root.RunFrame();
    }
    return moved;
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
