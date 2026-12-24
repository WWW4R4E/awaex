using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace awaex.Settings;

/// <summary>A newer official Rex release found on Superlogical's stable channel.</summary>
public sealed record RexRuntimeUpdate(
	RexRuntimeRelease Release,
	RexRuntimeArtifact Artifact,
	DateTimeOffset PublishedAt)
{
	public bool IsNewer => UpdateService.CompareVersions(Release.Version, RexRuntime.ActiveVersion) > 0;
}

/// <summary>
/// Checks Superlogical's public release manifest for newer Rex Server builds when awaex
/// manages the runtime. Downloads are never automatic: the user confirms and awaex
/// verifies SHA-256 plus the Rex API range before switching to the new build.
/// </summary>
public static class RexRuntimeUpdateService
{
	public const string StableManifestUrl = "https://blob.superlogical.com/api/releases/rex/stable";

	public static RexRuntimeUpdate? LastResult { get; private set; }

	public static bool HasUpdate => LastResult?.IsNewer == true;

	/// <summary>Parse the official <c>/api/releases/rex/{channel}</c> manifest JSON.</summary>
	public static RexRuntimeUpdate? ParseManifest(string json, string? runtimeId = null)
	{
		if (string.IsNullOrWhiteSpace(json)) return null;
		try
		{
			using var doc = JsonDocument.Parse(json);
			var root = doc.RootElement;
			if (root.ValueKind != JsonValueKind.Object) return null;
			var version = GetString(root, "version");
			var commit = GetString(root, "commit");
			if (string.IsNullOrWhiteSpace(version) || string.IsNullOrWhiteSpace(commit)) return null;
			var channel = GetString(root, "channel") ?? "stable";
			DateTimeOffset published = DateTimeOffset.MinValue;
			if (root.TryGetProperty("createdAt", out var created) && created.ValueKind == JsonValueKind.String &&
				DateTimeOffset.TryParse(created.GetString(), CultureInfo.InvariantCulture,
					DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed))
				published = parsed;

			var artifacts = new Dictionary<string, RexRuntimeArtifact>(StringComparer.OrdinalIgnoreCase);
			if (root.TryGetProperty("artifacts", out var list) && list.ValueKind == JsonValueKind.Array)
			{
				foreach (var item in list.EnumerateArray())
				{
					if (item.ValueKind != JsonValueKind.Object) continue;
					var rid = ToRuntimeId(GetString(item, "os"), GetString(item, "arch"), GetString(item, "libc"));
					var fileName = GetString(item, "filename");
					var sha256 = GetString(item, "sha256");
					if (rid is null || string.IsNullOrWhiteSpace(fileName) || string.IsNullOrWhiteSpace(sha256)) continue;
					if (!fileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) continue;
					long size = item.TryGetProperty("size", out var s) && s.TryGetInt64(out var n) ? n : 0;
					artifacts[rid] = new RexRuntimeArtifact(fileName!, sha256!, size);
				}
			}
			var release = new RexRuntimeRelease(version!, channel, commit!, 0, artifacts);
			var artifact = release.ForRuntime(runtimeId ?? UpdateService.CurrentRuntimeId);
			return artifact is null ? null : new RexRuntimeUpdate(release, artifact, published);
		}
		catch (JsonException) { return null; }
	}

	/// <summary>Query the official stable channel. Network failures leave the last result intact.</summary>
	public static async Task<RexRuntimeUpdate?> CheckAsync(CancellationToken cancellationToken = default)
	{
		try
		{
			using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(12) };
			using var request = new HttpRequestMessage(HttpMethod.Get, StableManifestUrl);
			request.Headers.UserAgent.ParseAdd("awaex/" + AppVersion.Current);
			using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
			response.EnsureSuccessStatusCode();
			var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
			var result = ParseManifest(json);
			if (result is not null) LastResult = result;
			return result;
		}
		catch { return LastResult; }
	}

	/// <summary>Download and activate the last checked Rex release after API validation.</summary>
	public static async Task<string> InstallAsync(
		IProgress<double>? progress = null,
		CancellationToken cancellationToken = default)
	{
		var update = LastResult
			?? throw new InvalidOperationException("No Rex Server release has been checked yet.");
		string path = await RexRuntime.InstallReleaseAsync(update.Release, update.Artifact,
			progress, cancellationToken).ConfigureAwait(false);
		LastResult = null;
		return path;
	}

	static string? ToRuntimeId(string? os, string? arch, string? libc)
	{
		if (!string.IsNullOrWhiteSpace(libc)) return null;
		string? o = os switch
		{
			"windows" => "win",
			"darwin" => "osx",
			"linux" => "linux",
			_ => null,
		};
		string? a = arch switch
		{
			"amd64" => "x64",
			"arm64" => "arm64",
			_ => null,
		};
		return o is not null && a is not null ? o + "-" + a : null;
	}

	static string? GetString(JsonElement element, string name) =>
		element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
			? value.GetString()
			: null;
}
