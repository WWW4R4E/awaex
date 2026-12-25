using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using awaex.Settings.Catalogs;
using awaex.UI;

namespace awaex.Plugins;

// 主窗口发布 client.set_script / client.keymap 快照，设置页（独立窗口）订阅显示。
public static class ClientLuaStore
{
  static IReadOnlyList<ClientScript> _scripts = Array.Empty<ClientScript>();
  static IReadOnlyList<ClientBinding> _bindings = Array.Empty<ClientBinding>();
  static IReadOnlyList<ClientAction> _actions = Array.Empty<ClientAction>();
  static IReadOnlyList<ClientDiagnostic> _diagnostics = Array.Empty<ClientDiagnostic>();

  public static IReadOnlyList<ClientScript> Scripts => _scripts;
  public static IReadOnlyList<ClientBinding> Bindings => _bindings;
  public static IReadOnlyList<ClientAction> Actions => _actions;
  public static IReadOnlyList<ClientDiagnostic> Diagnostics => _diagnostics;
  public static bool Enabled { get; private set; } = true;
  public static DateTimeOffset? LoadedAt { get; private set; }
  public static string? LastError { get; private set; }

  public static event Action? Changed;

  public static void Update(
    IReadOnlyList<ClientScript>? scripts,
    IReadOnlyList<ClientBinding>? bindings,
    IReadOnlyList<ClientAction>? actions,
    IReadOnlyList<ClientDiagnostic>? diagnostics,
    bool enabled,
    string? lastError = null,
    DateTimeOffset? loadedAt = null)
  {
    _scripts = scripts?.ToArray() ?? Array.Empty<ClientScript>();
    _bindings = bindings?.ToArray() ?? Array.Empty<ClientBinding>();
    _actions = actions?.ToArray() ?? Array.Empty<ClientAction>();
    _diagnostics = diagnostics?.ToArray() ?? Array.Empty<ClientDiagnostic>();
    Enabled = enabled;
    LastError = string.IsNullOrWhiteSpace(lastError) ? null : lastError;
    LoadedAt = loadedAt ?? DateTimeOffset.UtcNow;
    NotifyChanged();
  }

  public static void Update(
    IReadOnlyList<ClientScript>? scripts,
    ClientKeymapInfo? keymap,
    bool enabled,
    string? lastError = null,
    DateTimeOffset? loadedAt = null)
  {
    Update(
      scripts,
      keymap?.Bindings,
      keymap?.Actions,
      keymap?.Diagnostics,
      enabled,
      lastError,
      loadedAt);
  }

  public static void UpdateScripts(
    IReadOnlyList<ClientScript>? scripts,
    bool enabled,
    string? lastError = null,
    DateTimeOffset? loadedAt = null)
  {
    Update(scripts, _bindings, _actions, _diagnostics, enabled, lastError, loadedAt);
  }

  // 保留上一次快照，只发布连接/加载错误。
  public static void UpdateError(string? message, bool enabled = true)
  {
    Enabled = enabled;
    LastError = string.IsNullOrWhiteSpace(message) ? "Unknown error" : message;
    LoadedAt = DateTimeOffset.UtcNow;
    NotifyChanged();
  }

  public static void Reset()
  {
    _scripts = Array.Empty<ClientScript>();
    _bindings = Array.Empty<ClientBinding>();
    _actions = Array.Empty<ClientAction>();
    _diagnostics = Array.Empty<ClientDiagnostic>();
    Enabled = true;
    LoadedAt = null;
    LastError = null;
    NotifyChanged();
  }

  static void NotifyChanged()
  {
    try { Changed?.Invoke(); } catch { }
  }
}

// 把设置窗口的 Plugins 页接回运行中的会话控制器；
// 由 MainPage.OnMount 注册、OnUnmount 清理（同 HostBridge）。
public static class ClientLuaBridge
{
  // 重读 init.lua → client.set_script → client.keymap → 发布到 ClientLuaStore；
  // 由 设置 ▸ Plugins ▸ Reload plugins 调用。
  public static Func<Task>? Reload { get; set; }

  public static Func<IReadOnlyList<ClientScript>, Task>? ApplyScripts { get; set; }

  public static Func<Task>? RefreshKeymap { get; set; }

  public static Func<string, Task>? PerformAction { get; set; }

  // 经 client.key 转发给 Rex，让 Lua 先处理按键。
  public static Func<string, Task>? ForwardKey { get; set; }

  public static void Clear()
  {
    Reload = null;
    ApplyScripts = null;
    RefreshKeymap = null;
    PerformAction = null;
    ForwardKey = null;
  }
}
