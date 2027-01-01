using AwAUI;
using AwAUI.Platform;
using AwAUI.Shadcn;
using AwAUI.UI;
using awaex.I18n;
using awaex.Settings.Catalogs;
using awaex.Windowing;
using awaex.Shell.Services;
using awaex.Shell.ViewModels;
using awaex.Views.Workspace;

namespace awaex;

public static class AppComposition
{
  public static RexAppService RexApp { get; } = new();
  public static MainViewModel? Main { get; internal set; }


  public static Node CreateMainPage(string platformLabel, bool createSession = false) =>
    Context.Provide<RexAppService>(RexApp,
      Context.Provide<MainViewModel>(Main!,
        new MainPage { PlatformLabel = platformLabel, CreateSessionOnConnect = createSession }));
}

public sealed class App : Application
{
  public string PlatformLabel { get; }

  public App(string platformLabel = "Cross-Platform") => PlatformLabel = platformLabel;

  public App() : this("Cross-Platform")
  {
  }

  public override void Initialize()
  {
    ThemeStore.Load();
    awaex.Settings.ConfigWatcher.Start();
    ShadcnTheme.Register();
    AppComposition.RexApp.GetPlatform = () => Platform;
    AppComposition.RexApp.T = s => LanguageService.Translate(s, LanguageService.Current);
    AppComposition.RexApp.TFormat = (s, args) => LanguageService.TranslateFormat(s, args);
    AppComposition.Main = new MainViewModel(AppComposition.RexApp);
  }

  // 每端的入口构建器把主视图放到合适的位置：桌面端放进主窗口，浏览器 / 移动端 / 无头测试直接作为整个视图
  protected override Node CreateMainView() => AppComposition.CreateMainPage(PlatformLabel);

  // 只在桌面端生效；未设置的标题默认取程序集名，窗口默认居中
  protected override void ConfigureMainWindow(WindowOptions options)
  {
    options.Title = "awaex";
    options.Size = new Size(1200, 780);
    WindowAppearance.Configure(options);
  }
}
