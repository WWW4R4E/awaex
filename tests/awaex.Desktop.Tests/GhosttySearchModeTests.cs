using System;
using System.Text;
using Awaex;
using Awaex.Desktop.Terminal;
using Xunit;

namespace awaex.Desktop.Tests;

public sealed class GhosttySearchModeTests
{
	private static byte[] Utf8(string s) => Encoding.UTF8.GetBytes(s);

	[Fact]
	public void Case_sensitive_mode_matches_exact_case_only()
	{
		using var engine = new GhosttyVtEngine(40, 5);
		engine.WriteVt(Utf8("Needle\r\nneedle\r\nNEEDLE\r\nother"));

		engine.SetSearchMode(regex: false, caseSensitive: true);
		engine.SetSearchNeedle("needle");
		engine.RunSearch();
		Assert.Equal(1, engine.SearchTotalMatches);
		Assert.Equal(-1, engine.SearchSelectedIndex);

		Assert.True(engine.SearchSelect(false));
		Assert.Equal(0, engine.SearchSelectedIndex);
		var frame = engine.CaptureFrame();
		Assert.NotNull(frame.SearchMatches);
		var match = Assert.Single(frame.SearchMatches!);
		Assert.True(match.IsCurrent);
		Assert.Equal(1, match.Row);
		Assert.Equal(0, match.StartCol);
		Assert.Equal(6, match.EndCol);

		engine.SetSearchNeedle(null);
		engine.RunSearch();
		Assert.Equal(0, engine.SearchTotalMatches);
		Assert.Equal(-1, engine.SearchSelectedIndex);
		Assert.Empty(engine.CaptureFrame().SearchMatches ?? Array.Empty<TerminalSearchMatch>());
	}

	[Fact]
	public void Regex_mode_searches_across_scrollback_and_selects_newest_first()
	{
		using var engine = new GhosttyVtEngine(40, 5);
		var sb = new StringBuilder();
		for (int i = 0; i < 20; i++)
			sb.Append(i is 0 or 10 or 19 ? $"row{i} NEEDLE\r\n" : $"row{i} filler\r\n");
		engine.WriteVt(Utf8(sb.ToString()));
		Assert.True(engine.CaptureFrame().ScrollbackRows > 0);

		engine.SetSearchMode(regex: true, caseSensitive: false);
		engine.SetSearchNeedle("n[eE]+dle");
		engine.RunSearch();
		Assert.Equal(3, engine.SearchTotalMatches);
		Assert.Equal(-1, engine.SearchSelectedIndex);

		// Index 0 is the newest (bottom-most) match: row19.
		Assert.True(engine.SearchSelect(false));
		Assert.Equal(0, engine.SearchSelectedIndex);
		var frame = engine.CaptureFrame();
		Assert.NotNull(frame.SearchMatches);
		Assert.Contains(frame.SearchMatches!, m => m.IsCurrent);
		// Viewport scrolled so the selected match is visible.
		Assert.Contains(frame.Rows, row => row.Count >= 9 && row[6].Grapheme == "N");
		foreach (var m in frame.SearchMatches!)
			Assert.True(m.EndCol > m.StartCol);

		// Next moves to the older match; Previous goes back.
		Assert.True(engine.SearchSelect(false));
		Assert.Equal(1, engine.SearchSelectedIndex);
		Assert.True(engine.SearchSelect(true));
		Assert.Equal(0, engine.SearchSelectedIndex);

		engine.SetSearchNeedle(null);
		engine.RunSearch();
		Assert.Equal(0, engine.SearchTotalMatches);
		Assert.Equal(-1, engine.SearchSelectedIndex);
	}

	[Fact]
	public void Invalid_regex_reports_zero_matches_without_throwing()
	{
		using var engine = new GhosttyVtEngine(30, 4);
		engine.WriteVt(Utf8("alpha beta"));

		engine.SetSearchMode(regex: true, caseSensitive: false);
		engine.SetSearchNeedle("(");
		engine.RunSearch();
		Assert.Equal(0, engine.SearchTotalMatches);
		Assert.Equal(-1, engine.SearchSelectedIndex);
		Assert.False(engine.SearchSelect(false));
		Assert.Empty(engine.CaptureFrame().SearchMatches ?? Array.Empty<TerminalSearchMatch>());

		// Mode/needle state still usable for a valid pattern.
		engine.SetSearchNeedle("beta");
		engine.RunSearch();
		Assert.Equal(1, engine.SearchTotalMatches);
	}

	[Fact]
	public void Regex_search_survives_resize_and_reapplies()
	{
		using var engine = new GhosttyVtEngine(30, 5);
		engine.WriteVt(Utf8("Alpha\r\nalpha\r\nbeta"));

		engine.SetSearchMode(regex: true, caseSensitive: true);
		engine.SetSearchNeedle("Alpha");
		engine.RunSearch();
		Assert.Equal(1, engine.SearchTotalMatches);

		engine.Resize(20, 4);
		// Resize releases and re-applies the active search.
		Assert.Equal(1, engine.SearchTotalMatches);
		engine.RunSearch();
		Assert.Equal(1, engine.SearchTotalMatches);
		var frame = engine.CaptureFrame();
		Assert.NotNull(frame.SearchMatches);
		Assert.Single(frame.SearchMatches!);
		Assert.StartsWith("Alpha", RowText(frame, frame.SearchMatches![0].Row));

		Assert.True(engine.SearchSelect(false));
		Assert.NotNull(engine.CaptureFrame().SearchMatches);
	}

	[Fact]
	public void Switching_back_to_native_mode_uses_native_case_insensitive_search()
	{
		using var engine = new GhosttyVtEngine(40, 5);
		engine.WriteVt(Utf8("Needle\r\nneedle\r\nother"));

		engine.SetSearchMode(regex: false, caseSensitive: true);
		engine.SetSearchNeedle("needle");
		engine.RunSearch();
		Assert.Equal(1, engine.SearchTotalMatches);

		engine.SetSearchMode(regex: false, caseSensitive: false);
		engine.RunSearch();
		Assert.True(engine.SearchTotalMatches >= 2);
		Assert.True(engine.SearchSelect(false));
		Assert.True(engine.SearchSelectedIndex >= 0);
	}

	private static string RowText(TerminalFrame frame, int row)
	{
		var sb = new StringBuilder();
		foreach (var cell in frame.Rows[row])
			sb.Append(cell.Grapheme.Length == 0 ? ' ' : cell.Grapheme[0]);
		return sb.ToString();
	}
}
