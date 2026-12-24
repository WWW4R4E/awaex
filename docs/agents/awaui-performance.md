# AwAUI 性能与响应式规范

> 涉及 `State` / `[Computed]` / `[Motion]`、`@foreach` 列表、动画、滚动、文本与图片时加载本分块。

## 零重建组件（60–120fps）

- **禁止**在 16ms `UIClock.Schedule` 循环、`OnPointerMove`、`OnScroll` 处理器里写 `State<T>.Value`；**禁止**在 `Build()` 中读 `ScrollController.ReactiveOffset*`。
- 60–120fps 的 transform、opacity、滚动联动效果使用 `[Motion]` + `BindVisual` / `Element.SetVisualOverride(in VisualProps)`（零字符串、零级联）；仅布局尺寸弹簧回退到 `Ref<Element>` + `Element.SetStyleOverride` / `SetStyleOverrides`。
- 零帧闪烁的 FLIP 布局动画用 `UIRoot.RequestAfterLayout`；`Build()` 外读取 `State<T>.Peek()`；多次状态写入用 `Reactive.Batch(...)` 合并。
- 自定义矢量画布调用 `DrawingSurfaceElement.InvalidatePaint()`；所有计时器、适配器在 `OnUnmount()` 释放。
- 参考：`https://awaui.com/docs/concepts/high-performance-components.md`

## 响应式状态与 `PropsEqual` 稳定性

- `.awaui` `@code` 中优先使用 `[State]` / `[Computed]` / `[Motion]`，避免每次丢弃子载体都执行的急切字段初始化（如 `new List<>()`、`new State<T>(Expensive())`）。
- `@foreach` 中不要向子组件传捕获循环变量的 lambda（`() => Select(item)`）、新建 `.ToList()` 或非 `record` 对象作为 props（会破坏自动生成的 `PropsEqual`）；传条目本身 + 稳定的方法组。
- 可变属性用 `{ get; set; }`；`{ get; init; }` 变更会触发整棵子树卸载重建。
- 样式相关：优先静态 Tailwind 类（`ClassValue.Cx` 处理条件类），避免插值 `style="..."`；列表行保持干净（详见 `awaui-tailwind.md`）。

## 列表与虚拟化

- 超过约 100 项的集合使用 `ItemsRepeater` 虚拟化（`ItemsControl` / `ListBox` / `TreeView` 默认 `IsVirtualized = false`）。
- `ItemsRepeater` 必须有受约束视口（`height` / `max-height` 或 `flex: 1; min-height: 0` —— 一旦指定 `Class`/`Style` 就会失去 240px 兜底）、固定 `ItemHeight`、缓存的 `ItemTemplate` / `ItemKey` 委托，以保持滚动行复用。
- 重复行避免逐行 `style="..."`、`id`、`position: relative`、`opacity < 1`、`transform`，保持 O(1) StyleSharing 与 O(log N) 单调裁剪/命中测试。

## 文本、图片与 MVVM

- 高频数值/状态文本用 `Text.BindFormatted<T>` + CSS `contain: layout size`（零字符串分配、零祖先重排）；流式日志拆成 `ItemsRepeater` 行，避免单个巨大的 `white-space: pre-wrap` 文本块。
- `<Image>` 设置明确 `Width` / `Height` 提示防止异步加载抖动；`ImageSource.FromBytes` / `FromStream` 始终传稳定 `key`；超大图片预先降采样。
- MVVM 避免反射字符串路径 `Binding`（非 NativeAOT 安全）；使用编译期 `ObservableStateAdapter.For(...)` 并在 `OnUnmount()` 释放（不要在长生命周期 ViewModel 上用 `ToState` / `ToComputed`）。
