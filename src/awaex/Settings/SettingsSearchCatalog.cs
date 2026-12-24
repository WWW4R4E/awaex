using System;
using System.Collections.Generic;
using System.Linq;
using awaex.Commands;

namespace awaex.Settings;

/// <summary>One searchable settings row. <see cref="Id"/> matches the visibility ID in settings-visibility.json.</summary>
public sealed record SettingSearchEntry(string CategoryId, string Section, string Label, string Id, string Keywords = "");

/// <summary>
/// Full-text index over every setting row in the settings window (plus command shortcuts).
/// Search is case-insensitive, multi-token, and supports both substring and subsequence
/// matching plus common Chinese keywords.
/// </summary>
public static class SettingsSearchCatalog
{
	static readonly (string Needle, string Aliases)[] ChineseAliases =
	[
		("language", "语言 国际化 多语言"),
		("font", "字体 字形 字族"),
		("size", "大小 字号"),
		("line height", "行高"),
		("theme", "主题 配色 外观"),
		("appearance", "外观 主题"),
		("dark", "深色 暗色"),
		("transparent", "透明 背景"),
		("backdrop", "背景 材质 毛玻璃 亚克力 云母"),
		("titlebar", "标题栏"),
		("cursor", "光标"),
		("scroll", "滚动"),
		("copy", "复制"),
		("paste", "粘贴"),
		("selection", "选择 选中 前景色 背景色 颜色"),
		("selection colors", "选择颜色 选中颜色 前景色 背景色"),
		("shortcut", "快捷键 按键"),
		("key", "快捷键 按键"),
		("notification", "通知 提示"),
		("toast", "通知 提示"),
		("bell", "响铃 铃声"),
		("badge", "角标 徽标"),
		("idle", "空闲"),
		("status", "状态"),
		("plugin", "插件"),
		("host", "主机 远程"),
		("ssh", "远程 代理"),
		("log", "日志"),
		("animation", "动画"),
		("scale", "缩放"),
		("sidebar", "侧栏"),
		("pane", "分屏 面板"),
		("split", "分屏"),
		("tab", "标签"),
		("sound", "声音 音效"),
		("tray", "托盘"),
		("gpu", "显卡 渲染"),
		("vsync", "垂直同步"),
		("fps", "帧率"),
		("login", "开机 自启"),
		("update", "更新"),
		("blink", "闪烁"),
		("ligature", "连字"),
		("opacity", "透明度"),
		("folder", "目录 文件夹"),
		("toolbar", "工具栏"),
	];

	static IReadOnlyList<SettingSearchEntry>? _entries;
	public static IReadOnlyList<SettingSearchEntry> Entries => _entries ??= Build();

	static IReadOnlyList<SettingSearchEntry> Build()
	{
		var entries = new List<SettingSearchEntry>(180);
		foreach (var e in StaticEntries)
			entries.Add(e with { Keywords = KeywordsFor(e.Label, e.Section, e.Keywords, e.CategoryId) });

		// Shortcuts page renders the live command catalog, one row per command.
		foreach (var c in CommandCatalog.All)
			entries.Add(new SettingSearchEntry("shortcuts", "Commands", c.Title,
				"shortcuts.commands." + c.Id,
				KeywordsFor(c.Title, c.Group, c.Note ?? string.Empty, "shortcuts") + " " + c.Id));

		return entries;
	}

	static string CategoryKeywords(string categoryId) => categoryId switch
	{
		"language" => "语言 国际化 多语言",
		"general" => "常规 安装 更新 连接",
		"interface" => "界面 外观 窗口 标签 分屏",
		"themes" => "主题 配色 外观 深色 浅色",
		"terminal" => "终端 字体 光标 滚动 复制 粘贴",
		"shortcuts" => "快捷键 按键 命令",
		"notifications" => "通知 提醒 提示",
		"plugins" => "插件 脚本 扩展",
		"remote-hosts" => "远程 主机 服务器 ssh",
		"developer" => "开发者 诊断 日志 调试",
		"server" => "服务器 状态 本机",
		"shells" => "shell 终端 解释器",
		"integrations" => "集成 扩展 外部工具",
		_ => string.Empty,
	};

	static string KeywordsFor(string label, string section, string extra, string categoryId)
	{
		var text = (label + " " + section + " " + extra).ToLowerInvariant();
		var aliases = new List<string> { CategoryKeywords(categoryId) };
		foreach (var (needle, words) in ChineseAliases)
			if (text.Contains(needle, StringComparison.Ordinal))
				aliases.Add(words);
		return string.Join(' ', aliases) + (extra.Length > 0 ? " " + extra : string.Empty);
	}

	/// <summary>Returns matching rows ranked by relevance, or all rows when the query is empty.</summary>
	public static IReadOnlyList<SettingSearchEntry> Search(string? query)
	{
		var tokens = (query ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
		if (tokens.Length == 0) return Entries;

		var results = new List<(int Score, int Index, SettingSearchEntry Entry)>();
		for (int i = 0; i < Entries.Count; i++)
		{
			var entry = Entries[i];
			if (!SettingsVisibility.IsVisible(entry.Id)) continue;
			var category = SettingsIcons.Categories.FirstOrDefault(c => c.Id == entry.CategoryId);
			string categoryLabel = category?.Label ?? string.Empty;
			int score = 0;
			bool allMatched = true;
			foreach (var token in tokens)
			{
				int tokenScore = ScoreToken(entry, categoryLabel, token);
				if (tokenScore == 0) { allMatched = false; break; }
				score += tokenScore;
			}
			if (allMatched) results.Add((score, i, entry));
		}

		results.Sort((a, b) =>
		{
			int cmp = b.Score.CompareTo(a.Score);
			return cmp != 0 ? cmp : a.Index.CompareTo(b.Index);
		});
		return results.Select(r => r.Entry).ToArray();
	}

	static int ScoreToken(SettingSearchEntry e, string categoryLabel, string token)
	{
		if (e.Label.Equals(token, StringComparison.OrdinalIgnoreCase)) return 100;
		if (e.Label.Contains(token, StringComparison.OrdinalIgnoreCase)) return 80;
		if (FuzzyContains(e.Label, token)) return 45;
		if (e.Section.Contains(token, StringComparison.OrdinalIgnoreCase)) return 40;
		if (categoryLabel.Contains(token, StringComparison.OrdinalIgnoreCase)) return 35;
		if (e.CategoryId.Contains(token, StringComparison.OrdinalIgnoreCase)) return 30;
		if (ContainsToken(e.Keywords, token)) return 20;
		return 0;
	}

	static bool ContainsToken(string keywords, string token)
	{
		if (string.IsNullOrEmpty(keywords)) return false;
		foreach (var word in keywords.Split(' ', StringSplitOptions.RemoveEmptyEntries))
			if (word.Contains(token, StringComparison.OrdinalIgnoreCase)) return true;
		return false;
	}

	static bool FuzzyContains(string source, string token)
	{
		if (string.IsNullOrEmpty(source) || token.Length < 2) return false;
		int i = 0;
		foreach (var ch in source)
		{
			if (i < token.Length && char.ToLowerInvariant(ch) == char.ToLowerInvariant(token[i])) i++;
			if (i == token.Length) return true;
		}
		return false;
	}

	static readonly SettingSearchEntry[] StaticEntries =
	[
		new("language", "Language", "Display Language", "language.language.display_language", "English 简体中文 界面语言"),
		new("language", "Language", "Detected system language", "language.language.detected_system_language"),
		new("general", "Installation", "Status", "general.installation.status"),
		new("general", "Installation", "Location", "general.installation.location"),
		new("general", "Installation", "Installed Version", "general.installation.installed_version"),
		new("general", "Installation", "Current Version", "general.installation.current_version"),
		new("general", "Installation", "Start awaex at Login", "general.installation.start_rex_at_login"),
		new("general", "Updates", "Update Channel", "general.updates.update_channel"),
		new("general", "Updates", "Check for updates", "general.updates.check_for_updates"),
		new("general", "Updates", "Download New Updates When Available", "general.updates.download_new_updates_when_available"),
		new("general", "Updates", "Automatically Install Updates", "general.updates.automatically_install_updates"),
		new("general", "Connection", "深色主题 · Dark theme", "general.connection.dark_theme"),
		new("general", "Connection", "服务器地址 · Server address", "general.connection.server_address"),
		new("interface", "Window", "Titlebar Mode", "interface.window.titlebar_mode"),
		new("interface", "Window", "Show Window Controls", "interface.window.show_window_controls"),
		new("interface", "Window", "UI Scale Factor", "interface.window.ui_scale_factor"),
		new("interface", "Window", "UI Font Family", "interface.window.ui_font_family"),
		new("interface", "Window", "UI Font Weight", "interface.window.ui_font_weight"),
		new("interface", "Window", "Sidebar Text Size", "interface.window.sidebar_text_size"),
		new("interface", "Window", "Boomer Mode", "interface.window.boomer_mode"),
		new("interface", "Tabs", "Tab Placement", "interface.tabs.tab_placement"),
		new("interface", "Tabs", "Toolbar Behavior", "interface.tabs.toolbar_behavior"),
		new("interface", "Tabs", "Hide tab bar when there's only one tab", "interface.tabs.hide_tab_bar_when_there_s_only_one_tab"),
		new("interface", "Tabs", "Show Tab Close On Hover", "interface.tabs.show_tab_close_on_hover"),
		new("interface", "Tabs", "Warn Before Closing Tabs", "interface.tabs.warn_before_closing_tabs"),
		new("interface", "Tabs", "Closing last tab", "interface.tabs.closing_last_tab"),
		new("interface", "Tabs", "Show tab icons", "interface.tabs.show_tab_icons"),
		new("interface", "Tabs", "Use color for tab icons", "interface.tabs.use_color_for_tab_icons"),
		new("interface", "Tabs", "Shell icon theme", "interface.tabs.shell_icon_theme"),
		new("interface", "Tabs", "Program icon theme", "interface.tabs.program_icon_theme", "图标 主题 icon theme MacTahoe scan 扫描"),
		new("interface", "Tabs", "Keep Go to Tab in the current session", "interface.tabs.keep_go_to_tab_in_the_current_session"),
		new("interface", "Tabs", "Show tab shortcuts while holding modifiers", "interface.tabs.show_tab_shortcuts_while_holding_modifiers"),
		new("interface", "Tabs", "Tab shortcut delay", "interface.tabs.tab_shortcut_delay"),
		new("interface", "Panes", "Inactive Pane Dim Amount", "interface.panes.inactive_pane_dim_amount"),
		new("interface", "Panes", "Pane Style", "interface.panes.pane_style"),
		new("interface", "Panes", "Pane Headers", "interface.panes.pane_headers"),
		new("interface", "Panes", "Padding X", "interface.panes.padding_x"),
		new("interface", "Panes", "Padding Y", "interface.panes.padding_y"),
		new("interface", "Panes", "Fill with program colors", "interface.panes.fill_with_program_colors"),
		new("interface", "Panes", "Include pane header", "interface.panes.include_pane_header"),
		new("interface", "Panes", "Autobalance Splits", "interface.panes.autobalance_splits"),
		new("interface", "Panes", "Focus Follows Mouse", "interface.panes.focus_follows_mouse"),
		new("interface", "Panes", "Floating Taskbar Corner", "interface.panes.floating_taskbar_corner"),
		new("interface", "Active Pane", "Highlight Active Pane Edges", "interface.active-pane.highlight_active_pane_edges"),
		new("interface", "Active Pane", "Highlight Color", "interface.active-pane.highlight_color"),
		new("interface", "Active Pane", "Highlight Opacity", "interface.active-pane.highlight_opacity"),
		new("interface", "Active Pane", "Animate Active Pane Highlight", "interface.active-pane.animate_active_pane_highlight"),
		new("interface", "Undo Close", "Undo Close time limit", "interface.undo-close.undo_close_time_limit"),
		new("interface", "Menus and Toasts", "Use Native Context Menus", "interface.menus-and-toasts.use_native_context_menus"),
		new("interface", "Menus and Toasts", "Show Copy Paste Toasts", "interface.menus-and-toasts.show_copy_paste_toasts"),
		new("interface", "Menus and Toasts", "Show key sequence hints", "interface.menus-and-toasts.show_key_sequence_hints"),
		new("interface", "Animation", "Disable Animations", "interface.animation.disable_animations"),
		new("interface", "Animation", "Animation Speed Multiplier", "interface.animation.animation_speed_multiplier"),
		new("interface", "Animation", "Show cursor trail in inputs", "interface.animation.show_cursor_trail_in_inputs"),
		new("interface", "Rendering", "Preferred GPU Driver", "interface.rendering.preferred_gpu_driver"),
		new("interface", "Rendering", "Enable VSync", "interface.rendering.enable_vsync"),
		new("interface", "Rendering", "Max FPS", "interface.rendering.max_fps"),
		new("interface", "Rendering", "Use Backdrop Blur", "interface.rendering.use_backdrop_blur"),
		new("interface", "Sounds", "Disable All Sounds", "interface.sounds.disable_all_sounds"),
		new("interface", "Sounds", "Sound Volume", "interface.sounds.sound_volume"),
		new("interface", "Quick Terminal", "Shortcut", "interface.quick-terminal.shortcut"),
		new("interface", "Quick Terminal", "Host", "interface.quick-terminal.host"),
		new("interface", "Quick Terminal", "Open on", "interface.quick-terminal.open_on"),
		new("interface", "Quick Terminal", "Pin to", "interface.quick-terminal.pin_to"),
		new("interface", "Quick Terminal", "Toolbar", "interface.quick-terminal.toolbar"),
		new("interface", "Quick Terminal", "Close when focus is lost", "interface.quick-terminal.close_when_focus_is_lost"),
		new("interface", "Quick Terminal", "Hide during screen sharing", "interface.quick-terminal.hide_during_screen_sharing"),
		new("interface", "App", "App Icon", "interface.app.app_icon"),
		new("interface", "App", "Show Tray Icon", "interface.app.show_tray_icon"),
		new("interface", "App", "Restore Window Position", "interface.app.restore_window_position"),
		new("interface", "App", "Minimize to Tray on Quit", "interface.app.minimize_to_tray_on_quit"),
		new("interface", "Client Info", "Label", "interface.client-info.label"),
		new("interface", "Client Info", "Remote Control", "interface.client-info.remote_control"),
		new("themes", "Appearance", "Appearance", "themes.appearance.appearance"),
		new("themes", "Appearance", "Use System Accent Color", "themes.appearance.use_system_accent_color"),
		new("themes", "Appearance", "Accent Color", "themes.appearance.accent_color"),
		new("themes", "Appearance", "Adaptive Color Palette", "themes.appearance.adaptive_color_palette"),
		new("themes", "Appearance", "Use Transparent Background", "themes.appearance.use_transparent_background"),
		new("themes", "Appearance", "Window Backdrop", "themes.appearance.window_backdrop"),
		new("themes", "Appearance", "Background Opacity", "themes.appearance.background_opacity"),
		new("themes", "Appearance", "Tint With Theme", "themes.appearance.tint_with_theme"),
		new("terminal", "Typography", "Terminal font family", "terminal.typography.terminal_font_family"),
		new("terminal", "Typography", "Show all fonts", "terminal.typography.show_all_fonts"),
		new("terminal", "Typography", "Font style", "terminal.typography.font_style"),
		new("terminal", "Typography", "Font size", "terminal.typography.font_size"),
		new("terminal", "Typography", "Font weight", "terminal.typography.font_weight"),
		new("terminal", "Typography", "Line height", "terminal.typography.line_height"),
		new("terminal", "Typography", "Render bold and italic", "terminal.typography.render_bold_and_italic"),
		new("terminal", "Typography", "Force bold and italic styles", "terminal.typography.force_bold_and_italic_styles"),
		new("terminal", "Colors", "Bold text uses bright colors", "terminal.colors.bold_text_uses_bright_colors"),
		new("terminal", "Cursor", "Cursor style", "terminal.cursor.cursor_style"),
		new("terminal", "Cursor", "Force style", "terminal.cursor.force_style"),
		new("terminal", "Cursor", "Blink cursor", "terminal.cursor.blink_cursor"),
		new("terminal", "Cursor", "Blink speed", "terminal.cursor.blink_speed"),
		new("terminal", "Cursor", "Blink interval", "terminal.cursor.blink_interval"),
		new("terminal", "Cursor", "Adjust thickness", "terminal.cursor.adjust_thickness"),
		new("terminal", "Cursor", "Rounded corners", "terminal.cursor.rounded_corners"),
		new("terminal", "Cursor", "Cursor shader", "terminal.cursor.cursor_shader"),
		new("terminal", "Cursor", "Hide mouse while typing", "terminal.cursor.hide_mouse_while_typing"),
		new("terminal", "Scrolling", "Smooth scrolling", "terminal.scrolling.smooth_scrolling"),
		new("terminal", "Scrolling", "Scroll speed multiplier", "terminal.scrolling.scroll_speed_multiplier"),
		new("terminal", "Scrolling", "Scroll with wheel click", "terminal.scrolling.scroll_with_wheel_click"),
		new("terminal", "Scrolling", "Ctrl+scroll changes font size", "terminal.scrolling.ctrl_scroll_changes_font_size"),
		new("terminal", "Selection", "Copy on selection", "terminal.selection.copy_on_selection"),
		new("terminal", "Selection", "Play animation on copy", "terminal.selection.play_animation_on_copy"),
		new("terminal", "Selection", "Paste on right click", "terminal.selection.paste_on_right_click"),
		new("terminal", "Selection", "Paste on middle click", "terminal.selection.paste_on_middle_click"),
		new("terminal", "Selection", "Warn before pasting", "terminal.selection.warn_before_pasting"),
		new("terminal", "Selection", "Use Compose Input on unsafe paste", "terminal.selection.use_compose_input_on_unsafe_paste"),
		new("terminal", "Selection", "Trim trailing whitespace when pasting", "terminal.selection.trim_trailing_whitespace_when_pasting"),
		new("terminal", "Selection Colors", "Selection Foreground", "terminal.selection-colors.selection_foreground", "前景色 选中文字颜色"),
		new("terminal", "Selection Colors", "Selection Background", "terminal.selection-colors.selection_background", "背景色 选中高亮颜色"),
		new("terminal", "Uploads", "Files to upload at once", "terminal.uploads.files_to_upload_at_once"),
		new("terminal", "Compose Input", "Send with", "terminal.compose-input.send_with"),
		new("terminal", "Compose Input", "Use terminal font", "terminal.compose-input.use_terminal_font"),
		new("terminal", "Titles", "Prefer generated titles", "terminal.titles.prefer_generated_titles"),
		new("terminal", "New Sessions", "Default folder", "terminal.new-sessions.default_folder"),
		new("terminal", "Advanced", "Icon fallback font", "terminal.advanced.icon_fallback_font"),
		new("terminal", "Advanced", "Fallback fonts", "terminal.advanced.fallback_fonts"),
		new("terminal", "Advanced", "Character spacing", "terminal.advanced.character_spacing"),
		new("terminal", "Advanced", "Ligatures", "terminal.advanced.ligatures"),
		new("terminal", "Advanced", "Font features", "terminal.advanced.font_features"),
		new("terminal", "Advanced", "Use ClearType", "terminal.advanced.use_cleartype"),
		new("terminal", "Advanced", "ClearType gamma", "terminal.advanced.cleartype_gamma"),
		new("terminal", "Advanced", "ClearType contrast", "terminal.advanced.cleartype_contrast"),
		new("terminal", "Advanced", "Use Transparent Terminal Background", "terminal.advanced.use_transparent_terminal_background"),
		new("shortcuts", "From Rex / init.lua", "No Lua bindings", "shortcuts.from-rex-init-lua.no_lua_bindings"),
		new("notifications", "General", "Terminal Bell", "notifications.general.terminal_bell"),
		new("notifications", "General", "Enable notifications", "notifications.general.enable_notifications"),
		new("notifications", "Program Status", "Working", "notifications.events.working"),
		new("notifications", "Program Status", "Blocked", "notifications.events.blocked"),
		new("notifications", "Program Status", "Error", "notifications.events.error"),
		new("notifications", "Program Status", "Done", "notifications.events.done"),
		new("notifications", "Program Status", "Working sound", "notifications.events.sound_working"),
		new("notifications", "Program Status", "Blocked sound", "notifications.events.sound_blocked"),
		new("notifications", "Program Status", "Error sound", "notifications.events.sound_error"),
		new("notifications", "Program Status", "Done sound", "notifications.events.sound_done"),
		new("notifications", "Program Status", "Show activity in tabs", "notifications.events.show_activity_in_tabs"),
		new("notifications", "Program Status", "Include idle processes in activity", "notifications.events.include_idle_in_activity"),
		new("notifications", "Program Status", "Animate blocked tabs", "notifications.events.animate_blocked_tabs"),
		new("notifications", "System Notifications", "Show system notifications", "notifications.delivery.system_notifications"),
		new("notifications", "System Notifications", "Badge taskbar icon", "notifications.delivery.badge_taskbar_icon"),
		new("notifications", "System Notifications", "Terminal notifications", "notifications.delivery.terminal_notifications"),
		new("notifications", "Delivery", "Sound", "notifications.delivery.sound"),
		new("notifications", "In-App Notifications", "Notification position", "notifications.in-app.position"),
		new("plugins", "Installed", "init.lua", "plugins.installed.init_lua"),
		new("plugins", "Installed", "Last error", "plugins.installed.last_error"),
		new("plugins", "Installed", "No scripts loaded", "plugins.installed.no_scripts_loaded"),
		new("plugins", "Installed", "No actions", "plugins.installed.no_actions"),
		new("plugins", "Installed", "No Lua bindings", "plugins.installed.no_lua_bindings"),
		new("plugins", "Installed", "No diagnostics", "plugins.installed.no_diagnostics"),
		new("plugins", "Behaviour", "Enable plugins", "plugins.behaviour.enable_plugins"),
		new("plugins", "Behaviour", "Load community plugins", "plugins.behaviour.load_community_plugins"),
		new("plugins", "Behaviour", "Plugin directory", "plugins.behaviour.plugin_directory"),
		new("plugins", "Behaviour", "Update policy", "plugins.behaviour.update_policy"),
		new("remote-hosts", "Hosts", "This Computer", "remote-hosts.hosts.this_computer"),
		new("remote-hosts", "Hosts", "Add Remote Host…", "remote-hosts.hosts.add_remote_host"),
		new("remote-hosts", "Hosts", "No hosts", "remote-hosts.hosts.no_hosts"),
		new("remote-hosts", "Add Host", "Label", "remote-hosts.add-host.label"),
		new("remote-hosts", "Add Host", "Endpoints", "remote-hosts.add-host.endpoints"),
		new("remote-hosts", "SSH", "SSH agent", "remote-hosts.ssh.ssh_agent"),
		new("remote-hosts", "SSH", "SSH agent socket", "remote-hosts.ssh.ssh_agent_socket"),
		new("developer", "Diagnostics", "Log level", "developer.diagnostics.log_level"),
		new("developer", "Diagnostics", "API revision", "developer.diagnostics.api_revision"),
		new("developer", "Diagnostics", "Endpoint", "developer.diagnostics.endpoint"),
		new("developer", "Protocol", "Log control messages", "developer.protocol.log_control_messages"),
		new("developer", "Protocol", "Log raw VT stream", "developer.protocol.log_raw_vt_stream"),
		new("developer", "Protocol", "Filter rex1 APC sequences", "developer.protocol.filter_rex1_apc_sequences"),
		new("developer", "Protocol", "Snapshot decoder", "developer.protocol.snapshot_decoder"),
		new("developer", "Performance", "Show FPS overlay", "developer.performance.show_fps_overlay"),
		new("developer", "Performance", "Frame budget (ms)", "developer.performance.frame_budget_ms"),
		new("developer", "Experimental", "DevTools panel (F12)", "developer.experimental.devtools_panel_f12"),
		new("server", "Rex Server", "Connected to the Rex server on this computer", "server.rex-server.status", "运行状态 重启 停止"),
		new("server", "Rex Server", "Install Rex Server as a System Service", "server.rex-server.system_service", "系统服务 开机自启"),
		new("server", "Tailscale", "Sign in to Tailscale", "server.tailscale.sign_in", "远程 组网 登录"),
		new("server", "Server Version", "Installed", "server.server-version.installed", "版本"),
		new("server", "Server Version", "Works with this app", "server.server-version.compatibility", "兼容 API"),
		new("server", "Server Version", "Executable Path", "server.server-version.executable_path", "可执行文件路径 rex"),
		new("server", "Server Version", "Server Channel", "server.server-version.channel", "通道 Bundled"),
	];
}
