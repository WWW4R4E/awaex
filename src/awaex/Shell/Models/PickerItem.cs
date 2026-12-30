using System;
using System.Collections.Generic;
using AwAUI.Svg;
using awaex.Settings;

namespace awaex.Shell.Models;

public enum PickerItemKind
{
  Row,
  Separator,
}

// 选择器的行数据。输入框换成 awaex 自己的 PickerInput 后，Shadcn CommandInput 内部的
// 过滤 / 高亮状态不再可用，调用方只提供数据，过滤与上下键导航统一由 CommandPicker 负责。
public sealed record PickerItem(
  // 身份标识，激活时回传给 CommandPicker.OnSelect。
  string Id,
  // 主标题，既是显示文本也是默认过滤文本。
  string Text,
  PickerItemKind Kind = PickerItemKind.Row,
  // 参与匹配但不显示的额外文本；缺省用 Text。可用换行分隔多段。
  string? FilterText = null,
  // 主标题下方的次要文字。
  string? Detail = null,
  // 行尾标签（如设置项状态、当前标签）。
  string? Badge = null,
  // 行尾按键提示。
  IReadOnlyList<string>? Keys = null,
  // 标题前方的等宽前缀（如标签浮窗的 >_）。
  string? LeadingText = null,
  // 标题前方的图标。
  SvgDocument? LeadingIcon = null,
  // 行尾勾选标记。
  bool Checked = false,
  // 过滤词不命中时也保留该行（如会话切换末尾的「新建会话」）。
  bool ForceMount = false,
  // 行内复用设置页原生控件的动作（Switch / Select / Slider / Stepper）。
  SettingAction? Setting = null)
{
  public static PickerItem Separator(string id) => new(id, string.Empty, PickerItemKind.Separator);
}

// 过滤 / 导航规则只有这一份：CommandPicker 渲染与各调用方的数字键直选都走这里，避免顺序漂移。
public static class PickerFilter
{
  // 返回可见行（含分隔线，但去掉首尾与连续的分隔线）。
  public static List<PickerItem> Visible(IReadOnlyList<PickerItem> items, string? query,
    Func<string, string, double>? filter = null)
  {
    var q = (query ?? string.Empty).Trim();
    var list = new List<PickerItem>(items.Count);
    foreach (var item in items)
    {
      if (item.Kind == PickerItemKind.Separator)
      {
        if (list.Count > 0 && list[list.Count - 1].Kind != PickerItemKind.Separator) list.Add(item);
        continue;
      }
      if (item.ForceMount || q.Length == 0 || Matches(item, q, filter)) list.Add(item);
    }
    while (list.Count > 0 && list[list.Count - 1].Kind == PickerItemKind.Separator) list.RemoveAt(list.Count - 1);
    return list;
  }

  // 可选中行（去掉分隔线），上下键与数字键都按这个顺序。
  public static List<PickerItem> Navigable(IReadOnlyList<PickerItem> items, string? query,
    Func<string, string, double>? filter = null)
  {
    var rows = Visible(items, query, filter);
    var list = new List<PickerItem>(rows.Count);
    foreach (var row in rows)
      if (row.Kind == PickerItemKind.Row) list.Add(row);
    return list;
  }

  public static bool Matches(PickerItem item, string query, Func<string, string, double>? filter = null)
  {
    var text = item.FilterText ?? item.Text;
    if (filter is not null) return filter(text, query) > 0;
    return MatchesText(text, query);
  }

  // 过滤文本可用换行分隔多段（主标题 / 会话名 / id），任一段命中即可。
  public static bool MatchesText(string text, string query)
  {
    foreach (var line in text.Split('\n'))
      if (line.Contains(query, StringComparison.OrdinalIgnoreCase) || IsSubsequence(query, line)) return true;
    return false;
  }

  static bool IsSubsequence(string query, string text)
  {
    int at = 0;
    foreach (var ch in text)
    {
      if (at >= query.Length) return true;
      if (char.ToLowerInvariant(ch) == char.ToLowerInvariant(query[at])) at++;
    }
    return at >= query.Length;
  }
}
