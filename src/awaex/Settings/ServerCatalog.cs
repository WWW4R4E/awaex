using System;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Awaex;
using Awaex.Protocol;
using awaex.I18n;

namespace awaex.Settings;

/// <summary>Built-in Tailscale status reported by <c>server.status</c>.</summary>
public sealed record RexTailscaleStatus(
	string State,
	string? DnsName = null,
	string? AuthUrl = null,
	string? Account = null,
	string? HttpsUrl = null,
	string? Error = null);

/// <summary>Service-level view of Rex <c>server.status</c> (API revision 65).</summary>
public sealed record RexServerStatus(
	int Pid,
	string InstanceId,
	string? HostId,
	string? StartedAt,
	int SessionCount,
	bool ExitEmpty,
	int ApiRevision = 0,
	int ApiMinRevision = 0,
	RexTailscaleStatus? Tailscale = null,
	string? PairingState = null);

/// <summary>Service-level view of Rex <c>server.version</c>.</summary>
public sealed record RexServerVersion(
	string RexVersion,
	string? Platform = null,
	string? Commit = null,
	string? BuiltAt = null,
	int ApiRevision = 0,
	int ApiMinRevision = 0,
	bool Dirty = false);

/// <summary>
/// Optional protocol seam implemented by <see cref="RexSessionClient"/> for the Server
/// settings page. Kept separate from <see cref="IRexSessionClient"/> so non-Rex test
/// clients stay simple and NativeAOT-safe.
/// </summary>
public interface IRexServerControl
{
	Task<JsonElement?> ServerStatusAsync(CancellationToken ct = default);
	Task<JsonElement?> ServerVersionAsync(CancellationToken ct = default);
	Task ServerStopAsync(bool ifIdle = false, CancellationToken ct = default);
	Task<JsonElement?> TailscaleEnableAsync(bool allowTailnetMembers = false, CancellationToken ct = default);
	Task<JsonElement?> TailscaleLoginAsync(CancellationToken ct = default);
	Task<JsonElement?> TailscaleLogoutAsync(CancellationToken ct = default);
}

/// <summary>
/// Cross-window catalog of the live local Rex server: status, version, connection state,
/// Tailscale sign-in link and persisted server settings. The main window's session client
/// publishes protocol data; the Server settings page subscribes to <see cref="Changed"/>.
/// </summary>
public static class ServerCatalog
{
	public const string ExecutablePathKey = "server.executable_path";
	public const string ChannelKey = "server.channel";
	public const string SystemServiceKey = "server.system_service";
	public const string RuntimeModeKey = "server.runtime_mode";
	public const string EulaAcceptedKey = "server.eula_accepted";

	/// <summary>Superlogical's Rex End User License Agreement (governs the downloaded server).</summary>
	public const string EulaUrl = "https://www.superlogical.com/terms";

	public const string RuntimeManaged = "Managed";
	public const string RuntimeBringYourOwn = "BringYourOwn";

	public const string ChannelBundled = "Bundled";

	public static readonly string[] Channels = [ChannelBundled, "Stable", "Preview", "Snapshot"];

	static RexServerStatus? _status;
	static RexServerVersion? _version;
	static RexConnectionState _connection = RexConnectionState.Disconnected;
	static string _endpoint = string.Empty;
	static string _error = string.Empty;
	static string? _tailscaleAuthUrl;

	public static RexServerStatus? Status => _status;
	public static RexServerVersion? Version => _version;
	public static RexConnectionState Connection => _connection;
	public static string Endpoint => _endpoint;
	public static string LastError => _error;
	public static string? TailscaleAuthUrl => _tailscaleAuthUrl;

	/// <summary>Short status shown next to "Server" in the settings sidebar.</summary>
	public static string NavStatus => LanguageService.Translate(_connection switch
	{
		RexConnectionState.Connected or RexConnectionState.Reconnecting => "Running",
		RexConnectionState.Connecting => "Connecting",
		_ => "Stopped",
	});

	/// <summary>
	/// True when the connected server's API revision range covers <see cref="RexJson.ApiRevision"/>.
	/// Null when the server version has not been read yet.
	/// </summary>
	public static bool? IsCompatible
	{
		get
		{
			var v = _version;
			if (v is not null && v.ApiRevision > 0)
				return v.ApiRevision >= RexJson.ApiRevision &&
					(v.ApiMinRevision <= 0 || v.ApiMinRevision <= RexJson.ApiRevision);
			var s = _status;
			if (s is not null && s.ApiRevision > 0)
				return s.ApiRevision >= RexJson.ApiRevision &&
					(s.ApiMinRevision <= 0 || s.ApiMinRevision <= RexJson.ApiRevision);
			return null;
		}
	}

	public static string ExecutablePath
	{
		get => SettingsStore.GetString(ExecutablePathKey, string.Empty);
		set => SettingsStore.SetString(ExecutablePathKey, value ?? string.Empty);
	}

	/// <summary>
	/// Where the local <c>rex</c> executable comes from: <see cref="RuntimeManaged"/>
	/// (awaex-downloaded pinned build) or <see cref="RuntimeBringYourOwn"/> (system Rex,
	/// custom path or an externally started server).
	/// </summary>
	public static string RuntimeMode
	{
		get => string.Equals(SettingsStore.GetString(RuntimeModeKey, RuntimeBringYourOwn),
			RuntimeManaged, StringComparison.OrdinalIgnoreCase) ? RuntimeManaged : RuntimeBringYourOwn;
		set
		{
			SettingsStore.SetString(RuntimeModeKey, value == RuntimeManaged ? RuntimeManaged : RuntimeBringYourOwn);
			Notify();
		}
	}

	public static bool IsManagedRuntime => RuntimeMode == RuntimeManaged;

	/// <summary>User acknowledgement of the Rex EULA before awaex downloads Rex on their behalf.</summary>
	public static bool EulaAccepted
	{
		get => SettingsStore.GetBool(EulaAcceptedKey, false);
		set { SettingsStore.SetBool(EulaAcceptedKey, value); Notify(); }
	}

	public static string Channel
	{
		get
		{
			var saved = SettingsStore.GetString(ChannelKey, ChannelBundled);
			foreach (var c in Channels)
				if (string.Equals(c, saved, StringComparison.OrdinalIgnoreCase)) return c;
			return ChannelBundled;
		}
		set => SettingsStore.SetString(ChannelKey, value ?? ChannelBundled);
	}

	public static string DescribeChannel(string? channel) => LanguageService.Translate(
		(channel ?? ChannelBundled) switch
		{
			"Stable" => "The stable release channel.",
			"Preview" => "The preview release channel.",
			"Snapshot" => "The latest development snapshot.",
			_ => "The server that comes with Rex.",
		});

	public static bool SystemService
	{
		get => SettingsStore.GetBool(SystemServiceKey, false);
		set
		{
			SettingsStore.SetBool(SystemServiceKey, value);
			Notify();
		}
	}

	public static event Action? Changed;

	/// <summary>Parse a <c>server.status</c> (or <c>session.bootstrap.server_status</c>) payload.</summary>
	public static RexServerStatus? ParseStatus(JsonElement? element)
	{
		if (element is not JsonElement el || el.ValueKind != JsonValueKind.Object) return null;
		int pid = GetInt(el, "pid");
		string instance = GetString(el, "instance_id") ?? string.Empty;
		if (pid <= 0 && instance.Length == 0) return null;

		RexTailscaleStatus? tailscale = null;
		if (el.TryGetProperty("tailscale", out var ts) && ts.ValueKind == JsonValueKind.Object)
		{
			var state = GetString(ts, "state") ?? "disabled";
			string? httpsUrl = null;
			if (ts.TryGetProperty("https", out var https) && https.ValueKind == JsonValueKind.Object)
				httpsUrl = GetString(https, "url");
			string? account = null;
			if (ts.TryGetProperty("account", out var acc) && acc.ValueKind == JsonValueKind.Object)
				account = GetString(acc, "login_name");
			tailscale = new RexTailscaleStatus(state, GetString(ts, "dns_name"), GetString(ts, "auth_url"),
				account, httpsUrl, GetString(ts, "error"));
		}

		return new RexServerStatus(
			pid, instance, GetString(el, "host_id"), GetString(el, "started_at"),
			GetInt(el, "session_count"), GetBool(el, "exit_empty"),
			GetInt(el, "api_revision"), GetInt(el, "api_min_revision"),
			tailscale, PairingState: GetPairingState(el));
	}

	/// <summary>Parse a <c>server.version</c> payload.</summary>
	public static RexServerVersion? ParseVersion(JsonElement? element)
	{
		if (element is not JsonElement el || el.ValueKind != JsonValueKind.Object) return null;
		var version = GetString(el, "rex_version");
		if (string.IsNullOrWhiteSpace(version)) return null;
		return new RexServerVersion(version!, GetString(el, "platform"), GetString(el, "commit"),
			GetString(el, "built_at"), GetInt(el, "api_revision"), GetInt(el, "api_min_revision"),
			GetBool(el, "dirty"));
	}

	public static void PublishStatus(JsonElement? element)
	{
		var parsed = ParseStatus(element);
		_status = parsed;
		if (parsed?.Tailscale?.AuthUrl is { Length: > 0 } url)
			_tailscaleAuthUrl = url;
		Notify();
	}

	public static void PublishVersion(JsonElement? element)
	{
		_version = ParseVersion(element);
		Notify();
	}

	public static void PublishTailscaleAuthUrl(string? url)
	{
		_tailscaleAuthUrl = string.IsNullOrWhiteSpace(url) ? null : url;
		Notify();
	}

	public static void PublishConnection(RexConnectionState state, string? endpoint, string? error = null)
	{
		_connection = state;
		_endpoint = endpoint ?? string.Empty;
		_error = error ?? string.Empty;
		Notify();
	}

	public static void MarkStopped()
	{
		_connection = RexConnectionState.Disconnected;
		_status = null;
		_version = null;
		_tailscaleAuthUrl = null;
		_error = string.Empty;
		Notify();
	}

	/// <summary>Effective rex executable: managed build when selected, else custom path or system Rex.</summary>
	public static string ResolveExecutablePath(Func<string, string?> getEnv) =>
		ResolveExecutablePath(ExecutablePath, getEnv);

	public static string ResolveExecutablePath(string? customPath, Func<string, string?> getEnv)
	{
		if (RuntimeMode == RuntimeManaged && RexRuntime.IsInstalled(getEnv))
			return RexRuntime.ManagedExecutablePath(getEnv);
		if (!string.IsNullOrWhiteSpace(customPath))
		{
			var trimmed = customPath.Trim();
			if (File.Exists(trimmed)) return Path.GetFullPath(trimmed);
		}
		return BundledExecutablePath(getEnv);
	}

	/// <summary>Platform default location of the rex executable bundled with Rex.</summary>
	public static string BundledExecutablePath(Func<string, string?> getEnv)
	{
		try
		{
			if (OperatingSystem.IsWindows())
			{
				var local = getEnv("LOCALAPPDATA");
				if (!string.IsNullOrWhiteSpace(local))
					return Path.Combine(local, "Superlogical", "Rex", "bin", "rex.exe");
			}
			else if (OperatingSystem.IsMacOS())
			{
				var home = getEnv("HOME");
				if (!string.IsNullOrWhiteSpace(home))
					return Path.Combine(home, "Library", "Application Support", "Superlogical", "Rex", "bin", "rex");
			}
			else
			{
				var dataHome = getEnv("XDG_DATA_HOME");
				if (string.IsNullOrWhiteSpace(dataHome))
				{
					var home = getEnv("HOME");
					if (!string.IsNullOrWhiteSpace(home)) dataHome = Path.Combine(home, ".local", "share");
				}
				if (!string.IsNullOrWhiteSpace(dataHome))
					return Path.Combine(dataHome, "rex", "bin", "rex");
			}
		}
		catch { }
		return OperatingSystem.IsWindows() ? "rex.exe" : "rex";
	}

	static void Notify()
	{
		try { Changed?.Invoke(); } catch { }
	}

	static string? GetString(JsonElement el, string name) =>
		el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

	static int GetInt(JsonElement el, string name) =>
		el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? n : 0;

	static bool GetBool(JsonElement el, string name) =>
		el.TryGetProperty(name, out var v) && (v.ValueKind == JsonValueKind.True || v.ValueKind == JsonValueKind.False)
			? v.GetBoolean() : false;

	static string? GetPairingState(JsonElement el) =>
		el.TryGetProperty("pairing", out var p) && p.ValueKind == JsonValueKind.Object ? GetString(p, "state") : null;
}

/// <summary>
/// Bridges the Server settings page back to the main window's Rex session client
/// and local rex CLI. Registered by MainPage.OnMount, cleared in OnUnmount.
/// </summary>
public static class ServerBridge
{
	public static Func<Task<RexServerStatus?>>? Refresh { get; set; }
	public static Func<Task<string>>? Stop { get; set; }
	public static Func<Task<string>>? Start { get; set; }
	public static Func<Task<string>>? Restart { get; set; }
	public static Func<bool, Task<string>>? SetSystemService { get; set; }
	public static Func<Task<string>>? TailscaleSignIn { get; set; }
	public static Func<Task<string>>? TailscaleSignOut { get; set; }

	public static void Clear()
	{
		Refresh = null;
		Stop = null;
		Start = null;
		Restart = null;
		SetSystemService = null;
		TailscaleSignIn = null;
		TailscaleSignOut = null;
	}
}
