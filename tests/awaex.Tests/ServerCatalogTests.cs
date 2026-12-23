using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;
using AwAUI;
using AwAUI.Headless;
using AwAUI.UI;
using awaex.I18n;
using awaex.Pages;
using awaex.Settings;
using Xunit;

namespace awaex.Tests;

/// <summary>Live Rex server catalog, visibility and Server settings page integration.</summary>
public sealed class ServerCatalogTests : IDisposable
{
	readonly string _savedLanguage = LanguageService.Current;
	readonly CultureInfo _savedCulture = CultureInfo.CurrentUICulture;

	public ServerCatalogTests()
	{
		SettingsVisibility.LoadEmbedded();
		ServerCatalog.MarkStopped();
		ServerCatalog.PublishVersion(null);
		ServerBridge.Clear();
		LanguageService.SetLanguage("en");
	}

	public void Dispose()
	{
		ServerBridge.Clear();
		ServerCatalog.MarkStopped();
		ServerCatalog.PublishVersion(null);
		SettingsVisibility.LoadEmbedded();
		LanguageService.SetLanguage(_savedLanguage);
		CultureInfo.CurrentUICulture = _savedCulture;
	}

	const string StatusJson = """
		{
		  "pid": 41532,
		  "instance_id": "cbf6fe42-19d6-4cf9-a826-edb607ae6ce0",
		  "host_id": "9616de6c-b720-4c66-8980-665c73c6b18e",
		  "started_at": "2026-12-23T02:12:16Z",
		  "exit_empty": false,
		  "session_count": 2,
		  "api_revision": 65,
		  "api_min_revision": 0,
		  "tailscale": {
		    "state": "needs_login",
		    "auth_url": "https://login.tailscale.com/a/example",
		    "allow_tailnet_members": false
		  },
		  "pairing": { "state": "off" }
		}
		""";

	const string DisabledTailscaleStatusJson = """
		{
		  "pid": 41532,
		  "instance_id": "cbf6fe42-19d6-4cf9-a826-edb607ae6ce0",
		  "started_at": "2026-12-23T02:12:16Z",
		  "exit_empty": false,
		  "session_count": 2,
		  "api_revision": 65,
		  "tailscale": { "state": "disabled", "allow_tailnet_members": false }
		}
		""";

	const string VersionJson = """
		{
		  "rex_version": "1.1.0-preview.3",
		  "platform": "windows_amd64",
		  "commit": "1e625b63678f34ed0d18abe8de2cce6bd3308c30",
		  "api_revision": 65,
		  "api_min_revision": 0,
		  "dirty": false
		}
		""";

	static JsonElement Element(string json) => JsonDocument.Parse(json).RootElement.Clone();

	[Fact]
	public void Embedded_manifest_exposes_server_category_and_search_entries()
	{
		Assert.True(SettingsVisibility.IsVisible("server"));
		Assert.True(SettingsVisibility.IsVisible("server.rex-server.status"));
		Assert.False(SettingsVisibility.IsVisible("server.tailscale.sign_in"));
		Assert.True(SettingsVisibility.IsVisible("server.server-version.executable_path"));
		Assert.Contains(SettingsIcons.Categories, c => c.Id == "server" && SettingsIcons.IsCategoryVisible(c.Id));
		Assert.Contains(SettingsSearchCatalog.Search("Server Channel"), e => e.Id == "server.server-version.channel");
		Assert.DoesNotContain(SettingsSearchCatalog.Search("Tailscale"), e => e.Id == "server.tailscale.sign_in");
	}

	[Fact]
	public void Parses_real_server_status_and_version_payloads()
	{
		ServerCatalog.PublishStatus(Element(StatusJson));
		ServerCatalog.PublishVersion(Element(VersionJson));

		Assert.NotNull(ServerCatalog.Status);
		Assert.Equal(41532, ServerCatalog.Status!.Pid);
		Assert.Equal(2, ServerCatalog.Status.SessionCount);
		Assert.Equal("needs_login", ServerCatalog.Status.Tailscale?.State);
		Assert.Equal("https://login.tailscale.com/a/example", ServerCatalog.TailscaleAuthUrl);
		Assert.Equal("1.1.0-preview.3", ServerCatalog.Version?.RexVersion);
		Assert.Equal(true, ServerCatalog.IsCompatible);

		ServerCatalog.PublishConnection(Awaex.RexConnectionState.Connected, "npipe:////./pipe/rex-test");
		Assert.Equal("Running", ServerCatalog.NavStatus);
		Assert.Equal("npipe:////./pipe/rex-test", ServerCatalog.Endpoint);

		ServerCatalog.MarkStopped();
		Assert.Equal("Stopped", ServerCatalog.NavStatus);
	}

	[Fact]
	public void Compatibility_rejects_outdated_server_api()
	{
		ServerCatalog.PublishVersion(Element("""{ "rex_version": "0.9.0", "api_revision": 12 }"""));
		Assert.Equal(false, ServerCatalog.IsCompatible);

		ServerCatalog.PublishVersion(Element(VersionJson));
		Assert.Equal(true, ServerCatalog.IsCompatible);
	}

	[Fact]
	public void Custom_executable_path_is_used_when_it_exists()
	{
		var temp = Path.Combine(Path.GetTempPath(), "awaex-test-rex-" + Guid.NewGuid().ToString("N"));
		File.WriteAllText(temp, string.Empty);
		try
		{
			Assert.Equal(Path.GetFullPath(temp),
				ServerCatalog.ResolveExecutablePath(temp, _ => null));
			Assert.Equal(ServerCatalog.BundledExecutablePath(_ => null),
				ServerCatalog.ResolveExecutablePath(string.Empty, _ => null));
		}
		finally { File.Delete(temp); }
	}

	[Fact]
	public void Server_page_renders_live_status_from_catalog()
	{
		ServerCatalog.PublishStatus(Element(DisabledTailscaleStatusJson));
		ServerCatalog.PublishVersion(Element(VersionJson));
		ServerCatalog.PublishConnection(Awaex.RexConnectionState.Connected, "npipe:////./pipe/rex-test");
		ServerBridge.Refresh = () => Task.FromResult(ServerCatalog.Status);

		var root = new UIRoot();
		root.Mount(new ServerSettings());
		root.RunFrame();

		var text = root.RootElement.TextContent;
		Assert.Contains("Rex Server", text);
		Assert.Contains("Connected to the Rex server on this computer", text);
		Assert.Contains("Restart Server", text);
		Assert.Contains("Stop Server", text);
		Assert.Contains("Install Rex Server as a System Service", text);
		Assert.DoesNotContain("Sign in to Tailscale", text);
		Assert.Contains("Server Version", text);
		Assert.Contains("1.1.0-preview.3", text);
		Assert.Contains("Rex and this server understand each other fully.", text);
		Assert.Contains("Executable Path", text);
		Assert.Contains("Server Channel", text);
	}

	[Fact]
	public void Server_page_and_nav_status_translate_reactively()
	{
		ServerCatalog.PublishStatus(Element(DisabledTailscaleStatusJson));
		ServerCatalog.PublishVersion(Element(VersionJson));
		ServerCatalog.PublishConnection(Awaex.RexConnectionState.Connected, "npipe:////./pipe/rex-test");
		ServerBridge.Refresh = () => Task.FromResult(ServerCatalog.Status);

		var root = new UIRoot();
		root.Mount(new ServerSettings());
		root.RunFrame();

		LanguageService.SetLanguage("zh-CN");
		root.RunFrame();
		var zh = root.RootElement.TextContent;
		Assert.Contains("Rex 服务器", zh);
		Assert.Contains("重启服务器", zh);
		Assert.DoesNotContain("登录 Tailscale", zh);
		Assert.Contains("服务器版本", zh);
		Assert.Contains("可执行文件路径", zh);
		Assert.Contains("服务器通道", zh);
		Assert.Equal("运行中", ServerCatalog.NavStatus);
		Assert.Equal("随 Rex 提供的服务器。", ServerCatalog.DescribeChannel("Bundled"));

		LanguageService.SetLanguage("en");
		root.RunFrame();
		Assert.Contains("Restart Server", root.RootElement.TextContent);
		Assert.Equal("Running", ServerCatalog.NavStatus);
	}

	[Fact]
	public void Settings_window_shows_server_navigation_with_live_status()
	{
		ServerCatalog.PublishConnection(Awaex.RexConnectionState.Connected, "npipe:////./pipe/rex-test");

		var page = new SettingsPage();
		var root = new UIRoot();
		root.Mount(page);
		root.RunFrame();

		var text = root.RootElement.TextContent;
		Assert.Contains("Server", text);
		Assert.Contains("Running", text);

		var prop = typeof(SettingsPage).GetProperty("SettingsCategory",
			BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
		Assert.NotNull(prop);
		prop!.SetValue(page, "server");
		root.RunFrame();
		Assert.Contains("Connect Rex to the internet so you can reach this computer from other devices.",
			root.RootElement.TextContent);
	}

	[Fact]
	public void Server_rows_respect_visibility_manifest()
	{
		SettingsVisibility.Load("""{ "hidden": { "server.tailscale": "test" } }""");
		var root = new UIRoot();
		root.Mount(new ServerSettings());
		root.RunFrame();

		var text = root.RootElement.TextContent;
		Assert.DoesNotContain("Sign in to Tailscale", text);
		Assert.Contains("Server Version", text);
		Assert.DoesNotContain(SettingsSearchCatalog.Search("Tailscale"), e => e.CategoryId == "server");
	}
}
