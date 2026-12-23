using System;
using System.Linq;
using Awaex;
using awaex.Pages;
using Xunit;

namespace awaex.Tests;

/// <summary>Sidebar title / path / program / activity presentation.</summary>
public sealed class WindowPresentationTests
{
	static RexWindowInfo Window(
		string? title = null, string? cwd = null, string? process = null,
		string? status = null, int panes = 1, string label = "Shell") =>
		new("window:1", label, "block:1", Title: title, Cwd: cwd, Process: process,
			Status: status, BlockCount: panes);

	[Fact]
	public void Shell_at_prompt_uses_folder_name_and_parent_path()
	{
		var parts = WindowPresentation.TitleParts(Window(cwd: "/home/zd/work/awaex", process: "fish"));
		Assert.Equal("awaex", parts.Main);
		Assert.Contains("work", parts.Detail);
	}

	[Fact]
	public void Meaningful_osc_title_wins_over_program()
	{
		var parts = WindowPresentation.TitleParts(Window(title: "OpenCode", cwd: "/home/zd", process: "opencode"));
		Assert.Equal("OpenCode", parts.Main);
	}

	[Fact]
	public void Noise_titles_are_rejected()
	{
		var parts = WindowPresentation.TitleParts(Window(title: "pwsh.exe", cwd: "/home/zd", process: "fish"));
		Assert.NotEqual("pwsh.exe", parts.Main);
		Assert.NotEmpty(parts.Main);
	}

	[Fact]
	public void ShortPath_abbreviates_home()
	{
		var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile).Replace('\\', '/').TrimEnd('/');
		Assert.False(string.IsNullOrWhiteSpace(home));
		var path = WindowPresentation.ShortPath(home + "/work/awaex");
		Assert.StartsWith("~", path);
		Assert.DoesNotContain("//", path);
	}

	[Theory]
	[InlineData("claude", "claude")]
	[InlineData("codex", "codex")]
	[InlineData("opencode", "opencode")]
	[InlineData("fish", "shell")]
	[InlineData("git", "git")]
	[InlineData("docker", "docker")]
	[InlineData("vim", "editor")]
	[InlineData(null, "other")]
	public void ProgramKind_classifies_foreground_program(string? process, string expected)
		=> Assert.Equal(expected, WindowPresentation.ProgramKind(process));

	[Theory]
	[InlineData("blocked: permission", "blocked")]
	[InlineData("error: build failed", "error")]
	[InlineData("working: cargo test", "working")]
	[InlineData("done", "done")]
	[InlineData(null, "idle")]
	public void ActivityTone_maps_five_states(string? status, string expected)
		=> Assert.Equal(expected, WindowPresentation.ActivityTone(status));

	[Fact]
	public void PaneChips_are_stable_and_capped_at_three()
	{
		var chips = WindowPresentation.PaneChips(Window(process: "opencode", panes: 5));
		Assert.Equal(3, chips.Count);
		Assert.Equal(chips.Count, chips.Select(c => c.Id).Distinct().Count());
		Assert.Contains("opencode", chips.Select(c => c.Kind));
	}
}
