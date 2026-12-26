# Tailwind 样式与组件复用规范（awaex）

> `src/awaex/Styles/app.css` 通过 `AwAUITailwindStylesheet` 接入 AwAUI.Tailwind，以 `@import "tailwindcss"` 引入 Tailwind v4，并用 `@theme inline` 将语义色映射到主题变量。样式默认用工具类表达，不再手写 CSS 规则。

## 硬约束

1. **禁止新增手写 CSS 选择器**：不得在 `app.css` 中添加 `.awaex-xxx { ... }` 之类的样式规则、嵌套选择器或全局覆盖。允许存在的内容仅限：
   - `@import "tailwindcss";`
   - `@theme inline` 语义令牌映射（新增语义色只能在此处登记，并同步到主题变量）
   - 极少数 Tailwind 确实无法表达、且已论证的全局根布局/base 规则
2. **工具类优先**：布局用 `flex` / `grid` / `items-center` / `justify-between` / `gap-*`，间距用 `p-*` / `px-*` / `py-*` / `m-*`，尺寸用 `w-*` / `h-*` / `min-h-*` / `flex-1`，圆角与描边用 `rounded-*` / `border` / `border-*`，文字用 `text-*` / `font-*` / `truncate`。
3. **颜色只用语义令牌**：`bg-background`、`text-foreground`、`bg-card`、`text-card-foreground`、`bg-popover`、`bg-primary`、`text-primary-foreground`、`bg-secondary`、`bg-muted`、`text-muted-foreground`、`bg-accent`、`bg-destructive`、`border-border`、`border-input`、`ring-ring`。不要硬编码色值，也不要在组件里写 `style="background: ..."` 复刻主题色。
4. **内置元素 `class`，组件 `Class`**：`<div class="...">`、`<text class="...">`、`<span class="...">`；`<Card Class="...">`、`<Button Class="...">`。条件类名用静态类组合或 `ClassValue.Cx`，不要拼接插值 `style="..."`；只有运行时连续数值（坐标、尺寸、进度）才允许 `style`。
5. **复用优先，禁止复制粘贴长类名**：多处出现相同样式组合时，抽成可复用 `.awaui` 组件或在组件内定义一次基类常量并透传 `Class`；调用方只传差异类。先查 `src/awaex/UI/`、`src/awaex/Settings/Pages/` 下已有组件再动手写新 UI。
6. **保持 StyleSharing 友好**：重复列表行避免逐行 `style="..."`、`id`、`position: relative`、`opacity < 1`、`transform`；条件样式用静态类切换。需要条件类时用 `ClassValue.Cx` 而非运行时字符串拼接。
7. **合成与滚动**：非叶子容器优先 `rgba(...)` 而非 `opacity < 1`（避免离屏 `PushLayer`）；动画前声明 `will-change: transform`；避免在重型滚动视图上滥用 `backdrop-filter` 和 `position: sticky`；指针拖拽调用 `element.SetPointerCapture(e.PointerId)`。
8. **缩放单位（px / rem）**：`CommonSettings.Apply` 把根字号写成 `calc(16px * var(--awaex-ui-scale, 1))`（界面缩放 × Boomer 模式），而 Tailwind 的间距与字号都是 rem（`--spacing: 0.25rem`），所以 **rem 类写法已经自带一次缩放**。
   - **禁止给 rem 再乘缩放**：`calc(0.75rem * var(--awaex-ui-scale, 1))` 会缩放两次（应用菜单曾因此调到 2 倍时实际放大 4 倍）。需要手动缩放的值一律以 px 为基数：`calc(12px * var(--awaex-ui-scale, 1))`；`app.css` 里的缩放规则已是这种写法。
   - **同一个组件只能选一种基准**：要么文字和容器都用 rem 类（`text-sm` + `h-9`），要么都用 px 并各自乘缩放系数。混用会导致缩放时文字变大而容器不变。
   - **用 px 的情况只有两种**：发丝线（`1px` / `2px`）和系统标准尺寸（标题栏按钮 `46×36` 等）。
   - **禁止任意值 px 代替刻度类**：`w-[26px]`、`p-[8px]` 这类写法不随界面缩放，除发丝线（`1px` / `2px`）与系统标准尺寸外一律写刻度类（`w-12`、`p-2`）；刻度上没有的数值取就近的半档（`10px` → `2.5`，`14px` → `3.5`）。`text-[11px]` 同理换 `text-xs`，`rounded-[Npx]` 换 `rounded-xs/sm/md/lg/xl`（2/4/6/8/12px），圆角等非刻度值若视觉必需可保留任意值并写明原因。
   - **改到哪个组件就统一哪个组件**：不单独做全量替换，但每次修改组件时把该组件内的任意值 px 类一并换成刻度类，同一组件内文字与容器要么都随缩放、要么都不随。整件组件的选择（要么改完要么不改）比半换好，避免文字已缩放而容器仍写死。
   - **常用换算**：`4px→1`、`6px→1.5`、`8px→2`、`10px→2.5`、`12px→3`、`14px→3.5`、`16px→4`、`18px→4.5`、`20px→5`、`24px→6`（任意值 `Npx / 4` 即刻度数；没有整数档就写半档，如 `10px→2.5`、`26px→6.5`、`54px→13.5`）。

## 横切规则 vs 组件样式（已踩坑，务必按此划分）

判断标准只有一条：**这条规则要命中的元素，是在一个组件里渲染，还是分散在多条渲染路径里。**

- **组件自身的静态样式**（菜单、查找条、欢迎页、标题栏按钮、ColorPicker 部件）：写在该 `.awaui` 的工具类上，用 `[&_input]:`、`[&>*]:`、`[&+.x]:`、`hover:[&>.x]:`、`[&_[part=swatch]]:` 等变体表达后代关系。一切浮在内容之上的表面都从 `PopupSurface` 取材质，不要在组件里手写底色、模糊、阴影：菜单（应用菜单、右键菜单）用 `@PopupSurface.MenuClass`，对话框 / 命令面板等浮层用 `@PopupSurface.SurfaceClass`，查找条、错误横幅这类贴内容的窄条用 `@PopupSurface.BarClass`（圆角自定）。菜单与浮层是两套独立配色，禁止写 `var(--awaex-popover-bg, var(--awaex-menu-bg, …))` 这类互相兜底。
  浮层底色的链路只有三跳：`CommonSettings.Apply` 按设置的透明度算出 `rgba()` 写到根节点变量（`--awaex-menu-bg` / `--awaex-popover-bg`，曲线见 `CommonSettings.SurfaceCurve`）→ `PopupSurface` 用 `bg-[var(--…)]` 读它 → 各组件取 `PopupSurface` 预设。不要为这两个变量另造 `@theme` 令牌或在别处直接读它们。
- **横切规则**（根节点上的设置要命中全部同类元素）：**保留在 `app.css`，用 `[data-awaex-*]` 后代选择器**，不要改写成 `in-data-[...]:` 变体类。包括：
  - `CommonSettings.Apply` 写在根上的设置：UI 缩放字号、分屏内边距 / 暗化 / 高亮 / 浮动角标 / 查找条位置、侧栏字号、光标轨迹、Boomer 圆角、主题背景。
  - 设置页共享控件 `.awaex-set-*`（行聚焦、控件宽度、步进器、操作区），这些 hook 被十几个页面分发渲染。
  - 侧栏图标色 `[data-awaex-tab-icon-color]`。

原因：后代选择器是"一处命中全部"，新增渲染路径自动生效；改成变体类后，每条渲染路径（含 C# 拼接的 class，如 `MainPage.PaneClass()`）都得记得带类，漏一处就是一个设置项静默失效——分屏内边距就这样丢过一次。

`app.css` 里只允许出现：`@import` / `@theme inline`（含 `status-*`、`overlay` 等语义令牌）/ 根布局、`@keyframes`、上述横切规则（含 `.awaex-set-*` 度量与缩放）、内置控件弹出层 `.aw-color-picker-content`。新增横切规则前先确认它确实跨多个组件或渲染路径，否则写成组件工具类。

核对样式是否真的生效：编译后用 UTF-16 在 `src/awaex/bin/Debug/net11.0/awaex.dll` 内搜索选择器片段，工具类与 `app.css` 规则都内嵌在程序集里；`awaui check` 只报它认定为工具类的失败项。

AwAUI.Tailwind 变体的实际能力（供写组件样式时参考）：`in-data-[x=y]:`、`in-[[data-a='A_B']_.c:not(.d)]:`、`[&::after]:`、`[&_input]:`、`[&>*]:` 均可正确生成；`in-*` 后面不能再叠任意变体。DeepWiki（`AwAUI/AwAUI`）对变体能力的描述偏保守，以生成结果为准。

## AwAUI.Tailwind 编译器要点（已验证）

- 任意值用 `_` 表示空格，**不要手写反斜杠转义**：`max-w-[calc(100%_-_48px)]`、`w-[70%]`、`bg-[#7f7f7f]/9`、`shadow-[0_18px_48px_rgba(0,_0,_0,_0.45)]`；编译器会自行生成合法 CSS 选择器，手写 `\(` / `\%` 会把反斜杠泄漏进 CSS 值。
- 支持变体与任意变体：`hover:`、`active:`、`focus:`、`first:`、`last:`、`[&>*]:h-full`、`[scrollbar-width:thin]`；字体族等在 `@theme inline` 登记（如 `--font-segoe`）后用 `font-segoe`，不要在任意值里写带引号的 `font-family`（会破坏标记解析）。
- 覆盖基础工具类时，用 **尾部 `!`**（如 `hidden!`、`border-primary!`、`flex-[0_0_auto]!`）：Tailwind 按生成样式表中的顺序而非 `class` 属性顺序决胜；动态设置规则仍可覆盖普通工具类，但加 `!` 的工具类会压过普通动态规则，因此只对确需覆盖同元素基础类的变体使用。
- 未知工具类会产生 `AW5002` 警告；把警告当错误处理。

## 语义 hook class（零 CSS 规则）

`app.css` 中保留的 `[data-awaex-*]` 横切规则、`ThemePalette` 主题调色板、搜索索引（`SettingsSearchCatalog`）与查找测试仍依赖少量语义标记类，如 `awaex-set-row`、`awaex-set-label`、`awaex-set-section-title`、`awaex-set-value`、`awaex-terminal-pane-focused`、`awaex-topbar-tab`。这些类同时是横切规则的锚点（如 `.awaex-set-*` 的度量与字号规则），重构时不要删除，也不要在组件里再额外添加同名静态样式；没有 CSS 规则的纯锚点类不要给它补样式。状态圆点用语义令牌（`bg-status-done/error/working/idle`，由 `ThemePalette.Apply` 写入 `--status-*` 跟随主题），不要手写十六进制。

## 可复用组件约定

- 已提供 Tailwind 组合组件，优先使用而不是复制长类名：
  - `src/awaex/Settings/Pages/_Shared/SettingsRow.awaui`：`Label` + `Children` + `Class`/`ControlClass` + `@attributes` 透传 `data-setting-id` 等属性。
  - `src/awaex/Settings/Pages/_Shared/SettingsSection.awaui`：`Title` + `Children` + `Footer`。
  - `src/awaex/Settings/Pages/_Shared/SettingsValue.awaui`：只读数值/路径文本。
  - `src/awaex/Settings/Pages/SettingsStackedRow.awaui`：标签 + 说明行（`Label`/`Hint`/`Leading`/`Children`/`LabelClass`/`LeadingClass`/`ControlClass`）。
  - `src/awaex/Settings/Pages/SettingsGroup.awaui`：只有标题不套分组框的二级分区。
  - `src/awaex/Settings/Pages/SettingsHint.awaui` / `SettingsActions.awaui`：弱化提示与按钮操作区。
  - `src/awaex/Settings/Pages/SettingsAction.awaui`：行内文字操作（Revert / Unbind / Reset）。
  - `src/awaex/Settings/Pages/SettingsStepper.awaui`：离散数值步进器（`UpId`/`DownId`/`OnStepUp`/`OnStepDown`）。
  - `src/awaex/Settings/Pages/SettingsChoiceCard.awaui` / `SettingsCardStrip.awaui` / `SettingsSwatch.awaui` / `ThemePreviewCard.awaui`：可选卡片、横向卡片条、色块预览、主题缩略图。
- 新组件放在 `src/awaex/` 下对应功能目录（如 `UI/`、`Windowing/`、`Settings/Pages/`），命名与既有 `.awaui` 文件一致；自身组合 Tailwind 工具类表达基础外观，暴露 `Class` 参数与 `[CaptureUnmatchedAttributes] AttributeDictionary? Rest` 供调用方追加/透传差异样式。
- 组件只做展示与交互，业务状态由父级通过参数与回调传入；保持 `{ get; set; }` 可变属性，避免 `{ get; init; }` 触发整棵子树卸载重建（见 `awaui-performance.md`）。
- 新增主题令牌时，先确认现有 `@theme inline` 与运行时主题变量（`ThemePalette`）是否已经覆盖，不重复造色。

## 检查清单

- [ ] 没有新增自定义 CSS 选择器或内联主题色
- [ ] 复用了已有组件与语义令牌
- [ ] 重复样式已抽成组件，没有跨文件复制长串工具类
- [ ] `class` / `Class` 大小写正确，条件样式不用插值 `style`
- [ ] 没有出现 `rem * var(--awaex-ui-scale)`；新组件的尺寸 / 间距 / 字号用 rem 类
- [ ] 设置页刷新终端选项用 `SettingsBridge.ApplyTerminalOptionsFromSettings()`，不手写 `ApplyTerminalOptions?.Invoke(ReadTerminalOptions())`
- [ ] `awaui check src/awaex` 无样式诊断错误
