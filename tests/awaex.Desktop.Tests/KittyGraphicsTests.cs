using System;
using System.Text;
using System.Threading;
using Awaex;
using Awaex.Desktop.Terminal;
using Xunit;

namespace awaex.Desktop.Tests;

public sealed class KittyGraphicsTests
{
	private static byte[] Utf8(string s) => Encoding.UTF8.GetBytes(s);

	private static string B64(byte[] data) => Convert.ToBase64String(data);

	private static void TransmitRgba(GhosttyVtEngine engine, int id, int w, int h, byte[] rgba, string extra = "")
	{
		// a=T: transmit and display; f=32 RGBA.
		var seq = $"\x1b_Ga=T,f=32,s={w},v={h},i={id}{extra};{B64(rgba)}\x1b\\";
		engine.WriteVt(Utf8(seq));
	}

	private static byte[] SolidRgba(int w, int h, byte r, byte g, byte b, byte a = 255)
	{
		var data = new byte[w * h * 4];
		for (int i = 0; i < data.Length; i += 4)
		{
			data[i] = r;
			data[i + 1] = g;
			data[i + 2] = b;
			data[i + 3] = a;
		}
		return data;
	}

	[Fact]
	public void RgbaTransmitAndDisplay_ProducesPlacementWithPixels()
	{
		using var engine = new GhosttyVtEngine(40, 10);
		var pixels = SolidRgba(2, 2, 255, 0, 0);
		TransmitRgba(engine, 1, 2, 2, pixels, ",c=2,r=2");

		var frame = engine.CaptureFrame();
		Assert.NotNull(frame.Images);
		var img = Assert.Single(frame.Images!);
		Assert.Equal(1u, img.ImageId);
		Assert.Equal(1, img.Format);
		Assert.Equal(2, img.PixelWidth);
		Assert.Equal(2, img.PixelHeight);
		Assert.Equal(2, img.GridCols);
		Assert.Equal(2, img.GridRows);
		Assert.Equal(0, img.ViewportCol);
		Assert.Equal(0, img.ViewportRow);
		Assert.False(img.Compressed);
		Assert.Equal(pixels, img.Pixels);
		Assert.Equal(0f, img.CellOffsetX);
		Assert.Equal(0f, img.CellOffsetY);
		Assert.Equal(0, engine.NextAnimationTickMs);
	}

	[Fact]
	public void DeleteImage_ClearsPlacement()
	{
		using var engine = new GhosttyVtEngine(40, 10);
		TransmitRgba(engine, 5, 2, 2, SolidRgba(2, 2, 0, 255, 0), ",c=2,r=2");
		Assert.Single(engine.CaptureFrame().Images!);

		engine.WriteVt(Utf8("\x1b_Ga=d,d=I,i=5;\x1b\\"));
		var frame = engine.CaptureFrame();
		Assert.True(frame.Images is null || frame.Images.Count == 0);
	}

	[Fact]
	public void PlacementCellOffsets_AreExposed()
	{
		using var engine = new GhosttyVtEngine(40, 10);
		TransmitRgba(engine, 1, 2, 2, SolidRgba(2, 2, 255, 0, 0), ",c=2,r=2,X=3,Y=5");

		var img = Assert.Single(engine.CaptureFrame().Images!);
		Assert.Equal(3f, img.CellOffsetX);
		Assert.Equal(5f, img.CellOffsetY);
		Assert.Equal(2, img.GridCols);
		Assert.Equal(2, img.GridRows);
	}

	[Fact]
	public void PngPayload_DecodesThroughRegisteredCallback()
	{
		using var engine = new GhosttyVtEngine(40, 10);
		// 1x1 RGBA PNG (red pixel) from the Kitty f=100 format.
		const string pngBase64 =
			"iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==";
		engine.WriteVt(Utf8($"\x1b_Ga=T,f=100,i=7,c=1,r=1;{pngBase64}\x1b\\"));

		var frame = engine.CaptureFrame();
		Assert.NotNull(frame.Images);
		var img = Assert.Single(frame.Images!);
		Assert.Equal(7u, img.ImageId);
		Assert.Equal(1, img.PixelWidth);
		Assert.Equal(1, img.PixelHeight);
		// libghostty stores decoded PNGs as RGBA (unpremultiplied).
		Assert.Equal(1, img.Format);
		Assert.Equal(new byte[] { 255, 0, 0, 127 }, img.Pixels);
	}

	[Fact]
	public void CellPixelMetrics_AffectImplicitPlacementGridSize()
	{
		using var engine = new GhosttyVtEngine(40, 10);
		var pixels = SolidRgba(20, 10, 0, 0, 255);

		// Default cell metrics are 8x16 -> 20px wide spans 3 columns.
		TransmitRgba(engine, 1, 20, 10, pixels);
		var before = Assert.Single(engine.CaptureFrame().Images!);
		Assert.Equal(3, before.GridCols);
		Assert.Equal(1, before.GridRows);

		// Real metrics 10x20 -> 20px spans 2 columns.
		engine.SetCellPixelSize(10, 20);
		engine.WriteVt(Utf8("\x1b_Ga=d,d=I,i=1;\x1b\\"));
		TransmitRgba(engine, 2, 20, 10, pixels);
		var after = Assert.Single(engine.CaptureFrame().Images!);
		Assert.Equal(2, after.GridCols);
		Assert.Equal(1, after.GridRows);

		// Invalid metrics are ignored without throwing.
		engine.SetCellPixelSize(double.NaN, -5);
		engine.SetCellPixelSize(0, 0);
		engine.WriteVt(Utf8("\x1b_Ga=d,d=I,i=2;\x1b\\"));
		TransmitRgba(engine, 3, 20, 10, pixels);
		var clamped = Assert.Single(engine.CaptureFrame().Images!);
		Assert.Equal(20, clamped.GridCols); // metrics clamped to 1x1 cell -> 20 columns
	}

	[Fact]
	public void Animation_TickAdvancesFramesAndReportsNextTick()
	{
		using var engine = new GhosttyVtEngine(40, 10);
		var red = SolidRgba(2, 2, 255, 0, 0);
		var green = SolidRgba(2, 2, 0, 255, 0);

		// Root frame (red), then second frame (green) with a 400ms gap.
		TransmitRgba(engine, 1, 2, 2, red, ",c=2,r=2");
		engine.WriteVt(Utf8($"\x1b_Ga=f,i=1,z=400,f=32,s=2,v=2;{B64(green)}\x1b\\"));
		// Root gap 400ms and run the animation in looping mode.
		engine.WriteVt(Utf8("\x1b_Ga=a,i=1,r=1,z=400;\x1b\\"));
		engine.WriteVt(Utf8("\x1b_Ga=a,i=1,s=3;\x1b\\"));

		var first = Assert.Single(engine.CaptureFrame().Images!);
		Assert.Equal((byte)255, first.Pixels[0]);
		Assert.Equal((byte)0, first.Pixels[1]);
		long next = engine.NextAnimationTickMs;
		Assert.True(next > 0, "running animation should report a next tick time");

		// Wait for at least one frame advance and capture again.
		Thread.Sleep(500);
		var second = Assert.Single(engine.CaptureFrame().Images!);
		Assert.Equal((byte)0, second.Pixels[0]);
		Assert.Equal((byte)255, second.Pixels[1]);
		Assert.True(engine.NextAnimationTickMs > 0);

		// Stop the animation: tick reports no next deadline.
		engine.WriteVt(Utf8("\x1b_Ga=a,i=1,s=1;\x1b\\"));
		engine.CaptureFrame();
		Assert.Equal(0, engine.NextAnimationTickMs);
	}
}
