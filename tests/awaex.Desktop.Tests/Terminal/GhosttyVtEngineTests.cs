using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text;
using Awaex;
using Awaex.Desktop.Terminal;
using Ghostty.Vt;
using Ghostty.Vt.Raw;
using awaex.Settings.Catalogs;
using Xunit;
using GhosttyTerminal = Ghostty.Vt.Terminal;

namespace awaex.Desktop.Tests;

public sealed class GhosttyVtEngineTests
{
	private static byte[] Utf8(string s) => Encoding.UTF8.GetBytes(s);

	private static string RowText(TerminalFrame frame, int row)
	{
		var cells = frame.Rows[row];
		var sb = new StringBuilder(cells.Count);
		foreach (var cell in cells)
			sb.Append(cell.Grapheme.Length == 0 ? ' ' : cell.Grapheme[0]);
		return sb.ToString();
	}

	// TerminalSearchMatch.EndCol is exclusive (libghostty's inclusive selection end + 1),
	// matching GhosttyTerminalCanvas's highlight rectangle math.
	private static void AssertMatchCovers(TerminalFrame frame, TerminalSearchMatch m, string expected)
	{
		string text = RowText(frame, m.Row);
		Assert.True(m.StartCol >= 0 && m.StartCol < text.Length);
		Assert.StartsWith(expected, text[m.StartCol..]);
		int len = m.EndCol - m.StartCol;
		Assert.Equal(expected.Length, len);
	}

	private static string FrameText(TerminalFrame frame)
	{
		var sb = new StringBuilder();
		for (int r = 0; r < frame.Rows.Count; r++)
			sb.AppendLine(RowText(frame, r));
		return sb.ToString();
	}

	// ── 1. WriteVt + CaptureFrame ──

	[Fact]
	public void WriteVt_CaptureFrame_ReflectsGraphemesAndCursor()
	{
		using var engine = new GhosttyVtEngine(20, 5);
		engine.WriteVt(Utf8("hello\r\nworld"));

		Assert.Equal(20, engine.Cols);
		Assert.Equal(5, engine.Rows);

		var frame = engine.CaptureFrame();
		Assert.Equal(5, frame.Rows.Count);
		Assert.Equal(20, frame.Rows[0].Count);

		Assert.Equal("hello", RowText(frame, 0)[..5]);
		Assert.Equal("world", RowText(frame, 1)[..5]);
		Assert.Equal('h', frame.Rows[0][0].Grapheme[0]);
		Assert.Equal('o', frame.Rows[0][4].Grapheme[0]);
		Assert.Equal('w', frame.Rows[1][0].Grapheme[0]);

		Assert.Equal(5, frame.CursorX);
		Assert.Equal(1, frame.CursorY);

		Assert.False(string.IsNullOrEmpty(frame.DefaultForegroundHex));
		Assert.False(string.IsNullOrEmpty(frame.DefaultBackgroundHex));
		Assert.StartsWith("#", frame.DefaultForegroundHex);
		Assert.StartsWith("#", frame.DefaultBackgroundHex);
	}

	[Fact]
	public void Cursor_is_hidden_when_viewport_is_scrolled_into_history()
	{
		using var engine = new GhosttyVtEngine(20, 5);
		var output = new StringBuilder();
		for (int i = 0; i < 20; i++) output.Append("line").Append(i).Append("\r\n");
		engine.WriteVt(Utf8(output.ToString()));

		Assert.True(engine.CaptureFrame().CursorVisible);
		engine.ScrollToTop();
		Assert.False(engine.CaptureFrame().CursorVisible);

		engine.ScrollToBottom();
		Assert.True(engine.CaptureFrame().CursorVisible);
	}

	[Fact]
	public void Scrollbar_tracks_native_viewport_offset()
	{
		using var engine = new GhosttyVtEngine(40, 5);
		var output = new StringBuilder();
		for (int i = 0; i < 1600; i++) output.Append("row").Append(i).Append("\r\n");
		engine.WriteVt(Utf8(output.ToString()));

		var bottom = engine.CaptureFrame();
		Assert.True(bottom.ScrollbarTotal > bottom.ScrollbarViewportRows);
		Assert.True(bottom.ScrollbarOffset > 0);

		engine.ScrollToRow(0);
		Assert.Equal(0ul, engine.CaptureFrame().ScrollbarOffset);

		engine.ScrollToBottom();
		var restored = engine.CaptureFrame();
		Assert.True(restored.ScrollbarOffset > 0);
		Assert.True(restored.CursorVisible);
	}

	// ── 2. SGR / truecolor / resize ──

	[Fact]
	public void MouseTrackingMode_ReflectsAppMouseReporting()
	{
		using var engine = new GhosttyVtEngine(20, 4);
		Assert.False(engine.IsMouseTrackingEnabled);

		engine.WriteVt(Utf8("\x1b[?1000h\x1b[?1006h"));
		Assert.True(engine.IsMouseTrackingEnabled);

		engine.WriteVt(Utf8("\x1b[?1000l"));
		Assert.False(engine.IsMouseTrackingEnabled);

		engine.WriteVt(Utf8("\x1b[?1002h"));
		Assert.True(engine.IsMouseTrackingEnabled);

		engine.WriteVt(Utf8("\x1b[?1002l\x1b[?1003h"));
		Assert.True(engine.IsMouseTrackingEnabled);

		engine.WriteVt(Utf8("\x1b[?1003l"));
		Assert.False(engine.IsMouseTrackingEnabled);
	}

	[Fact]
	public void WriteVt_TrueColorSgr_ResolvesForegroundAndBackground()
	{
		using var engine = new GhosttyVtEngine(20, 4);
		// fg truecolor (1,2,3), bg truecolor (4,5,6), then reset and write a default cell.
		engine.WriteVt(Utf8("\x1b[38;2;1;2;3;48;2;4;5;6mX\x1b[0mY"));

		var frame = engine.CaptureFrame();
		var x = frame.Rows[0][0];
		Assert.Equal("X", x.Grapheme);
		Assert.Equal((byte)1, x.FgR);
		Assert.Equal((byte)2, x.FgG);
		Assert.Equal((byte)3, x.FgB);
		Assert.Equal((byte)4, x.BgR);
		Assert.Equal((byte)5, x.BgG);
		Assert.Equal((byte)6, x.BgB);

		var y = frame.Rows[0][1];
		Assert.Equal("Y", y.Grapheme);
		Assert.NotEqual((byte)1, y.FgR);
	}

	[Fact]
	public void ApplyTheme_ChangesAnsiPaletteColorsInCapturedFrame()
	{
		using var engine = new GhosttyVtEngine(20, 4);
		engine.WriteVt(Utf8("\x1b[31mR"));
		var ansi = new[]
		{
			"#101010", "#A020F0", "#20A020", "#A0A020", "#2020A0", "#A020A0", "#20A0A0", "#E0E0E0",
			"#404040", "#C040FF", "#40C040", "#C0C040", "#4040C0", "#C040C0", "#40C0C0", "#FFFFFF",
		};
		engine.ApplyTheme(new Theme("probe", "Probe", true, ansi,
			"#101010", "#E0E0E0", "#E0E0E0", "#101010", "#303030", "#E0E0E0"));

		var cell = engine.CaptureFrame().Rows[0][0];
		Assert.Equal((byte)0xA0, cell.FgR);
		Assert.Equal((byte)0x20, cell.FgG);
		Assert.Equal((byte)0xF0, cell.FgB);
	}

	// OSC 4 的逐索引覆盖优先于 SetColorPalette；ApplyTheme 必须先发 OSC 104 清覆盖，
	// 否则快照重放/shell 写过的覆盖会让主题 16 色失效（只有背景/前景/光标跟随主题）。
	[Fact]
	public void ApplyTheme_OverridesStaleOsc4PaletteEntries()
	{
		using var engine = new GhosttyVtEngine(20, 4);
		engine.WriteVt(Utf8("\x1b]4;1;#112233\x07\x1b[31mR"));
		var ansi = new[]
		{
			"#101010", "#A020F0", "#20A020", "#A0A020", "#2020A0", "#A020A0", "#20A0A0", "#E0E0E0",
			"#404040", "#C040FF", "#40C040", "#C0C040", "#4040C0", "#C040C0", "#40C0C0", "#FFFFFF",
		};
		engine.ApplyTheme(new Theme("probe", "Probe", true, ansi,
			"#101010", "#E0E0E0", "#E0E0E0", "#101010", "#303030", "#E0E0E0"));

		var cell = engine.CaptureFrame().Rows[0][0];
		Assert.Equal((byte)0xA0, cell.FgR);
		Assert.Equal((byte)0x20, cell.FgG);
		Assert.Equal((byte)0xF0, cell.FgB);
	}

	[Fact]
	public void WriteVt_SgrAttributes_BoldItalicUnderline()
	{
		using var engine = new GhosttyVtEngine(10, 2);
		engine.WriteVt(Utf8("\x1b[1;3;4mA\x1b[0mB"));

		var frame = engine.CaptureFrame();
		var a = frame.Rows[0][0];
		Assert.True(a.Bold);
		Assert.True(a.Italic);
		Assert.True(a.Underline);

		var b = frame.Rows[0][1];
		Assert.False(b.Bold);
		Assert.False(b.Italic);
		Assert.False(b.Underline);
	}

	[Fact]
	public void Resize_UpdatesColsAndRows_AndInvalidSizeIgnored()
	{
		using var engine = new GhosttyVtEngine(80, 24);
		engine.WriteVt(Utf8("resize me"));

		engine.Resize(40, 10);
		Assert.Equal(40, engine.Cols);
		Assert.Equal(10, engine.Rows);

		var frame = engine.CaptureFrame();
		Assert.Equal(10, frame.Rows.Count);
		Assert.Equal(40, frame.Rows[0].Count);
		Assert.Equal("resize me", RowText(frame, 0)[..9]);

		engine.Resize(0, 10);
		engine.Resize(40, -1);
		Assert.Equal(40, engine.Cols);
		Assert.Equal(10, engine.Rows);
	}

	// ── 3. Search ──

	[Fact]
	public void Search_FindsMatchesAcrossScrollback_SelectsAndClears()
	{
		using var engine = new GhosttyVtEngine(80, 10);
		var sb = new StringBuilder();
		for (int i = 0; i < 60; i++)
		{
			if (i % 10 == 0)
				sb.Append("line ").Append(i).Append(" needle here\r\n");
			else
				sb.Append("line ").Append(i).Append(" filler\r\n");
		}
		engine.WriteVt(Utf8(sb.ToString()));

		var before = engine.CaptureFrame();
		Assert.True(before.ScrollbackRows > 0, "expected scrollback rows to be created");

		engine.SetSearchNeedle("needle");
		engine.RunSearch();
		int total = engine.SearchTotalMatches;
		Assert.True(total >= 6, $"expected at least 6 needle matches, got {total}");

		// Selection moves with SearchSelect and viewport matches mark the current one.
		Assert.True(engine.SearchSelect(false));
		int firstIndex = engine.SearchSelectedIndex;
		Assert.True(firstIndex >= 0);

		Assert.True(engine.SearchSelect(false));
		int secondIndex = engine.SearchSelectedIndex;
		Assert.NotEqual(firstIndex, secondIndex);

		Assert.True(engine.SearchSelect(true));
		Assert.Equal(firstIndex, engine.SearchSelectedIndex);

		var frame = engine.CaptureFrame();
		Assert.NotNull(frame.SearchMatches);
		Assert.True(frame.SearchMatches!.Count > 0, "expected viewport matches after selecting");
		bool anyCurrent = false;
		foreach (var m in frame.SearchMatches)
		{
			Assert.InRange(m.Row, 0, engine.Rows - 1);
			Assert.True(m.EndCol > m.StartCol);
			if (m.IsCurrent) anyCurrent = true;
			AssertMatchCovers(frame, m, "needle");
		}
		Assert.True(anyCurrent, "expected selected match to be marked IsCurrent");

		// Clearing the needle resets totals.
		engine.SetSearchNeedle(null);
		engine.RunSearch();
		Assert.Equal(0, engine.SearchTotalMatches);
	}

	[Fact]
	public void Search_IsAsciiCaseInsensitive()
	{
		using var engine = new GhosttyVtEngine(40, 5);
		engine.WriteVt(Utf8("Needle\r\nnEeDlE\r\nother"));

		engine.SetSearchNeedle("needle");
		engine.RunSearch();
		Assert.True(engine.SearchTotalMatches >= 2, $"expected case-insensitive matches, got {engine.SearchTotalMatches}");

		engine.SetSearchNeedle("NEEDLE");
		engine.RunSearch();
		Assert.True(engine.SearchTotalMatches >= 2);

		// Empty string clears too.
		engine.SetSearchNeedle(string.Empty);
		engine.RunSearch();
		Assert.Equal(0, engine.SearchTotalMatches);
	}

	[Fact]
	public void Search_AfterResize_StillWorks()
	{
		using var engine = new GhosttyVtEngine(80, 10);
		engine.WriteVt(Utf8("alpha needle beta\r\ngamma needle delta"));

		engine.SetSearchNeedle("needle");
		engine.RunSearch();
		Assert.Equal(2, engine.SearchTotalMatches);

		engine.Resize(60, 8);
		engine.RunSearch();
		Assert.Equal(2, engine.SearchTotalMatches);

		// Resize releases/recreates the search handle so viewport matches remain resolvable.
		var frame = engine.CaptureFrame();
		Assert.NotNull(frame.SearchMatches);
		Assert.Equal(2, frame.SearchMatches!.Count);
		foreach (var m in frame.SearchMatches!)
			AssertMatchCovers(frame, m, "needle");
	}

	// ── 4. Snapshot round-trip + search-after-load regression ──

	[UnsafeAccessor(UnsafeAccessorKind.Method, Name = "get_NativeHandle")]
	private static extern nint GetNativeHandle(GhosttyTerminal terminal);

	private static unsafe byte[] EncodeSnapshot(GhosttyTerminal terminal)
	{
		nint handle = GetNativeHandle(terminal);
		byte* ptr = null;
		nuint len = 0;
		var rc = GhosttyVtNative.ghostty_snapshot_encode_alloc(handle, null, &ptr, &len);
		Assert.Equal(GhosttyResult.GHOSTTY_SUCCESS, rc);
		Assert.True(ptr != null && len > 0);
		try
		{
			var bytes = new byte[(int)len];
			new ReadOnlySpan<byte>(ptr, (int)len).CopyTo(bytes);
			return bytes;
		}
		finally
		{
			GhosttyVtNative.ghostty_free(null, ptr, len);
		}
	}

	[Fact]
	public unsafe void Snapshot_EncodeIsAvailableAndStartsWithMagic()
	{
		using var source = new GhosttyTerminal(30, 5);
		source.VTWrite("hello snapshot");
		var snapshot = EncodeSnapshot(source);

		Assert.True(snapshot.Length > 8);
		Assert.Equal("GHOSTSNP", Encoding.ASCII.GetString(snapshot, 0, 8));
	}

	[Fact]
	public void LoadSnapshot_RoundTripsAndReturnsTrailingOnce_ThenSearchWorks()
	{
		byte[] snapshot;
		using (var source = new GhosttyTerminal(30, 5))
		{
			source.VTWrite("base line\r\nNeedle one");
			snapshot = EncodeSnapshot(source);
		}

		// Trailing live VT bytes appended after the snapshot's FINISH marker.
		var combined = new byte[snapshot.Length + 6];
		snapshot.CopyTo(combined, 0);
		Encoding.ASCII.GetBytes("\r\nTAIL").CopyTo(combined, snapshot.Length);

		using var engine = new GhosttyVtEngine(10, 2);
		engine.WriteVt(Utf8("old contents that should be replaced"));

		bool loaded = engine.LoadSnapshot(combined, out var trailing);
		Assert.True(loaded, "LoadSnapshot should decode the encoded snapshot");
		Assert.Equal("\r\nTAIL", Encoding.ASCII.GetString(trailing));

		// Engine must NOT have written trailing bytes itself; caller feeds them.
		var beforeTrailing = FrameText(engine.CaptureFrame());
		Assert.Contains("base line", beforeTrailing);
		Assert.Contains("Needle one", beforeTrailing);
		Assert.DoesNotContain("TAIL", beforeTrailing);
		Assert.DoesNotContain("old contents", beforeTrailing);

		// Search on the post-snapshot terminal must not use a dangling native handle.
		engine.SetSearchNeedle("needle");
		engine.RunSearch();
		Assert.Equal(1, engine.SearchTotalMatches);
		var selectedFrame = engine.CaptureFrame();
		Assert.NotNull(selectedFrame.SearchMatches);
		Assert.True(selectedFrame.SearchMatches!.Count >= 1);

		// Feed trailing live bytes exactly once.
		engine.WriteVt(trailing);
		var afterTrailing = FrameText(engine.CaptureFrame());
		Assert.Contains("TAIL", afterTrailing);
		int occurrences = 0;
		int idx = 0;
		while ((idx = afterTrailing.IndexOf("TAIL", idx, StringComparison.Ordinal)) >= 0)
		{
			occurrences++;
			idx += 4;
		}
		Assert.Equal(1, occurrences);

		// Search continues to work after trailing input.
		engine.RunSearch();
		Assert.Equal(1, engine.SearchTotalMatches);
		engine.SetSearchNeedle("TAIL");
		engine.RunSearch();
		Assert.Equal(1, engine.SearchTotalMatches);
		var tailFrame = engine.CaptureFrame();
		Assert.NotNull(tailFrame.SearchMatches);
		Assert.True(tailFrame.SearchMatches!.Count >= 1);
	}

	[Fact]
	public void LoadSnapshot_InvalidInputsReturnFalseWithoutTrailing()
	{
		using var engine = new GhosttyVtEngine(20, 4);
		engine.WriteVt(Utf8("keep me"));

		Assert.False(engine.LoadSnapshot(ReadOnlySpan<byte>.Empty, out var trailing1));
		Assert.Empty(trailing1);

		Assert.False(engine.LoadSnapshot(Utf8("NOTGHOST"), out var trailing2));
		Assert.Empty(trailing2);

		// Truncated snapshot magic + garbage must fail cleanly.
		Assert.False(engine.LoadSnapshot(Utf8("GHOSTSNP\x00\x00"), out var trailing3));
		Assert.Empty(trailing3);

		// Existing terminal state untouched by failed loads.
		var frame = engine.CaptureFrame();
		Assert.Contains("keep me", FrameText(frame));
	}

	// ── 5. Dispose safety ──

	[Fact]
	public void Dispose_WithSearchState_DoesNotCrash()
	{
		var engine = new GhosttyVtEngine(20, 4);
		engine.WriteVt(Utf8("dispose me needle"));
		engine.SetSearchNeedle("needle");
		engine.RunSearch();
		Assert.Equal(1, engine.SearchTotalMatches);

		engine.Dispose();
		engine.Dispose();
	}
}
