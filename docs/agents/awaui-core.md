# AwAUI 核心硬规则（写任何 UI 前必读）

来源：`https://awaui.com/llms/rules.txt`，结合 awaex 项目（AwAUI 0.3.24 + Tailwind v4）整理。

## 14 条防幻觉硬规则

1. **只有 7 种运行时支持的内置元素**：`div`、`text`、`span`、`img`、`input`、`textarea`、`svg`（`<path>` 仅允许在 `<svg>` 内；`<canvas>` 和独立 `<path>` 会报 `AW4012`）。禁止输出 `<p>`、`<h1>`–`<h6>`、`<strong>`、`<header>`、`<main>`、`<section>`、`<ul>`、`<li>`、`<button>`、`<a>` 等 HTML 标签。
2. **`class` 与 `Class` 大小写严格区分**：内置元素用小写 `class="..."`；C# / `.awaui` 组件用 PascalCase `Class="..."`。
3. **不存在 `<LucideIcon>` 组件**：用 `<Icon Document="@LucideIcons.Plus" Size="16px" />`（来自 `AwAUI.UI` + `AwAUI.Icons.Lucide`）或 `<Svg Document="@LucideIcons.Sun" Class="..." />`。
4. **窗口构造使用 `WindowOptions`**（优先 `Run<MainPage>(args, w => ...)` 或 `CreateMainView()`）：禁止 `new Window { Width = ..., Height = ... }`。单窗口跨端应用可传 `w => { w.Title = "..."; w.Size = new Size(1240, 820); }`，或重写 `Application.CreateMainView()`（`Node?`）+ `ConfigureMainWindow(WindowOptions)`。仅在多窗口、托盘或自定义退出策略时切换 `Lifetime`（`DesktopApplicationLifetime` / `SingleViewApplicationLifetime`）。
5. **避免 Shadcn 与 Fluent 标签冲突**：每个应用只选一套主视觉栈；Shadcn 项目在 `.csproj` 中设置 `<AwAUIMarkupBuiltInNamespaces>none</AwAUIMarkupBuiltInNamespaces>`，使 `<Button>`、`<Slider>`、`<Calendar>`、`<Tabs>` 明确解析到 `AwAUI.Shadcn`。
6. **禁止 Avalonia XAML 与 Web/JS DOM API**：不要输出 `{Binding}`、`x:DataType`、`StackPanel.Orientation`、`StyledProperty`、`TopLevel.GetTopLevel`、`window`、`document` 或任意 DOM JS 互操作。AwAUI 是纯 C# 原生渲染（非 WebView 壳）；托管 ECharts、Monaco 等富 Web 组件时使用可选的 `AwAUI.WebView` 宿主并设置 `AutoFreezeOnOverlay = true`。
7. **响应式集合使用不可变更新**：修改 `State<List<T>>` 时用 `_items.Update(list => ...)` 或替换引用，不要原地 `list.Add(...)`。
8. **`@foreach` 必须带 `@key`**：渲染组件或交互行的循环必须提供稳定的 `@key="item.Id"`。
9. **共享基础枚举**：使用 `Side`、`Orientation`、`Direction` 时，在 `_Imports.awaui` 导入 `@using AwAUI.Controls.Primitives`。
10. **双向绑定与受控属性**：内置 `<input>` 支持 `@bind="_draft"`（`State<string>`）；Shadcn 组件提供 `Value`/`ValueChanged`、`Checked`/`CheckedChanged`、`Open`/`OpenChanged`、`Pressed`/`PressedChanged`，支持 `@bind-Value` 或显式回调。
11. **默认 NativeAOT / Trim 安全**：`.awaui` 经 Roslyn 源生成在编译期完成；避免 `System.Reflection` 和动态 `Type.GetType`，保证桌面与 HarmonyOS 的 `<PublishAot>true</PublishAot>` 正常工作。
12. **宿主与共享 UI 解耦**：共享 UI（`MyApp`）与平台宿主头（`MyApp.Desktop`、`MyApp.Browser`、`MyApp.Android`、`MyApp.iOS`、`MyApp.HarmonyOS`）分离。使用平台入口包（`AwAUI.Desktop.App` 等），在 `#if DEBUG` 通过 `.UseDevToolsPanel()`（桌面/浏览器）或 `.UseRemoteDevTools()`（移动/HarmonyOS）挂 DevTools；Release 默认 `AwAUI.Diagnostics.Enabled=false`，诊断代码自动裁剪。
13. **高性能零重建组件**：详见 `awaui-performance.md`。
14. **统一 `Platform` 与 `AwAUI.Media` API**：详见 `awaui-platform.md`。

## 官方按需抓取策略

不要盲目下载 `/llms-full.txt`（约 1,840 KB / 471K tokens），按任务加载：

- **始终先读**：`https://awaui.com/llms/rules.txt`
- **现代 SaaS / AI 应用（Shadcn + Tailwind v4）**：`rules.txt` + `quickstart.txt` + `shadcn.txt`
- **企业桌面 / DataGrid / MVVM（Fluent）**：`rules.txt` + `quickstart.txt` + `fluent.txt`
- **纯 C# code-first UI（`AwAUIUseMarkup=false`）**：`rules.txt` + `csharp.txt`
- **迁移现有 Avalonia 11/12**：`rules.txt` + `migration.txt`
- **迁移现有 WPF**：`https://awaui.com/llms-wpf.txt` 或 `/llms/wpf-migration.txt`
- **多窗口、Android/iOS/HarmonyOS（NativeAOT）、Browser WASM、OS 服务、`AwAUI.Media`、`AwAUI.WebView`**：`platforms.txt`
- **图表、Lucide 图标、自定义绘制、60fps 动画**：`visuals.txt`
- **单页原始 Markdown**：`https://awaui.com/docs/{slug}.md`（追加 `?locale=zh-CN` 获取中文；`/llms.txt`、`/llms-full.txt` 支持 `?locale=zh-CN` 与 `ETag`/`304`）
- **机器可读 JSON API**：`/api/v1/ai/packs`、`/api/v1/components?page=1&pageSize=100`、`/api/v1/components/{slug}`、`/api/v1/samples`、`/api/v1/docs/search?q=...`

## 验证闭环

```sh
awaui check src/awaex        # .awaui 标记与 CSS 快速诊断
dotnet build awaex.slnx      # 编译 Roslyn 生成的组件
dotnet test awaex.slnx       # 运行 AwAUI.Headless UI 交互测试
dotnet run --project src/awaex.Desktop -- --devtools   # 桌面启动 + F12 DevTools
```
