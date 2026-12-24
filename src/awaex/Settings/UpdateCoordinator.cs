using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AwAUI.Platform;
using awaex.I18n;
using awaex.Pages;

namespace awaex.Settings;

/// <summary>
/// Desktop-side coordinator for GitHub Releases updates: periodic/manual checks,
/// notifications, downloading the matching platform installer and handing it to the OS.
/// </summary>
public sealed class UpdateCoordinator : IDisposable
{
	const int PeriodicCheckHours = 6;

	readonly PlatformServices _platform;
	readonly Action<Action> _postToUi;
	readonly Timer _timer;
	bool _busy;
	bool _disposed;
	string? _lastNotifiedTag;

	public UpdateCoordinator(PlatformServices platform, Action<Action> postToUi)
	{
		_platform = platform;
		_postToUi = postToUi;
		_timer = new Timer(OnTimer, null,
			TimeSpan.FromHours(PeriodicCheckHours), TimeSpan.FromHours(PeriodicCheckHours));
	}

	/// <summary>Run a startup check when the configured frequency says one is due.</summary>
	public void Start() => _ = CheckIfDueAsync(manual: false);

	void OnTimer(object? state) => _ = CheckIfDueAsync(manual: false);

	public async Task<UpdateCheckResult> CheckIfDueAsync(bool manual)
	{
		if (manual || UpdateService.IsCheckDue()) return await CheckAsync(manual).ConfigureAwait(false);
		if (UpdateService.HasUpdate) Notify();
		return UpdateService.LastResult;
	}

	public async Task<UpdateCheckResult> CheckAsync(bool manual)
	{
		if (_busy || _disposed) return UpdateService.LastResult;
		_busy = true;
		try
		{
			var result = await UpdateService.CheckAsync().ConfigureAwait(false);
			Notify();

			if (result.Status == UpdateStatus.UpdateAvailable && result.Release is { } release)
			{
				NotifyUpdate(release);
				if (SettingsStore.GetBool(UpdateService.DownloadKey, false) && result.RecommendedAsset is { } asset)
					await DownloadAsync(release, asset).ConfigureAwait(false);
				else if (manual && result.RecommendedAsset is null && _platform.Launcher.IsSupported)
					await _platform.Launcher.LaunchUriAsync(new Uri(release.HtmlUrl)).ConfigureAwait(false);
			}
			else if (manual)
			{
				string title = T("Check for Updates");
				string message = result.Status switch
				{
					UpdateStatus.UpToDate => TFormat("awaex {0} is up to date.", AppVersion.Current),
					UpdateStatus.NoRelease => T("No releases found on GitHub."),
					_ => UpdateService.FriendlyErrorMessage(result.Message),
				};
				var kind = result.Status == UpdateStatus.Error ? ToastKind.Error : ToastKind.Info;
				_postToUi(() => ToastCenter.Show(kind, title, message));
			}
			return result;
		}
		finally { _busy = false; }
	}

	public async Task DownloadAsync(UpdateRelease? release = null, UpdateAsset? asset = null)
	{
		release ??= UpdateService.Latest;
		if (release is null) return;
		asset ??= UpdateService.SelectAsset(release.Assets, release.Tag) ?? release.Assets.FirstOrDefault();
		if (asset is null)
		{
			if (_platform.Launcher.IsSupported)
				await _platform.Launcher.LaunchUriAsync(new Uri(release.HtmlUrl)).ConfigureAwait(false);
			return;
		}

		try
		{
			_postToUi(() => ToastCenter.Show(ToastKind.Info,
				T("Downloading update"), TFormat("Downloading awaex {0}…", release.Version)));
			string path = await UpdateService.DownloadAsync(asset).ConfigureAwait(false);
			bool autoInstall = SettingsStore.GetBool(UpdateService.AutoInstallKey, false);
			if (autoInstall && asset.IsInstaller && _platform.Launcher.IsSupported)
			{
				var file = await _platform.Files.TryGetFileFromPathAsync(path).ConfigureAwait(false);
				if (file is not null && await _platform.Launcher.LaunchFileAsync(file).ConfigureAwait(false))
				{
					_postToUi(() => ToastCenter.Show(ToastKind.Success,
						T("Update downloaded"), TFormat("Installing awaex {0}…", release.Version)));
					return;
				}
			}
			if (_platform.Launcher.IsSupported)
			{
				try { await _platform.Launcher.RevealAsync(path).ConfigureAwait(false); } catch { }
			}
			string message = TFormat("awaex {0} downloaded.", release.Version)
				+ "\n" + path + "\n" + T("Close awaex and run the installer to update.");
			_postToUi(() => ToastCenter.Show(ToastKind.Success, T("Update downloaded"), message));
		}
		catch (Exception ex)
		{
			string message = TFormat("Could not download update: {0}", ex.Message);
			_postToUi(() => ToastCenter.Show(ToastKind.Error, T("Update download failed"), message));
		}
	}

	public void OpenReleasesPage()
	{
		if (_platform.Launcher.IsSupported)
			_ = _platform.Launcher.LaunchUriAsync(new Uri(UpdateService.ReleasesPageUrl));
	}

	void NotifyUpdate(UpdateRelease release)
	{
		if (string.Equals(_lastNotifiedTag, release.Tag, StringComparison.Ordinal)) return;
		_lastNotifiedTag = release.Tag;
		string title = TFormat("awaex {0} is available", release.Version);
		string body = T("Open Settings or the app menu to update.");
		_postToUi(() => ToastCenter.Show(ToastKind.Info, title, body));
		if (!NotificationSettings.ShouldShowSystemNotifications()) return;
		try
		{
			var svc = _platform.Notifications;
			if (!svc.IsSupported) return;
			_ = NotifyOsAsync(svc, title, body, release.Tag);
		}
		catch { }
	}

	static async Task NotifyOsAsync(NotificationService svc, string title, string body, string tag)
	{
		try
		{
			if (await svc.GetPermissionAsync().ConfigureAwait(false) == NotificationPermission.Denied) return;
			await svc.RegisterChannelAsync(new NotificationChannel("awaex.updates", "awaex Updates")).ConfigureAwait(false);
			await svc.ShowAsync(new NotificationRequest
			{
				Id = "awaex-update-" + tag,
				ChannelId = "awaex.updates",
				Title = title,
				Body = body,
				Payload = UpdateService.ReleasesPageUrl,
			}).ConfigureAwait(false);
		}
		catch { }
	}

	void Notify() => _postToUi(UpdateBridge.NotifyChanged);

	static string T(string source) => LanguageService.Translate(source);
	static string TFormat(string source, params object[] args) => LanguageService.TranslateFormat(source, args);

	public void Dispose()
	{
		if (_disposed) return;
		_disposed = true;
		_timer.Dispose();
	}
}
