using System;
using System.Collections.Generic;
using Awaex;
using awaex.Settings;
using Xunit;

namespace awaex.Tests;

/// <summary>Service-level host list shared between the main and settings windows.</summary>
public sealed class HostCatalogTests
{
	[Fact]
	public void Update_publishes_hosts_and_Changed()
	{
		var hosts = new List<RexHostInfo>
		{
			new("host:1", "studio", new List<string> { "studio.ts.net", "192.168.1.2:7297" }, "id-1"),
			new("host:2", "local", new List<string> { "unix:///tmp/rex.sock" }),
		};
		bool changed = false;
		Action handler = () => changed = true;
		HostCatalog.Changed += handler;
		try
		{
			HostCatalog.Update(hosts);
			Assert.True(changed);
			Assert.Equal(2, HostCatalog.Hosts.Count);
			Assert.Equal("studio.ts.net", HostCatalog.PreferredEndpoint(hosts[0]));
			Assert.Null(HostCatalog.PreferredEndpoint(new RexHostInfo("host:3", "empty", new List<string>())));
		}
		finally
		{
			HostCatalog.Changed -= handler;
			HostCatalog.Update(Array.Empty<RexHostInfo>());
		}
	}
}
