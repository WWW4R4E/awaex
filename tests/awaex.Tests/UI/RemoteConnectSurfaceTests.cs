using System;
using System.Threading.Tasks;
using AwAUI.Platform;
using AwAUI.UI;
using Awaex;
using awaex.Platform;
using awaex.Settings;
using awaex.Settings.Catalogs;
using Xunit;
using awaex.Views.Workspace;

namespace awaex.Tests;

public sealed class RemoteConnectSurfaceTests
{
	static Element? Find(Element element, Func<Element, bool> predicate)
	{
		if (predicate(element)) return element;
		foreach (var child in element.ElementChildren)
		{
			var found = Find(child, predicate);
			if (found is not null) return found;
		}
		return null;
	}

	static string TextAfterTyping(string query)
	{
		var root = new UIRoot();
		root.Mount(new RemoteConnectSurface());
		root.RunFrame();
		var input = Find(root.RootElement, e => e.Tag == "input");
		Assert.NotNull(input);
		Assert.True(root.FocusManager.Focus(input!));
		root.Input.DispatchTextInput(query);
		root.RunUntilIdle();
		return root.RootElement.TextContent;
	}

	[Fact]
	public void Suggestions_filter_while_typing_and_connect_on_click()
	{
		string key = ConnectHistory.Key;
		bool hadHistory = SettingsStore.HasOverride(key);
		string previousHistory = SettingsStore.GetString(key);
		var previousManaged = ManagedHostCatalog.Hosts;
		var previousCatalog = HostCatalog.Hosts;
		try
		{
			ConnectHistory.Record("build-box", "wss://build.example.com:7297");
			ManagedHostCatalog.Update([new RexHostInfo("studio-id", "studio", ["wss://studio.example.com:7297"])]);
			HostCatalog.Update([]);

			var historyText = TextAfterTyping("build");
			Assert.Contains("build-box", historyText);
			Assert.Contains("wss://build.example.com:7297", historyText);
			Assert.DoesNotContain("studio", historyText);

			var savedText = TextAfterTyping("studio");
			Assert.Contains("studio", savedText);
			Assert.Contains("wss://studio.example.com:7297", savedText);
			Assert.DoesNotContain("build-box", savedText);

			RemoteTarget? connected = null;
			var root = new UIRoot();
			root.Mount(new RemoteConnectSurface
			{
				OnConnect = (target, _) =>
				{
					connected = target;
					return Task.FromResult(RemoteConnectOutcome.Success("ok"));
				},
			});
			root.RunFrame();
			var input = Find(root.RootElement, e => e.Tag == "input");
			Assert.NotNull(input);
			Assert.True(root.FocusManager.Focus(input!));
			root.Input.DispatchTextInput("build");
			root.RunUntilIdle();
			var row = Find(root.RootElement, e => e.GetAttribute("role") == "option" &&
				e.TextContent.Contains("build-box", StringComparison.OrdinalIgnoreCase));
			Assert.NotNull(row);
			root.Input.Click(row!);
			root.RunUntilIdle();
			Assert.NotNull(connected);
			Assert.Equal("build-box", connected!.Label);
			Assert.Equal("https://build.example.com:7297", connected.Endpoint);
		}
		finally
		{
			if (hadHistory) SettingsStore.SetString(key, previousHistory);
			else SettingsStore.ClearOverride(key);
			ManagedHostCatalog.Update(previousManaged);
			HostCatalog.Update(previousCatalog);
		}
	}
}
