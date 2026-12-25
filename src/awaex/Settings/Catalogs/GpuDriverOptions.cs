using System;
using System.Collections.Generic;

namespace awaex.Settings.Catalogs;

// 仅列出 AwAUI 0.3.24 桌面宿主实际支持的 GPU 后端：各平台原生后端加 AWAUI_RENDERER
// 提供的 vulkan(Linux) 与 software 覆盖；不可选项不得出现在设置界面。
public static class GpuDriverOptions
{
  public const string Auto = "Auto";
  public const string Vulkan = "Vulkan";
  public const string OpenGL = "OpenGL";
  public const string Software = "Software";

  public static IReadOnlyList<string> Supported => ForCurrentPlatform();

  public static IReadOnlyList<string> ForPlatform(bool isWindows, bool isMacOS, bool isLinux)
  {
    if (isLinux) return [Auto, Vulkan, Software];
    return [Auto, Software];
  }

  public static IReadOnlyList<string> ForCurrentPlatform() => ForPlatform(
    OperatingSystem.IsWindows(), OperatingSystem.IsMacOS(), OperatingSystem.IsLinux());

  public static string AutoBackend => AutoBackendForCurrentPlatform();

  public static string AutoBackendForCurrentPlatform()
  {
    if (OperatingSystem.IsWindows()) return "Direct3D 11";
    if (OperatingSystem.IsMacOS()) return "Metal";
    if (OperatingSystem.IsLinux()) return "OpenGL ES";
    return "Default GPU";
  }

  public static bool IsSupported(string? value, bool isWindows, bool isMacOS, bool isLinux)
  {
    foreach (var option in ForPlatform(isWindows, isMacOS, isLinux))
      if (string.Equals(option, value, StringComparison.OrdinalIgnoreCase)) return true;
    return false;
  }

  public static bool IsSupported(string? value) => IsSupported(value,
    OperatingSystem.IsWindows(), OperatingSystem.IsMacOS(), OperatingSystem.IsLinux());

  // 把可能来自其他系统或旧版本的持久化值收敛为当前平台的合法选项；
  // 旧值 OpenGL 映射为 Auto（Linux 默认后端即 OpenGL ES）。
  public static string Normalize(string? value) => Normalize(value,
    OperatingSystem.IsWindows(), OperatingSystem.IsMacOS(), OperatingSystem.IsLinux());

  public static string Normalize(string? value, bool isWindows, bool isMacOS, bool isLinux) =>
    IsSupported(value, isWindows, isMacOS, isLinux) ? NormalizeCase(value!) : Auto;

  // 返回 AWAUI_RENDERER 的值；无需覆盖时返回 null。
  public static string? RendererEnvironmentValue(string? value, bool isLinux = false)
  {
    bool linux = isLinux || OperatingSystem.IsLinux();
    if (string.Equals(value, Software, StringComparison.OrdinalIgnoreCase)) return "software";
    if (string.Equals(value, Vulkan, StringComparison.OrdinalIgnoreCase) && linux) return "vulkan";
    return null;
  }

  static string NormalizeCase(string value)
  {
    if (string.Equals(value, Auto, StringComparison.OrdinalIgnoreCase)) return Auto;
    if (string.Equals(value, Vulkan, StringComparison.OrdinalIgnoreCase)) return Vulkan;
    if (string.Equals(value, Software, StringComparison.OrdinalIgnoreCase)) return Software;
    return Auto;
  }
}
