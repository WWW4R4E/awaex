using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Awaex.Protocol;

namespace awaex.Settings;

/// <summary>One pinned Rex Server archive from Superlogical's release server.</summary>
public sealed record RexRuntimeArtifact(string FileName, string Sha256, long Size)
{
	public string DownloadUrl => RexRuntime.DownloadBaseUrl + FileName;
}

/// <summary>The exact Rex Server build awaex is tested against (API revision 31).</summary>
public sealed record RexRuntimeRelease(
	string Version,
	string Channel,
	string Commit,
	int ApiRevision,
	IReadOnlyDictionary<string, RexRuntimeArtifact> Artifacts)
{
	public RexRuntimeArtifact? ForRuntime(string runtimeId) =>
		Artifacts.TryGetValue(runtimeId, out var artifact) ? artifact : null;
}

/// <summary>
/// Downloads and installs Rex Server builds into awaex's own data directory.
///
/// awaex never bundles or redistributes the Rex binary: it fetches commit-addressed
/// zips from Superlogical's public release server and verifies their SHA-256. A pinned
/// build matching <see cref="RexJson.ApiRevision"/> is embedded for bootstrapping and
/// offline use; newer official builds can be installed after their API range is checked.
/// </summary>
public static class RexRuntime
{
	const string ManifestResource = "awaex.Settings.rex-runtime.json";
	const string DownloadHost = "https://blob.superlogical.com/download/rex/";
	const string ActiveCommitKey = "server.runtime_commit";
	const string ActiveVersionKey = "server.runtime_version";
	const string ActiveApiRevisionKey = "server.runtime_api_revision";

	public static RexRuntimeRelease Pinned { get; } = LoadManifest();

	public static string DownloadBaseUrl => DownloadHost + Pinned.Channel + "/" + Pinned.Commit + "/";

	/// <summary>Commit of the currently selected managed Rex build.</summary>
	public static string ActiveCommit
	{
		get
		{
			var saved = SettingsStore.GetString(ActiveCommitKey);
			return string.IsNullOrWhiteSpace(saved) ? Pinned.Commit : saved;
		}
		private set => SettingsStore.SetString(ActiveCommitKey, value);
	}

	/// <summary>Version of the currently selected managed Rex build.</summary>
	public static string ActiveVersion
	{
		get
		{
			var saved = SettingsStore.GetString(ActiveVersionKey);
			return string.IsNullOrWhiteSpace(saved) ? Pinned.Version : saved;
		}
		private set => SettingsStore.SetString(ActiveVersionKey, value);
	}

	/// <summary>API revision reported by the selected managed Rex build.</summary>
	public static int ActiveApiRevision
	{
		get
		{
			var saved = SettingsStore.GetString(ActiveApiRevisionKey);
			return int.TryParse(saved, NumberStyles.None, CultureInfo.InvariantCulture, out var n)
				? n : Pinned.ApiRevision;
		}
		private set => SettingsStore.SetString(ActiveApiRevisionKey, value.ToString(CultureInfo.InvariantCulture));
	}

	static RexRuntimeRelease LoadManifest()
	{
		using var stream = typeof(RexRuntime).Assembly.GetManifestResourceStream(ManifestResource)
			?? throw new InvalidOperationException("Missing embedded Rex runtime manifest.");
		using var doc = JsonDocument.Parse(stream);
		var root = doc.RootElement;
		var artifacts = new Dictionary<string, RexRuntimeArtifact>(StringComparer.OrdinalIgnoreCase);
		if (root.TryGetProperty("artifacts", out var list) && list.ValueKind == JsonValueKind.Object)
		{
			foreach (var item in list.EnumerateObject())
			{
				if (item.Value.ValueKind != JsonValueKind.Object) continue;
				var fileName = GetString(item.Value, "filename");
				var sha256 = GetString(item.Value, "sha256");
				if (string.IsNullOrWhiteSpace(fileName) || string.IsNullOrWhiteSpace(sha256)) continue;
				long size = item.Value.TryGetProperty("size", out var s) && s.TryGetInt64(out var n) ? n : 0;
				artifacts[item.Name] = new RexRuntimeArtifact(fileName!, sha256!, size);
			}
		}
		return new RexRuntimeRelease(
			GetString(root, "version") ?? string.Empty,
			GetString(root, "channel") ?? "stable",
			GetString(root, "commit") ?? string.Empty,
			root.TryGetProperty("apiRevision", out var rev) && rev.TryGetInt32(out var r) ? r : 0,
			artifacts);
	}

	/// <summary>awaex-private root for downloaded Rex builds.</summary>
	public static string ManagedRoot(Func<string, string?> getEnv)
	{
		if (OperatingSystem.IsWindows())
		{
			var local = getEnv("LOCALAPPDATA");
			if (string.IsNullOrWhiteSpace(local))
				local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
			return Path.Combine(local ?? Path.GetTempPath(), "awaex", "rex");
		}
		if (OperatingSystem.IsMacOS())
		{
			var home = getEnv("HOME");
			if (string.IsNullOrWhiteSpace(home)) home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
			return Path.Combine(home ?? Path.GetTempPath(), "Library", "Application Support", "awaex", "rex");
		}
		var dataHome = getEnv("XDG_DATA_HOME");
		if (string.IsNullOrWhiteSpace(dataHome))
		{
			var home = getEnv("HOME");
			if (string.IsNullOrWhiteSpace(home)) home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
			if (!string.IsNullOrWhiteSpace(home)) dataHome = Path.Combine(home!, ".local", "share");
		}
		return Path.Combine(dataHome ?? Path.GetTempPath(), "awaex", "rex");
	}

	/// <summary>Directory holding the active managed Rex build.</summary>
	public static string ManagedDirectory(Func<string, string?> getEnv) =>
		Path.Combine(ManagedRoot(getEnv), ActiveCommit);

	/// <summary>Path of the managed <c>rex</c> executable.</summary>
	public static string ManagedExecutablePath(Func<string, string?> getEnv) =>
		Path.Combine(ManagedDirectory(getEnv), OperatingSystem.IsWindows() ? "rex.exe" : "rex");

	public static bool IsInstalled(Func<string, string?> getEnv) =>
		File.Exists(ManagedExecutablePath(getEnv));

	/// <summary>Download, verify and unpack the pinned Rex build (API revision 31).</summary>
	public static Task<string> InstallAsync(
		IProgress<double>? progress = null,
		CancellationToken cancellationToken = default)
	{
		var artifact = Pinned.ForRuntime(UpdateService.CurrentRuntimeId)
			?? throw new NotSupportedException("No pinned Rex Server build for this platform: " + UpdateService.CurrentRuntimeId);
		return InstallArtifactAsync(Pinned, artifact, DownloadBaseUrl, progress, cancellationToken,
			onSuccess: () =>
			{
				ActiveCommit = Pinned.Commit;
				ActiveVersion = Pinned.Version;
				ActiveApiRevision = Pinned.ApiRevision;
			});
	}

	/// <summary>
	/// Install a newer official Rex release after verifying both its SHA-256 and that
	/// its API range covers <see cref="RexJson.ApiRevision"/>. The previous build is kept
	/// on disk until the new one passes all checks.
	/// </summary>
	public static Task<string> InstallReleaseAsync(
		RexRuntimeRelease release,
		RexRuntimeArtifact artifact,
		IProgress<double>? progress = null,
		CancellationToken cancellationToken = default)
	{
		if (string.IsNullOrWhiteSpace(release.Commit) || string.IsNullOrWhiteSpace(release.Version))
			throw new ArgumentException("Invalid Rex release.", nameof(release));
		string baseUrl = DownloadHost + release.Channel + "/" + release.Commit + "/";
		return InstallArtifactAsync(release, artifact, baseUrl, progress, cancellationToken,
			onSuccess: () =>
			{
				ActiveCommit = release.Commit;
				ActiveVersion = release.Version;
				ActiveApiRevision = release.ApiRevision;
			}, verifyApi: true);
	}

	static async Task<string> InstallArtifactAsync(
		RexRuntimeRelease release,
		RexRuntimeArtifact artifact,
		string baseUrl,
		IProgress<double>? progress,
		CancellationToken cancellationToken,
		Action onSuccess,
		bool verifyApi = false)
	{
		var asset = new UpdateAsset(artifact.FileName, baseUrl + artifact.FileName, artifact.Size, artifact.Sha256);
		string cacheDir = Path.Combine(
			SettingsStore.Platform?.Paths.Cache ?? Path.GetTempPath(), "awaex-rex");
		string archive = await UpdateService.DownloadAsync(asset, progress, cacheDir, cancellationToken)
			.ConfigureAwait(false);

		string root = ManagedRoot(Environment.GetEnvironmentVariable);
		string finalDir = Path.Combine(root, release.Commit);
		string stagingDir = Path.Combine(root, release.Commit + ".staging");
		Directory.CreateDirectory(root);
		try
		{
			if (Directory.Exists(stagingDir)) Directory.Delete(stagingDir, recursive: true);
			ZipFile.ExtractToDirectory(archive, stagingDir, overwriteFiles: true);

			// Some archives wrap their files in a single top-level folder.
			string unpacked = stagingDir;
			var exeName = OperatingSystem.IsWindows() ? "rex.exe" : "rex";
			if (!File.Exists(Path.Combine(unpacked, exeName)))
			{
				foreach (var dir in Directory.EnumerateDirectories(stagingDir))
				{
					if (File.Exists(Path.Combine(dir, exeName))) { unpacked = dir; break; }
				}
			}
			var exePath = Path.Combine(unpacked, exeName);
			if (!File.Exists(exePath))
				throw new InvalidOperationException("Rex archive did not contain " + exeName + ".");

			if (!OperatingSystem.IsWindows())
			{
				try
				{
					File.SetUnixFileMode(exePath,
						UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
						UnixFileMode.GroupRead | UnixFileMode.OtherRead);
				}
				catch { }
			}

			if (verifyApi) VerifyApiRange(exePath);

			if (Directory.Exists(finalDir)) Directory.Delete(finalDir, recursive: true);
			if (unpacked == stagingDir) Directory.Move(stagingDir, finalDir);
			else
			{
				Directory.CreateDirectory(finalDir);
				foreach (var file in Directory.EnumerateFiles(unpacked))
					File.Move(file, Path.Combine(finalDir, Path.GetFileName(file)), overwrite: true);
				Directory.Delete(stagingDir, recursive: true);
			}
			onSuccess();
			progress?.Report(1);
			return Path.Combine(finalDir, exeName);
		}
		catch
		{
			try { if (Directory.Exists(stagingDir)) Directory.Delete(stagingDir, recursive: true); } catch { }
			throw;
		}
	}

	/// <summary>Run <c>rex version</c> and require support for this client's API revision.</summary>
	internal static void VerifyApiRange(string exePath)
	{
		var psi = new ProcessStartInfo
		{
			FileName = exePath,
			Arguments = "version",
			UseShellExecute = false,
			CreateNoWindow = true,
			RedirectStandardOutput = true,
			RedirectStandardError = true,
		};
		using var process = Process.Start(psi)
			?? throw new InvalidOperationException("Could not inspect the downloaded Rex build.");
		string output = process.StandardOutput.ReadToEnd();
		if (!process.WaitForExit(15000))
		{
			try { process.Kill(entireProcessTree: true); } catch { }
			throw new InvalidOperationException("Rex version check timed out.");
		}
		// Output: "api: revision 31 (supports 0 to 31)"
		int index = output.IndexOf("api:", StringComparison.OrdinalIgnoreCase);
		if (index < 0) throw new InvalidOperationException("Rex build did not report an API revision.");
		var line = output[(index + 4)..].Split('\n')[0].Trim();
		var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
		int to = Array.FindIndex(parts, p => p.Equals("to", StringComparison.OrdinalIgnoreCase));
		if (to < 1 || to + 1 >= parts.Length ||
			!int.TryParse(parts[to - 1], NumberStyles.None, CultureInfo.InvariantCulture, out var min) ||
			!int.TryParse(parts[to + 1].Trim(')', '(', '.'), NumberStyles.None, CultureInfo.InvariantCulture, out var max))
			throw new InvalidOperationException("Could not parse Rex API revision: " + line);
		if (min > RexJson.ApiRevision || max < RexJson.ApiRevision)
			throw new InvalidOperationException(
				$"Rex API revision {min}..{max} is not compatible with awaex (needs {RexJson.ApiRevision}).");
	}

	/// <summary>Delete the downloaded Rex build (never touches a user-installed Rex).</summary>
	public static void Uninstall(Func<string, string?> getEnv)
	{
		try
		{
			var dir = ManagedDirectory(getEnv);
			if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
		}
		catch { }
	}

	static string? GetString(JsonElement element, string name) =>
		element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
			? value.GetString()
			: null;
}
