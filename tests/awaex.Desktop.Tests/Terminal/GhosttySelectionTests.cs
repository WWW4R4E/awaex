using System;
using System.Text;
using Awaex;
using Awaex.Desktop.Terminal;
using Xunit;

namespace awaex.Desktop.Tests;

public sealed class GhosttySelectionTests
{
	private static byte[] Utf8(string s) => Encoding.UTF8.GetBytes(s);

	[Fact]
	public void SelectAll_copies_screen_and_scrollback()
	{
		using var engine = new GhosttyVtEngine(20, 5);
		var sb = new StringBuilder();
		for (int i = 0; i < 12; i++)
			sb.Append("line").Append(i).Append(i < 11 ? "\r\n" : string.Empty);
		engine.WriteVt(Utf8(sb.ToString()));
		Assert.True(engine.CaptureFrame().ScrollbackRows > 0);

		engine.SelectAll();
		Assert.True(engine.HasSelection);
		var text = engine.GetSelectedText();
		Assert.NotNull(text);
		Assert.Contains("line0", text);
		Assert.Contains("line6", text);
		Assert.Contains("line11", text);
		Assert.Equal("line0\nline1\nline2\nline3\nline4\nline5\nline6\nline7\nline8\nline9\nline10\nline11", text);

		var frame = engine.CaptureFrame();
		Assert.NotNull(frame.Selection);
		Assert.NotEmpty(frame.Selection!);
		foreach (var span in frame.Selection!)
		{
			Assert.InRange(span.Row, 0, engine.Rows - 1);
			Assert.True(span.EndCol > span.StartCol);
			Assert.True(span.EndCol <= engine.Cols);
		}
	}

	[Fact]
	public void SetSelection_single_cell_and_multi_row_spans_have_exclusive_end()
	{
		using var engine = new GhosttyVtEngine(10, 4);
		engine.WriteVt(Utf8("abc\r\ndef\r\nghi"));

		engine.SetSelection(1, 1, 1, 1);
		Assert.True(engine.HasSelection);
		Assert.Equal("e", engine.GetSelectedText());
		var single = engine.CaptureFrame().Selection;
		Assert.NotNull(single);
		Assert.Single(single!);
		Assert.Equal(new TerminalSelectionSpan(1, 1, 2), single![0]);

		engine.SetSelection(0, 1, 2, 1);
		Assert.Equal("bc\ndef\ngh", engine.GetSelectedText());
		var multi = engine.CaptureFrame().Selection;
		Assert.NotNull(multi);
		Assert.Equal(3, multi!.Count);
		Assert.Equal(new TerminalSelectionSpan(0, 1, 10), multi[0]);
		Assert.Equal(new TerminalSelectionSpan(1, 0, 10), multi[1]);
		Assert.Equal(new TerminalSelectionSpan(2, 0, 2), multi[2]);
	}

	[Fact]
	public void SetSelection_reversed_coordinates_are_ordered()
	{
		using var engine = new GhosttyVtEngine(10, 4);
		engine.WriteVt(Utf8("abc\r\ndef"));

		engine.SetSelection(1, 2, 0, 1);
		Assert.True(engine.HasSelection);
		Assert.Equal("bc\ndef", engine.GetSelectedText());
		var spans = engine.CaptureFrame().Selection;
		Assert.NotNull(spans);
		Assert.Equal(new TerminalSelectionSpan(0, 1, 10), spans![0]);
		Assert.Equal(new TerminalSelectionSpan(1, 0, 3), spans[1]);
	}

	[Fact]
	public void Rectangle_selection_highlights_rectangular_spans()
	{
		using var engine = new GhosttyVtEngine(10, 4);
		engine.WriteVt(Utf8("abcd\r\nefgh\r\nijkl"));

		engine.SetSelection(0, 1, 2, 2, rectangle: true);
		Assert.True(engine.HasSelection);
		var spans = engine.CaptureFrame().Selection;
		Assert.NotNull(spans);
		Assert.Equal(3, spans!.Count);
		foreach (var span in spans)
		{
			Assert.Equal(1, span.StartCol);
			Assert.Equal(3, span.EndCol);
		}
	}

	[Fact]
	public void ClearSelection_clears_text_and_spans()
	{
		using var engine = new GhosttyVtEngine(10, 4);
		engine.WriteVt(Utf8("abc"));
		engine.SelectAll();
		Assert.True(engine.HasSelection);

		engine.ClearSelection();
		Assert.False(engine.HasSelection);
		Assert.Null(engine.GetSelectedText());
		Assert.Null(engine.CaptureFrame().Selection);
	}

	[Fact]
	public void Out_of_range_Selection_is_rejected_gracefully()
	{
		using var engine = new GhosttyVtEngine(10, 4);
		engine.WriteVt(Utf8("abc"));
		engine.ClearSelection();

		engine.SetSelection(0, 0, 99, 0);
		engine.SetSelection(0, 0, 0, 99);
		engine.SetSelection(-1, 0, 0, 0);
		Assert.False(engine.HasSelection);
		Assert.Null(engine.GetSelectedText());

		// Still usable afterwards.
		engine.SetSelection(0, 0, 0, 2);
		Assert.Equal("abc", engine.GetSelectedText());
	}

	[Fact]
	public void Selection_is_cleared_safely_after_resize()
	{
		using var engine = new GhosttyVtEngine(20, 5);
		engine.WriteVt(Utf8("alpha\r\nbeta\r\ngamma"));
		engine.SelectAll();
		Assert.True(engine.HasSelection);

		engine.Resize(15, 4);
		Assert.False(engine.HasSelection);
		Assert.Null(engine.GetSelectedText());
		Assert.Null(engine.CaptureFrame().Selection);

		// New selection after resize works.
		engine.SetSelection(0, 0, 0, 4);
		Assert.Equal("alpha", engine.GetSelectedText());
	}
}
