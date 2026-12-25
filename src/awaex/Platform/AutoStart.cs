using System;
using System.IO;
using System.Runtime.Versioning;
using Microsoft.Win32;
using awaex.Windowing;

namespace awaex.Platform;

// 仅配置当前用户的登录自启（注册表 Run / LaunchAgents / .desktop），无需管理员权限。
public static class AutoStart
{
  const string AppName = "awaex";
  const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
  const string MacLabel = "com.awaex.desktop";

  public static bool IsEnabled()
  {
    if (OperatingSystem.IsWindows()) return WindowsEnabled();
    if (OperatingSystem.IsMacOS()) return File.Exists(MacAgentPath());
    if (OperatingSystem.IsLinux()) return File.Exists(LinuxEntryPath());
    return false;
  }

  public static bool SetEnabled(bool enabled)
  {
    if (OperatingSystem.IsWindows()) return WindowsSet(enabled);
    if (OperatingSystem.IsMacOS()) return MacSet(enabled);
    if (OperatingSystem.IsLinux()) return LinuxSet(enabled);
    return false;
  }

  static string LaunchCommand()
  {
    var path = Environment.ProcessPath;
    return string.IsNullOrWhiteSpace(path) ? string.Empty : "\"" + path + "\"";
  }

  [SupportedOSPlatform("windows")]
  static bool WindowsEnabled()
  {
    try
    {
      using var key = Registry.CurrentUser.OpenSubKey(RunKey, false);
      return key?.GetValue(AppName) is string value &&
        value.Contains("awaex", StringComparison.OrdinalIgnoreCase);
    }
    catch { return false; }
  }

  [SupportedOSPlatform("windows")]
  static bool WindowsSet(bool enabled)
  {
    var command = LaunchCommand();
    if (enabled && command.Length == 0) return false;
    try
    {
      using var key = Registry.CurrentUser.OpenSubKey(RunKey, true);
      if (key is null) return false;
      if (enabled) key.SetValue(AppName, command, RegistryValueKind.String);
      else key.DeleteValue(AppName, false);
      return true;
    }
    catch { return false; }
  }

  static string LinuxEntryPath() => Path.Combine(
    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "autostart", "awaex.desktop");

  static bool LinuxSet(bool enabled)
  {
    var path = LinuxEntryPath();
    try
    {
      if (!enabled)
      {
        if (File.Exists(path)) File.Delete(path);
        return true;
      }
      var command = LaunchCommand();
      if (command.Length == 0) return false;
      Directory.CreateDirectory(Path.GetDirectoryName(path)!);
      File.WriteAllText(path,
        "[Desktop Entry]\nType=Application\nName=awaex\nExec=" + command +
        "\nTerminal=false\nX-GNOME-Autostart-enabled=true\n");
      return true;
    }
    catch { return false; }
  }

  static string MacAgentPath() => Path.Combine(
    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "LaunchAgents", MacLabel + ".plist");

  static bool MacSet(bool enabled)
  {
    var path = MacAgentPath();
    try
    {
      if (!enabled)
      {
        if (File.Exists(path)) File.Delete(path);
        return true;
      }
      var command = Environment.ProcessPath;
      if (string.IsNullOrWhiteSpace(command)) return false;
      Directory.CreateDirectory(Path.GetDirectoryName(path)!);
      File.WriteAllText(path,
        "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n" +
        "<!DOCTYPE plist PUBLIC \"-//Apple//DTD PLIST 1.0//EN\" \"http://www.apple.com/DTDs/PropertyList-1.0.dtd\">\n" +
        "<plist version=\"1.0\"><dict>" +
        "<key>Label</key><string>" + MacLabel + "</string>" +
        "<key>ProgramArguments</key><array><string>" + EscapeXml(command) + "</string></array>" +
        "<key>RunAtLoad</key><true/></dict></plist>\n");
      return true;
    }
    catch { return false; }
  }

  static string EscapeXml(string value) => value
    .Replace("&", "&amp;", StringComparison.Ordinal)
    .Replace("<", "&lt;", StringComparison.Ordinal)
    .Replace(">", "&gt;", StringComparison.Ordinal)
    .Replace("\"", "&quot;", StringComparison.Ordinal);
}
