# solidjs2 — awaex 单页展示

基于 **Solid 2.0 + Solid UI + Tailwind CSS v4** 的单页展示，参考 [rexia.app](https://rexia.app) 的形式：
直接呈现 awaex 桌面端的**完整窗口截图**，并提供主题、圆角、边框、阴影、着色与宽度等外观控制。无导航、无后端。

## 快速开始

```bash
bun install
bun run dev      # http://localhost:3000（若端口占用则自动顺延）
bun run build    # 静态产物输出到 dist/
bun run lint     # oxlint
bunx tsc --noEmit
```

## 填入你的截图

见 [`SCREENSHOTS.md`](./SCREENSHOTS.md)：把 awaex 完整窗口截图覆盖到 `public/awaex-main.png` 与 `public/awaex-settings.png` 即可，页面不额外绘制窗口装饰器。

## 结构

```
solidjs2/
├── components.json          # solidui-cli 配置（可继续 bunx solidui-cli add ...）
├── SCREENSHOTS.md           # 截图填写清单
├── public/
│   ├── awaex-icon.png       # awaex 应用图标
│   ├── awaex-main.png       # 主窗口截图（占位，待替换）
│   └── awaex-settings.png   # 设置窗口截图（占位，待替换）
└── src/
    ├── App.tsx              # 单页展示 + 外观控制
    ├── App.css              # Tailwind + solid-ui.css + 展示样式
    ├── solid-ui.css         # solidui-cli 生成的主题（preset b2fA, nova）
    ├── components/ui/       # Solid UI 组件（copy-and-own）
    ├── demo/data.ts         # 外观开关、侧栏/窗口配置与截图清单
    ├── demo/themes.ts       # 由 scripts/sync-solid-themes.py 从 Base16Schemes.cs 生成（45 套 base16 主题）
    └── demo/icons.tsx       # 内联 Lucide 图标
```

## 技术栈

- Solid 2.0 (`solid-js@2`, `@solidjs/web@2`) + `@solidjs/vite-plugin@3`
- Solid UI 1.0 (`solidui-cli@1` + `@ui-sdk/solid` + `@ui-sdk/core`)
- Tailwind CSS v4.3 (`@tailwindcss/vite`)
- Bun

## 主题同步

`solidjs2` 的主题卡与 CSS 令牌由 `src/awaex/Settings/Base16Schemes.cs` 单一数据源生成（对应桌面端 `ThemePalette`）。桌面端增删主题后，在仓库根目录运行：

```bash
python scripts/sync-solid-themes.py
```
