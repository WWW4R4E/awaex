using System.Collections.Generic;
using awaex.Platform;
using Awaex;
using Xunit;

namespace awaex.Tests;

public sealed class RemoteTargetParserTests
{
	[Fact]
	public void Parses_labels_endpoints_and_ssh_forms()
	{
		var existing = new List<RexHostInfo> { new("host:1", "office", new List<string> { "10.0.0.9" }) };

		Assert.True(RemoteTargetParser.TryParse("office=wss://10.0.0.5:7297", existing, out var explicitLabel, out _));
		Assert.Equal("office-2", explicitLabel!.Label);
		Assert.Equal("https://10.0.0.5:7297", explicitLabel.Endpoint);
		Assert.True(explicitLabel.Persist);

		Assert.True(RemoteTargetParser.TryParse("studio.tail1234.ts.net", existing, out var tailscale, out _));
		Assert.Equal("studio.tail1234.ts.net", tailscale!.Endpoint);
		Assert.Equal("studio", tailscale.Label);

		Assert.True(RemoteTargetParser.TryParse("me@build-box", existing, out var ssh, out _));
		Assert.Equal(RemoteTargetKind.Ssh, ssh!.Kind);
		Assert.Equal("ssh://me@build-box", ssh.Endpoint);

		Assert.True(RemoteTargetParser.TryParse("ws://127.0.0.1:7297", existing, out var ws, out _));
		Assert.Equal("http://127.0.0.1:7297", ws!.Endpoint);

		Assert.True(RemoteTargetParser.TryParse("unix:///tmp/rex.sock", existing, out var sock, out _));
		Assert.False(sock!.Persist);

		Assert.False(RemoteTargetParser.TryParse("ftp://x", existing, out _, out _));

		// Rex 管理列表的标签可能带 @，补口令阶段按 label=endpoint 重开浮层也要解析成功。
		Assert.True(RemoteTargetParser.TryParse("me@wsl=ssh://me@wsl:22", existing, out var atLabel, out _));
		Assert.Equal("me@wsl", atLabel!.Label);
		Assert.Equal(RemoteTargetKind.Ssh, atLabel.Kind);

		var sameHost = new List<RexHostInfo> { new("host:2", "office", new List<string> { "wss://10.0.0.5:7297" }) };
		Assert.True(RemoteTargetParser.TryParse("office=wss://10.0.0.5:7297", sameHost, out var reconnect, out _));
		Assert.Equal("office", reconnect!.Label);
	}
}
