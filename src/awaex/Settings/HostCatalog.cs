using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Awaex;

namespace awaex.Settings;

/// <summary>
/// Service-level host list (hosts.list) shared between the settings window and the main window.
/// The main agent's RexSessionClient publishes via <see cref="Update"/>; setting pages subscribe
/// to <see cref="Changed"/> so multiple windows stay in sync.
/// </summary>
public static class HostCatalog
{
	private static IReadOnlyList<RexHostInfo> _hosts = Array.Empty<RexHostInfo>();

	public static IReadOnlyList<RexHostInfo> Hosts => _hosts;

	public static event Action? Changed;

	public static void Update(IReadOnlyList<RexHostInfo> hosts)
	{
		_hosts = hosts ?? Array.Empty<RexHostInfo>();
		try { Changed?.Invoke(); } catch { }
	}

	public static string? PreferredEndpoint(RexHostInfo host)
		=> host.Endpoints.FirstOrDefault(e => !string.IsNullOrWhiteSpace(e));

	/// <summary>Key used to persist the endpoint selected in Settings ▸ Remote Hosts.</summary>
	public const string ActiveEndpointKey = "remote_hosts.active_endpoint";

	/// <summary>Last endpoint selected from the hosts.list catalog.</summary>
	public static string ActiveEndpoint => SettingsStore.GetString(ActiveEndpointKey, string.Empty);

	public static void SetActiveEndpoint(string endpoint) => SettingsStore.SetString(ActiveEndpointKey, endpoint);

	public static bool NotifyOnBlocked => SettingsStore.GetBool("notifications.blocked", true);
}

/// <summary>
/// Bridges the settings window's Remote Hosts page back to the running session client.
/// Registered by MainPage.OnMount, cleared in OnUnmount.
/// </summary>
public static class HostBridge
{
	public static Func<Task<IReadOnlyList<RexHostInfo>>>? Refresh { get; set; }
	public static Func<string, IReadOnlyList<string>, Task<bool>>? Add { get; set; }
	public static Func<string, Task<bool>>? Remove { get; set; }
	public static Func<string, Task<bool>>? Connect { get; set; }

	public static void Clear()
	{
		Refresh = null;
		Add = null;
		Remove = null;
		Connect = null;
	}
}
