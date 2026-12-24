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
5. **复用优先，禁止复制粘贴长类名**：多处出现相同样式组合时，抽成可复用 `.awaui` 组件或在组件内定义一次基类常量并透传 `Class`；调用方只传差异类。先查 `src/awaex/Pages/`、`src/awaex/Settings/Pages/` 下已有组件再动手写新 UI。
6. **保持 StyleSharing 友好**：重复列表行避免逐行 `style="..."`、`id`、`position: relative`、`opacity < 1`、`transform`；条件样式用静态类切换。需要条件类时用 `ClassValue.Cx` 而非运行时字符串拼接。
7. **合成与滚动**：非叶子容器优先 `rgba(...)` 而非 `opacity < 1`（避免离屏 `PushLayer`）；动画前声明 `will-change: transform`；避免在重型滚动视图上滥用 `backdrop-filter` 和 `position: sticky`；指针拖拽调用 `element.SetPointerCapture(e.PointerId)`。

## AwAUI.Tailwind 编译器要点（已验证）

- 任意值用 `_` 表示空格，**不要手写反斜杠转义**：`max-w-[calc(100%_-_48px)]`、`w-[70%]`、`bg-[#7f7f7f]/9`、`shadow-[0_18px_48px_rgba(0,_0,_0,_0.45)]`；编译器会自行生成合法 CSS 选择器，手写 `\(` / `\%` 会把反斜杠泄漏进 CSS 值。
- 支持变体与任意变体：`hover:`、`active:`、`focus:`、`first:`、`last:`、`[&>*]:h-full`、`[scrollbar-width:thin]`；字体族等在 `@theme inline` 登记（如 `--font-segoe`）后用 `font-segoe`，不要在任意值里写带引号的 `font-family`（会破坏标记解析）。
- 覆盖基础工具类时，用 **尾部 `!`**（如 `hidden!`、`border-primary!`、`flex-[0_0_auto]!`）：Tailwind 按生成样式表中的顺序而非 `class` 属性顺序决胜；动态设置规则仍可覆盖普通工具类，但加 `!` 的工具类会压过普通动态规则，因此只对确需覆盖同元素基础类的变体使用。
- 未知工具类会产生 `AW5002` 警告；把警告当错误处理。

## 语义 hook class（零 CSS 规则）

`app.css` 中保留的 `[data-awaex-*]` 动态规则、`ThemePalette` 主题调色板、搜索索引（`SettingsSearchCatalog`）与查找测试依赖少量语义标记类，如 `awaex-set-row`、`awaex-set-label`、`awaex-set-section-title`、`awaex-set-value`、`awaex-terminal-pane-focused`、`awaex-topbar-tab`。它们**没有对应的静态 CSS 规则**，只作为属性/结构锚点与 Tailwind 工具类共存；重构时不要删除这些标记，也不要在 `app.css` 为它们重新添加静态样式。

## 可复用组件约定

- 已提供 Tailwind 组合组件，优先使用而不是复制长类名：
  - `src/awaex/Settings/Pages/SettingsRow.awaui`：`Label` + `Children` + `Class`/`ControlClass` + `@attributes` 透传 `data-setting-id` 等属性。
  - `src/awaex/Settings/Pages/SettingsSection.awaui`：`Title` + `Children` + `Footer`。
  - `src/awaex/Settings/Pages/SettingsValue.awaui`：只读数值/路径文本。
- 新组件放在 `src/awaex/` 下对应功能目录（如 `Pages/`、`Settings/Pages/`），命名与既有 `.awaui` 文件一致；自身组合 Tailwind 工具类表达基础外观，暴露 `Class` 参数与 `[CaptureUnmatchedAttributes] AttributeDictionary? Rest` 供调用方追加/透传差异样式。
- 组件只做展示与交互，业务状态由父级通过参数与回调传入；保持 `{ get; set; }` 可变属性，避免 `{ get; init; }` 触发整棵子树卸载重建（见 `awaui-performance.md`）。
- 新增主题令牌时，先确认现有 `@theme inline` 与运行时主题变量（`ThemePalette`）是否已经覆盖，不重复造色。

## 检查清单

- [ ] 没有新增自定义 CSS 选择器或内联主题色
- [ ] 复用了已有组件与语义令牌
- [ ] 重复样式已抽成组件，没有跨文件复制长串工具类
- [ ] `class` / `Class` 大小写正确，条件样式不用插值 `style`
- [ ] `awaui check src/awaex` 无样式诊断错误
