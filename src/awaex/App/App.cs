using AwAUI;
using AwAUI.Platform;
using AwAUI.Shadcn;
using AwAUI.UI;
using awaex.UI;
using awaex.Windowing;

namespace awaex;

public sealed class App : Application
{
  public string PlatformLabel { get; }

  public App(string platformLabel = "Cross-Platform") => PlatformLabel = platformLabel;

  public App() : this("Cross-Platform")
  {
  }

  public override void Initialize()
  {
    ShadcnTheme.Register();
  }

  // 每端的入口构建器把主视图放到合适的位置：桌面端放进主窗口，浏览器 / 移动端 / 无头测试直接作为整个视图
  protected override Node CreateMainView() => new MainPage { PlatformLabel = PlatformLabel };

  // 只在桌面端生效；未设置的标题默认取程序集名，窗口默认居中
  protected override void ConfigureMainWindow(WindowOptions options)
  {
    options.Title = "awaex";
    options.Size = new Size(1200, 780);
    WindowAppearance.Configure(options);
  }
}
