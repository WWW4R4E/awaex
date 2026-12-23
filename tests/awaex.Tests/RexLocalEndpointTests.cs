using System;
using System.Collections.Generic;
using awaex.Settings;
using Xunit;

namespace awaex.Tests;

/// <summary>Platform-specific local Rex endpoint resolution (no hardcoded UID or user path).</summary>
public sealed class RexLocalEndpointTests
{
	static Func<string, string?> Env(Dictionary<string, string?> values) => key =>
		values.TryGetValue(key, out var value) ? value : null;

	[Fact]
	public void Explicit_REX_SERVER_wins_on_every_platform()
	{
		var env = Env(new() { ["REX_SERVER"] = "wss://rex.example.ts.net" });
		Assert.Equal("wss://rex.example.ts.net", RexLocalEndpoint.Resolve(env));
	}

	[Fact]
	public void Windows_uses_REX_PIPE_then_log_then_current_user_SID()
	{
		var pipe = RexLocalEndpoint.ResolveWindows(Env(new() { ["REX_PIPE"] = @"\\.\pipe\rex-custom" }));
		Assert.Equal("npipe:////./pipe/rex-custom", pipe);

		var sid = RexLocalEndpoint.ResolveWindows(Env(new()));
		Assert.StartsWith("npipe:////./pipe/rex-S-1-5-21-", sid);
	}

	[Fact]
	public void Linux_uses_XDG_RUNTIME_DIR_or_uid_not_hardcoded_1000()
	{
		var xdg = RexLocalEndpoint.ResolveUnix(Env(new() { ["XDG_RUNTIME_DIR"] = "/run/user/2000" }));
		Assert.Equal("unix:///run/user/2000/rex/server.sock", xdg);

		var uid = RexLocalEndpoint.ResolveUnix(Env(new() { ["UID"] = "1750", ["HOME"] = "/home/alice" }));
		Assert.Equal("unix:///run/user/1750/rex/server.sock", uid);
	}

	[Fact]
	public void MacOS_uses_runtime_dir_or_application_support()
	{
		var xdg = RexLocalEndpoint.ResolveMacOS(Env(new() { ["XDG_RUNTIME_DIR"] = "/var/folders/tmp" }));
		Assert.Equal("unix:///var/folders/tmp/rex/server.sock", xdg);
		var appSupport = RexLocalEndpoint.ResolveMacOS(Env(new() { ["HOME"] = "/Users/alice" }));
		Assert.Equal("unix:///Users/alice/Library/Application Support/rex/server.sock", appSupport);
	}

	[Fact]
	public void ToNpipe_normalizes_pipe_name_and_unc_path()
	{
		Assert.Equal("npipe:////./pipe/rex-test", RexLocalEndpoint.ToNpipe("rex-test"));
		Assert.Equal("npipe:////./pipe/rex-test", RexLocalEndpoint.ToNpipe(@"\\.\pipe\rex-test"));
		Assert.Equal("npipe:////./pipe/rex-test", RexLocalEndpoint.ToNpipe("./pipe/rex-test"));
	}

	[Fact]
	public void Placeholder_is_platform_specific()
	{
		Assert.False(string.IsNullOrWhiteSpace(RexLocalEndpoint.Placeholder));
	}
}
