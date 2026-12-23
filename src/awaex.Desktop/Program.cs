using System;
using AwAUI.Desktop;
using AwAUI.UI;
using Awaex;
using Awaex.Desktop.Terminal;
using Awaex.Protocol;
using awaex.Settings;

namespace awaex.Desktop;

public static class Program
{
	public static int Main(string[] args)
	{
		ApplyEndpointArg(args);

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
			SettingsStore.GetBool("interface.enable_vsync", true) ? "1" : "0");

		var builder = AwAppBuilder.Create();
		// Renderer choice is startup-time only; Vulkan/OpenGL both use the GPU renderer.
		if (string.Equals(SettingsStore.GetString("interface.preferred_gpu_driver", "Auto"), "Software",
				StringComparison.OrdinalIgnoreCase))
			builder.UseSoftwareRenderer();
		else
			builder.UseGpuRenderer();

		return builder
			// Tray-resident mode: closing the last window must not kill the process while
			// "Minimize to Tray on Quit" is active; TrayService adjusts the mode per settings.
			.UseShutdownMode(ShutdownMode.OnExplicitShutdown)
#if DEBUG
			// DevTools 只进 Debug 构建（见 csproj），Release 与发布输出里没有它：
			// F12 拾取元素，Ctrl+Shift+I / Cmd+Option+I 开关面板，--devtools 启动即打开
			.UseDevTools()
#endif
			.RunApplication(new App("Desktop"), args);
	}

	/// <summary>
	/// Host system beep for Terminal Bell and per-status sounds. No audio assets are bundled;
	/// distinct tones give each status an audible cue on Windows hosts.
	/// </summary>
	static void PlayNotificationSound(string sound)
	{
		if (!OperatingSystem.IsWindows()) return;
		double volume = Math.Clamp(awaex.Settings.SettingsStore.GetDouble("interface.sound_volume", 1), 0, 1);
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

	static void ApplyEndpointArg(string[] args)
	{
		for (int i = 0; i < args.Length; i++)
		{
			string? value = null;
			if (args[i].StartsWith("--endpoint=", StringComparison.Ordinal))
				value = args[i]["--endpoint=".Length..];
			else if (args[i] == "--endpoint" && i + 1 < args.Length)
				value = args[++i];

			if (!string.IsNullOrWhiteSpace(value))
			{
				Environment.SetEnvironmentVariable("REX_SERVER", value.Trim());
				return;
			}
		}
	}
}
