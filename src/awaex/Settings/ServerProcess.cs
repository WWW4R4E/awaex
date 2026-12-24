using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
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

	/// <summary>
	/// True when the endpoint is this machine's default Rex listener, awaex's managed build is
	/// installed, no explicit server override is active, and the local server is not running yet.
	/// </summary>
	public static bool ShouldStartManagedServer(string endpoint, Func<string, string?> getEnv)
	{
		if (!string.Equals(ServerCatalog.RuntimeMode, ServerCatalog.RuntimeManaged, StringComparison.OrdinalIgnoreCase)) return false;
		if (!RexRuntime.IsInstalled(getEnv)) return false;
		if (!string.IsNullOrWhiteSpace(getEnv(RexLocalEndpoint.EnvVar))) return false;
		if (!string.IsNullOrWhiteSpace(getEnv(RexLocalEndpoint.PipeEnvVar))) return false;
		string local = RexLocalEndpoint.Resolve(getEnv);
		if (string.IsNullOrWhiteSpace(local) || !string.Equals(endpoint.Trim(), local, StringComparison.Ordinal)) return false;
		return !RexLocalEndpoint.IsAvailable(endpoint);
	}

	/// <summary>Start the installed managed Rex server when needed and wait for its local listener.</summary>
	public static async Task<bool> EnsureManagedServerStartedAsync(string endpoint, Func<string, string?> getEnv, int waitMs = 10000)
	{
		if (!ShouldStartManagedServer(endpoint, getEnv))
			return RexLocalEndpoint.IsAvailable(endpoint);
		var (ok, _) = await RunAsync("server start").ConfigureAwait(false);
		if (!ok) return false;
		for (int waited = 0; waited < waitMs && !RexLocalEndpoint.IsAvailable(endpoint); waited += 250)
			await Task.Delay(250).ConfigureAwait(false);
		return RexLocalEndpoint.IsAvailable(endpoint);
	}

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

	/// <summary>
	/// Install or uninstall the OS service/autostart entry. On Windows this triggers a UAC
	/// prompt so the rex CLI can register the service without requiring an elevated launch of awaex.
	/// </summary>
	public static Task<(bool Ok, string Output)> RunSystemServiceAsync(bool install) =>
		RunSystemServiceAsync(install, OperatingSystem.IsWindows() ? 180000 : DefaultTimeoutMs);

	public static async Task<(bool Ok, string Output)> RunSystemServiceAsync(bool install, int timeoutMs)
	{
		var args = install ? "server install" : "server uninstall";
		if (OperatingSystem.IsWindows())
		{
			string executable = ServerCatalog.ResolveExecutablePath(Environment.GetEnvironmentVariable);
			return await RunElevatedAsync(executable, args, timeoutMs).ConfigureAwait(false);
		}
		return await RunAsync(args, timeoutMs).ConfigureAwait(false);
	}

	/// <summary>Run a rex CLI command through a UAC-elevated cmd.exe, capturing its output.</summary>
	public static async Task<(bool Ok, string Output)> RunElevatedAsync(string executable,
		string arguments, int timeoutMs = 180000)
	{
		if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(executable))
			return await RunProcessAsync(executable,
				arguments.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
				DefaultTimeoutMs).ConfigureAwait(false);

		string dir = Path.Combine(Path.GetTempPath(), "awaex-elevate-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(dir);
		string bat = Path.Combine(dir, "rex.cmd");
		string outputPath = Path.Combine(dir, "output.txt");
		string codePath = Path.Combine(dir, "code.txt");
		try
		{
			string exe = executable.Replace("%", "%%");
			File.WriteAllText(bat,
				"@\"" + exe + "\" " + arguments + " > \"" + outputPath + "\" 2>&1\r\n" +
				"echo %ERRORLEVEL%> \"" + codePath + "\"\r\n");

			var psi = new ProcessStartInfo
			{
				FileName = bat,
				UseShellExecute = true,
				Verb = "runas",
				WindowStyle = ProcessWindowStyle.Hidden,
				WorkingDirectory = Path.GetDirectoryName(executable) ?? dir,
			};

			using var process = Process.Start(psi);
			if (process is null) return (false, "Could not start the elevated rex command.");
			{
				var sw = Stopwatch.StartNew();
				while (!File.Exists(codePath) && sw.ElapsedMilliseconds < timeoutMs)
					await Task.Delay(200).ConfigureAwait(false);
				if (!File.Exists(codePath))
				{
					try { process.Kill(); } catch { }
					return (false, "Elevated rex command timed out.");
				}
				await process.WaitForExitAsync().ConfigureAwait(false);
			}
			await Task.Delay(100).ConfigureAwait(false);
			string output = File.Exists(outputPath) ? File.ReadAllText(outputPath).Trim() : string.Empty;
			string code = File.Exists(codePath) ? File.ReadAllText(codePath).Trim() : string.Empty;
			return code == "0"
				? (true, output.Length > 0 ? output : "rex command completed.")
				: (false, output.Length > 0 ? output : "rex command failed.");
		}
		catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
		{
			return (false, "Administrator elevation was cancelled.");
		}
		catch (Exception ex)
		{
			return (false, ex.Message);
		}
		finally
		{
			try { Directory.Delete(dir, recursive: true); } catch { }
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
