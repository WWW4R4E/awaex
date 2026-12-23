using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace awaex.Plugins;

/// <summary>
/// Shared snapshot of the client Lua state (scripts, keymap bindings/actions/diagnostics),
/// published by the main window after <c>client.set_script</c> / <c>client.keymap</c> and
/// consumed by the settings pages (which have their own UIRoot/window).
/// </summary>
public static class ClientLuaStore
{
	static IReadOnlyList<ClientScript> _scripts = Array.Empty<ClientScript>();
	static IReadOnlyList<ClientBinding> _bindings = Array.Empty<ClientBinding>();
	static IReadOnlyList<ClientAction> _actions = Array.Empty<ClientAction>();
	static IReadOnlyList<ClientDiagnostic> _diagnostics = Array.Empty<ClientDiagnostic>();

	public static IReadOnlyList<ClientScript> Scripts => _scripts;
	public static IReadOnlyList<ClientBinding> Bindings => _bindings;
	public static IReadOnlyList<ClientAction> Actions => _actions;
	public static IReadOnlyList<ClientDiagnostic> Diagnostics => _diagnostics;
	public static bool Enabled { get; private set; } = true;
	public static DateTimeOffset? LoadedAt { get; private set; }
	public static string? LastError { get; private set; }

	public static event Action? Changed;

	public static void Update(
		IReadOnlyList<ClientScript>? scripts,
		IReadOnlyList<ClientBinding>? bindings,
		IReadOnlyList<ClientAction>? actions,
		IReadOnlyList<ClientDiagnostic>? diagnostics,
		bool enabled,
		string? lastError = null,
		DateTimeOffset? loadedAt = null)
	{
		_scripts = scripts?.ToArray() ?? Array.Empty<ClientScript>();
		_bindings = bindings?.ToArray() ?? Array.Empty<ClientBinding>();
		_actions = actions?.ToArray() ?? Array.Empty<ClientAction>();
		_diagnostics = diagnostics?.ToArray() ?? Array.Empty<ClientDiagnostic>();
		Enabled = enabled;
		LastError = string.IsNullOrWhiteSpace(lastError) ? null : lastError;
		LoadedAt = loadedAt ?? DateTimeOffset.UtcNow;
		NotifyChanged();
	}

	public static void Update(
		IReadOnlyList<ClientScript>? scripts,
		ClientKeymapInfo? keymap,
		bool enabled,
		string? lastError = null,
		DateTimeOffset? loadedAt = null)
	{
		Update(
			scripts,
			keymap?.Bindings,
			keymap?.Actions,
			keymap?.Diagnostics,
			enabled,
			lastError,
			loadedAt);
	}

	/// <summary>Replace the script list while keeping the current keymap snapshot.</summary>
	public static void UpdateScripts(
		IReadOnlyList<ClientScript>? scripts,
		bool enabled,
		string? lastError = null,
		DateTimeOffset? loadedAt = null)
	{
		Update(scripts, _bindings, _actions, _diagnostics, enabled, lastError, loadedAt);
	}

	/// <summary>Publish a connection/load error without discarding the previous snapshot.</summary>
	public static void UpdateError(string? message, bool enabled = true)
	{
		Enabled = enabled;
		LastError = string.IsNullOrWhiteSpace(message) ? "Unknown error" : message;
		LoadedAt = DateTimeOffset.UtcNow;
		NotifyChanged();
	}

	/// <summary>Clear every field and publish the change (used on disconnect and in tests).</summary>
	public static void Reset()
	{
		_scripts = Array.Empty<ClientScript>();
		_bindings = Array.Empty<ClientBinding>();
		_actions = Array.Empty<ClientAction>();
		_diagnostics = Array.Empty<ClientDiagnostic>();
		Enabled = true;
		LoadedAt = null;
		LastError = null;
		NotifyChanged();
	}

	static void NotifyChanged()
	{
		try { Changed?.Invoke(); } catch { }
	}
}

/// <summary>
/// Bridges the settings window's Plugins page back to the running session controller.
/// Registered by MainPage.OnMount, cleared in OnUnmount (same pattern as HostBridge).
/// </summary>
public static class ClientLuaBridge
{
	/// <summary>
	/// Reload init.lua and apply it: read scripts (<see cref="ClientLuaConfig.LoadScripts"/>),
	/// call <c>client.set_script</c>, then <c>client.keymap</c>, and publish into
	/// <see cref="ClientLuaStore"/>. Invoked by Settings ▸ Plugins ▸ Reload plugins.
	/// </summary>
	public static Func<Task>? Reload { get; set; }

	/// <summary>Send the given scripts to Rex with <c>client.set_script</c> (empty unloads).</summary>
	public static Func<IReadOnlyList<ClientScript>, Task>? ApplyScripts { get; set; }

	/// <summary>Re-read <c>client.keymap</c> and publish into <see cref="ClientLuaStore"/>.</summary>
	public static Func<Task>? RefreshKeymap { get; set; }

	/// <summary>Run a config/Lua action through <c>client.action</c> (command palette / shortcuts).</summary>
	public static Func<string, Task>? PerformAction { get; set; }

	/// <summary>Forward a key/sequence to Rex through <c>client.key</c> so Lua sees it first.</summary>
	public static Func<string, Task>? ForwardKey { get; set; }

	public static void Clear()
	{
		Reload = null;
		ApplyScripts = null;
		RefreshKeymap = null;
		PerformAction = null;
		ForwardKey = null;
	}
}
