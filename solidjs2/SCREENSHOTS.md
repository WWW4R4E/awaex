# awaex 截图清单

`solidjs2` 单页展示直接呈现 awaex 桌面端的**完整窗口截图**（含原生标题栏、边框、圆角），页面不额外绘制窗口装饰器。

| 文件 | 显示位置 | 内容 | 状态 |
| --- | --- | --- | --- |
| `public/awaex-main.png` | 主画面「主窗口」 | awaex 主界面完整窗口（终端 pane + 右侧会话侧栏） | ✅ 已提供 |
| `public/awaex-settings.png` | 主画面「设置窗口」 | 主窗口上叠加 General 设置窗口的完整画面 | ✅ 已提供 |

主画面支持点击主窗口左下角的齿轮打开设置，再点击设置窗口的 `×` 或设置窗口外（含四周露出的主窗口区域）返回主窗口；对应热区坐标在 `src/App.tsx` 的 `SHOT_HOTSPOTS` 中，替换截图后需同步调整。

## 想加更多画面？

1. 把新图放到 `public/awaex-xxx.png`。
2. 在 `src/demo/data.ts` 的 `CAPTIONS` 中加一项：

```ts
panes: {
  src: `${import.meta.env.BASE_URL}awaex-xxx.png`,
  label: '多 pane',
},
```

`CAPTIONS` 的 `main` / `settings` 两项驱动主画面的点击切换；替换截图后需同步调整 `src/App.tsx` 中的 `SHOT_HOTSPOTS` 热区。
