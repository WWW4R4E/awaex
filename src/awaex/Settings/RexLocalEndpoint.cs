using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Awaex.Protocol;

namespace awaex.Settings;

/// <summary>
/// Resolves the local Rex server endpoint for the current platform.
///
/// Priority: <c>REX_SERVER</c> (also set by <c>--endpoint</c>) → platform-native local
/// listener (Windows named pipe, Unix domain socket). No hardcoded UID, user name or
/// home directory: each platform builds its own address from the current account and
/// runtime directory.
/// </summary>
public static partial class RexLocalEndpoint
{
	public const string EnvVar = "REX_SERVER";
	public const string PipeEnvVar = "REX_PIPE";
	const string XdgRuntimeDirEnvVar = "XDG_RUNTIME_DIR";
	const string XdgStateHomeEnvVar = "XDG_STATE_HOME";
	const string SocketFileName = "server.sock";

	/// <summary>Short platform-specific example shown in server address inputs.</summary>
	public static string Placeholder =>
		OperatingSystem.IsWindows() ? "npipe:////./pipe/rex-<SID> 或 ws://host:port" :
		OperatingSystem.IsMacOS() ? "unix://~/Library/Application Support/rex/server.sock 或 ws://host:port" :
		"unix://$XDG_RUNTIME_DIR/rex/server.sock 或 ws://host:port";

	/// <summary>Resolves the default endpoint using the process environment.</summary>
	public static string Resolve() => Resolve(Environment.GetEnvironmentVariable);

	/// <summary>Testable resolution with an injected environment lookup.</summary>
	public static string Resolve(Func<string, string?> getEnv)
	{
		var explicitEndpoint = getEnv(EnvVar);
		if (!string.IsNullOrWhiteSpace(explicitEndpoint)) return explicitEndpoint.Trim();

		if (OperatingSystem.IsWindows()) return ResolveWindows(getEnv);
		if (OperatingSystem.IsMacOS()) return ResolveMacOS(getEnv);
		return ResolveUnix(getEnv);
	}

	/// <summary>True when the resolved local socket / named pipe currently exists.</summary>
	public static bool IsAvailable(string endpoint)
	{
		if (string.IsNullOrWhiteSpace(endpoint)) return false;
		try
		{
			if (RexTransport.TryGetNamedPipeName(endpoint, out var pipeName))
				return OperatingSystem.IsWindows() && File.Exists(@"\\.\pipe\" + pipeName);
			if (RexTransport.TryGetUnixSocketPath(endpoint, out var socketPath))
				return File.Exists(socketPath);
		}
		catch { }
		return false;
	}

	/// <summary>Windows resolution: REX_PIPE → rexapp's server-start.log → current user SID.</summary>
	public static string ResolveWindows(Func<string, string?> getEnv)
	{
		var pipe = getEnv(PipeEnvVar);
		if (!string.IsNullOrWhiteSpace(pipe)) return ToNpipe(pipe.Trim());

		// rexapp writes the exact pipe (including any REX_RUNTIME_DIR suffix) here.
		var logged = ReadPipeFromServerStartLog(getEnv);
		if (!string.IsNullOrWhiteSpace(logged)) return logged;

		var sid = CurrentUserSid();
		return sid is null ? string.Empty : ToNpipe("rex-" + sid);
	}

	/// <summary>Converts a Windows pipe name or UNC path into Rex's npipe:// endpoint form.</summary>
	public static string ToNpipe(string pipe)
	{
		pipe = pipe.Trim().Replace('\\', '/').TrimStart('/');
		if (pipe.StartsWith("./pipe/", StringComparison.OrdinalIgnoreCase)) pipe = pipe["./pipe/".Length..];
		else if (pipe.StartsWith("pipe/", StringComparison.OrdinalIgnoreCase)) pipe = pipe["pipe/".Length..];
		return string.IsNullOrEmpty(pipe) ? string.Empty : "npipe:////./pipe/" + pipe;
	}

	static string UnixSocketPath(string directory, string subDir) =>
		"unix://" + directory.Trim().Replace('\\', '/').TrimEnd('/') + "/" + subDir + "/" + SocketFileName;

	static string? ReadPipeFromServerStartLog(Func<string, string?> getEnv)
	{
		try
		{
			var local = getEnv("LOCALAPPDATA");
			if (string.IsNullOrWhiteSpace(local)) return null;
			var log = Path.Combine(local, "Superlogical", "Rex", "bin", "server-start.log");
			if (!File.Exists(log)) return null;
			foreach (var line in File.ReadAllLines(log))
			{
				const string marker = "Rex server running at ";
				int index = line.IndexOf(marker, StringComparison.Ordinal);
				if (index < 0) continue;
				var endpoint = line[(index + marker.Length)..].Trim();
				int space = endpoint.IndexOf(' ');
				if (space > 0) endpoint = endpoint[..space].Trim();
				if (endpoint.StartsWith("npipe://", StringComparison.OrdinalIgnoreCase)) return endpoint;
			}
		}
		catch { }
		return null;
	}

	static string? CurrentUserSid()
	{
		if (!OperatingSystem.IsWindows()) return null;
		try
		{
			var sid = WindowsIdentity.GetCurrent().User?.Value;
			return string.IsNullOrWhiteSpace(sid) ? null : sid;
		}
		catch { return null; }
	}

	/// <summary>macOS resolution: $XDG_RUNTIME_DIR/rex, else ~/Library/Application Support/rex.</summary>
	public static string ResolveMacOS(Func<string, string?> getEnv)
	{
		var runtimeDir = getEnv(XdgRuntimeDirEnvVar);
		if (!string.IsNullOrWhiteSpace(runtimeDir))
			return UnixSocketPath(runtimeDir, "rex");

		var home = getEnv("HOME");
		if (string.IsNullOrWhiteSpace(home)) home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
		return string.IsNullOrWhiteSpace(home)
			? string.Empty
			: UnixSocketPath(home + "/Library/Application Support", "rex");
	}

	/// <summary>Linux/FreeBSD resolution: $XDG_RUNTIME_DIR/rex (or /run/user/&lt;uid&gt;/rex), else ~/.local/state/rex/run.</summary>
	public static string ResolveUnix(Func<string, string?> getEnv)
	{
		// Linux personal server: $XDG_RUNTIME_DIR/rex/server.sock (usually /run/user/<uid>/rex).
		var runtimeDir = getEnv(XdgRuntimeDirEnvVar);
		if (string.IsNullOrWhiteSpace(runtimeDir))
		{
			var uid = getEnv("UID");
			if (string.IsNullOrWhiteSpace(uid) && !OperatingSystem.IsWindows()) uid = GetEffectiveUid().ToString();
			if (!string.IsNullOrWhiteSpace(uid)) runtimeDir = "/run/user/" + uid.Trim();
		}
		if (!string.IsNullOrWhiteSpace(runtimeDir))
			return UnixSocketPath(runtimeDir, "rex");

		// Containers / FreeBSD without /run/user: ~/.local/state/rex/run/server.sock.
		var stateHome = getEnv(XdgStateHomeEnvVar);
		if (string.IsNullOrWhiteSpace(stateHome))
		{
			var home = getEnv("HOME");
			if (string.IsNullOrWhiteSpace(home)) home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
			if (string.IsNullOrWhiteSpace(home)) return string.Empty;
			stateHome = home.Replace('\\', '/').TrimEnd('/') + "/.local/state";
		}
		return UnixSocketPath(stateHome, "rex/run");
	}

	[LibraryImport("libc", EntryPoint = "geteuid")]
	private static partial uint GetEffectiveUid();
}
