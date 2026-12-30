using AwAUI;
using AwAUI.UI;
using awaex.Shell.Services;
using awaex.Shell.ViewModels;
using awaex.Views.Workspace;

namespace awaex.Tests;

// MVVM 拆分后 MainPage 通过注入获取 MainViewModel；测试用独立的服务实例装配，避免跨用例共享状态。
public static class TestViews
{
  public static Node MainPage()
  {
    var server = new RexAppService();
    var vm = new MainViewModel(server);
    return Context.Provide<MainViewModel>(vm,
      Context.Provide<RexAppService>(server, new MainPage()));
  }
}
