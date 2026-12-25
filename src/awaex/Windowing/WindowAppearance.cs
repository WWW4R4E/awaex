using System;
using AwAUI;
using AwAUI.Platform;
using AwAUI.UI;
using awaex.Settings;
using awaex;

namespace awaex.Windowing;

// 将窗口外观设置映射到 AwAUI 原生窗口：扩展客户区、系统材质、圆角与明暗主题。
// 由启动引导与各桌面窗口共用。
public static class WindowAppearance
{
  public const string DefaultBackdrop = "Acrylic";
  public const string PositionKey = "interface.window_position";
  public const string SizeKey = "interface.window_size";

  public static bool UseBackdropBlur =>
    SettingsStore.GetBool("interface.use_backdrop_blur");

  public static bool RestorePositionEnabled =>
    SettingsStore.GetBool("interface.restore_window_position");

  // "None"/"Solid" 都映射到无系统材质，二者区别由 IsSolidBackdrop 与窗口透明背景决定。
  public static WindowBackdrop BackdropFromSetting(string? value) => value switch
  {
    "Mica" => WindowBackdrop.Mica,
    "MicaAlt" => WindowBackdrop.MicaAlt,
    "Acrylic" => WindowBackdrop.Acrylic,
    "Vibrancy" => WindowBackdrop.Vibrancy,
    "Glass" => WindowBackdrop.Glass,
    "Auto" => WindowBackdrop.Auto,
    _ => WindowBackdrop.None,
  };

  // "Solid" 不用系统材质，但窗口与 UI 根节点都不透明；"None" 则保持透明。
  public static bool IsSolidBackdrop =>
    string.Equals(SettingsStore.GetString("themes.window_backdrop"), "Solid", StringComparison.Ordinal);

  public static bool HasSystemBackdrop =>
    BackdropFromSetting(SettingsStore.GetString("themes.window_backdrop")) != WindowBackdrop.None;

  // UI 根节点保持透明以透出系统材质；"Solid" 无论 use_transparent_background 如何都填充不透明背景。
  public static bool TransparentRoot =>
    !IsSolidBackdrop && (SettingsStore.GetBool("themes.use_transparent_background") || HasSystemBackdrop);

  // 必须在 Show() 前调用：部分选项（尤其 X11）仅在创建窗口时生效。
  public static void Configure(WindowOptions options)
  {
    options.AppId = "awaex";
    options.Icon = AppIcon.Bitmap;
    options.Decorations = WindowDecorations.ExtendClientArea;
    options.Backdrop = UseBackdropBlur
      ? BackdropFromSetting(SettingsStore.GetString("themes.window_backdrop"))
      : WindowBackdrop.None;
    options.TransparentBackground = !IsSolidBackdrop &&
      SettingsStore.GetBool("themes.use_transparent_background");
    options.CornerPreference = WindowCornerPreference.Round;
    if (RestorePositionEnabled && TryLoadBounds(out var position, out var size))
    {
      options.Position = position;
      options.Size = size;
    }
    // Microsoft recommends <= 330 epx so Win11 Snap Layouts narrow zones stay available.
    options.MinWidth = 330;
    options.MinHeight = 280;
    options.Theme = CommonSettings.ResolveDark() ? WindowTheme.Dark : WindowTheme.Light;
  }

  // 仅更新显示后可变项；Decorations 与 TransparentBackground 只能在 Configure 中设置，Win32 上 Show() 后再赋值会抛异常。
  // "Solid"/"None" 的即时切换由各页面的 TransparentRoot 体现。
  public static void Apply(Window window)
  {
    window.Backdrop = !UseBackdropBlur || IsSolidBackdrop
      ? WindowBackdrop.None
      : BackdropFromSetting(SettingsStore.GetString("themes.window_backdrop"));
    window.CornerPreference = WindowCornerPreference.Round;
    window.Theme = CommonSettings.ResolveDark() ? WindowTheme.Dark : WindowTheme.Light;
  }

  public static void ApplyTheme(Window window, bool dark) =>
    window.Theme = dark ? WindowTheme.Dark : WindowTheme.Light;

  public static void PersistBounds(Window window)
  {
    if (!RestorePositionEnabled || window.WindowState == WindowState.Maximized) return;
    var p = window.Position;
    var s = window.ClientSize;
    if (s.Width <= 0 || s.Height <= 0) return;
    SettingsStore.SetString(PositionKey, FormattableString.Invariant($"{p.X},{p.Y}"));
    SettingsStore.SetString(SizeKey, FormattableString.Invariant($"{s.Width},{s.Height}"));
  }

  static bool TryLoadBounds(out Point position, out Size size)
  {
    position = default;
    size = default;
    var p = SettingsStore.GetString(PositionKey);
    var s = SettingsStore.GetString(SizeKey);
    if (p.Length == 0 || s.Length == 0) return false;
    var pv = p.Split(',');
    var sv = s.Split(',');
    if (pv.Length != 2 || sv.Length != 2) return false;
    if (!float.TryParse(pv[0], System.Globalization.NumberStyles.Float,
        System.Globalization.CultureInfo.InvariantCulture, out float x) ||
      !float.TryParse(pv[1], System.Globalization.NumberStyles.Float,
        System.Globalization.CultureInfo.InvariantCulture, out float y) ||
      !float.TryParse(sv[0], System.Globalization.NumberStyles.Float,
        System.Globalization.CultureInfo.InvariantCulture, out float w) ||
      !float.TryParse(sv[1], System.Globalization.NumberStyles.Float,
        System.Globalization.CultureInfo.InvariantCulture, out float h))
      return false;
    if (w < 330 || h < 280) return false;
    position = new Point(x, y);
    size = new Size(w, h);
    return true;
  }
}
