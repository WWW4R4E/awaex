using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;

namespace awaex.Settings;

/// <summary>
/// Runs the local <c>rex</c> CLI for server lifecycle actions that are not exposed as
/// control RPCs (install/uninstall system service, start a detached server after stop).
/// All calls are best-effort: failures return a human-readable message instead of throwing.
/// </summary>
public static class ServerProcess
{
	public const int DefaultTimeoutMs = 20000;

	public static bool IsSupported =>
		OperatingSystem.IsWindows() || OperatingSystem.IsLinux() || OperatingSystem.IsMacOS();

	/// <summary>Run <c>rex &lt;arguments&gt;</c> using the configured or bundled executable.</summary>
	public static Task<(bool Ok, string Output)> RunAsync(string arguments, int timeoutMs = DefaultTimeoutMs) =>
		RunAsync(ServerCatalog.ResolveExecutablePath(Environment.GetEnvironmentVariable), arguments, timeoutMs);

	public static Task<(bool Ok, string Output)> RunAsync(string executable, string arguments,
		int timeoutMs = DefaultTimeoutMs) =>
		RunProcessAsync(executable,
			arguments.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), timeoutMs);

	public static async Task<(bool Ok, string Output)> RunProcessAsync(string executable,
		IReadOnlyList<string> args, int timeoutMs = DefaultTimeoutMs)
	{
		if (!IsSupported || string.IsNullOrWhiteSpace(executable))
			return (false, "Server commands are not available on this platform.");

		try
		{
			var psi = new ProcessStartInfo
			{
				FileName = executable,
				UseShellExecute = false,
				CreateNoWindow = true,
				RedirectStandardOutput = true,
				RedirectStandardError = true,
				RedirectStandardInput = true,
			};
			foreach (var arg in args)
				psi.ArgumentList.Add(arg);

			// Never inherit REX_SERVER / REX_PIPE: CLI commands must act on the local machine's
			// default server even when awaex was launched with --endpoint pointing elsewhere.
			psi.Environment.Remove(RexLocalEndpoint.EnvVar);
			psi.Environment.Remove(RexLocalEndpoint.PipeEnvVar);

			using var process = Process.Start(psi);
			if (process is null) return (false, "Could not start the rex executable.");

			// Close stdin so install never blocks on an interactive password prompt.
			process.StandardInput.Close();
			var stdout = process.StandardOutput.ReadToEndAsync();
			var stderr = process.StandardError.ReadToEndAsync();
			var exit = process.WaitForExitAsync();
			var completed = await Task.WhenAny(exit, Task.Delay(timeoutMs)).ConfigureAwait(false);
			if (completed != exit)
			{
				try { process.Kill(entireProcessTree: true); } catch { }
				return (false, "rex command timed out.");
			}

			await exit.ConfigureAwait(false);
			string output = (await stdout.ConfigureAwait(false)).Trim();
			string err = (await stderr.ConfigureAwait(false)).Trim();
			if (err.Length > 0) output = output.Length > 0 ? output + "\n" + err : err;
			return (process.ExitCode == 0, output.Length > 0 ? output : "rex command completed.");
		}
		catch (Exception ex)
		{
			return (false, ex.Message);
		}
	}

	/// <summary>Check whether the OS autostart entry (Windows service / Linux socket) is installed.</summary>
	public static async Task<bool> DetectSystemServiceAsync()
	{
		if (OperatingSystem.IsWindows())
		{
			var (ok, output) = await RunProcessAsync("sc.exe", ["query", "state=", "all"], 6000).ConfigureAwait(false);
			if (!ok) return false;
			foreach (var line in output.Split('\n'))
			{
				var trimmed = line.Trim();
				if (!trimmed.StartsWith("SERVICE_NAME:", StringComparison.OrdinalIgnoreCase)) continue;
				var name = trimmed["SERVICE_NAME:".Length..].Trim();
				if (name.Equals("Rex", StringComparison.OrdinalIgnoreCase) ||
					name.Equals("RexServer", StringComparison.OrdinalIgnoreCase) ||
					name.StartsWith("RexServer", StringComparison.OrdinalIgnoreCase))
					return true;
			}
			return false;
		}
		if (OperatingSystem.IsLinux())
		{
			var (ok, output) = await RunProcessAsync("systemctl", ["is-enabled", "rex.socket"], 6000).ConfigureAwait(false);
			return ok && output.Trim().Equals("enabled", StringComparison.OrdinalIgnoreCase);
		}
		return false;
	}
}
