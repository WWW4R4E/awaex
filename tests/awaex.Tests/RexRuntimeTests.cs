using System;
using System.IO;
using Awaex.Protocol;
using awaex.Settings;
using Xunit;

namespace awaex.Tests;

/// <summary>Pinned Rex runtime manifest and the managed-runtime executable selection.</summary>
public sealed class RexRuntimeTests
{
	[Fact]
	public void Pinned_release_matches_client_api_revision_and_current_platform()
	{
		var pinned = RexRuntime.Pinned;
		Assert.Equal(RexJson.ApiRevision, pinned.ApiRevision);
		Assert.False(string.IsNullOrWhiteSpace(pinned.Commit));
		var artifact = pinned.ForRuntime(UpdateService.CurrentRuntimeId);
		Assert.NotNull(artifact);
		Assert.Equal(64, artifact!.Sha256.Length);
		Assert.Contains(pinned.Commit, artifact.DownloadUrl);
	}

	[Fact]
	public void ParseManifest_reads_official_release_and_selects_platform_zip()
	{
		const string json = """
			{
			  "schemaVersion": 1, "product": "rex", "channel": "stable", "version": "1.0.9",
			  "commit": "abc123", "createdAt": "2026-12-24T00:00:00Z",
			  "artifacts": [
			    {"os":"windows","arch":"amd64","filename":"rex-windows-amd64.zip","sha256":"1111","size":100},
			    {"os":"linux","arch":"amd64","libc":"musl","filename":"rex-linux-amd64-musl.zip","sha256":"2222","size":100}
			  ]
			}
			""";
		var update = RexRuntimeUpdateService.ParseManifest(json, "win-x64");
		Assert.NotNull(update);
		Assert.Equal("1.0.9", update!.Release.Version);
		Assert.Equal("abc123", update.Release.Commit);
		Assert.Equal("rex-windows-amd64.zip", update.Artifact.FileName);
		Assert.Null(RexRuntimeUpdateService.ParseManifest(json, "linux-x64"));
	}

	[Fact]
	public void ResolveExecutablePath_prefers_managed_build_when_selected_and_installed()
	{
		var savedMode = ServerCatalog.RuntimeMode;
		var root = Path.Combine(Path.GetTempPath(), "awaex-rex-test-" + Guid.NewGuid().ToString("N"));
		var env = new Func<string, string?>(name =>
			name is "LOCALAPPDATA" or "XDG_DATA_HOME" or "HOME" ? root : null);
		try
		{
			var exe = RexRuntime.ManagedExecutablePath(env);
			Directory.CreateDirectory(Path.GetDirectoryName(exe)!);
			File.WriteAllText(exe, "rex");
			ServerCatalog.RuntimeMode = ServerCatalog.RuntimeManaged;
			Assert.Equal(Path.GetFullPath(exe),
				ServerCatalog.ResolveExecutablePath(string.Empty, env));
		}
		finally
		{
			ServerCatalog.RuntimeMode = savedMode;
			if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
		}
	}
}
