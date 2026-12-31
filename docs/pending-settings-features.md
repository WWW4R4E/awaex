# 已露出设置但功能尚未实现的项

这里记录设置页可见但仍未在运行时生效的项目，以及平台/底层能力限制。Quick Terminal 与 Terminal 已接入的项目不再列为待办。

## Quick Terminal（`interface.quick-terminal.*`）

位置：`src/awaex/Views/Settings/Pages/InterfaceAppSettings.awaui`

已接线：`Open Quick Terminal` 默认全局快捷键在“设置 → 快捷键 → App”统一编辑，热键 / 命令面板为同一入口：可见则收起，否则唤出（toggle）。Quick Terminal 窗口是一个**精简的主窗口**：拥有自己的 `RexAppService` / `MainViewModel` / `SessionController`（与 `AppComposition.Main` 平行，经 `Context.Provide` 注入页面），连同一个 Rex server，并固定使用一个标签为 `Quick Terminal` 的会话——首次连接时按标签查找，找不到才创建，重启后复用。窗口内容直接是 `TerminalWorkspace`（无标题栏），终端交互（选区、滚轮、鼠标上报、右键菜单、查找、撰写框、快捷键、输入法）与主窗口完全一致，设置变更通过 `SettingsBridge` 实时作用到它自己的控制器。收起只隐藏窗口（`Window.Hide()` / `BringToFront()`），会话、shell 与滚动缓冲原样保留。窗口为无边框浮窗（自绘可拖动标题条与缩放边）。支持主显示器或活动窗口所在显示器、边缘定位（改动后在下次唤出时重建窗口生效；Wayland 上固定到边缘时使用 layer-shell 面板）和失焦自动收起；全局热键经 `Platform.HotKeys` 注册（Wayland 走 portal），注册失败时快捷键仅在应用内生效。Remote Host 选择会回落到 This Computer。

平台差异：AwAUI 当前没有全局鼠标坐标查询接口，因此 `Display containing mouse` 暂以活动窗口所在显示器代替；Wayland compositor 不允许客户端指定坐标或全局置顶，边缘定位/Topmost 由 compositor 决定，可能无法生效。

| 设置 | 待实现行为 |
| --- | --- |
| `interface.quick-terminal.host` | `Remote Host…` 尚不支持；Quick Terminal 固定在主窗口当前连接的会话里。 |
| `interface.quick-terminal.hide_during_screen_sharing` | 屏幕共享时自动隐藏 |
| `interface.quick-terminal.toolbar` | 窗口已无标题栏，该设置暂无作用对象。 |
| 系统屏幕共享检测 | 没有跨平台 AwAUI API；终端帧采集不等同系统屏幕共享状态。 |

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

十项设置都已进入 `CommonSettings.TerminalOptions` 快照并由设置变更广播。运行时已消费生成标题偏好、图标 fallback 字体、平滑 scrollback 滚动和中键拖动滚动；中键未拖动时保留既有中键粘贴/终端鼠标行为。

位置：`src/awaex/Views/Settings/Pages/TerminalBehaviorSettings.awaui`、`src/awaex/Views/Settings/Pages/TerminalTypographySettings.awaui`

| 设置 ID | 配置键 | 待实现行为 |
| --- | --- | --- |
| `terminal.advanced.use_cleartype` | `terminal.use_cleartype` | 自绘终端启用 ClearType 亚像素抗锯齿；当前 AwAUI `TextStyle` 绘制入口没有 ClearType/亚像素开关。ClearType 本身为 Windows 特定行为。 |
| `terminal.advanced.cleartype_gamma` | `terminal.cleartype_gamma` | ClearType 伽马值；当前 glyph layout / canvas 绘制路径没有 gamma 校正参数。 |
| `terminal.advanced.cleartype_contrast` | `terminal.cleartype_contrast` | ClearType 对比度；当前 glyph layout / canvas 绘制路径没有 contrast 校正参数。 |
| `terminal.colors.bold_text_uses_bright_colors` | `terminal.bold_text_bright_colors` | VT engine 在颜色解析后只向 `TerminalCell` 输出 RGB 与 Bold，不保留 ANSI 16 色索引；canvas 无法可靠把粗体基础色映射到亮色。 |
| `terminal.cursor.force_style` | `terminal.cursor_force_style` | VT frame 只输出 cursor 位置、可见与闪烁状态，不输出程序通过 DECSCUSR 请求的光标形状；关闭强制覆盖时无法恢复程序样式。 |
| `terminal.cursor.hide_mouse_while_typing` | `terminal.hide_mouse_while_typing` | AwAUI 当前跨平台输入/平台服务契约没有隐藏并恢复系统指针的 API。 |

