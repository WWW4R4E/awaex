using System;
using System.Collections.Generic;
using System.Text;
using AwAUI;
using AwAUI.Platform;
using AwAUI.Threading;
using AwAUI.UI;
using awaex.I18n;
using awaex.Settings;
using awaex.Settings.Catalogs;
using awaex.Platform.Updates;

namespace awaex.Windowing;

// macOS 顶部应用菜单栏：把 AppMenuCatalog 映射到 PlatformServices.MenuBar，点击路由到当前激活的主窗口。
// 原生菜单栏是应用级的，整个进程只有一个实例（与 TrayService 一致）。
public sealed class NativeAppMenuBar : IDisposable
{
  static readonly object Sync = new();
  static NativeAppMenuBar? _current;

  readonly PlatformServices _platform;
  readonly List<Entry> _entries = new();
  NativeMenu? _menu;
  string _signature = string.Empty;
  Entry? _active;
  bool _disposed;

  NativeAppMenuBar(PlatformServices platform)
  {
    _platform = platform;
    LanguageService.Changed += OnGlobalChanged;
    SettingsStore.Changed += OnGlobalChanged;
    ShellCatalog.Changed += OnGlobalChangedNoArg;
    UpdateBridge.Changed += OnGlobalChangedNoArg;
  }

  // 进程唯一的菜单栏实例；macOS 主窗口挂载前为 null。
  public static NativeAppMenuBar? Current
  {
    get { lock (Sync) return _current is { _disposed: false } ? _current : null; }
  }

  public static bool IsActive => OperatingSystem.IsMacOS() && Current?._menu is not null;

  // 非 macOS 宿主直接返回 null；PlatformServices 后端变化时重建旧实例。
  public static NativeAppMenuBar? GetOrCreate(PlatformServices platform)
  {
    if (!OperatingSystem.IsMacOS() || !platform.MenuBar.IsSupported) return null;
    lock (Sync)
    {
      if (_current is { _disposed: false } && !ReferenceEquals(_current._platform.Backend, platform.Backend))
        _current.Dispose();
      return _current ??= new NativeAppMenuBar(platform);
    }
  }

  public Entry Register(INativeMenuTarget target, Window? window = null)
  {
    var entry = new Entry(this, target, window);
    lock (Sync)
    {
      if (_disposed) return entry;
      _entries.Add(entry);
      if (window is not null) window.Activated += entry.OnActivated;
      _active = entry;
      Refresh();
    }
    return entry;
  }

  public void Unregister(Entry entry)
  {
    lock (Sync)
    {
      if (!_entries.Remove(entry)) return;
      if (entry.Window is not null) entry.Window.Activated -= entry.OnActivated;
      if (ReferenceEquals(_active, entry)) _active = _entries.Count > 0 ? _entries[^1] : null;
      Refresh();
    }
  }

  public void SetActive(Entry entry)
  {
    if (ReferenceEquals(_active, entry)) return;
    lock (Sync)
    {
      _active = entry;
      Refresh();
    }
  }

  public void Refresh()
  {
    if (_disposed || !_platform.MenuBar.IsSupported) return;
    // Read component [State] and update the native menu on the UI thread.
    var dispatcher = _platform.Backend?.Dispatcher;
    if (dispatcher is not null && !dispatcher.CheckAccess())
    {
      dispatcher.Post(Refresh);
      return;
    }
    var state = _active?.Target.MenuState ?? new NativeMenuState([], [], "", "", _ => "", false);
    var sig = new StringBuilder();
    var menu = NativeMenuBuilder.BuildMenu(state, sig);
    string signature = sig.ToString();
    if (signature == _signature && _menu is not null) return;
    _signature = signature;
    _menu = menu;
    _platform.MenuBar.Menu = menu;
  }

  public void Dispose()
  {
    if (_disposed) return;
    _disposed = true;
    LanguageService.Changed -= OnGlobalChanged;
    SettingsStore.Changed -= OnGlobalChanged;
    ShellCatalog.Changed -= OnGlobalChangedNoArg;
    UpdateBridge.Changed -= OnGlobalChangedNoArg;
    foreach (var entry in _entries)
      if (entry.Window is not null) entry.Window.Activated -= entry.OnActivated;
    _entries.Clear();
    _active = null;
    _menu = null;
    lock (Sync)
    {
      if (ReferenceEquals(_current, this)) _current = null;
    }
  }

  void OnGlobalChanged(string? _) => Refresh();
  void OnGlobalChangedNoArg() => Refresh();

  internal static void Dispatch(Action<INativeMenuTarget> action)
  {
    var target = Current?._active?.Target;
    if (target is not null) action(target);
  }

  public sealed class Entry
  {
    readonly NativeAppMenuBar _owner;
    public INativeMenuTarget Target { get; }
    public Window? Window { get; }
    public Action<Window> OnActivated { get; }

    public Entry(NativeAppMenuBar owner, INativeMenuTarget target, Window? window)
    {
      _owner = owner;
      Target = target;
      Window = window;
      OnActivated = _ => _owner.SetActive(this);
    }

    public void Unregister() => _owner.Unregister(this);
  }
}
