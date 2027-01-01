using System;
using awaex.Settings.Catalogs;
using Xunit;

namespace awaex.Tests;

public sealed class TerminalPaletteExtractorTests
{
	// 八等分色环：每个色相占一块，其余留白。
	static RgbImage Wheel()
	{
		const int size = 64;
		var pixels = new byte[size * size * 3];
		(byte R, byte G, byte B)[] colors =
		[
			(220, 50, 50), (60, 180, 70), (230, 200, 50), (60, 90, 220),
			(190, 60, 200), (50, 190, 200), (240, 140, 40), (130, 60, 220),
		];
		for (int y = 0; y < size; y++)
			for (int x = 0; x < size; x++)
			{
				var rgb = colors[(y / 16) * 2 + x / 32];
				int i = (y * size + x) * 3;
				pixels[i] = rgb.R;
				pixels[i + 1] = rgb.G;
				pixels[i + 2] = rgb.B;
			}
		return new RgbImage(size, size, pixels);
	}

	static double Luma(string hex)
	{
		int r = Convert.ToInt32(hex.Substring(1, 2), 16), g = Convert.ToInt32(hex.Substring(3, 2), 16), b = Convert.ToInt32(hex.Substring(5, 2), 16);
		return 0.2126 * r + 0.7152 * g + 0.0722 * b;
	}

	static double Hue(string hex)
	{
		int r = Convert.ToInt32(hex.Substring(1, 2), 16), g = Convert.ToInt32(hex.Substring(3, 2), 16), b = Convert.ToInt32(hex.Substring(5, 2), 16);
		return Theme.RgbToHue(r, g, b);
	}

	static void AssertNear(double hue, double target)
	{
		double distance = Math.Abs(hue - target) % 360;
		Assert.True(distance <= 12 || distance >= 348, $"{hue} is not near {target}");
	}

	[Fact]
	public void Hue_wheel_lands_in_matching_ansi_slots_and_follows_mode()
	{
		var dark = TerminalPaletteExtractor.Extract(Wheel(), dark: true);
		var light = TerminalPaletteExtractor.Extract(Wheel(), dark: false);

		AssertNear(Hue(dark.Ansi[1]), 0);     // red
		AssertNear(Hue(dark.Ansi[4]), 240);   // blue
		AssertNear(Hue(dark.Ansi[6]), 180);   // cyan
		AssertNear(Hue(dark.Ansi[5]), 300);   // magenta

		// 深色主题背景暗、前景亮；浅色主题反过来，且 ANSI 色压暗以保证在浅底上可读。
		Assert.True(Luma(dark.Background) < Luma(dark.Foreground));
		Assert.True(Luma(light.Background) > Luma(light.Foreground));
		Assert.True(Luma(light.Ansi[1]) < Luma(dark.Ansi[1]));
		Assert.All(dark.Ansi, hex => Assert.True(ThemePalette.IsHexColor(hex)));
	}
}
