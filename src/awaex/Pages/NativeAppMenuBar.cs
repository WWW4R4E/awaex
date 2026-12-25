using System;
using System.Collections.Generic;
using System.Text;
using Awaex;
using AwAUI;
using AwAUI.Platform;
using AwAUI.Threading;
using AwAUI.UI;
using awaex.Commands;
using awaex.I18n;
using awaex.Settings;

namespace awaex.Pages;

/// <summary>Live state of the active main window needed to build the macOS application menu.</summary>
public sealed record NativeMenuState(
	IReadOnlyList<RexWindowInfo> Windows,
	IReadOnlyList<RexSessionEntryInfo> Sessions,
	string ActiveWindowId,
	string CurrentSessionId,
	Func<string, string> DescribeChord,
	bool UpdateAvailable);

/// <summary>One mounted MainPage that can receive native menu bar commands.</summary>
public interface INativeMenuTarget
{
	NativeMenuState MenuState { get; }
	void RunMenuCommand(string id);
	void SelectWindow(string id);
	void SelectSession(string id);
	void CheckForUpdates();
	void DownloadUpdate();
}

/// <summary>
/// macOS 顶部应用菜单栏（<c>NSApplication.mainMenu</c>）：把 <see cref="AppMenuCatalog"/> 映射到
/// <see cref="PlatformServices.MenuBar"/>，并把点击路由到当前激活的主窗口。
/// 原生菜单栏是应用级的，因此整个进程只有一个实例（与 <see cref="TrayService"/> 一致）。
/// </summary>
public sealed class NativeAppMenuBar : IDisposable
{
	static readonly object Sync = new();
	static NativeAppMenuBar? _current;

	readonly PlatformServices _platform;
	readonly List<Entry> _entries = new();
	NativeMenu? _menu;
	string _signature = string.Empty;
	Entry? _active;
	bool _disposed;

	NativeAppMenuBar(PlatformServices platform)
	{
		_platform = platform;
		LanguageService.Changed += OnGlobalChanged;
		SettingsStore.Changed += OnGlobalChanged;
		ShellCatalog.Changed += OnGlobalChangedNoArg;
		UpdateBridge.Changed += OnGlobalChangedNoArg;
	}

	/// <summary>The single menu bar service for this process (null until a macOS main window mounts).</summary>
	public static NativeAppMenuBar? Current
	{
		get { lock (Sync) return _current is { _disposed: false } ? _current : null; }
	}

	/// <summary>True when the native macOS application menu bar is installed.</summary>
	public static bool IsActive => OperatingSystem.IsMacOS() && Current?._menu is not null;

	/// <summary>Get or create the process-wide menu bar; returns null on non-macOS hosts.</summary>
	public static NativeAppMenuBar? GetOrCreate(PlatformServices platform)
	{
		if (!OperatingSystem.IsMacOS() || !platform.MenuBar.IsSupported) return null;
		lock (Sync)
		{
			if (_current is { _disposed: false } && !ReferenceEquals(_current._platform.Backend, platform.Backend))
				_current.Dispose();
			return _current ??= new NativeAppMenuBar(platform);
		}
	}

	/// <summary>Register a MainPage window and make it the active menu target.</summary>
	public Entry Register(INativeMenuTarget target, Window? window = null)
	{
		var entry = new Entry(this, target, window);
		lock (Sync)
		{
			if (_disposed) return entry;
			_entries.Add(entry);
			if (window is not null) window.Activated += entry.OnActivated;
			_active = entry;
			Refresh();
		}
		return entry;
	}

	public void Unregister(Entry entry)
	{
		lock (Sync)
		{
			if (!_entries.Remove(entry)) return;
			if (entry.Window is not null) entry.Window.Activated -= entry.OnActivated;
			if (ReferenceEquals(_active, entry)) _active = _entries.Count > 0 ? _entries[^1] : null;
			Refresh();
		}
	}

	public void SetActive(Entry entry)
	{
		if (ReferenceEquals(_active, entry)) return;
		lock (Sync)
		{
			_active = entry;
			Refresh();
		}
	}

	/// <summary>Rebuild the native menu from the active window's state (no-op when unchanged).</summary>
	public void Refresh()
	{
		if (_disposed || !_platform.MenuBar.IsSupported) return;
		// Read component [State] and update the native menu on the UI thread.
		var dispatcher = _platform.Backend?.Dispatcher;
		if (dispatcher is not null && !dispatcher.CheckAccess())
		{
			dispatcher.Post(Refresh);
			return;
		}
		var state = _active?.Target.MenuState ?? new NativeMenuState([], [], "", "", _ => "", false);
		var sig = new StringBuilder();
		var menu = BuildMenu(state, sig);
		string signature = sig.ToString();
		if (signature == _signature && _menu is not null) return;
		_signature = signature;
		_menu = menu;
		_platform.MenuBar.Menu = menu;
	}

	public void Dispose()
	{
		if (_disposed) return;
		_disposed = true;
		LanguageService.Changed -= OnGlobalChanged;
		SettingsStore.Changed -= OnGlobalChanged;
		ShellCatalog.Changed -= OnGlobalChangedNoArg;
		UpdateBridge.Changed -= OnGlobalChangedNoArg;
		foreach (var entry in _entries)
			if (entry.Window is not null) entry.Window.Activated -= entry.OnActivated;
		_entries.Clear();
		_active = null;
		_menu = null;
		lock (Sync)
		{
			if (ReferenceEquals(_current, this)) _current = null;
		}
	}

	void OnGlobalChanged(string? _) => Refresh();
	void OnGlobalChangedNoArg() => Refresh();

	/// <summary>Build the full native menu model from <paramref name="state"/> and the app menu catalog.</summary>
	public static NativeMenu BuildMenu(NativeMenuState state, StringBuilder? sig = null)
	{
		sig ??= new StringBuilder();
		var lang = LanguageService.Current;
		string T(string source) => LanguageService.Translate(source, lang);

		var menu = new NativeMenu();
		// MacMenuBuilder 把角色项提升到 Apple 应用菜单；这个包装子菜单本身不会显示为顶层菜单。
		menu.Items.Add(Top("awaex",
		[
			Role(T("About awaex"), NativeMenuItemRole.About, () => { }, sig),
			Role(T("Settings …"), NativeMenuItemRole.Preferences, () => Dispatch(t => t.RunMenuCommand(AppMenuCatalog.CmdSettings)), sig, "Meta+,"),
			Role(T("Quit awaex"), NativeMenuItemRole.Quit, () => { }, sig),
		], sig));

		menu.Items.Add(Top(T("File"), new List<MenuRow>
		{
			new("New Tab", AppMenuCatalog.CmdNewTab),
			new("New Window", AppMenuCatalog.CmdNewWindow),
			new(string.Empty, Dynamic: "openNewTab"),
			AppMenuCatalog.Divider,
			new("Close Tab", "tab.close"),
			new("Close Window", AppMenuCatalog.CmdCloseWindow),
		}, state, T, sig));

		foreach (var group in AppMenuCatalog.GroupKeys)
			menu.Items.Add(Top(T(group), AppMenuCatalog.Rows(group), state, T, sig));

		var helpMenu = new NativeMenu();
		var palette = T("Command Palette …");
		helpMenu.Items.Add(new NativeMenuItem(palette, () => Dispatch(t => t.RunMenuCommand(AppMenuCatalog.CmdPalette)))
		{
			Gesture = MacGesture(state.DescribeChord(AppMenuCatalog.CmdPalette)),
		});
		sig.Append('|').Append(palette);
		if (SettingsVisibility.IsVisible("app-menu.check_for_updates"))
		{
			helpMenu.Items.Add(NativeMenuItem.Separator());
			string check = T("Check for Updates …");
			helpMenu.Items.Add(new NativeMenuItem(check, () => Dispatch(t => t.CheckForUpdates())));
			sig.Append('|').Append(check);
			if (state.UpdateAvailable && SettingsVisibility.IsVisible("general.installation.check_for_updates_button"))
			{
				string download = T("Download Update …");
				helpMenu.Items.Add(new NativeMenuItem(download, () => Dispatch(t => t.DownloadUpdate())));
				sig.Append('|').Append(download);
			}
		}
		menu.Items.Add(Sub(T("Help"), helpMenu, sig));
		return menu;
	}

	static NativeMenuItem Top(string title, IReadOnlyList<MenuRow> rows, NativeMenuState state, Func<string, string> T, StringBuilder sig)
	{
		sig.Append('[').Append(title);
		var submenu = new NativeMenu();
		foreach (var row in rows)
			submenu.Items.Add(Item(row, state, T, sig));
		return Sub(title, submenu, sig);
	}

	static NativeMenuItem Top(string title, IReadOnlyList<NativeMenuItem> items, StringBuilder sig)
	{
		sig.Append('[').Append(title);
		var submenu = new NativeMenu();
		foreach (var item in items)
			submenu.Items.Add(item);
		return Sub(title, submenu, sig);
	}

	static NativeMenuItem Sub(string title, NativeMenu submenu, StringBuilder sig)
	{
		sig.Append('{').Append(title).Append(':').Append(submenu.Items.Count);
		return new NativeMenuItem(title) { Submenu = submenu };
	}

	static NativeMenuItem Role(string title, NativeMenuItemRole role, Action click, StringBuilder sig, string? gesture = null)
	{
		sig.Append('(').Append(title).Append('|').Append(role).Append('|').Append(gesture);
		return new NativeMenuItem(title, click) { Role = role, Gesture = gesture };
	}

	static NativeMenuItem Item(MenuRow row, NativeMenuState state, Func<string, string> T, StringBuilder sig)
	{
		if (row.Divider)
		{
			sig.Append('-');
			return NativeMenuItem.Separator();
		}
		if (row.Dynamic is { Length: > 0 })
		{
			sig.Append('~').Append(row.Dynamic);
			return row.Dynamic switch
			{
				"tabs" => DynamicWindows(state, T, sig),
				"openNewTab" => DynamicShells(T, sig),
				"sessions" => DynamicSessions(state, T, sig),
				_ => NativeMenuItem.Separator(),
			};
		}
		string label = T(row.Label);
		string? gesture = MacGesture(row.Shortcut ?? (row.CommandId is null ? null : state.DescribeChord(row.CommandId)));
		NativeMenuItem item = row.Submenu is { Length: > 0 }
			? ThirdLevel(label, row.Submenu, T, sig)
			: new NativeMenuItem(label, () => Dispatch(_ => RunRow(row)));
		if (row.Submenu is null)
		{
			item.IsEnabled = !row.Disabled;
			item.Gesture = gesture;
			sig.Append('|').Append(label).Append('|').Append(gesture).Append('|').Append(row.Disabled ? '0' : '1');
		}
		return item;
	}

	static NativeMenuItem ThirdLevel(string label, string group, Func<string, string> T, StringBuilder sig)
	{
		string selected = group switch
		{
			"theme" => SettingsStore.GetString(ThemePalette.KeyAppearance, "Auto"),
			"tabPlacement" => SettingsStore.GetString("interface.tab_placement", "Right"),
			_ => string.Empty,
		};
		var submenu = new NativeMenu();
		sig.Append('|').Append(label).Append('|').Append(selected);
		foreach (var row in AppMenuCatalog.Rows(group))
		{
			string title = T(row.Label);
			bool check = selected.Length > 0 && row.Label == selected;
			submenu.Items.Add(new NativeMenuItem(title, () => Dispatch(_ => RunRow(row)))
			{
				IsEnabled = !row.Disabled,
				IsChecked = check ? true : null,
			});
			sig.Append('|').Append(title).Append(check ? '1' : '0');
		}
		return new NativeMenuItem(label) { Submenu = submenu };
	}

	static NativeMenuItem DynamicWindows(NativeMenuState state, Func<string, string> T, StringBuilder sig)
	{
		var submenu = new NativeMenu();
		var windows = state.Windows ?? [];
		for (int i = 0; i < windows.Count && i < 9; i++)
		{
			var w = windows[i];
			string goTo = "tab.goTo" + (i + 1);
			bool check = string.Equals(w.Id, state.ActiveWindowId, StringComparison.Ordinal);
			string title = w.Title ?? w.Label;
			submenu.Items.Add(new NativeMenuItem(title, () => Current?._active?.Target.SelectWindow(w.Id))
			{
				IsChecked = check ? true : null,
				Gesture = MacGesture(state.DescribeChord(goTo)),
			});
			sig.Append('|').Append(title).Append('|').Append(w.Id).Append(check ? '1' : '0');
		}
		if (submenu.Items.Count == 0)
			submenu.Items.Add(new NativeMenuItem(T("No Windows")) { IsEnabled = false });
		return new NativeMenuItem(T("Windows")) { Submenu = submenu };
	}

	static NativeMenuItem DynamicShells(Func<string, string> T, StringBuilder sig)
	{
		var submenu = new NativeMenu();
		foreach (var shell in ShellCatalog.Available())
		{
			string title = T(shell.Label);
			submenu.Items.Add(new NativeMenuItem(title,
				() => Current?._active?.Target.RunMenuCommand(AppMenuActions.Shell(shell.Id))));
			sig.Append('|').Append(title).Append('|').Append(shell.Id);
		}
		return new NativeMenuItem(T("Open New Tab")) { Submenu = submenu };
	}

	static NativeMenuItem DynamicSessions(NativeMenuState state, Func<string, string> T, StringBuilder sig)
	{
		var submenu = new NativeMenu();
		var sessions = state.Sessions ?? [];
		if (sessions.Count == 0)
		{
			submenu.Items.Add(new NativeMenuItem(T("No Sessions")) { IsEnabled = false });
		}
		else
		{
			foreach (var s in sessions)
			{
				bool check = string.Equals(s.Id, state.CurrentSessionId, StringComparison.Ordinal);
				submenu.Items.Add(new NativeMenuItem(s.Label, () => Current?._active?.Target.SelectSession(s.Id))
				{
					IsChecked = check ? true : null,
				});
				sig.Append('|').Append(s.Label).Append('|').Append(s.Id).Append(check ? '1' : '0');
			}
		}
		return new NativeMenuItem(T("Sessions")) { Submenu = submenu };
	}

	static void Dispatch(Action<INativeMenuTarget> action)
	{
		var target = Current?._active?.Target;
		if (target is not null) action(target);
	}

	static void RunRow(MenuRow row)
	{
		if (row.Disabled || row.CommandId is null) return;
		Dispatch(t => t.RunMenuCommand(row.CommandId));
	}

	/// <summary>Convert a canonical display chord (e.g. <c>Cmd+Shift+N</c>) to AppKit gesture syntax.</summary>
	public static string? MacGesture(string? chord)
	{
		if (string.IsNullOrWhiteSpace(chord)) return null;
		var parts = chord.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
		if (parts.Length == 0) return null;
		var tokens = new List<string>(parts.Length);
		for (int i = 0; i < parts.Length - 1; i++)
		{
			string mod = parts[i] switch
			{
				"Cmd" or "Meta" or "Command" => "Meta",
				"Alt" or "Option" => "Alt",
				"Ctrl" or "Control" => "Ctrl",
				"Shift" => "Shift",
				_ => string.Empty,
			};
			if (mod.Length == 0) return null;
			tokens.Add(mod);
		}
		// MacGestures.Parse lowercases single letters when creating the NSMenu key equivalent.
		tokens.Add(parts[^1]);
		return string.Join("+", tokens);
	}

	public sealed class Entry
	{
		readonly NativeAppMenuBar _owner;
		public INativeMenuTarget Target { get; }
		public Window? Window { get; }
		public Action<Window> OnActivated { get; }

		public Entry(NativeAppMenuBar owner, INativeMenuTarget target, Window? window)
		{
			_owner = owner;
			Target = target;
			Window = window;
			OnActivated = _ => _owner.SetActive(this);
		}

		public void Unregister() => _owner.Unregister(this);
	}
}
