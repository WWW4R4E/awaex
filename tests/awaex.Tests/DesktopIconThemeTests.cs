using awaex;
using awaex.Settings;
using Xunit;

namespace awaex.Tests;

public sealed class DesktopIconThemeTests
{
	[Fact]
	public void ScanThemes_lists_Default_and_None_first()
	{
		var themes = DesktopIconTheme.ScanThemes();
		Assert.True(themes.Count >= 2);
		Assert.Equal(DesktopIconTheme.DefaultThemeId, themes[0].Id);
		Assert.Equal(DesktopIconTheme.NoneThemeId, themes[1].Id);
	}

	[Fact]
	public void Default_theme_resolves_bundled_MacTahoe_icon()
	{
		string saved = SettingsStore.GetString(DesktopIconTheme.SettingKey, string.Empty);
		try
		{
			SettingsStore.SetString(DesktopIconTheme.SettingKey, DesktopIconTheme.DefaultThemeId);
			DesktopIconTheme.InvalidateCache();
			var icon = DesktopIconTheme.Resolve("claude");
			Assert.NotNull(icon);
			Assert.NotNull(icon!.Vector);
		}
		finally
		{
			SettingsStore.SetString(DesktopIconTheme.SettingKey, saved);
			DesktopIconTheme.InvalidateCache();
		}
	}

	[Fact]
	public void Default_theme_resolves_all_MacTahoe_app_icons_by_process_name()
	{
		string saved = SettingsStore.GetString(DesktopIconTheme.SettingKey, string.Empty);
		try
		{
			SettingsStore.SetString(DesktopIconTheme.SettingKey, DesktopIconTheme.DefaultThemeId);
			DesktopIconTheme.InvalidateCache();
			Assert.NotNull(DesktopIconTheme.Resolve("other", "htop"));
			Assert.NotNull(DesktopIconTheme.Resolve("other", "com.mitchellh.ghostty"));
			Assert.NotNull(DesktopIconTheme.Resolve("editor", "code-oss"));
			Assert.NotNull(DesktopIconTheme.Resolve("shell", "fish"));
		}
		finally
		{
			SettingsStore.SetString(DesktopIconTheme.SettingKey, saved);
			DesktopIconTheme.InvalidateCache();
		}
	}

	[Fact]
	public void None_theme_returns_no_program_icon()
	{
		string saved = SettingsStore.GetString(DesktopIconTheme.SettingKey, string.Empty);
		try
		{
			SettingsStore.SetString(DesktopIconTheme.SettingKey, DesktopIconTheme.NoneThemeId);
			DesktopIconTheme.InvalidateCache();
			Assert.Null(DesktopIconTheme.Resolve("claude"));
		}
		finally
		{
			SettingsStore.SetString(DesktopIconTheme.SettingKey, saved);
			DesktopIconTheme.InvalidateCache();
		}
	}
}
