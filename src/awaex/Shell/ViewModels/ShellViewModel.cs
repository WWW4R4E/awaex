using System;
using System.ComponentModel;
using AwAUI;
using AwAUI.Controls.Primitives;
using AwAUI.Mvvm;
using AwAUI.Platform;
using AwAUI.UI;
using Awaex;
using awaex.Notification;
using awaex.Platform.Updates;
using awaex.Settings;
using awaex.Settings.Catalogs;
using awaex.Windowing;
using AwAUI.Shadcn;
using awaex.Shell.Interaction;
using awaex.Shell.Services;

namespace awaex.Shell.ViewModels;

// 窗口外观、布局、浮层与本地导航状态；持久化与设置同步沿用原 SettingsSync 的规则。
public sealed class ShellViewModel : ObservableObject
{
  readonly RexAppService _server;

  bool _paletteOpen;
  bool _activityOpen;
  bool _menuOpen;
  bool _aboutOpen;
  bool _sessionSwitcherOpen;
  bool _tabSwitcherOpen;
  bool _addHostOpen;
  bool _editHostOpen;
  bool _contextMenuOpen;
  string _addHostInitialText = string.Empty;
  bool _addHostSecretVisible;
  string _editHostId = string.Empty;
  string _editHostLabel = string.Empty;
  string _editHostEndpoints = string.Empty;
  string _collapsedSessions = string.Empty;
  string _collapsedHosts = string.Empty;

  public ShellViewModel(RexAppService server)
  {
    _server = server;
    ((INotifyPropertyChanged)_server).PropertyChanged += OnServerPropertyChanged;

    ToggleAppMenuCommand = new RelayCommand(ToggleAppMenu);
    CloseMenuCommand = new RelayCommand(() => MenuOpen = false);
    OpenPaletteCommand = new RelayCommand(OpenPalette);
    ClosePaletteCommand = new RelayCommand(() => PaletteOpen = false);
    OpenAboutCommand = new RelayCommand(() => { CloseAllOverlays(); AboutOpen = true; });
    CloseAboutCommand = new RelayCommand(() => AboutOpen = false);
    ToggleActivityCommand = new RelayCommand(ToggleActivity);
    CloseActivityCommand = new RelayCommand(() => ActivityOpen = false);
    OpenSessionSwitcherCommand = new RelayCommand(() => { CloseAllOverlays(); SessionSwitcherOpen = true; });
    CloseSessionSwitcherCommand = new RelayCommand(() => SessionSwitcherOpen = false);
    OpenTabSwitcherCommand = new RelayCommand(() => { CloseAllOverlays(); TabSwitcherOpen = true; });
    CloseTabSwitcherCommand = new RelayCommand(() => TabSwitcherOpen = false);
    OpenAddHostCommand = new RelayCommand(() => OpenAddHostWith(string.Empty));
    CloseAddHostCommand = new RelayCommand(() => AddHostOpen = false);
    CloseEditHostCommand = new RelayCommand(() => EditHostOpen = false);
    OpenTerminalContextMenuCommand = new RelayCommand(() => { CloseAllOverlays(); ContextMenuOpen = true; });
    CloseContextMenuCommand = new RelayCommand(() => ContextMenuOpen = false);
    ToggleSidebarCommand = new RelayCommand(() => SetTabPlacement(SidebarOpen ? "Top" : "Right"));
    SetTabPlacementCommand = new RelayCommand<string>(placement =>
    {
      if (!string.IsNullOrEmpty(placement)) SetTabPlacement(placement);
    });
    ToggleFullScreenCommand = new RelayCommand(ToggleFullScreen);
    SwitchAppearanceCommand = new RelayCommand(SwitchAppearance);
    SetUiScaleCommand = new RelayCommand<double>(SetUiScale);
    AdjustUiScaleCommand = new RelayCommand<double>(AdjustUiScale);
    CheckUpdatesCommand = new RelayCommand(CheckUpdatesFromAbout);
  }

  // ── 服务器投影属性 ──

  public string WindowTitle => _server.WindowTitleText;
  public string TitlebarMode { get => _server.TitlebarMode; set => _server.TitlebarMode = value; }
  public bool ShowWindowControls { get => _server.ShowWindowControls; set => _server.ShowWindowControls = value; }
  public bool TransparentRoot { get => _server.TransparentRoot; set => _server.TransparentRoot = value; }
  public bool Maximized { get => _server.Maximized; set => _server.Maximized = value; }
  public Thickness TitleBarInsets { get => _server.TitleBarInsets; set => _server.TitleBarInsets = value; }
  public bool SidebarOpen { get => _server.SidebarOpen; set => SetTabPlacement(value ? "Right" : "Top"); }
  public double SidebarWidth
  {
    get => _server.SidebarWidth;
    set
    {
      _server.SidebarWidth = value;
      SettingsStore.SetDouble(MainUiStyles.SidebarWidthKey, Math.Round(value, 2));
    }
  }
  public string TabPlacement { get => _server.TabPlacement; set => SetTabPlacement(value); }
  public bool ShowHello { get => _server.ShowHello; set => _server.ShowHello = value; }
  public bool WelcomeSelected { get => _server.WelcomeSelected; set => _server.WelcomeSelected = value; }
  public string ActionHint { get => _server.ActionHint; set => _server.ActionHint = value; }
  public string StatusMessage { get => _server.StatusMessage; set => _server.StatusMessage = value; }
  public ToasterPosition ToastPosition => _server.ToastPosition;
  public int NotificationSettingsVersion
  {
    get => _server.NotificationSettingsVersion;
    set => _server.NotificationSettingsVersion = value;
  }
  public string Language { get => _server.Language; set => _server.Language = value; }

  public string RootClass => _server.RootClass;
  public string LayoutRowClass => _server.LayoutRowClass;
  public string MainBlockClass => _server.MainBlockClass;
  public string TopbarClass => _server.TopbarClass;
  public bool SidebarOnLeft => _server.SidebarOnLeft;
  public bool ShowBlockError => _server.ShowBlockError;

  // ── 本地浮层与折叠状态 ──

  public bool PaletteOpen { get => _paletteOpen; set => SetProperty(ref _paletteOpen, value); }
  public bool ActivityOpen { get => _activityOpen; set => SetProperty(ref _activityOpen, value); }
  public bool MenuOpen { get => _menuOpen; set => SetProperty(ref _menuOpen, value); }
  public bool AboutOpen { get => _aboutOpen; set => SetProperty(ref _aboutOpen, value); }
  public bool SessionSwitcherOpen { get => _sessionSwitcherOpen; set => SetProperty(ref _sessionSwitcherOpen, value); }
  public bool TabSwitcherOpen { get => _tabSwitcherOpen; set => SetProperty(ref _tabSwitcherOpen, value); }
  public bool AddHostOpen { get => _addHostOpen; set => SetProperty(ref _addHostOpen, value); }
  public bool EditHostOpen { get => _editHostOpen; set => SetProperty(ref _editHostOpen, value); }
  public bool ContextMenuOpen { get => _contextMenuOpen; set => SetProperty(ref _contextMenuOpen, value); }
  public string AddHostInitialText { get => _addHostInitialText; set => SetProperty(ref _addHostInitialText, value); }
  public bool AddHostSecretVisible { get => _addHostSecretVisible; set => SetProperty(ref _addHostSecretVisible, value); }
  public string EditHostId { get => _editHostId; set => SetProperty(ref _editHostId, value); }
  public string EditHostLabel { get => _editHostLabel; set => SetProperty(ref _editHostLabel, value); }
  public string EditHostEndpoints { get => _editHostEndpoints; set => SetProperty(ref _editHostEndpoints, value); }
  public string CollapsedSessions { get => _collapsedSessions; set => SetProperty(ref _collapsedSessions, value); }
  public string CollapsedHosts { get => _collapsedHosts; set => SetProperty(ref _collapsedHosts, value); }

  public bool AnyPrimaryOpen =>
    PaletteOpen || ActivityOpen || MenuOpen ||
    SessionSwitcherOpen || TabSwitcherOpen || AddHostOpen || EditHostOpen;

  // ── 命令 ──

  public RelayCommand ToggleAppMenuCommand { get; }
  public RelayCommand CloseMenuCommand { get; }
  public RelayCommand OpenPaletteCommand { get; }
  public RelayCommand ClosePaletteCommand { get; }
  public RelayCommand OpenAboutCommand { get; }
  public RelayCommand CloseAboutCommand { get; }
  public RelayCommand ToggleActivityCommand { get; }
  public RelayCommand CloseActivityCommand { get; }
  public RelayCommand OpenSessionSwitcherCommand { get; }
  public RelayCommand CloseSessionSwitcherCommand { get; }
  public RelayCommand OpenTabSwitcherCommand { get; }
  public RelayCommand CloseTabSwitcherCommand { get; }
  public RelayCommand OpenAddHostCommand { get; }
  public RelayCommand CloseAddHostCommand { get; }
  public RelayCommand CloseEditHostCommand { get; }
  public RelayCommand OpenTerminalContextMenuCommand { get; }
  public RelayCommand CloseContextMenuCommand { get; }
  public RelayCommand ToggleSidebarCommand { get; }
  public RelayCommand<string> SetTabPlacementCommand { get; }
  public RelayCommand ToggleFullScreenCommand { get; }
  public RelayCommand SwitchAppearanceCommand { get; }
  public RelayCommand<double> SetUiScaleCommand { get; }
  public RelayCommand<double> AdjustUiScaleCommand { get; }
  public RelayCommand CheckUpdatesCommand { get; }

  // 打开主浮层前收起其余浮层；用 Reactive.Batch 合并写入避免中间态。
  public void CloseAllOverlays() => Reactive.Batch(() =>
  {
    PaletteOpen = false;
    ActivityOpen = false;
    MenuOpen = false;
    AboutOpen = false;
    SessionSwitcherOpen = false;
    TabSwitcherOpen = false;
    AddHostOpen = false;
    EditHostOpen = false;
    ContextMenuOpen = false;
  });

  public static string ToggleCollapsed(string value, string id)
  {
    if (string.IsNullOrEmpty(id)) return value;
    var ids = new List<string>((value ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
    if (!ids.Remove(id)) ids.Add(id);
    return string.Join(';', ids);
  }

  public void ToggleAppMenu()
  {
    bool next = !MenuOpen;
    CloseAllOverlays();
    MenuOpen = next;
  }

  public void OpenPalette() { CloseAllOverlays(); PaletteOpen = true; }
  public void ToggleActivity()
  {
    bool next = !ActivityOpen;
    CloseAllOverlays();
    ActivityOpen = next;
    if (ActivityOpen) _ = _server.Controller?.RefreshViewAsync();
  }
  public void OpenAddHost() => OpenAddHostWith(string.Empty);
  public void OpenAddHostWith(string initialText, bool secretVisible = false)
  {
    CloseAllOverlays();
    AddHostInitialText = initialText;
    AddHostSecretVisible = secretVisible;
    AddHostOpen = true;
  }

  public void OpenEditHost(string id, string label, string endpoints)
  {
    CloseAllOverlays();
    EditHostId = id;
    EditHostLabel = label;
    EditHostEndpoints = endpoints;
    EditHostOpen = true;
  }
  public void OnContextMenuOpenChange(bool open)
  {
    if (open) OpenTerminalContextMenuCommand.Execute(null);
    else ContextMenuOpen = false;
  }

  // 收起侧栏切到终端上方的 Top 布局，展开回到 Right；两种状态都持久化。
  public void SetTabPlacement(string placement)
  {
    if (string.IsNullOrEmpty(placement)) return;
    bool visible = placement is "Left" or "Right";
    SettingsStore.SetBool("interface.sidebar_visible", visible);
    SettingsStore.SetString("interface.tab_placement", placement);
    Reactive.Batch(() =>
    {
      _server.TabPlacement = placement;
      _server.SidebarOpen = visible;
    });
    CommonSettings.ApplyAll();
    _server.GetRoot()?.RequestAfterLayout(() => _server.Controller?.InvalidateCanvases());
  }

  public void SetUiScale(double scale)
  {
    SettingsStore.SetDouble("interface.ui_scale_factor", Math.Clamp(Math.Round(scale, 2), 0.5, 2.0));
    CommonSettings.ApplyAll();
  }

  public void AdjustUiScale(double delta) =>
    SetUiScale(SettingsStore.GetDouble("interface.ui_scale_factor") + delta);

  public static double ClampSidebarWidth(double widthRem) =>
    double.IsNaN(widthRem) || widthRem <= 0 ? 20 :
    Math.Clamp(widthRem, MainUiStyles.SidebarMinWidthRem, MainUiStyles.SidebarMaxWidthRem);

  public void UpdateWindowAppearance()
  {
    Reactive.Batch(() =>
    {
      _server.TitlebarMode = SettingsStore.GetString("interface.titlebar_mode");
      _server.ShowWindowControls = SettingsStore.GetBool("interface.show_window_controls");
      _server.TransparentRoot = WindowAppearance.TransparentRoot;
    });
    if (_server.GetHostWindow() is { } window) WindowAppearance.Apply(window);
    _server.Controller?.InvalidateCanvases();
  }

  // 设置窗口与主窗口的 UIRoot 独立，公共设置改动需同步样式、布局状态并重算终端视口。
  public void ApplyCommonFromSettings()
  {
    CommonSettings.ApplyAll();
    string placement = SettingsStore.GetString("interface.tab_placement");
    bool sidebarVisible = SettingsStore.GetBool("interface.sidebar_visible");
    double sidebarWidth = ClampSidebarWidth(SettingsStore.GetDouble(MainUiStyles.SidebarWidthKey));
    bool layoutChanged = _server.TabPlacement != placement || _server.SidebarOpen != sidebarVisible ||
      Math.Abs(_server.SidebarWidth - sidebarWidth) > 0.5;
    Reactive.Batch(() =>
    {
      _server.TabPlacement = placement;
      _server.SidebarOpen = sidebarVisible;
      _server.SidebarWidth = sidebarWidth;
      _server.ToastPositionSetting = SettingsStore.GetString(ToastCenter.PositionSettingKey);
    });
    UpdateWindowAppearance();
    _server.NotificationSettingsVersion++;
    _server.Controller?.InvalidateCanvases();
    if (layoutChanged) _server.GetRoot()?.RequestAfterLayout(() => _server.Controller?.InvalidateCanvases());
  }

  public void ApplyFontFromSettings(string family, double fontSizePx, double lineHeight)
  {
    var prefs = _server.GetPreferences();
    prefs.FontFamily = family;
    prefs.FontSizePx = fontSizePx;
    prefs.LineHeight = lineHeight;
    prefs.Save(_server.GetPlatform());
    _server.Controller?.SetFont(family, fontSizePx, lineHeight);
  }

  public void ApplyDarkFromSettings(bool dark)
  {
    var prefs = _server.GetPreferences();
    prefs.Dark = dark;
    prefs.Save(_server.GetPlatform());
    if (_server.GetRoot() is { } root) ShadcnTheme.SetDark(root, dark);
    if (_server.GetHostWindow() is { } window) WindowAppearance.ApplyTheme(window, dark);
    _ = _server.Controller?.SetDark(dark);
  }

  public void ApplyFontDelta(double deltaY)
  {
    var c = _server.Controller;
    if (c is null) return;
    ApplyFontFromSettings(c.FontFamily,
      Math.Clamp(c.FontSizePx + (deltaY > 0 ? 1 : -1), AppPreferences.MinFontSizePx, AppPreferences.MaxFontSizePx),
      c.LineHeight);
  }

  public void ResetFontSize()
  {
    var c = _server.Controller;
    if (c is null) return;
    ApplyFontFromSettings(c.FontFamily, 14, c.LineHeight);
  }

  void ToggleFullScreen()
  {
    var w = _server.GetHostWindow();
    if (w is null) return;
    w.WindowState = w.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
  }

  void SwitchAppearance()
  {
    bool dark = !_server.GetPreferences().Dark;
    ThemePalette.SetAppearance(dark ? "Dark" : "Light");
  }

  public void CheckUpdatesFromAbout() =>
    _ = UpdateBridge.CheckForUpdates?.Invoke(true) ?? UpdateService.CheckAsync();

  void OnServerPropertyChanged(object? sender, PropertyChangedEventArgs e)
  {
    switch (e.PropertyName)
    {
      case nameof(RexAppService.WindowTitleText):
        RaisePropertyChanged(nameof(WindowTitle));
        break;
      case nameof(RexAppService.ToastPositionSetting):
      case nameof(RexAppService.ToastPosition):
        RaisePropertyChanged(nameof(ToastPosition));
        break;
      case nameof(RexAppService.SidebarOpen):
      case nameof(RexAppService.TabPlacement):
      case nameof(RexAppService.TransparentRoot):
        RaisePropertyChanged(e.PropertyName!);
        RaisePropertyChanged(nameof(SidebarOnLeft));
        RaisePropertyChanged(nameof(RootClass));
        RaisePropertyChanged(nameof(MainBlockClass));
        RaisePropertyChanged(nameof(TopbarClass));
        break;
      case nameof(RexAppService.TitlebarMode):
      case nameof(RexAppService.ShowWindowControls):
      case nameof(RexAppService.Maximized):
      case nameof(RexAppService.TitleBarInsets):
      case nameof(RexAppService.SidebarWidth):
      case nameof(RexAppService.ShowHello):
      case nameof(RexAppService.WelcomeSelected):
      case nameof(RexAppService.ActionHint):
      case nameof(RexAppService.StatusMessage):
      case nameof(RexAppService.NotificationSettingsVersion):
      case nameof(RexAppService.Language):
        RaisePropertyChanged(e.PropertyName!);
        break;
      case nameof(RexAppService.RootClass):
      case nameof(RexAppService.LayoutRowClass):
      case nameof(RexAppService.MainBlockClass):
      case nameof(RexAppService.TopbarClass):
        RaisePropertyChanged(e.PropertyName!);
        break;
      case nameof(RexAppService.SidebarOnLeft):
        RaisePropertyChanged(nameof(SidebarOnLeft));
        RaisePropertyChanged(nameof(MainBlockClass));
        break;
      case nameof(RexAppService.ShowBlockError):
        RaisePropertyChanged(nameof(ShowBlockError));
        break;
    }
  }
}
