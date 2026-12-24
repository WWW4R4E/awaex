using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using AwAUI.Platform;

namespace awaex.Settings;

/// <summary>One downloadable file attached to a GitHub Release.</summary>
public sealed record UpdateAsset(string Name, string DownloadUrl, long Size, string? Sha256 = null)
{
	/// <summary>True when the file can be launched directly as an installer / AppImage.</summary>
	public bool IsInstaller =>
		Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
		Name.EndsWith(".dmg", StringComparison.OrdinalIgnoreCase) ||
		Name.EndsWith(".pkg", StringComparison.OrdinalIgnoreCase) ||
		Name.EndsWith(".AppImage", StringComparison.OrdinalIgnoreCase) ||
		Name.EndsWith(".deb", StringComparison.OrdinalIgnoreCase);
}

/// <summary>A GitHub Release with the fields awaex needs to check for and download updates.</summary>
public sealed record UpdateRelease(
	string Tag,
	string Version,
	string HtmlUrl,
	string Body,
	DateTimeOffset PublishedAt,
	bool Prerelease,
	IReadOnlyList<UpdateAsset> Assets);

public enum UpdateStatus
{
	UpdateAvailable,
	UpToDate,
	NoRelease,
	Error,
}

/// <summary>Outcome of an update check against GitHub Releases.</summary>
public sealed record UpdateCheckResult(
	UpdateStatus Status,
	UpdateRelease? Release = null,
	UpdateAsset? RecommendedAsset = null,
	string? Message = null)
{
	public static readonly UpdateCheckResult NoRelease = new(UpdateStatus.NoRelease);
}

/// <summary>
/// NativeAOT-safe GitHub Releases update checker and installer downloader.
///
/// Reads <c>general.check_for_updates</c> and <c>general.download_updates</c> from
/// <see cref="SettingsStore"/>; only normal <c>v0.x.x</c> releases are considered
/// and assets are matched against the current OS/architecture RID from the release workflow.
/// No reflection and no UI dependencies.
/// </summary>
public static class UpdateService
{
	public const string Repository = "WWW4R4E/awaex";
	public const string ReleasesPageUrl = "https://github.com/" + Repository + "/releases";
	public const string ApiReleasesUrl = "https://api.github.com/repos/" + Repository + "/releases?per_page=30";

	public const string CheckEveryWeek = "Every Week";
	public const string CheckEveryDay = "Every Day";
	public const string CheckNever = "Never";

	public const string CheckFrequencyKey = "general.check_for_updates";
	public const string DownloadKey = "general.download_updates";
	public const string AutoInstallKey = "general.auto_install_updates";
	public const string LastCheckKey = "general.update.last_check";
	public const string ETagKey = "general.update.etag";

	static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(12);

	public static UpdateCheckResult LastResult { get; private set; } = UpdateCheckResult.NoRelease;

	public static UpdateRelease? Latest => LastResult.Release;

	public static bool HasUpdate => LastResult.Status == UpdateStatus.UpdateAvailable;

	/// <summary>Drop the cached check result (e.g. after the user switches update channel).</summary>
	public static void ClearResult() => LastResult = UpdateCheckResult.NoRelease;

	/// <summary>Last successful (or attempted) check time, persisted in <see cref="SettingsStore"/>.</summary>
	public static DateTimeOffset? LastCheckedAt
	{
		get
		{
			var raw = SettingsStore.GetString(LastCheckKey);
			return DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture,
				DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed)
				? parsed
				: null;
		}
		private set
		{
			if (value.HasValue)
				SettingsStore.SetString(LastCheckKey, value.Value.ToString("o", CultureInfo.InvariantCulture));
		}
	}

	/// <summary>RID matching the naming convention in <c>.github/workflows/release.yml</c>.</summary>
	public static string CurrentRuntimeId
	{
		get
		{
			string os = OperatingSystem.IsWindows() ? "win"
				: OperatingSystem.IsMacOS() ? "osx"
				: OperatingSystem.IsLinux() ? "linux"
				: string.Empty;
			string arch = RuntimeInformation.ProcessArchitecture switch
			{
				Architecture.X64 => "x64",
				Architecture.Arm64 => "arm64",
				Architecture.X86 => "x86",
				_ => string.Empty,
			};
			return os.Length > 0 && arch.Length > 0 ? os + "-" + arch : string.Empty;
		}
	}

	/// <summary>Directory where downloaded installers are saved (user Downloads, then cache/temp).</summary>
	public static string DefaultDownloadDirectory
	{
		get
		{
			try
			{
				string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
				if (!string.IsNullOrWhiteSpace(home))
					return Path.Combine(home, "Downloads");
			}
			catch { }
			try
			{
				string? cache = SettingsStore.Platform?.Paths.Cache;
				if (!string.IsNullOrWhiteSpace(cache)) return cache!;
			}
			catch { }
			return Path.GetTempPath();
		}
	}

	/// <summary>User-facing error text, with a clear hint for GitHub's unauthenticated rate limit.</summary>
	public static string FriendlyErrorMessage(string? message)
	{
		if (message is not null &&
			(message.Contains("rate limit", StringComparison.OrdinalIgnoreCase) ||
			 message.Contains("403", StringComparison.Ordinal) ||
			 message.Contains("429", StringComparison.Ordinal)))
			return awaex.I18n.LanguageService.Translate(
				"GitHub API rate limit exceeded. Try again later or view releases in Settings.");
		return awaex.I18n.LanguageService.TranslateFormat(
			"Could not check for updates: {0}", message ?? awaex.I18n.LanguageService.Translate("Unknown error"));
	}

	public static string NormalizeFrequency(string? frequency) =>
		string.Equals(frequency, CheckNever, StringComparison.OrdinalIgnoreCase) ? CheckNever
		: string.Equals(frequency, CheckEveryDay, StringComparison.OrdinalIgnoreCase) ? CheckEveryDay
		: CheckEveryWeek;

	/// <summary>True when a background check should run according to the configured frequency.</summary>
	public static bool IsCheckDue()
	{
		var frequency = NormalizeFrequency(SettingsStore.GetString(CheckFrequencyKey, CheckEveryWeek));
		if (frequency == CheckNever) return false;
		var last = LastCheckedAt;
		if (last is null) return true;
		var interval = frequency == CheckEveryDay ? TimeSpan.FromDays(1) : TimeSpan.FromDays(7);
		return DateTimeOffset.UtcNow - last.Value >= interval;
	}

	/// <summary>Parse <c>vX.Y.Z</c> / <c>X.Y.Z-preview.1</c> into a comparable <see cref="Version"/>.</summary>
	public static bool TryParseVersion(string? tag, out Version version)
	{
		version = new Version(0, 0, 0, 0);
		if (string.IsNullOrWhiteSpace(tag)) return false;
		string s = tag!.Trim();
		if (s.StartsWith("v", StringComparison.OrdinalIgnoreCase)) s = s[1..];
		int plus = s.IndexOf('+');
		if (plus >= 0) s = s[..plus];
		int dash = s.IndexOf('-');
		if (dash >= 0) s = s[..dash];
		var parts = s.Split('.');
		var numbers = new int[4];
		int count = 0;
		foreach (var part in parts)
		{
			if (count >= 4) break;
			if (!int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out int n)) break;
			numbers[count++] = n;
		}
		if (count == 0) return false;
		version = new Version(numbers[0], numbers[1], numbers[2], numbers[3]);
		return true;
	}

	/// <summary>
	/// Compare two release tags numerically; a stable release wins over a prerelease
	/// with the same numeric version.
	/// </summary>
	public static int CompareVersions(string? left, string? right)
	{
		TryParseVersion(left, out var lv);
		TryParseVersion(right, out var rv);
		int cmp = lv.CompareTo(rv);
		if (cmp != 0) return cmp;
		string lp = PrereleaseSuffix(left);
		string rp = PrereleaseSuffix(right);
		if (lp.Length == 0 && rp.Length > 0) return 1;
		if (lp.Length > 0 && rp.Length == 0) return -1;
		return string.CompareOrdinal(lp, rp);
	}

	public static bool IsNewerVersion(string? candidate) => CompareVersions(candidate, AppVersion.Current) > 0;

	/// <summary>Pick the best asset for the given RID (defaults to the running platform).</summary>
	public static UpdateAsset? SelectAsset(IReadOnlyList<UpdateAsset> assets, string? tag, string? runtimeId = null)
	{
		if (assets.Count == 0) return null;
		string rid = string.IsNullOrWhiteSpace(runtimeId) ? CurrentRuntimeId : runtimeId!;
		if (rid.Length == 0) return null;
		string prefix = "awaex-" + (tag ?? string.Empty) + "-" + rid;
		var ranked = new List<(int Priority, UpdateAsset Asset)>();
		foreach (var asset in assets)
		{
			if (!asset.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
			string name = asset.Name;
			int priority = name.EndsWith("-setup.exe", StringComparison.OrdinalIgnoreCase) ? 0
				: name.EndsWith(".AppImage", StringComparison.OrdinalIgnoreCase) ? 0
				: name.EndsWith(".dmg", StringComparison.OrdinalIgnoreCase) ? 0
				: name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? 1
				: name.EndsWith(".deb", StringComparison.OrdinalIgnoreCase) ? 1
				: name.EndsWith(".pkg", StringComparison.OrdinalIgnoreCase) ? 1
				: name.EndsWith("-app.zip", StringComparison.OrdinalIgnoreCase) ? 2
				: name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ? 3
				: name.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase) ? 4
				: 5;
			ranked.Add((priority, asset));
		}
		return ranked.Count == 0 ? null : ranked.OrderBy(x => x.Priority).First().Asset;
	}

	/// <summary>
	/// Pure parser for the GitHub <c>/repos/{owner}/{repo}/releases</c> JSON response.
	/// Drafts and prereleases are ignored: awaex ships a single normal <c>v0.x.x</c> channel.
	/// </summary>
	public static UpdateCheckResult ParseReleases(
		string json,
		string? currentVersion = null,
		string? runtimeId = null)
	{
		if (string.IsNullOrWhiteSpace(json))
			return new UpdateCheckResult(UpdateStatus.Error, Message: "Empty response from GitHub Releases.");
		try
		{
			using var doc = JsonDocument.Parse(json);
			if (doc.RootElement.ValueKind != JsonValueKind.Array)
				return new UpdateCheckResult(UpdateStatus.Error, Message: "Unexpected GitHub Releases response.");
			var releases = new List<UpdateRelease>();
			foreach (var item in doc.RootElement.EnumerateArray())
			{
				if (item.ValueKind != JsonValueKind.Object) continue;
				if (item.TryGetProperty("draft", out var draft) && draft.ValueKind == JsonValueKind.True) continue;
				string tag = GetString(item, "tag_name") ?? GetString(item, "name") ?? string.Empty;
				if (tag.Length == 0) continue;
				bool prerelease = item.TryGetProperty("prerelease", out var pre) && pre.ValueKind == JsonValueKind.True;
				if (prerelease || PrereleaseSuffix(tag).Length > 0) continue;
				string htmlUrl = GetString(item, "html_url") ?? ReleasesPageUrl;
				string body = GetString(item, "body") ?? string.Empty;
				DateTimeOffset published = DateTimeOffset.MinValue;
				if (item.TryGetProperty("published_at", out var pub) && pub.ValueKind == JsonValueKind.String &&
					DateTimeOffset.TryParse(pub.GetString(), CultureInfo.InvariantCulture,
						DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed))
					published = parsed;
				var assets = new List<UpdateAsset>();
				if (item.TryGetProperty("assets", out var assetsEl) && assetsEl.ValueKind == JsonValueKind.Array)
				{
					foreach (var a in assetsEl.EnumerateArray())
					{
						if (a.ValueKind != JsonValueKind.Object) continue;
						string name = GetString(a, "name") ?? string.Empty;
						string url = GetString(a, "browser_download_url") ?? string.Empty;
						if (name.Length == 0 || url.Length == 0) continue;
						long size = a.TryGetProperty("size", out var sizeEl) && sizeEl.TryGetInt64(out var s) ? s : 0;
						string? digest = GetString(a, "digest");
						if (digest is not null && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
							digest = digest["sha256:".Length..];
						assets.Add(new UpdateAsset(name, url, size, digest));
					}
				}
				releases.Add(new UpdateRelease(tag, NormalizeVersionTag(tag), htmlUrl, body, published, prerelease, assets));
			}
			if (releases.Count == 0) return UpdateCheckResult.NoRelease;

			releases.Sort((a, b) =>
			{
				int cmp = CompareVersions(b.Tag, a.Tag);
				return cmp != 0 ? cmp : b.PublishedAt.CompareTo(a.PublishedAt);
			});

			string current = currentVersion ?? AppVersion.Current;
			var newest = releases[0];
			var newer = releases.FirstOrDefault(r => CompareVersions(r.Tag, current) > 0);
			if (newer is null)
				return new UpdateCheckResult(UpdateStatus.UpToDate, newest, Message: newest.Tag);
			return new UpdateCheckResult(UpdateStatus.UpdateAvailable, newer,
				SelectAsset(newer.Assets, newer.Tag, runtimeId), Message: newer.Tag);
		}
		catch (JsonException ex)
		{
			return new UpdateCheckResult(UpdateStatus.Error, Message: ex.Message);
		}
	}

	/// <summary>Query GitHub Releases and cache the result in <see cref="LastResult"/>.</summary>
	public static async Task<UpdateCheckResult> CheckAsync(CancellationToken cancellationToken = default)
	{
		try
		{
			string etag = SettingsStore.GetString(ETagKey);
			var response = await GetReleasesAsync(ApiReleasesUrl, etag, cancellationToken).ConfigureAwait(false);
			if (response.Status == HttpStatusCode.NotModified && LastResult.Status == UpdateStatus.NoRelease)
			{
				SettingsStore.SetString(ETagKey, string.Empty);
				response = await GetReleasesAsync(ApiReleasesUrl, string.Empty, cancellationToken).ConfigureAwait(false);
			}
			UpdateCheckResult result = response.Status == HttpStatusCode.NotModified
				? LastResult
				: ParseReleases(response.Json, AppVersion.Current, CurrentRuntimeId);
			if (!string.IsNullOrEmpty(response.ETag))
				SettingsStore.SetString(ETagKey, response.ETag!);
			if (response.RateLimited && result.Status != UpdateStatus.UpdateAvailable)
				result = new UpdateCheckResult(UpdateStatus.Error,
					Message: "GitHub API rate limit exceeded. Try again later or open the releases page.");
			LastResult = result;
			// Record the attempt so startup checks do not hammer the unauthenticated API.
			try { LastCheckedAt = DateTimeOffset.UtcNow; } catch { }
			return result;
		}
		catch (OperationCanceledException)
		{
			var cancelled = new UpdateCheckResult(UpdateStatus.Error, Message: "Update check cancelled.");
			LastResult = cancelled;
			return cancelled;
		}
		catch (Exception ex)
		{
			var failed = new UpdateCheckResult(UpdateStatus.Error, Message: ex.Message);
			LastResult = failed;
			try { LastCheckedAt = DateTimeOffset.UtcNow; } catch { }
			return failed;
		}
	}

	/// <summary>
	/// Download a release asset into <paramref name="directory"/> (or
	/// <see cref="DefaultDownloadDirectory"/>) and verify its SHA-256 digest when present.
	/// Returns the path of the completed file.
	/// </summary>
	public static async Task<string> DownloadAsync(
		UpdateAsset asset,
		IProgress<double>? progress = null,
		string? directory = null,
		CancellationToken cancellationToken = default)
	{
		string fileName = Path.GetFileName(asset.Name.Replace('\\', '/'));
		if (fileName.Length == 0) throw new ArgumentException("Invalid asset name.", nameof(asset));
		string dir = directory ?? DefaultDownloadDirectory;
		Directory.CreateDirectory(dir);
		string target = Path.Combine(dir, fileName);

		if (File.Exists(target) && string.IsNullOrEmpty(asset.Sha256))
			return target;
		if (File.Exists(target) && !string.IsNullOrEmpty(asset.Sha256) &&
			string.Equals(HashFile(target), asset.Sha256, StringComparison.OrdinalIgnoreCase))
			return target;

		string partial = target + ".part";
		using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(120) };
		try
		{
			using var request = new HttpRequestMessage(HttpMethod.Get, asset.DownloadUrl);
			request.Headers.UserAgent.ParseAdd("awaex/" + AppVersion.Current);
			using var response = await client.SendAsync(request,
				HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
			response.EnsureSuccessStatusCode();
			long? total = response.Content.Headers.ContentLength;
			await using (var source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false))
			await using (var destination = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true))
			{
				var buffer = new byte[81920];
				long readTotal = 0;
				while (true)
				{
					int read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
					if (read == 0) break;
					await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
					readTotal += read;
					if (total is > 0) progress?.Report(Math.Clamp((double)readTotal / total.Value, 0, 1));
				}
			}
			if (!string.IsNullOrEmpty(asset.Sha256))
			{
				string actual = HashFile(partial);
				if (!string.Equals(actual, asset.Sha256, StringComparison.OrdinalIgnoreCase))
				{
					File.Delete(partial);
					throw new InvalidOperationException("Downloaded file failed SHA-256 verification.");
				}
			}
			progress?.Report(1);
			File.Move(partial, target, overwrite: true);
			return target;
		}
		catch
		{
			try { if (File.Exists(partial)) File.Delete(partial); } catch { }
			throw;
		}
	}

	static string NormalizeVersionTag(string tag)
	{
		string s = tag.Trim();
		return s.StartsWith("v", StringComparison.OrdinalIgnoreCase) ? s[1..] : s;
	}

	static string PrereleaseSuffix(string? tag)
	{
		if (string.IsNullOrWhiteSpace(tag)) return string.Empty;
		string s = tag!.Trim();
		int plus = s.IndexOf('+');
		if (plus >= 0) s = s[..plus];
		int dash = s.IndexOf('-');
		return dash >= 0 ? s[(dash + 1)..] : string.Empty;
	}

	static string? GetString(JsonElement element, string name) =>
		element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
			? value.GetString()
			: null;

	static string HashFile(string path)
	{
		using var stream = File.OpenRead(path);
		return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
	}

	sealed record GitHubResponse(HttpStatusCode Status, string Json, string? ETag, bool RateLimited);

	static async Task<GitHubResponse> GetReleasesAsync(
		string url, string etag, CancellationToken cancellationToken)
	{
		using var client = new HttpClient { Timeout = CheckInterval };
		using var request = new HttpRequestMessage(HttpMethod.Get, url);
		request.Headers.UserAgent.ParseAdd("awaex/" + AppVersion.Current);
		request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
		request.Headers.TryAddWithoutValidation("X-GitHub-Api-Version", "2022-11-28");
		if (!string.IsNullOrEmpty(etag)) request.Headers.TryAddWithoutValidation("If-None-Match", etag);
		using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
		bool rateLimited = response.StatusCode == HttpStatusCode.Forbidden ||
			response.StatusCode == HttpStatusCode.TooManyRequests;
		string body = response.StatusCode == HttpStatusCode.OK || response.StatusCode == HttpStatusCode.NotModified
			? await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false)
			: string.Empty;
		string? responseEtag = response.Headers.ETag?.Tag;
		if (!rateLimited && !response.IsSuccessStatusCode && response.StatusCode != HttpStatusCode.NotModified)
			response.EnsureSuccessStatusCode();
		return new GitHubResponse(response.StatusCode, body, responseEtag, rateLimited);
	}
}
