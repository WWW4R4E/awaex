using System;
using System.Collections.Generic;
using awaex.Settings;
using Xunit;

namespace awaex.Tests;

/// <summary>Shell detection, customization and startup command wiring.</summary>
public sealed class ShellCatalogTests
{
	[Fact]
	public void Windows_detects_pwsh_alongside_powershell()
	{
		if (!OperatingSystem.IsWindows()) return;
		var shells = ShellCatalog.DetectDefaults();
		Assert.Contains(shells, s => s.Id == "powershell" && s.Command.EndsWith("powershell.exe", StringComparison.OrdinalIgnoreCase));
		var pwsh = Assert.Single(shells, s => s.Id == "pwsh");
		Assert.Equal("PowerShell 7", pwsh.Label);
		Assert.EndsWith("pwsh.exe", pwsh.Command, StringComparison.OrdinalIgnoreCase);
		Assert.True(System.IO.File.Exists(pwsh.Command));
		Assert.Contains(shells, s => s.Id == "pwsh-admin" && s.IsAdmin);
	}

	[Fact]
	public void Custom_shell_list_and_startup_command_round_trip()
	{
		string savedEntries = SettingsStore.GetString(ShellCatalog.EntriesKey, string.Empty);
		string savedStartup = SettingsStore.GetString(ShellCatalog.StartupCommandKey, ShellCatalog.DefaultStartupId);
		try
		{
			var custom = new ShellOption("pwsh-custom", "PowerShell 7", "pwsh", IconKey: "pwsh", IsCustom: true);
			ShellCatalog.Save([custom]);
			ShellCatalog.SetStartupCommand(custom.Id);

			Assert.Equal(custom.Command, ShellCatalog.Find("pwsh-custom")?.Command);
			Assert.Equal(custom.Command, ShellCatalog.ResolveStartupShellPath());

			ShellCatalog.Reset();
			Assert.Equal(ShellCatalog.DefaultStartupId, ShellCatalog.StartupCommand);
			Assert.Null(ShellCatalog.ResolveStartupShellPath());
			Assert.NotEmpty(ShellCatalog.Available());
		}
		finally
		{
			SettingsStore.SetString(ShellCatalog.EntriesKey, savedEntries);
			SettingsStore.SetString(ShellCatalog.StartupCommandKey, savedStartup);
			_ = ShellCatalog.Available(); // refresh cache from restored values
		}
	}
}
