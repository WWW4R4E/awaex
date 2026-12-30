# 已露出设置但功能尚未实现的项

这些设置行已在设置窗口可见并可持久化，但对应功能尚未在 awaex 中接线；本次只把设置露出，功能待后续实现。

## Quick Terminal（`interface.quick-terminal.*`）

位置：`src/awaex/Views/Settings/Pages/InterfaceAppSettings.awaui`

| 设置 | 待实现行为 |
| --- | --- |
| `interface.quick-terminal.shortcut` | 全局快捷键唤出 / 隐藏快速终端（`Win+\`` 与 `interface.quick_terminal_shortcut_extra`） |
| `interface.quick-terminal.host` | 快速终端连接的主机（This Computer / Remote Host…） |
| `interface.quick-terminal.open_on` | 唤出位置：鼠标所在显示器 / 主显示器 / 活动窗口 |
| `interface.quick-terminal.pin_to` | 固定到屏幕边缘（Off / Top / Bottom / Left / Right） |
| `interface.quick-terminal.toolbar` | 快速终端工具栏显隐（Hidden / Visible / Auto） |
| `interface.quick-terminal.close_when_focus_is_lost` | 失焦后自动关闭 |
| `interface.quick-terminal.hide_during_screen_sharing` | 屏幕共享时自动隐藏 |

## Remote Hosts · SSH agent（`remote-hosts.ssh.*`）

位置：`src/awaex/Views/Settings/Pages/RemoteHostsSettings.awaui`

| 设置 | 待实现行为 |
| --- | --- |
| `remote-hosts.ssh.ssh_agent` | SSH agent 来源（System / None / Custom） |
| `remote-hosts.ssh.ssh_agent_socket` | 自定义 SSH agent socket 路径 |

## Notifications · 旧版兼容行（`notifications.*`）

位置：`src/awaex/Views/Settings/Pages/NotificationsSettings.awaui`

| 设置 | 待实现/整理行为 |
| --- | --- |
| `notifications.general.enable_notifications` | 旧总开关（默认开），运行时仍参与 toast / 系统通知判定；考虑与现有分区合并 |
| `notifications.delivery.sound` | 旧总音效开关，与四个状态音效下拉联动；考虑移除旧行 |
| `notifications.events.hints` / `notifications.delivery.hints` | 说明文案，按是否展示提示决定是否保留 |

## Themes · 主题编辑器（`themes.light-mode.*` / `themes.dark-mode-active.*`）

位置：`src/awaex/Views/Settings/Pages/ThemesSettings.awaui`

四个图标按钮（Open / Add × Light / Dark Mode）已露出，目前 `OnLightOpen` / `OnLightAdd` / `OnDarkOpen` / `OnDarkAdd` 只是选中内置主题卡片的占位实现，主题编辑器与自定义主题新增尚未实现。

## Terminal · 已露出但尚未接线的设置

以下设置行已可见并持久化到 `SettingsStore`，但运行时（终端渲染 `GhosttyTerminalCanvas`、标题解析、滚轮与交互控制器）尚无任何消费方；接线时统一经 `CommonSettings.TerminalOptions.ReadTerminalOptions()` → `SettingsBridge.ApplyTerminalOptionsFromSettings()` → `ITerminalCanvas.SetAppearance()` 传递。

位置：`src/awaex/Views/Settings/Pages/TerminalBehaviorSettings.awaui`、`src/awaex/Views/Settings/Pages/TerminalTypographySettings.awaui`

| 设置 ID | 配置键 | 待实现行为 |
| --- | --- | --- |
| `terminal.titles.prefer_generated_titles` | `terminal.prefer_generated_titles` | 优先使用服务端生成的会话/窗口标题，而不是 shell 进程标题 |
| `terminal.advanced.icon_fallback_font` | `terminal.icon_fallback_font` | 终端 Nerd Font / 图标字形的回退字体（Default / Segoe UI Emoji / Noto Color Emoji） |
| `terminal.advanced.use_cleartype` | `terminal.use_cleartype` | 自绘终端启用 ClearType 亚像素抗锯齿 |
| `terminal.advanced.cleartype_gamma` | `terminal.cleartype_gamma` | ClearType 伽马值，传给渲染器字重/笔画校正 |
| `terminal.advanced.cleartype_contrast` | `terminal.cleartype_contrast` | ClearType 对比度，传给渲染器字重/笔画校正 |
| `terminal.colors.bold_text_uses_bright_colors` | `terminal.bold_text_bright_colors` | Off / On / Auto：粗体文本是否映射为 ANSI 亮色 |
| `terminal.cursor.force_style` | `terminal.cursor_force_style` | 强制覆盖程序设置的 DECSCUSR 光标样式，始终使用 `terminal.cursor_style` |
| `terminal.cursor.hide_mouse_while_typing` | `terminal.hide_mouse_while_typing` | 向终端输入时隐藏系统鼠标指针，移动或交互时恢复 |
| `terminal.scrolling.smooth_scrolling` | `terminal.smooth_scrolling` | 滚轮滚动 scrollback 时使用平滑动画而非逐行跳变 |
| `terminal.scrolling.scroll_with_wheel_click` | `terminal.scroll_with_wheel_click` | 按住滚轮中键拖拽时进入 scrollback 滚动模式 |

