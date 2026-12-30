using System;
using System.Collections.Generic;

namespace awaex.Settings;

// 将设置窗口广播到本进程所有已打开的主窗口；各 MainPage 在 OnMount/OnUnmount 注册与注销回调。
public static class SettingsBridge
{
  public sealed class Handlers
  {
    public Action<string, double, double>? ApplyFont { get; set; }
    public Action<bool>? ApplyDark { get; set; }
    public Action<string>? Connect { get; set; }
    public Action<string>? ApplyTabPlacement { get; set; }
    public Action? ApplyWindowAppearance { get; set; }
    public Action? ApplyCommon { get; set; }
    public Action<CommonSettings.TerminalOptions>? ApplyTerminalOptions { get; set; }
    public Action? ApplyProgramIcons { get; set; }
    public Action? ApplyTray { get; set; }
    public Func<string>? GetStatusText { get; set; }
  }

  static readonly object Sync = new();
  static readonly List<Handlers> Registered = new();

  public static void Register(Handlers handlers)
  {
    if (handlers is null) return;
    lock (Sync)
    {
      if (!Registered.Contains(handlers)) Registered.Add(handlers);
      ApplyFont += handlers.ApplyFont;
      ApplyDark += handlers.ApplyDark;
      Connect += handlers.Connect;
      ApplyTabPlacement += handlers.ApplyTabPlacement;
      ApplyWindowAppearance += handlers.ApplyWindowAppearance;
      ApplyCommon += handlers.ApplyCommon;
      ApplyTerminalOptions += handlers.ApplyTerminalOptions;
      ApplyProgramIcons += handlers.ApplyProgramIcons;
      ApplyTray += handlers.ApplyTray;
      GetStatusText += handlers.GetStatusText;
    }
  }

  public static void Unregister(Handlers handlers)
  {
    if (handlers is null) return;
    lock (Sync)
    {
      if (!Registered.Remove(handlers)) return;
      ApplyFont -= handlers.ApplyFont;
      ApplyDark -= handlers.ApplyDark;
      Connect -= handlers.Connect;
      ApplyTabPlacement -= handlers.ApplyTabPlacement;
      ApplyWindowAppearance -= handlers.ApplyWindowAppearance;
      ApplyCommon -= handlers.ApplyCommon;
      ApplyTerminalOptions -= handlers.ApplyTerminalOptions;
      ApplyProgramIcons -= handlers.ApplyProgramIcons;
      ApplyTray -= handlers.ApplyTray;
      GetStatusText -= handlers.GetStatusText;
    }
  }

  public static Action<string, double, double>? ApplyFont { get; set; }
  public static Action<bool>? ApplyDark { get; set; }
  public static Action<string>? Connect { get; set; }
  // 界面 ▸ 标签位置 → 主窗口侧栏 / 工具栏布局。
  public static Action<string>? ApplyTabPlacement { get; set; }
  // 界面 ▸ 窗口 / 主题 ▸ 外观 → 实时窗口外观。
  public static Action? ApplyWindowAppearance { get; set; }
  // 通用 UI 设置 → 当前 UI 根的 CSS 变量与主题。
  public static Action? ApplyCommon { get; set; }
  // 通用终端 / 应用选项 → 活动终端会话与画布。
  public static Action<CommonSettings.TerminalOptions>? ApplyTerminalOptions { get; set; }
  // 重读终端相关设置并广播给所有主窗口；设置页改动可能影响终端的项之后调用。
  public static void ApplyTerminalOptionsFromSettings()
    => ApplyTerminalOptions?.Invoke(CommonSettings.ReadTerminalOptions());
  // 程序图标主题变更 → 清理图标缓存并刷新标签与侧栏图标。
  public static Action? ApplyProgramIcons { get; set; }
  // 界面 ▸ 应用托盘开关 → 实时托盘图标与关闭行为。
  public static Action? ApplyTray { get; set; }
  public static Func<string>? GetStatusText { get; set; }
  // 搜索跳转的目标设置行 ID，供折叠页面自动展开定位。
  public static string PendingSettingFocusId { get; set; } = string.Empty;
  // 打开设置窗口时指定的分类（如从应用菜单进入）。
  public static string PendingCategory { get; set; } = string.Empty;
  // 设置页「添加主机…」→ 主窗口关闭设置、回到主窗口并打开远程连接浮层。
  public static Action? RequestRemoteConnect { get; set; }
  // 设置页 / 侧栏「编辑主机」→ 主窗口打开编辑浮层。
  public static Action<string, string, string>? RequestEditHost { get; set; }
  // 由设置页注册：关掉自己那个窗口，让主窗口拿回焦点。
  public static Action? CloseSettingsWindow { get; set; }

  private static Action<string>? _settingFocusRequested;
  public static event Action<string>? SettingFocusRequested
  {
    add => _settingFocusRequested += value;
    remove => _settingFocusRequested -= value;
  }
  public static void RequestSettingFocus(string settingId) => _settingFocusRequested?.Invoke(settingId);
}
