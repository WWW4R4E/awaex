using System;
using System.Collections.Generic;

namespace awaex.Settings;

/// <summary>
/// GPU driver choices that are actually wired to the AwAUI 0.3.16 desktop host.
///
/// <para>
/// AwAUI selects the native GPU backend per platform (D3D11 on Windows, Metal on macOS,
/// OpenGL ES on Linux) and only exposes two overrides through <c>AWAUI_RENDERER</c>:
/// <c>vulkan</c> (Linux) and <c>software</c>. Options that cannot be selected on a given
/// platform must not appear in the settings UI.
/// </para>
/// </summary>
public static class GpuDriverOptions
{
	public const string Auto = "Auto";
	public const string Vulkan = "Vulkan";
	public const string OpenGL = "OpenGL";
	public const string Software = "Software";

	/// <summary>Choices available on the current host OS.</summary>
	public static IReadOnlyList<string> Supported => ForCurrentPlatform();

	/// <summary>Choices available on a specific desktop OS (used by both UI and tests).</summary>
	public static IReadOnlyList<string> ForPlatform(bool isWindows, bool isMacOS, bool isLinux)
	{
		if (isLinux) return [Auto, Vulkan, Software];
		return [Auto, Software];
	}

	public static IReadOnlyList<string> ForCurrentPlatform() => ForPlatform(
		OperatingSystem.IsWindows(), OperatingSystem.IsMacOS(), OperatingSystem.IsLinux());

	/// <summary>Native GPU backend used by <see cref="Auto"/> on the current OS.</summary>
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

	/// <summary>
	/// Coerce a persisted value (possibly written on another OS or from an older build) into
	/// a valid choice for this host. Legacy <c>OpenGL</c> maps to <see cref="Auto"/> because
	/// OpenGL ES is the Linux default GPU backend.
	/// </summary>
	public static string Normalize(string? value) => Normalize(value,
		OperatingSystem.IsWindows(), OperatingSystem.IsMacOS(), OperatingSystem.IsLinux());

	public static string Normalize(string? value, bool isWindows, bool isMacOS, bool isLinux) =>
		IsSupported(value, isWindows, isMacOS, isLinux) ? NormalizeCase(value!) : Auto;

	/// <summary>Value for <c>AWAUI_RENDERER</c>, or <c>null</c> when no override is needed.</summary>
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
