using System;
using System.Collections.Generic;
using AwAUI;
using AwAUI.Platform;
using AwAUI.UI;
using awaex.Settings;
using awaex.Windowing;
using awaex.Platform;
using awaex.Views.Workspace;

namespace awaex;

// 单实例进程（由 AwAppBuilder.UseSingleInstance 的命名互斥/管道保证），但允许多个窗口；
// 重复启动会恢复已隐藏窗口或再开主窗口，所有窗口共享托盘与同一份 SettingsStore。
public static class AppInstance
{
  // 单实例通道标识，需与 WindowOptions.AppId 保持一致。
  public const string AppId = "awaex";

  // 主进程处理二次启动转发（在 UI 线程调用）。
  public static void OnSecondaryLaunch(IReadOnlyList<string>? arguments = null)
  {
    if (arguments is { Count: > 0 })
    {
      if (HasFlag(arguments, "--reload-theme"))
      {
        ConfigWatcher.Apply(2);
        if (arguments.Count == 1) return;
      }
      ApplyEndpointArg(arguments);
    }
    if (Application.Current?.Lifetime is DesktopApplicationLifetime lifetime &&
        TrayService.Current is { HasVisibleWindows: false } tray &&
        lifetime.Windows.Count > 0)
    {
      tray.RestoreAllWindows();
      return;
    }

    OpenMainWindow(createSession: true);
  }

  static bool HasFlag(IReadOnlyList<string> args, string flag)
  {
    foreach (var a in args)
      if (string.Equals(a, flag, StringComparison.OrdinalIgnoreCase)) return true;
    return false;
  }

  // createSession 为 true 时，新页面连接后立即创建默认 shell 会话。
  public static Window OpenMainWindow(bool createSession = false)
  {
    var options = new WindowOptions { Title = "awaex", Size = new Size(1200, 780) };
    WindowAppearance.Configure(options);
    var window = new Window(options)
    {
      Content = AppComposition.CreateMainPage("Desktop", createSession),
    };
    window.Show();
    return window;
  }

  // 将 --endpoint 启动参数写入进程级 REX_SERVER 覆盖值。
  public static void ApplyEndpointArg(IReadOnlyList<string> args)
  {
    for (int i = 0; i < args.Count; i++)
    {
      string? value = null;
      if (args[i].StartsWith("--endpoint=", StringComparison.Ordinal))
        value = args[i]["--endpoint=".Length..];
      else if (args[i] == "--endpoint" && i + 1 < args.Count)
        value = args[++i];

      if (!string.IsNullOrWhiteSpace(value))
      {
        Environment.SetEnvironmentVariable("REX_SERVER", value.Trim());
        return;
      }
    }
  }
}
