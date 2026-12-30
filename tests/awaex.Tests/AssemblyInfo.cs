using System;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using awaex.I18n;
using awaex.Settings;
using awaex.Settings.Catalogs;
using Xunit;
using Awaex;
using awaex.Commands;
using awaex.Views.Workspace;

// SettingsStore / SettingsBridge / ShortcutStore / HostCatalog / AppServices factories are
// process-wide statics; running test classes in parallel races them (e.g. ResetAll vs Record).
// The suite is small and headless, so serialize it.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

// UI text assertions in this suite are written against the default English catalog;
// pin the test-run UI culture so OS locale does not select another language implicitly.
internal static class TestCultureSetup
{
	[ModuleInitializer]
	internal static void Initialize()
	{
		// Isolate the whole test process from the developer's real ~/.config/awaex/config.ini.
		var testDir = Path.Combine(Path.GetTempPath(), "awaex-tests-" + Environment.ProcessId);
		Directory.CreateDirectory(testDir);
		Environment.SetEnvironmentVariable("AWAEX_SETTINGS_PATH", Path.Combine(testDir, "config.ini"));
		AppDomain.CurrentDomain.ProcessExit += (_, _) =>
		{
			try { Directory.Delete(testDir, true); } catch { }
		};

		var english = CultureInfo.GetCultureInfo("en-US");
		CultureInfo.DefaultThreadCurrentUICulture = english;
		CultureInfo.CurrentUICulture = english;
		LanguageService.SetLanguage(LanguageService.DefaultId);
		// Tests that mount MainPage assume onboarding is already complete; pin it here so
		// test order cannot change whether the welcome page covers the terminal host.
		HelloPage.MarkCompleted();
	}
}
