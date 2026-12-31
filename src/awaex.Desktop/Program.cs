using System;
using AwAUI.Desktop;
using AwAUI.UI;
using Awaex;
using Awaex.Desktop.Terminal;
using Awaex.Protocol;
using awaex.Settings;
using awaex.Settings.Catalogs;
using awaex.Platform;

namespace awaex.Desktop;

public static class Program
{
  public static int Main(string[] args)
  {
    // ssh 首次登录时由 ssh 自己把 awaex 当 SSH_ASKPASS 助手拉起：只写口令到标准输出就退出，
    // 必须在单实例注册与界面之前返回，否则会抢主窗口或死等。
    if (awaex.Platform.SshAskpass.TryServe(out int askpassExit)) return askpassExit;

    // 共享 SSH 隧道由 awaex 进程持有，退出时必须收掉后台 ssh.exe，避免残留转发进程。
    AppDomain.CurrentDomain.ProcessExit += (_, _) => SshTunnelPool.DisposeAsync().GetAwaiter().GetResult();

    AppInstance.ApplyEndpointArg(args);

    // 宿主 primary 槽位只供首个 block 使用；切 tab 与各分屏均由 Block*Factory 创建独立引擎与画布。
    var engine = new Lazy<GhosttyVtEngine>(() => new GhosttyVtEngine());
    AppServices.RexClientFactory = () => new RexSessionClient();
    AppServices.TerminalEngineFactory = () => engine.Value;
    AppServices.TerminalCanvasFactory = () => new GhosttyTerminalCanvas(engine.Value);
    AppServices.BlockTerminalEngineFactory = () => new GhosttyVtEngine();
    AppServices.BlockTerminalCanvasFactory = e => new GhosttyTerminalCanvas(e);
    AppServices.SnapshotCompleteProbe = GhosttyVtEngine.IsCompleteSnapshot;
    AppServices.PlayNotificationSound = NotificationSound.Play;

    Environment.SetEnvironmentVariable("AWAUI_D3D11_VSYNC",
      SettingsStore.GetBool("interface.enable_vsync") ? "1" : "0");

    string gpuDriver = GpuDriverOptions.Normalize(
      SettingsStore.GetString("interface.preferred_gpu_driver"));
    var rendererOverride = GpuDriverOptions.RendererEnvironmentValue(gpuDriver);
    if (rendererOverride is not null)
      Environment.SetEnvironmentVariable("AWAUI_RENDERER", rendererOverride);
    else
      Environment.SetEnvironmentVariable("AWAUI_RENDERER", null);

    var builder = AwAppBuilder.Create();
    if (string.Equals(gpuDriver, GpuDriverOptions.Software, StringComparison.Ordinal))
      builder.UseSoftwareRenderer();
    else
      builder.UseGpuRenderer();

    return builder
      .UseSingleInstance(AppInstance.AppId,
        activation => AppInstance.OnSecondaryLaunch(activation.Arguments),
        activateMainWindow: false)
      .UseShutdownMode(ShutdownMode.OnExplicitShutdown)
#if DEBUG
      .UseDevTools()
      .UseDevToolsPanel()
#endif
      .RunApplication(new App("Desktop"), args);
  }
}
