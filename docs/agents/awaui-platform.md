# AwAUI 平台 / OS / 媒体 API 速查

> 使用剪贴板、文件选择、托盘、通知、原生菜单、热键、显示信息、震动、分享、音视频、多窗口时加载本分块。

## 硬规则（第 14 条）

禁止臆造 WPF / WinForms / MAUI / Avalonia 的 OS API：`OpenFileDialog`、`SaveFileDialog`、`NotifyIcon`、`MessageBox.Show`、`MediaElement`、`Microsoft.Maui.Essentials`、`TopLevel.StorageProvider`。

统一使用组件、窗口、`Application` 上非空的 `Platform` 入口（`AwAUI.Platform`）：`Platform.Clipboard`、`Platform.Files`、`Platform.Dialogs`、`Platform.Launcher`、`Platform.Paths`、`Platform.Notifications`、`Platform.HotKeys`、`Platform.Tray`、`Platform.MenuBar`、`Platform.Preferences`、`Platform.SecureStorage`、`Platform.Share`、`Platform.Haptics`、`Platform.Get<T>()`；媒体使用 `AwAUI.Media`（`.UseMedia()`、`<Video>`、`<Audio>`、`AudioPlayer`、`MediaController`、`IMediaDataSource`）。检查 `IsSupported` / `PickerResult<T>.IsOk`，CI 使用 `AwAUI.Headless` 测试替身。

参考：`https://awaui.com/docs/concepts/platform-services.md`

## 能力速查表（Source-Verified）

| 能力 | 主契约与入口 | 关键方法 / 属性 | 原始文档 |
| --- | --- | --- | --- |
| **剪贴板** | `Platform.Clipboard` (`AwAUI.Platform.Clipboard`) | `GetTextAsync()`, `SetTextAsync(text)`, `GetHtmlAsync()`, `GetImageAsync()`, `SetDataAsync(mime, bytes, text)`, `GetDataAsync(mime)`, `SupportedFormats`, `ClearAsync()` | `https://awaui.com/docs/concepts/platform-services.md` |
| **文件与文件夹选择** | `Platform.Files` (`StorageProvider`) | `FilePickerOptions`, `PickFilesAsync(opts)`, `PickSaveFileAsync(opts)`, `PickFolderAsync(opts)` → `PickerResult<T>` (`IsOk`, `Status`: `Ok`/`Cancelled`/`Unsupported`/`Failed`), `Capabilities`, `StorageFile.OpenReadAsync()` / `OpenWriteAsync()` | 同上 |
| **全局热键与存储** | `Platform.HotKeys`, `Platform.Preferences`, `Platform.SecureStorage` | `Register(...)`, 类型化键值偏好, 系统钥匙串/加密密钥存储（检查 `IsSupported`） | 同上 |
| **对话框与启动器** | `Platform.Dialogs` / `Platform.Launcher` | `ConfirmAsync(...)`, `ShowMessageAsync(...)`, `LaunchUriAsync(uri)`, `RevealAsync(path)` | 同上 |
| **系统通知** | `Platform.Notifications` (`NotificationService`) | `IsSupported`, `Capabilities`, `RegisterChannelAsync(ch)`, `GetPermissionAsync()`, `RequestPermissionAsync()`, `ShowAsync(NotificationRequest)`, `CloseAsync(id)`, `Activated` / `Dismissed` | 同上 |
| **原生菜单栏** | `Platform.MenuBar` (`NativeMenuBar`) | `NativeMenu`, `NativeMenuItem` (`Gesture`, `IsChecked`, `Submenu`, `Role`), `NotifyChanged()` | 同上 |
| **系统托盘** | `Platform.Tray` (`TrayIconProvider`) | `TrayIcon` (`Icon`, `ToolTip`, `Title`, `IsTemplateIcon`, `Menu`, `ClickBehavior`, `Clicked`, `IsVisible`, `Dispose()`)；配合 `ShutdownMode.OnExplicitShutdown` | 同上 |
| **显示器与 HiDPI** | `Platform.Screens` (`Screens`) | `All`, `Primary`, `FromPoint(pt)`, `FromWindow(win)`, `Screen` (`Bounds`, `WorkingArea`, `Scaling`, `IsPrimary`), `Changed` | 同上 |
| **系统偏好与无障碍** | `Platform.Settings` / `Platform.Get<T>()` (`PlatformSettings`, `IAppearancePreference`, `IReducedMotionPreference`) | `PrefersDark`, `PrefersReducedMotion`, `AccentColor`, `HighContrast`, `FontScale`, `PrimaryPointerCapability` (`Fine`/`Coarse`), `WindowImpl.Accessibility` | 同上 |
| **移动与分享服务** | `Platform.Haptics`, `Platform.Share`, `Platform.Get<IAppActivationService>()` / `ISystemBarsService` / `IBackButtonService` | `Perform(HapticFeedbackKind)`, `ShareAsync(ShareRequest)`, `InitialActivation`/`Activated` (Deep Links), `SetStatusBarStyle(SystemBarStyle)`, `BackRequested`, `WindowImpl.SafeAreaInsets` | `https://awaui.com/docs/mobile.md` |
| **音频与视频** | `AwAUI.Media` + `AwAUI.Media.Desktop` (`.UseMedia()`) / `Android`/`iOS`/`HarmonyOS` | `<Video Source="..." ShowControls="true" />`, `<Audio>`, `AudioPlayer`, `MediaController` (`Open`/`Play`/`Pause`/`Seek`/`Volume`/`PlaybackRate`), `MediaSource.FromUri`/`FromFile`/`FromStream`/`FromDataSource(IMediaDataSource)`, `HeadlessMediaBackend` | `https://awaui.com/docs/concepts/media-playback.md` |
| **多窗口与窗口装饰** | `Window`, `WindowOptions`, `IWindowChrome`, `WindowManager` | `ShowDialogAsync<T>(owner)`, `WindowDecorations.None`, `BeginDragResize`, `WindowCapabilities`, `RequestAttention`, `ClosingRequested` | `https://awaui.com/docs/concepts/multi-window.md` |
| **输入、IME 与拖放** | `PointerEvent`, `KeyEvent`, `TextInputMethod`, `ITextInputClient`, `DragSource`, `DataTransfer` | `SetPointerCapture`/`ReleasePointerCapture`, `PhysicalKey`/`KeyValues`, `TextInputContentType`, `DragSource.StartDragAsync(data, effects)`, `IWindowDragDropEvents` | `https://awaui.com/docs/concepts/input-events.md` |
| **0.3.1–0.3.6 新增** | `@inject` / `[Inject]` (0.3.2+), `TextSelection` / `HighlightSpans`, `Popup.AnchorRect` / `VirtualAnchor`, `AwAUI.UI.DesignMode` | 源生成 DI (`AW4007`/`AW1015`, `ServiceProviderBoundary`), `TextHighlightSpan`/`InputHighlightSpan`, 编辑/剪贴板/IME 事件 (`@ondblclick`/`@oncopy`/`@oncut`/`@onpaste`/`@onselectionchange`/`@oncomposition*`), `AwAUI.MacOS.ConsoleError.Enabled`, `UseSingleInstance()` 按需链接 | `https://awaui.com/docs/migrating-to-0-3.md` |
| **7 平台宿主头** | `AwAUI.Desktop.App` / `Browser.App` / `Android.App` / `iOS.App` / `HarmonyOS.App` / `Headless` | `AwAppBuilder.Create().Run<MainPage>(args)`, `BrowserAppBuilder.Create().RunAsync<MainPage>(args)`, `AwAUIActivity` / `AndroidAppBuilder`, `IosAppBuilder.Create().Run<MainPage>(args)`, `OhosAppBuilder.Create().Init<MainPage>(...)`, `HeadlessPlatform` | `https://awaui.com/docs/platforms.md` |
