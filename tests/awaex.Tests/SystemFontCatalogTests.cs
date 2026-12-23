using System;
using System.Linq;
using AwAUI.UI;
using awaex.Settings;
using Xunit;

namespace awaex.Tests;

/// <summary>Real installed system font enumeration (not a hard-coded family list).</summary>
public sealed class SystemFontCatalogTests
{
	[Fact]
	public void Refresh_enumerates_installed_system_families()
	{
		var root = new UIRoot();
		SystemFontCatalog.Refresh(root);

		Assert.True(SystemFontCatalog.IsLoaded);
		Assert.True(SystemFontCatalog.Families.Count > 10,
			"expected real installed families, got: " + string.Join(", ", SystemFontCatalog.Families));
		Assert.Equal("monospace", SystemFontCatalog.Families[0]);
		Assert.Contains("monospace", SystemFontCatalog.MonospaceFamilies);
		Assert.True(SystemFontCatalog.Contains("monospace"));

		if (OperatingSystem.IsWindows())
		{
			Assert.Contains(SystemFontCatalog.Families, f =>
				f.Equals("Consolas", StringComparison.OrdinalIgnoreCase) ||
				f.Equals("Segoe UI", StringComparison.OrdinalIgnoreCase));
		}
	}
}
