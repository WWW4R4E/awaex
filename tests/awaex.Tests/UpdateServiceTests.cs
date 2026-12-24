using System;
using awaex.Settings;
using Xunit;

namespace awaex.Tests;

/// <summary>Core GitHub Releases parsing for the single v0.x.x update channel.</summary>
public sealed class UpdateServiceTests
{
	[Fact]
	public void ParseReleases_finds_newer_stable_version_and_platform_installer()
	{
		Assert.True(UpdateService.TryParseVersion(AppVersion.Current, out var current));
		string newer = $"v{current.Major}.{current.Minor}.{current.Build + 1}";
		string json = $$"""
		[{
		  "tag_name": "v{{current.Major}}.{{current.Minor}}.{{current.Build + 2}}-beta.1",
		  "prerelease": true, "draft": false, "assets": []
		}, {
		  "tag_name": "{{newer}}", "html_url": "https://github.com/WWW4R4E/awaex/releases/tag/{{newer}}",
		  "body": "Release notes", "draft": false, "prerelease": false,
		  "published_at": "2026-12-24T02:56:58Z",
		  "assets": [{ "name": "awaex-{{newer}}-win-x64-setup.exe", "browser_download_url": "https://example.test/setup.exe", "size": 1 }]
		}]
		""";

		var result = UpdateService.ParseReleases(json, AppVersion.Current, "win-x64");
		Assert.Equal(UpdateStatus.UpdateAvailable, result.Status);
		Assert.Equal(newer, result.Release?.Tag);
		Assert.Equal("awaex-" + newer + "-win-x64-setup.exe", result.RecommendedAsset?.Name);
	}
}
