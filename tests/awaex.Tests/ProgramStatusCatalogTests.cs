using System;
using System.Collections.Generic;
using System.Text.Json;
using Awaex;
using awaex.Pages;
using Xunit;

namespace awaex.Tests;

/// <summary>OSC 7501 Program Status aggregation / notification gating regressions.</summary>
public sealed class ProgramStatusCatalogTests
{
	static JsonElement Parse(string json)
	{
		using var doc = JsonDocument.Parse(json);
		return doc.RootElement.Clone();
	}

	[Fact]
	public void ParseRecords_reads_all_fields_tolerantly()
	{
		var el = Parse("""
        {"records":[
          {"id":"build/test","app":"cargo","effective_app":"cargo","state":"working",
           "title":"Running tests","msg":"cargo test","progress":40,"updated_at":"2026-12-23T10:00:00Z"},
          {"id":"ask","state":"blocked","kind":"permission","msg":"Need approval"}
        ]}
        """);
		var records = ProgramStatusCatalog.ParseRecords(el);
		Assert.Equal(2, records.Count);
		Assert.Equal("working", records[0].State);
		Assert.Equal("cargo", records[0].App);
		Assert.Equal(40, records[0].Progress);
		Assert.Equal("permission", records[1].Kind);
		Assert.Equal("blocked", records[1].State);
	}

	[Fact]
	public void Most_urgent_record_drives_tone_and_brief()
	{
		var records = new List<RexProgramStatusRecord>
		{
			new("a", null, null, "working", null, null, "building", null, null),
			new("b", null, null, "blocked", "question", "Approval", "waiting for you", null, null),
			new("c", null, null, "done", null, null, "finished", null, null),
		};
		Assert.Equal("blocked", ProgramStatusCatalog.ToneOf(records));
		Assert.Equal("waiting for you", ProgramStatusCatalog.BriefOf(records));
		Assert.Equal("idle", ProgramStatusCatalog.ToneOf(Array.Empty<RexProgramStatusRecord>()));
	}

	[Theory]
	[InlineData("blocked", 4)]
	[InlineData("error", 3)]
	[InlineData("working", 2)]
	[InlineData("done", 1)]
	[InlineData("idle", 0)]
	[InlineData("unknown", 0)]
	public void Rank_matches_urgency(string state, int expected)
		=> Assert.Equal(expected, ProgramStatusCatalog.Rank(state));

	[Theory]
	[InlineData("blocked", "awaex-dot awaex-act-blocked")]
	[InlineData("working", "awaex-dot awaex-dot-pending")]
	[InlineData("done", "awaex-dot awaex-dot-connected")]
	[InlineData("idle", "awaex-dot awaex-dot-idle")]
	public void DotClass_maps_tones(string tone, string expected)
		=> Assert.Contains(expected, ProgramStatusCatalog.DotClass(tone));

	[Fact]
	public void Summary_uses_tone_and_brief()
	{
		var state = new RexActivityState("block:1", "window:1", "session:1",
			new List<RexProgramStatusRecord>
			{
				new(null, null, null, "blocked", null, null, "waiting for input", null, null),
			}, "blocked", "waiting for input");
		Assert.Contains("Blocked", ProgramStatusCatalog.Summary(state));
		Assert.Contains("waiting for input", ProgramStatusCatalog.Summary(state));
	}
}
