using awaex.Settings.Catalogs;
using Xunit;

namespace awaex.Tests;

public sealed class ThemeStoreTests
{
	[Fact]
	public void Parse_reads_ghostty_theme_format_and_fills_missing_optional_keys()
	{
		const string text = """
			# comment line
			palette = 0=#51443b
			palette = 1=#ffb4ab
			palette = 2=#ffb77b
			palette = 3=#e3c0a5
			palette = 4=#c4cb97
			palette = 5=#ebc06e
			palette = 6=#e6bdbf
			palette = 7=#d6c3b6
			palette = 8=#9e8e82
			palette = 9=#ffcbc5
			palette = 10=#ffcda7
			palette = 11=#ded9a5
			palette = 12=#b9e3ac
			palette = 13=#ffd077
			palette = 14=#f7ccdf
			palette = 15=#efe0d6
			background = #19120c
			foreground = #efe0d6
			""";

		var theme = ThemeStore.Parse(text, "noctalia");

		Assert.NotNull(theme);
		Assert.Equal("noctalia", theme!.Id);
		Assert.True(theme.IsDark);
		Assert.Equal("#FFB4AB", theme.Ansi[1]);
		Assert.Equal("#EFE0D6", theme.Ansi[15]);
		// 缺省派生键：光标 = 前景，光标文字 = 背景，选区前景 = 前景。
		Assert.Equal("#EFE0D6", theme.Cursor);
		Assert.Equal("#19120C", theme.CursorText);
		Assert.Equal("#EFE0D6", theme.SelectionForeground);
		Assert.Equal(6, theme.ToCard().Swatches.Count);
	}
}
