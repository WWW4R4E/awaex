using System;
using System.Collections.Generic;

namespace awaex.Plugins;

public sealed record ClientBindingRow(
  string Id,
  string Keys,
  string Action,
  string ActionTitle,
  string? Mode,
  string? Source,
  string? Diagnostic);

public sealed record ClientDiagnosticRow(
  string Id,
  string Severity,
  string Message,
  string? Source,
  string? Action,
  string? Key,
  string? Mode);

// PluginsSettings 与 ShortcutsSettings 共用的纯展示格式化工具。
public static class ClientLuaDisplay
{
  // 插件设置页只展示来自 Lua / 插件侧的动作与绑定；服务器内置 block 动作
  // （source 为空）在命令面板与快捷键体系里可见，不在插件页重复列出。
  public static bool HasPluginSource(ClientAction action) =>
    !string.IsNullOrWhiteSpace(action.Source);

  public static bool HasPluginSource(ClientBinding binding) =>
    !string.IsNullOrWhiteSpace(binding.Source);

  public static string FormatKeys(IReadOnlyList<string>? keys)
  {
    if (keys is null || keys.Count == 0) return "—";
    return string.Join(" ", keys);
  }

  public static string ActionTitleOf(string action, IReadOnlyList<ClientAction>? actions)
  {
    if (actions is not null)
    {
      for (int i = 0; i < actions.Count; i++)
      {
        var item = actions[i];
        if (!string.Equals(item.Name, action, StringComparison.Ordinal)) continue;
        if (!string.IsNullOrWhiteSpace(item.Title)) return item.Title!;
        break;
      }
    }
    return action;
  }

  public static string ActionLabel(ClientAction action) =>
    string.IsNullOrWhiteSpace(action.Title) ? action.Name : action.Title!;

  public static string ActionHint(ClientAction action)
  {
    var parts = new List<string>(4);
    if (!string.IsNullOrWhiteSpace(action.Kind)) parts.Add(action.Kind!);
    if (!string.IsNullOrWhiteSpace(action.Category)) parts.Add(action.Category!);
    if (action.Repeats) parts.Add("repeats");
    if (!string.IsNullOrWhiteSpace(action.Source)) parts.Add("source: " + action.Source);
    if (parts.Count == 0) parts.Add(action.Name);
    return string.Join(" · ", parts);
  }

  public static string BindingHint(ClientBindingRow row)
  {
    var parts = new List<string>(4);
    if (!string.IsNullOrWhiteSpace(row.Action)
      && !string.Equals(row.Action, row.ActionTitle, StringComparison.Ordinal))
      parts.Add(row.Action);
    if (!string.IsNullOrWhiteSpace(row.Mode)) parts.Add("mode: " + row.Mode);
    if (!string.IsNullOrWhiteSpace(row.Source)) parts.Add("source: " + row.Source);
    if (!string.IsNullOrWhiteSpace(row.Diagnostic)) parts.Add(row.Diagnostic);
    return parts.Count == 0 ? "Rex keymap" : string.Join(" · ", parts);
  }

  public static IReadOnlyList<ClientBindingRow> BindingRows(
    IReadOnlyList<ClientBinding>? bindings,
    IReadOnlyList<ClientAction>? actions,
    IReadOnlyList<ClientDiagnostic>? diagnostics)
  {
    if (bindings is null || bindings.Count == 0) return Array.Empty<ClientBindingRow>();
    var rows = new List<ClientBindingRow>(bindings.Count);
    for (int i = 0; i < bindings.Count; i++)
    {
      var b = bindings[i];
      var keys = FormatKeys(b.Keys);
      var title = ActionTitleOf(b.Action, actions);
      var diagnostic = DiagnosticFor(b, keys, diagnostics);
      var id = b.Action + "|" + keys + "|" + (b.Mode ?? string.Empty) + "|"
        + (b.Source ?? string.Empty) + "|" + i;
      rows.Add(new ClientBindingRow(id, keys, b.Action, title, b.Mode, b.Source, diagnostic));
    }
    return rows;
  }

  public static IReadOnlyList<ClientDiagnosticRow> DiagnosticRows(
    IReadOnlyList<ClientDiagnostic>? diagnostics)
  {
    if (diagnostics is null || diagnostics.Count == 0) return Array.Empty<ClientDiagnosticRow>();
    var rows = new List<ClientDiagnosticRow>(diagnostics.Count);
    for (int i = 0; i < diagnostics.Count; i++)
    {
      var d = diagnostics[i];
      var id = (d.Severity ?? string.Empty) + "|" + (d.Source ?? string.Empty) + "|"
        + (d.Message ?? string.Empty) + "|" + i;
      rows.Add(new ClientDiagnosticRow(
        id,
        string.IsNullOrWhiteSpace(d.Severity) ? "warning" : d.Severity,
        d.Message ?? string.Empty,
        d.Source,
        d.Action,
        d.Key,
        d.Mode));
    }
    return rows;
  }

  public static string? DiagnosticFor(
    ClientBinding binding,
    string keysText,
    IReadOnlyList<ClientDiagnostic>? diagnostics)
  {
    if (diagnostics is null || diagnostics.Count == 0) return null;
    for (int i = 0; i < diagnostics.Count; i++)
    {
      var d = diagnostics[i];
      bool actionMatch = string.IsNullOrWhiteSpace(d.Action)
        || string.Equals(d.Action, binding.Action, StringComparison.Ordinal);
      if (!actionMatch) continue;

      bool keyMatch = string.IsNullOrWhiteSpace(d.Key)
        || string.Equals(d.Key, keysText, StringComparison.Ordinal);
      if (!keyMatch) continue;

      bool modeMatch = string.IsNullOrWhiteSpace(d.Mode)
        || string.Equals(d.Mode, binding.Mode ?? string.Empty, StringComparison.Ordinal);
      if (!modeMatch) continue;

      // Require at least one matching selector so unrelated global diagnostics are not repeated on every row.
      if (string.IsNullOrWhiteSpace(d.Action)
        && string.IsNullOrWhiteSpace(d.Key)
        && string.IsNullOrWhiteSpace(d.Mode))
        continue;

      return d.Message;
    }
    return null;
  }

  public static string DiagnosticHint(ClientDiagnosticRow row)
  {
    var parts = new List<string>(4);
    if (!string.IsNullOrWhiteSpace(row.Source)) parts.Add(row.Source!);
    if (!string.IsNullOrWhiteSpace(row.Action)) parts.Add("action: " + row.Action);
    if (!string.IsNullOrWhiteSpace(row.Key)) parts.Add("key: " + row.Key);
    if (!string.IsNullOrWhiteSpace(row.Mode)) parts.Add("mode: " + row.Mode);
    return parts.Count == 0 ? row.Severity : string.Join(" · ", parts);
  }
}
