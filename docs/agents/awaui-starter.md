# AwAUI 项目启动蓝图（新建项目 / 宿主时加载）

## 1. 选择技术栈

- **现代应用 / SaaS / AI UI（推荐，awaex 采用）**：`AwAUI.Desktop.App` + `AwAUI.Markup` + `AwAUI.Shadcn` + `AwAUI.Tailwind` + `AwAUI.Icons.Lucide`（可选 `AwAUI.Charts`）。在 `.csproj` 设置 `<AwAUIMarkupBuiltInNamespaces>none</AwAUIMarkupBuiltInNamespaces>`，在 builder 上调用 `.UseShadcnTheme()`。
- **经典桌面 / DataGrid / Avalonia 风格 MVVM**：`AwAUI.Desktop.App`（含 `AwAUI.Controls` + 默认 Fluent 主题）+ `AwAUI.Controls.DataGrid` + `AwAUI.Mvvm`。
- **纯 C# code-first UI（无 `.awaui`）**：`<AwAUIUseMarkup>false</AwAUIUseMarkup>`，重写 `Component.Build()` 构造 `Node` 树（见 `https://awaui.com/docs/csharp/code-first-ui.md`）。
- **跨端多宿主（`awaui-cross`）**：`awaui new MyApp -t awaui-cross --platforms desktop,browser,ios,android,harmony --ui shadcn`。
- **跨栈通用资源**：`AwAUI.Charts`、`AwAUI.Icons.Lucide`、`AwAUI.Controls.Primitives`、可选 `AwAUI.WebView`（ECharts / Monaco）。

## 2. `.csproj` + `_Imports.awaui`（Shadcn + Tailwind，AwAUI 0.3.20）

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>WinExe</OutputType>
    <TargetFramework>net11.0</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>disable</ImplicitUsings>
    <RootNamespace>MyApp</RootNamespace>
    <AwAUIMarkupBuiltInNamespaces>none</AwAUIMarkupBuiltInNamespaces>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="AwAUI.Desktop.App" Version="0.3.20" />
    <PackageReference Include="AwAUI.Markup" Version="0.3.20" />
    <PackageReference Include="AwAUI.Shadcn" Version="0.3.20" />
    <PackageReference Include="AwAUI.Tailwind" Version="0.3.20" />
    <PackageReference Include="AwAUI.Icons.Lucide" Version="0.3.20" />
    <PackageReference Include="AwAUI.DevTools" Version="0.3.20" Condition="'$(Configuration)' == 'Debug'" />
  </ItemGroup>
  <ItemGroup>
    <AwAUITailwindStylesheet Include="Styles/app.css" />
  </ItemGroup>
</Project>
```

`Styles/app.css` 只需 Tailwind 入口与语义令牌，不写自定义选择器：

```css
@import "tailwindcss";

@theme inline {
  --color-background: var(--background);
  --color-foreground: var(--foreground);
  --color-card: var(--card);
  --color-card-foreground: var(--card-foreground);
  --color-primary: var(--primary);
  --color-primary-foreground: var(--primary-foreground);
  --color-secondary: var(--secondary);
  --color-muted: var(--muted);
  --color-muted-foreground: var(--muted-foreground);
  --color-accent: var(--accent);
  --color-destructive: var(--destructive);
  --color-border: var(--border);
  --color-input: var(--input);
  --color-ring: var(--ring);
}
```

`_Imports.awaui`：

```razor
@using AwAUI.Controls.Primitives
@using AwAUI.Shadcn
@using AwAUI.Icons.Lucide
@using AwAUI.UI
@using AwAUI.Svg
```

## 3. `Program.cs` 与跨平台 `Application`

```csharp
using AwAUI;
using AwAUI.Desktop;
using AwAUI.Platform;
using AwAUI.Shadcn;
using AwAUI.UI;

return AwAppBuilder.Create()
    .UseShadcnTheme()
#if DEBUG
    .UseDevToolsPanel()
#endif
    .Run<MyApplication>(args);

public sealed class MyApplication : Application
{
    protected override Node? CreateMainView() => new App();

    protected override void ConfigureMainWindow(WindowOptions options)
    {
        options.Title = "My AwAUI Product";
        options.Size = new Size(1240, 820);
    }
}
```

## 4. 单文件 `.awaui` 组件示例（纯 Tailwind 工具类）

```razor
@using System
@using System.Collections.Generic
@using AwAUI.Shadcn
@using AwAUI.Icons.Lucide
@using AwAUI.UI

<div class="flex h-full flex-col gap-6 bg-background p-8 text-foreground">
    <div class="flex items-center justify-between">
        <text class="text-2xl font-semibold">@_title</text>
        <Badge Variant="BadgeVariant.Secondary">Total: @_items.Count</Badge>
    </div>
    <Card Class="max-w-lg">
        <CardHeader>
            <CardTitle>Quick Task</CardTitle>
            <CardDescription>Pure C# reactive [State] + Tailwind v4 + NativeAOT</CardDescription>
        </CardHeader>
        <CardContent Class="flex flex-col gap-4">
            <Input Value="@_draft" ValueChanged="OnDraftChanged" Placeholder="Enter task title..." />
            <div class="flex items-center gap-2">
                <Button Variant="ButtonVariant.Default" @onclick="AddTask">
                    <Icon Document="@LucideIcons.Plus" Size="16px" /> Add Task
                </Button>
                <Button Variant="ButtonVariant.Outline" @onclick="ClearAll">Clear</Button>
            </div>
            <div class="flex flex-col gap-2">
                @foreach (var item in _items)
                {
                    <div @key="item.Id" class="flex items-center justify-between rounded-md border border-border px-3 py-2">
                        <text class="text-sm">@item.Title</text>
                    </div>
                }
            </div>
        </CardContent>
    </Card>
</div>

@code {
    sealed record TaskItem(Guid Id, string Title);

    [State] string _title = "AwAUI Workspace";
    [State] string _draft = string.Empty;
    [State] IReadOnlyList<TaskItem> _items = [];

    void OnDraftChanged(string? value) => _draft = value ?? string.Empty;

    void AddTask()
    {
        var title = Reactive.Untrack(() => _draft).Trim();
        if (title.Length == 0) return;
        Reactive.Batch(() =>
        {
            _items = [new TaskItem(Guid.NewGuid(), title), .._items];
            _draft = string.Empty;
        });
    }

    void ClearAll() => _items = [];
}
```

> 从 0.2.x 升级见 `https://awaui.com/docs/migrating-to-0-3.md`。
