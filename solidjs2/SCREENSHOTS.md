# awaex 截图清单

`solidjs2` 单页展示直接呈现 awaex 桌面端的**完整窗口截图**（含原生标题栏、边框、圆角），页面不额外绘制窗口装饰器。

| 文件 | 显示位置 | 内容 | 状态 |
| --- | --- | --- | --- |
| `public/awaex-main.png` | 主画面「主窗口」 | awaex 主界面完整窗口（终端 pane + 右侧会话侧栏） | ✅ 已提供 |
| `public/awaex-settings.png` | 主画面「设置窗口」 | General 设置窗口完整画面 | ✅ 已提供 |

## 想加更多画面？

1. 把新图放到 `public/awaex-xxx.png`。
2. 在 `src/demo/data.ts` 的 `CAPTIONS` 中加一项：

```ts
panes: {
  src: '/awaex-xxx.png',
  label: '多 pane',
},
```

页面底部的切换按钮会自动出现。
