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
    AppInstance.ApplyEndpointArg(args);

    // Primary pane keeps the original lazy engine; every extra pane gets its own engine
    // and canvas (multi-pane: one libghostty-vt replica + one /api/data stream per block).
    var engine = new Lazy<GhosttyVtEngine>(() => new GhosttyVtEngine());
    AppServices.RexClientFactory = () => new RexSessionClient();
    AppServices.TerminalEngineFactory = () => engine.Value;
    AppServices.TerminalCanvasFactory = () => new GhosttyTerminalCanvas(engine.Value);
    AppServices.PaneTerminalEngineFactory = () => new GhosttyVtEngine();
    AppServices.PaneTerminalCanvasFactory = e => new GhosttyTerminalCanvas(e);
    AppServices.PlayNotificationSound = PlayNotificationSound;

    // D3D11 swapchain reads this at creation time; Vulkan/OpenGL backends ignore it.
    Environment.SetEnvironmentVariable("AWAUI_D3D11_VSYNC",
      SettingsStore.GetBool("interface.enable_vsync") ? "1" : "0");

    // Renderer choice is startup-time only. AWAUI_RENDERER is the host's backend switch:
    // "vulkan" (Linux) and "software" are the only overrides; Auto uses D3D11/Metal/GLES.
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
      // One process + one tray icon for repeated launches; secondary launches forward
      // their arguments here and open another window in this process.
      .UseSingleInstance(AppInstance.AppId,
        activation => AppInstance.OnSecondaryLaunch(activation.Arguments),
        activateMainWindow: false)
      // Tray-resident mode: closing the last window must not kill the process while
      // "Minimize to Tray on Quit" is active; TrayService adjusts the mode per settings.
      .UseShutdownMode(ShutdownMode.OnExplicitShutdown)
#if DEBUG
      // DevTools 只进 Debug 构建（见 csproj），Release 与发布输出里没有它：
      // F12 拾取元素，Ctrl+Shift+I / Cmd+Option+I 开关面板，--devtools 启动即打开
      .UseDevTools()
      .UseDevToolsPanel()
#endif
      .RunApplication(new App("Desktop"), args);
  }

  // 不打包音频资源，按状态用不同频率的蜂鸣在 Windows 上提供提示音。
  static void PlayNotificationSound(string sound)
  {
    if (!OperatingSystem.IsWindows()) return;
    double volume = Math.Clamp(awaex.Settings.SettingsStore.GetDouble("interface.sound_volume"), 0, 1);
    if (volume <= 0) return;
    int frequency = sound switch
    {
      "Bell" => 750,
      "Loading" => 440,
      "Attention" => 620,
      "Error" => 260,
      "Success" => 880,
      _ => 600,
    };
    try { Console.Beep(frequency, Math.Max(20, (int)Math.Round(90 * volume))); }
    catch { /* Audio device unavailable; notifications still arrive visually. */ }
  }
}
