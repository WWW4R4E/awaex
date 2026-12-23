using System.Globalization;
using System.Runtime.CompilerServices;
using awaex.I18n;
using Xunit;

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
		var english = CultureInfo.GetCultureInfo("en-US");
		CultureInfo.DefaultThreadCurrentUICulture = english;
		CultureInfo.CurrentUICulture = english;
		LanguageService.SetLanguage(LanguageService.DefaultId);
	}
}
