using System;
using System.Linq;
using awaex.Plugins;
using Xunit;

namespace awaex.Tests;

public sealed class RegistryCatalogTests
{
	[Fact]
	public void Parse_reads_registry_json_and_tolerates_bad_entries()
	{
		const string json = """
        {
          "version": 1,
          "generatedAt": "2026-12-20T10:00:00Z",
          "count": 3,
          "plugins": [
            {
              "id": "handoff",
              "name": "Agent Handoff",
              "description": "Hand off to another agent.",
              "type": "action",
              "repository": "https://github.com/x/rex-handoff",
              "tags": ["agents", "palette"],
              "platforms": ["macos"],
              "stars": 12,
              "rexpkg": true
            },
            {"id": 42},
            {"description": "no id"},
            "bad-entry",
            {
              "id": "minimal",
              "name": "Minimal"
            }
          ]
        }
        """;

		var plugins = RegistryCatalog.Parse(json, out var generatedAt);

		Assert.NotNull(generatedAt);
		Assert.Equal(2, plugins.Count);
		var handoff = plugins[0];
		Assert.Equal("handoff", handoff.Id);
		Assert.Equal("Agent Handoff", handoff.Name);
		Assert.Equal("action", handoff.Type);
		Assert.Equal(new[] { "agents", "palette" }, handoff.Tags);
		Assert.Equal(new[] { "macos" }, handoff.Platforms);
		Assert.Equal(12, handoff.Stars);
		Assert.True(handoff.Rexpkg);
		Assert.False(handoff.SupportsLinux);
		Assert.False(handoff.SupportsCurrentPlatform);
		Assert.Contains("rex-handoff", handoff.InstallCommand);

		var minimal = plugins[1];
		Assert.Equal("minimal", minimal.Id);
		Assert.Equal("Minimal", minimal.Name);
		Assert.Empty(minimal.Platforms);
		Assert.True(minimal.SupportsCurrentPlatform);
		Assert.Equal(0, minimal.Stars);
		Assert.False(minimal.Rexpkg);

		Assert.Empty(RegistryCatalog.Parse("not json", out _));
		Assert.Empty(RegistryCatalog.Parse("", out _));
	}
}
