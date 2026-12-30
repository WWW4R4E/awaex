using System;
using System.Collections.Generic;

namespace awaex.Settings;

// 全应用共享的底层写入 / 应用层：设置页的 SetXxx 只做「写 store + 调 Apply*」，
// 命令面板行内控件直接调用同一套写入，不依赖设置页实例，也不模拟点击。
// 设置页仍可保留自己的 SetXxx 做状态同步，但落盘与副作用统一交这里，避免各页重复。
public static class SettingWriters
{
  // ── 应用的 bridge（按设置类别）──
  public static void ApplyCommon() => SettingsBridge.ApplyCommon?.Invoke();
  public static void ApplyWindowAppearance() => SettingsBridge.ApplyWindowAppearance?.Invoke();
  public static void ApplyTabPlacement(string value) => SettingsBridge.ApplyTabPlacement?.Invoke(value);
  public static void ApplyProgramIcons() => SettingsBridge.ApplyProgramIcons?.Invoke();
  public static void ApplyTray() => SettingsBridge.ApplyTray?.Invoke();

  // ── 每个 settingId 的写入函数（由设置页 OnMount 登记，绑定页面自己的 SetXxx）──
  static readonly object Sync = new();
  static readonly Dictionary<string, Action<bool>> Bools = new(StringComparer.Ordinal);
  static readonly Dictionary<string, Action<double>> Numbers = new(StringComparer.Ordinal);
  static readonly Dictionary<string, Action<string>> Strings = new(StringComparer.Ordinal);
  static int _revision;

  // 每次登记都递增：供 SettingActionCatalog 判断写入函数是否已就绪，避免缓存空引用。
  public static int Revision
  {
    get { lock (Sync) return _revision; }
  }

  public static void RegisterBool(string settingId, Action<bool> writer)
  {
    if (string.IsNullOrEmpty(settingId) || writer is null) return;
    lock (Sync) { Bools[settingId] = writer; _revision++; }
  }

  public static void RegisterDouble(string settingId, Action<double> writer)
  {
    if (string.IsNullOrEmpty(settingId) || writer is null) return;
    lock (Sync) { Numbers[settingId] = writer; _revision++; }
  }

  public static void RegisterString(string settingId, Action<string> writer)
  {
    if (string.IsNullOrEmpty(settingId) || writer is null) return;
    lock (Sync) { Strings[settingId] = writer; _revision++; }
  }

  public static bool TryInvokeBool(string settingId, bool value)
  {
    Action<bool>? w = null;
    lock (Sync) Bools.TryGetValue(settingId, out w);
    if (w is null) return false;
    w(value);
    return true;
  }

  public static bool TryInvokeDouble(string settingId, double value)
  {
    Action<double>? w = null;
    lock (Sync) Numbers.TryGetValue(settingId, out w);
    if (w is null) return false;
    w(value);
    return true;
  }

  public static bool TryInvokeString(string settingId, string value)
  {
    Action<string>? w = null;
    lock (Sync) Strings.TryGetValue(settingId, out w);
    if (w is null) return false;
    w(value);
    return true;
  }
}
