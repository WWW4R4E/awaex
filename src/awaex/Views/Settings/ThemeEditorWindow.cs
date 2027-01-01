using AwAUI;
using AwAUI.Platform;
using AwAUI.UI;
using awaex.Platform;
using awaex.Settings;
using awaex.Settings.Catalogs;
using awaex.Windowing;

namespace awaex.Views.Settings;

// 主题编辑器窗口入口：同一时刻只有一个编辑器，重复打开时激活已有窗口。
public static class ThemeEditorWindow
{
  public const string Key = "awaex-theme-editor";

  public static void Open(Window? owner, bool dark, Theme? theme = null)
  {
    ThemePalette.SetPreviewOverride(null);
    Application.Current?.WindowManager?.OpenOrActivate(Key + (dark ? "-dark" : "-light"), () =>
    {
      var options = new WindowOptions
      {
        Title = "awaex · Theme Editor",
        Size = new Size(1040, 780),
        MinWidth = 640,
        MinHeight = 480,
        StartupLocation = WindowStartupLocation.CenterOwner,
      };
      WindowAppearance.Configure(options);
      return new Window(options) { Content = new ThemeEditorPage { InitialTheme = theme, IsDark = dark } };
    }, owner);
  }
}
