using System;
using awaex.Settings;
using Xunit;

namespace awaex.Tests;

/// <summary>GPU driver choices shown in settings must match what the host can actually select.</summary>
public sealed class GpuDriverOptionsTests
{
	[Fact]
	public void Only_current_platform_backends_are_offered()
	{
		Assert.Equal(["Auto", "Software"], GpuDriverOptions.ForPlatform(true, false, false));
		Assert.Equal(["Auto", "Software"], GpuDriverOptions.ForPlatform(false, true, false));
		Assert.Equal(["Auto", "Vulkan", "Software"], GpuDriverOptions.ForPlatform(false, false, true));
	}

	[Fact]
	public void Persisted_value_from_another_os_is_normalized_to_a_supported_choice()
	{
		// Vulkan is Linux-only: a setting written on Linux must not select an invisible option on Windows.
		Assert.Equal(GpuDriverOptions.Auto,
			GpuDriverOptions.Normalize(GpuDriverOptions.Vulkan, true, false, false));
		Assert.Equal(GpuDriverOptions.Vulkan,
			GpuDriverOptions.Normalize(GpuDriverOptions.Vulkan, false, false, true));
		// Legacy OpenGL maps to Auto (OpenGL ES is the Linux default GPU backend).
		Assert.Equal(GpuDriverOptions.Auto,
			GpuDriverOptions.Normalize(GpuDriverOptions.OpenGL, false, false, true));
		Assert.Equal(GpuDriverOptions.Auto,
			GpuDriverOptions.Normalize("bogus", true, false, false));
	}

}
