# awaex Agent Rules

> 本文件只保留项目级基本约束与按需加载索引。AwAUI 的框架细节、API 速查、性能与平台能力按任务加载 `docs/agents/` 下对应分块，不要凭记忆猜测 API。

## 项目概览

- **awaex**：基于 AwAUI 0.3.24 + .NET 11 的 Rex 桌面终端客户端（Windows / macOS / Linux），支持多窗口、多会话、分屏与浮动面板、scrollback 查找、Kitty 图形、系统通知与托盘、可搜索设置窗口。
- **共享 UI 核心**：`src/awaex/`（`.awaui` + C#），平台宿主在 `src/awaex.Desktop/` 等；样式入口为 `src/awaex/Styles/app.css`（`@import "tailwindcss"` + `@theme inline` 语义色令牌）。
- **样式体系**：Tailwind v4 工具类优先；详见 `docs/agents/awaui-tailwind.md`。

## 基本约束

1. **先读再改**：修改前先查看同目录/相关文件既有写法，保持命名、结构、风格一致；只改任务范围内文件，不擅自重构无关代码，不覆盖用户未提交的改动。
2. **Tailwind-first，禁止手写组件 CSS**：组件自身的样式一律用 Tailwind 工具类，颜色使用 `@theme inline` 语义令牌（如 `bg-background`、`text-foreground`、`border-border`）；不得在 `app.css` 为单个组件新增 `.awaui` 对应的选择器。**例外：横切规则保留在 `app.css` 用 `[data-awaex-*]` 后代选择器**——根节点设置要命中全部分屏 / 侧栏 / 设置页元素的规则（缩放、内边距、高亮等），以及 `.awaex-set-*` 这类被多页分发渲染的共享 hook；不要把它们改写成 `in-data-[...]:` 变体类（曾导致分屏内边距静默失效）。划分标准见 `docs/agents/awaui-tailwind.md`。
3. **复用优先**：写新界面前先查已有 `.awaui` 组件和工具类；重复出现的样式组合必须抽成可复用组件（组件内部组合 Tailwind 类并透传 `Class`），禁止在多处复制粘贴长串类名。
4. **按需加载，不猜 API**：涉及 AwAUI 标记语法、组件、响应式状态、性能、平台/OS 能力时，先按下表加载对应分块；仍不确定时查官方文档（见 `docs/agents/awaui-core.md` 的抓取策略），不要臆造 WPF / WinForms / MAUI / Avalonia / DOM API。
5. **NativeAOT 安全**：避免 `System.Reflection` 与动态 `Type.GetType`；发布链路使用 NativeAOT。
6. **注释约束（中文 + 少而精）**：awaex 是桌面应用，没有外部 API 消费者，且未开启 `GenerateDocumentationFile`；禁止堆砌 `/// <summary>` XML 文档注释。
   - **新写注释一律用中文 `//`**，一到两行，简洁自然，不逐字翻译英文。
   - **只写"为什么"**：设计约束、平台/协议行为、设置键语义、开关依赖、边界条件、跨模块接缝。复述类型名/方法名/常量名的注释直接不写。
   - **不新增 `<summary>`**：仅 `src/awaex/App/Contracts.cs` 与 `src/awaex/Protocol/` 中确实面向跨模块契约的类型/事件可保留既有 `<summary>`；其余源码禁止添加，清理时按「复述型删、实质型降级为中文 `//`」处理。
   - **既有中文 `//` 注释原样保留**，不要顺手重排或改写未涉及代码的注释。
7. **验证闭环**：完成改动后按需运行 `awaui check src/awaex`、`dotnet build awaex.slnx`、`dotnet test awaex.slnx`；不要留下编译告警或失败断言。
8. **缩放单位（px / rem）**：根字号被「界面缩放」改写为 `16px × 系数`，所以 rem 类写法（`p-4`、`text-sm`、`0.75rem`）已经自带一次缩放。
   - **禁止再给 rem 乘缩放**：不要写 `calc(0.75rem * var(--awaex-ui-scale))`，那是平方缩放；需要手动缩放时用 px 作基数：`calc(12px * var(--awaex-ui-scale, 1))`。
   - **新写组件**：尺寸、间距、字号用 Tailwind 间距类 / 字号类（rem），只有发丝线与系统标准尺寸（如标题栏按钮 `46×36`）写死 px。
   - **禁止任意值 px 代替刻度类**：`w-[26px]`、`p-[8px]` 这类写法不随界面缩放，除发丝线（`1px` / `2px`）与系统标准尺寸外一律写刻度类（`w-12`、`p-2`）；刻度上没有的数值取就近的半档（`10px` → `2.5`，`14px` → `3.5`）。
   - **改到哪个组件就统一哪个组件**：不单独做全量替换，但每次修改组件时把该组件内的任意值 px 类一并换成刻度类，同一组件内文字与容器要么都随缩放、要么都不随。细则见 `docs/agents/awaui-tailwind.md`。

## 按需加载索引

| 什么时候读                                               | 分块文件                           | 内容                                                       |
| -------------------------------------------------------- | ---------------------------------- | ---------------------------------------------------------- |
| 写任何 `.awaui` / C# UI 前（强制）                       | `docs/agents/awaui-core.md`        | 14 条防幻觉硬规则、官方按需抓取策略、验证命令              |
| 写样式、调主题、抽公共组件时                             | `docs/agents/awaui-tailwind.md`    | Tailwind 约束、语义令牌、组件复用规范                      |
| 改响应式状态、列表、动画、滚动、高频更新时               | `docs/agents/awaui-performance.md` | 零重建组件、PropsEqual、虚拟化、文本/图片/MVVM             |
| 用剪贴板、文件选择、托盘、通知、菜单、音视频等 OS 能力时 | `docs/agents/awaui-platform.md`    | `Platform` / `AwAUI.Media` 速查表                          |
| 新建项目/宿主、配置 `.csproj`、写首个组件时              | `docs/agents/awaui-starter.md`     | 技术栈选择、`.csproj`、`_Imports.awaui`、`Program.cs` 蓝图 |
| 查找具体控件用法时                                       | `docs/agents/awaui-components.md`  | 51 个组件族速查与示例                                      |

## 测试约束（必须遵守）

> 本项目测试要少而精，禁止为了“覆盖率”堆砌过渡测试。违反以下约束的测试 PR/改动应被删除或精简。

1. **配置类改动不新增测试**：调整 `settings-visibility.json`、翻译表、CSS、图标或纯展示文案时，只同步修改已有断言，不新增测试文件/测试用例。
2. **每个功能最多 1–2 个测试**：只在「纯核心逻辑」与「关键用户入口接线」各留一个高价值用例；不要做矩阵式 `[Theory]` 穷举、分支覆盖、HTTP 状态码/缓存头/重试/校验细节的逐项测试。
3. **不写实现细节断言**：避免把字形数量、DOM 层级、内部缓存键、具体 HTTP header 或临时实现细节写死在断言里；这类测试只会制造维护负担。
4. **不为测试过度改造生产代码**：不要为了可测性给生产代码塞一堆 `Func<HttpClient>` / `Clock` / 工厂注入钩子，除非该能力本身就是产品需求。
5. **优先跑现有套件验证回归**：`dotnet build` + `dotnet test` 通过即可；能用一次手工操作验证的行为，就不必再写测试。新增测试文件控制在 ~60 行以内。
