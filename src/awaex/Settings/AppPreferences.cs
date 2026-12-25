using System;
using AwAUI.Platform;
using awaex.Platform;
using awaex.Settings.Catalogs;

namespace awaex.Settings;

// 终端设置的兼容视图；读写统一走 SettingsStore，不存在第二份偏好文件。
public sealed class AppPreferences
{
  // 本地 Rex 地址由平台解析，REX_SERVER / --endpoint 优先。
  public static string DefaultEndpoint => RexLocalEndpoint.Resolve();
  public const double MinFontSizePx = 10;
  public const double MaxFontSizePx = 24;
  public const double MinLineHeight = 1.0;
  public const double MaxLineHeight = 1.6;

  public const string KeyFontFamily = "terminal.font_family";
  public const string KeyFontSize = "terminal.font_size_px";
  public const string KeyLineHeight = "terminal.line_height";
  public const string KeyDark = "themes.dark";
  public const string KeyEndpoint = "server.endpoint";

  public string FontFamily { get; set; } = SystemFontCatalog.DefaultFamily;
  public double FontSizePx { get; set; } = 14;
  public double LineHeight { get; set; } = 1.2;
  public bool Dark { get; set; } = true;
  public string Endpoint { get; set; } = FromEnvironmentOrDefault();

  public static string FromEnvironmentOrDefault() => RexLocalEndpoint.Resolve();

  public static AppPreferences Load(PlatformServices? platform = null)
  {
    var prefs = new AppPreferences
    {
      FontFamily = SettingsStore.GetString(KeyFontFamily),
      FontSizePx = SettingsStore.GetDouble(KeyFontSize),
      LineHeight = SettingsStore.GetDouble(KeyLineHeight),
      Dark = SettingsStore.GetBool(KeyDark),
      Endpoint = SettingsStore.GetString(KeyEndpoint),
    };
    if (string.IsNullOrWhiteSpace(prefs.Endpoint)) prefs.Endpoint = FromEnvironmentOrDefault();
    prefs.Clamp();
    return prefs;
  }

  // 仅写回发生变化的项，避免默认值被固化为用户覆盖。
  public void Save(PlatformServices? platform = null)
  {
    Clamp();
    if (SettingsStore.GetString(KeyFontFamily) != FontFamily)
      SettingsStore.SetString(KeyFontFamily, FontFamily);
    if (SettingsStore.GetDouble(KeyFontSize) != FontSizePx)
      SettingsStore.SetDouble(KeyFontSize, FontSizePx);
    if (SettingsStore.GetDouble(KeyLineHeight) != LineHeight)
      SettingsStore.SetDouble(KeyLineHeight, LineHeight);
    if (SettingsStore.GetBool(KeyDark) != Dark)
      SettingsStore.SetBool(KeyDark, Dark);
    if (SettingsStore.HasOverride(KeyEndpoint)
      ? SettingsStore.GetString(KeyEndpoint) != Endpoint
      : Endpoint != FromEnvironmentOrDefault())
      SettingsStore.SetString(KeyEndpoint, Endpoint);
  }

  public void Clamp()
  {
    FontFamily = SystemFontCatalog.ResolveTerminalFamily(FontFamily);

    if (double.IsNaN(FontSizePx) || double.IsInfinity(FontSizePx)) FontSizePx = 14;
    FontSizePx = Math.Clamp(FontSizePx, MinFontSizePx, MaxFontSizePx);

    if (double.IsNaN(LineHeight) || double.IsInfinity(LineHeight)) LineHeight = 1.2;
    LineHeight = Math.Clamp(LineHeight, MinLineHeight, MaxLineHeight);

    if (string.IsNullOrWhiteSpace(Endpoint)) Endpoint = FromEnvironmentOrDefault();
    else Endpoint = Endpoint.Trim();
  }
}
