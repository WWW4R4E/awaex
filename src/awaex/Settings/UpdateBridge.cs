using System;
using System.Threading.Tasks;

namespace awaex.Settings;

/// <summary>
/// Connects update entry points (app menu and settings pages) to the main window's
/// <see cref="UpdateCoordinator"/>, which owns dialogs, notifications and the OS launcher.
/// Registered in <c>MainPage.OnMount</c>, cleared in <c>OnUnmount</c>.
/// </summary>
public static class UpdateBridge
{
	/// <summary>Raised on the UI thread when the available update changes.</summary>
	public static event Action? Changed;

	public static Func<bool, Task<UpdateCheckResult>>? CheckForUpdates { get; set; }
	public static Func<Task>? DownloadUpdate { get; set; }
	public static Func<Task>? DownloadRexUpdate { get; set; }
	public static Action? OpenReleasesPage { get; set; }

	public static void NotifyChanged() => Changed?.Invoke();

	public static void Clear()
	{
		CheckForUpdates = null;
		DownloadUpdate = null;
		DownloadRexUpdate = null;
		OpenReleasesPage = null;
	}
}
