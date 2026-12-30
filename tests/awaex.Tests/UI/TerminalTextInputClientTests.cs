using System;
using System.Collections.Generic;
using AwAUI;
using AwAUI.Platform;
using Xunit;
using awaex.Shell.Services;

namespace awaex.Tests;

public sealed class TerminalTextInputClientTests
{
	[Fact]
	public void Caret_rect_comes_from_terminal_cursor_provider()
	{
		var rect = new Rect(12, 34, 8, 16);
		var client = new TerminalTextInputClient(_ => { }, () => rect);
		var actual = client.GetCaretRect();
		Assert.Equal(12f, actual.X);
		Assert.Equal(34f, actual.Y);
		Assert.Equal(8f, actual.Width);
		Assert.Equal(16f, actual.Height);
	}

	[Fact]
	public void Composition_is_tracked_and_commit_clears_it()
	{
		var committed = new List<string>();
		var client = new TerminalTextInputClient(committed.Add);

		Assert.Null(client.Composition);
		client.SetComposition("ni", new TextInputRange(0, 2));
		Assert.NotNull(client.Composition);
		Assert.Equal(2, client.Composition!.Value.Length);

		client.Commit("你好");
		Assert.Null(client.Composition);
		Assert.Equal(new[] { "你好" }, committed);
	}
}
