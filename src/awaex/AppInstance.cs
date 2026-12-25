using System;
using System.Collections.Generic;
using AwAUI;
using AwAUI.Platform;
using AwAUI.UI;
using awaex.Pages;
using awaex.Settings;

namespace awaex;

/// <summary>
/// Process-wide desktop window coordination. awaex is single-instance (one named mutex/pipe via
/// <c>AwAppBuilder.UseSingleInstance</c>) but allows multiple windows inside that one process:
/// every repeated launch either restores hidden windows or opens another main window, and all
/// windows share the single tray icon and unified <see cref="SettingsStore"/>.
/// </summary>
public static class AppInstance
{
	/// <summary>Stable single-instance channel, shared with <see cref="WindowOptions.AppId"/>.</summary>
	public const string AppId = "awaex";

	/// <summary>Handle a forwarded launch in the primary process (invoked on the UI thread).</summary>
	public static void OnSecondaryLaunch(IReadOnlyList<string>? arguments = null)
	{
		if (arguments is { Count: > 0 }) ApplyEndpointArg(arguments);
		if (Application.Current?.Lifetime is not DesktopApplicationLifetime lifetime) return;

		// When everything was minimized to the tray, a new launch restores the existing windows
		// instead of piling up duplicates.
		if (TrayService.Current is { HasVisibleWindows: false } tray && lifetime.Windows.Count > 0)
		{
			tray.RestoreAllWindows();
			return;
		}

		OpenMainWindow(createSession: true);
	}

	/// <summary>Opens a fresh main window; when <paramref name="createSession"/> is set,
	/// the new page creates a default shell session as soon as it connects.</summary>
	public static Window OpenMainWindow(bool createSession = false)
	{
		var options = new WindowOptions { Title = "awaex", Size = new Size(1200, 780) };
		WindowAppearance.Configure(options);
		var window = new Window(options)
		{
			Content = new MainPage { PlatformLabel = "Desktop", CreateSessionOnConnect = createSession },
		};
		window.Show();
		return window;
	}

	/// <summary>Apply a <c>--endpoint</c> launch argument to the process-wide REX_SERVER override.</summary>
	public static void ApplyEndpointArg(IReadOnlyList<string> args)
	{
		for (int i = 0; i < args.Count; i++)
		{
			string? value = null;
			if (args[i].StartsWith("--endpoint=", StringComparison.Ordinal))
				value = args[i]["--endpoint=".Length..];
			else if (args[i] == "--endpoint" && i + 1 < args.Count)
				value = args[++i];

			if (!string.IsNullOrWhiteSpace(value))
			{
				Environment.SetEnvironmentVariable("REX_SERVER", value.Trim());
				return;
			}
		}
	}
}
