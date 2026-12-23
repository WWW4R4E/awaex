using System;
using System.Threading.Tasks;
using Awaex.Protocol;
using awaex.Settings;
using Xunit;

namespace awaex.Tests;

/// <summary>Endpoint parsing, actionable diagnostics and live local named-pipe transport.</summary>
public sealed class RexTransportEndpointTests
{
	[Fact]
	public void TryGetNamedPipeName_accepts_rex_npipe_and_unc_forms()
	{
		Assert.True(RexTransport.TryGetNamedPipeName(
			"npipe:////./pipe/rex-S-1-5-21-1234", out var name));
		Assert.Equal("rex-S-1-5-21-1234", name);
		Assert.True(RexTransport.TryGetNamedPipeName(@"\\.\pipe\rex-test", out var unc));
		Assert.Equal("rex-test", unc);
		Assert.False(RexTransport.TryGetNamedPipeName("npipe:////./pipe/a/b", out _));
		Assert.False(RexTransport.TryGetNamedPipeName("ws://127.0.0.1:7297", out _));
	}

	[Fact]
	public async Task ConnectAsync_invalid_endpoint_explains_supported_formats()
	{
		var transport = new RexTransport();
		try
		{
			var ex = await Assert.ThrowsAsync<ArgumentException>(
				() => transport.ConnectAsync("http://127.0.0.1:7297", "/api/control", "rex.control.v1"));
			Assert.Contains("http://127.0.0.1:7297", ex.Message);
			Assert.Contains("wss://", ex.Message);
			Assert.DoesNotContain("(Parameter 'endpoint')", ex.Message);
		}
		finally
		{
			await transport.DisposeAsync();
		}
	}

	[Fact]
	public void DescribeUnsupportedEndpoint_linux_path_on_windows_explains_how_to_fix()
	{
		var message = RexTransport.DescribeUnsupportedEndpoint("unix:///run/user/1000/rex/server.sock");
		Assert.Contains("rex whoami", message);
		Assert.Contains("REX_SERVER", message);
	}

	[Fact]
	public void TryGetUnixSocketPath_accepts_unix_and_absolute_paths()
	{
		Assert.True(RexTransport.TryGetUnixSocketPath("unix:///run/user/1000/rex/server.sock", out var a));
		Assert.Equal("/run/user/1000/rex/server.sock", a);
		Assert.True(RexTransport.TryGetUnixSocketPath("unix://run/user/1000/rex/server.sock", out var b));
		Assert.Equal("/run/user/1000/rex/server.sock", b);
		Assert.True(RexTransport.TryGetUnixSocketPath("/tmp/rex.sock", out var c));
		Assert.Equal("/tmp/rex.sock", c);
		Assert.False(RexTransport.TryGetUnixSocketPath("npipe:////./pipe/rex-test", out _));
		Assert.False(RexTransport.TryGetUnixSocketPath("ws://127.0.0.1:7297", out _));
	}

	[Fact]
	public async Task ConnectAsync_default_local_endpoint_upgrades_to_websocket()
	{
		// Exercises the real local Rex server when present on the developer's machine.
		var endpoint = RexLocalEndpoint.Resolve();
		if (!OperatingSystem.IsWindows() || !RexLocalEndpoint.IsAvailable(endpoint)) return;

		var transport = new RexTransport();
		try
		{
			await transport.ConnectAsync(endpoint, "/api/control", "rex.control.v1");
			Assert.True(transport.IsConnected);
			await transport.CloseAsync();
			Assert.False(transport.IsConnected);
		}
		finally
		{
			await transport.DisposeAsync();
		}
	}

	[Fact]
	public async Task Control_bootstrap_completes_over_local_named_pipe()
	{
		// A synchronous named pipe serializes ReadAsync/WriteAsync behind one semaphore:
		// the control reader's pending receive would deadlock every request after hello.
		var endpoint = RexLocalEndpoint.Resolve();
		if (!OperatingSystem.IsWindows() || !RexLocalEndpoint.IsAvailable(endpoint)) return;

		async Task RunAsync()
		{
			var control = new RexControlClient();
			try
			{
				await control.ConnectAsync(endpoint);
				var boot = await control.BootstrapAsync();
				Assert.False(string.IsNullOrEmpty(boot.ClientId));
			}
			finally
			{
				await control.DisposeAsync();
			}
		}

		var handshake = RunAsync();
		var completed = await Task.WhenAny(handshake, Task.Delay(TimeSpan.FromSeconds(10)));
		Assert.Same(handshake, completed);
		await handshake;
	}
}
