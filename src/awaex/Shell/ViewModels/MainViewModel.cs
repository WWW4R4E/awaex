using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using AwAUI;
using AwAUI.Mvvm;
using AwAUI.Platform;
using AwAUI.UI;
using Awaex;
using awaex.Commands;
using awaex.I18n;
using awaex.Notification;
using awaex.Platform;
using awaex.Plugins;
using awaex.Settings;
using awaex.Settings.Catalogs;
using awaex.Windowing;
using awaex.Shell.Models;
using awaex.Shell.Services;
using awaex.Views.Settings.Pages;

namespace awaex.Shell.ViewModels;

// 主界面 ViewModel 组合根：统一派发快捷键、命令面板与菜单动作。
public sealed class MainViewModel : ObservableObject
{
  static readonly IReadOnlyList<ClientAction> ClientLuaClientActions =
    [
      new ClientAction("block.splitRight", "Split Block Right", Kind: "client"),
      new ClientAction("block.splitDown", "Split Block Down", Kind: "client"),
      new ClientAction("block.focusLeft", "Focus Block Left", Kind: "client"),
      new ClientAction("block.focusRight", "Focus Block Right", Kind: "client"),
      new ClientAction("block.focusUp", "Focus Block Up", Kind: "client"),
      new ClientAction("block.focusDown", "Focus Block Down", Kind: "client"),
      new ClientAction("block.zoom", "Zoom Block", Kind: "client"),
      new ClientAction("tab.new", "New Tab", Kind: "client"),
      new ClientAction("session.new", "New Session", Kind: "client"),
    ];

  public MainViewModel(RexAppService server)
  {
    Server = server;
    Shell = new ShellViewModel(server);
    Hosts = new HostViewModel(server, Shell);
    Workspace = new WorkspaceViewModel(server, Shell, Hosts);
    Palette = new CommandPaletteViewModel(server, RunFromPalette);
  }

  public RexAppService Server { get; }
  public ShellViewModel Shell { get; }
  public HostViewModel Hosts { get; }
  public WorkspaceViewModel Workspace { get; }
  public CommandPaletteViewModel Palette { get; }
  public RenameRequest RenameRequest { get; } = new();

  // 快捷键、命令面板与菜单共用的命令派发入口；返回 false 表示未识别的命令。
  public bool ExecuteCommand(string id)
  {
    var cmd = CommandCatalog.Find(id);
    string shellTitle = string.Empty;
    if (cmd is null && id.StartsWith(AppMenuActions.MenuShellPrefix, StringComparison.Ordinal))
      foreach (var shell in ShortcutStore.ShellCommands())
        if (string.Equals(shell.Id, id, StringComparison.Ordinal)) { shellTitle = shell.Title; break; }
    if (cmd is null && shellTitle.Length == 0) return false;
    Shell.ActionHint = Server.TerminalOptions.ShowKeySequenceHints
      ? T(cmd?.Title ?? shellTitle) : string.Empty;
    var controller = Server.Controller;
    switch (id)
    {
      case "window.toggleFullScreen": Shell.ToggleFullScreenCommand.Execute(null); break;
      case "window.close":
      case "tab.close": Workspace.CloseFocusedBlockOrWindowCommand.Execute(null); break;
      case "app.commandPalette": Shell.OpenPaletteCommand.Execute(null); break;
      case "app.quickTerminal": QuickTerminalService.Toggle(); break;
      case "app.settings": OpenSettings(string.Empty); break;
      case "app.diagnostics": OpenSettings("developer"); break;
      case "app.reloadPlugins": _ = ReloadClientLuaAsync(); break;
      case "app.refreshView": _ = controller?.RefreshViewAsync(); break;
      case "app.undoClose": _ = controller?.UndoCloseAsync(); break;
      case "session.new": Hosts.NewSessionCommand.Execute(null); break;
      case "session.change":
        Shell.OpenSessionSwitcherCommand.Execute(null);
        _ = controller?.ListSessionsAsync();
        break;
      case "session.next": Hosts.CycleSessionCommand.Execute(1); break;
      case "session.previous": Hosts.CycleSessionCommand.Execute(-1); break;
      case "session.rename":
        if (!Shell.SidebarOpen) Shell.SidebarOpen = true;
        RenameRequest.RequestSession(Server.CurrentSessionId);
        break;
      case "session.close": Hosts.CloseCurrentSessionCommand.Execute(null); break;
      case "tab.new": Hosts.NewWindowCommand.Execute(null); break;
      case "tab.rename": RenameRequest.RequestWindow(Server.ActiveWindowId); break;
      case "tab.closeOthers": Hosts.CloseOtherWindowsCommand.Execute(Server.ActiveWindowId); break;
      case "tab.next": _ = controller?.CycleWindowAsync(true); break;
      case "tab.previous": _ = controller?.CycleWindowAsync(false); break;
      case "tab.moveBackward": Hosts.MoveWindowCommand.Execute((Server.ActiveWindowId, -1)); break;
      case "tab.moveForward": Hosts.MoveWindowCommand.Execute((Server.ActiveWindowId, 1)); break;
      case "tab.goTo1": Hosts.GoToWindowCommand.Execute(0); break;
      case "tab.goTo2": Hosts.GoToWindowCommand.Execute(1); break;
      case "tab.goTo3": Hosts.GoToWindowCommand.Execute(2); break;
      case "tab.goTo4": Hosts.GoToWindowCommand.Execute(3); break;
      case "tab.goTo5": Hosts.GoToWindowCommand.Execute(4); break;
      case "tab.goTo6": Hosts.GoToWindowCommand.Execute(5); break;
      case "tab.goTo7": Hosts.GoToWindowCommand.Execute(6); break;
      case "tab.goTo8": Hosts.GoToWindowCommand.Execute(7); break;
      case "tab.goTo9": Hosts.GoToWindowCommand.Execute(8); break;
      case "block.splitRight": Workspace.SplitHorizontalCommand.Execute(null); break;
      case "block.splitDown": Workspace.SplitVerticalCommand.Execute(null); break;
      case "block.splitLeft": Workspace.SplitDirectionCommand.Execute("left"); break;
      case "block.splitUp": Workspace.SplitDirectionCommand.Execute("up"); break;
      case "block.splitBestFit": Workspace.SplitDirectionCommand.Execute("auto"); break;
      case "block.focusLeft": Workspace.FocusDirection("left"); break;
      case "block.focusRight": Workspace.FocusDirection("right"); break;
      case "block.focusUp": Workspace.FocusDirection("up"); break;
      case "block.focusDown": Workspace.FocusDirection("down"); break;
      case "block.focusNext": _ = controller?.FocusNextBlockAsync(false); break;
      case "block.focusPrevious": _ = controller?.FocusNextBlockAsync(true); break;
      case "block.zoom": Workspace.ToggleBlockZoomCommand.Execute(null); break;
      case "block.swapNext": Workspace.SwapFocusedWithNext(); break;
      case "block.moveLeft": Workspace.SwapFocusedWithDirection("left"); break;
      case "block.moveRight": Workspace.SwapFocusedWithDirection("right"); break;
      case "block.moveUp": Workspace.SwapFocusedWithDirection("up"); break;
      case "block.moveDown": Workspace.SwapFocusedWithDirection("down"); break;
      case "block.closeOthers": Workspace.CloseOtherBlocksCommand.Execute(null); break;
      case "block.shrinkWidth": Workspace.ResizeFocusedBlockCommand.Execute((true, -0.05)); break;
      case "block.growWidth": Workspace.ResizeFocusedBlockCommand.Execute((true, 0.05)); break;
      case "block.shrinkHeight": Workspace.ResizeFocusedBlockCommand.Execute((false, -0.05)); break;
      case "block.growHeight": Workspace.ResizeFocusedBlockCommand.Execute((false, 0.05)); break;
      case "block.balance": Workspace.BalanceBlocksCommand.Execute(null); break;
      case "block.float": Workspace.LayerFocusedBlockCommand.Execute(null); break;
      case "block.close": Workspace.CloseFocusedBlockOrWindowCommand.Execute(null); break;
      case "block.clear": Workspace.ClearFocusedTerminalCommand.Execute(null); break;
      case "block.reset": Workspace.ResetFocusedTerminalCommand.Execute(null); break;
      case "block.copyId": Workspace.CopyFocusedBlockIdCommand.Execute(null); break;
      case "block.scrollTop": Workspace.ScrollToTop(); break;
      case "block.scrollBottom": Workspace.ScrollToBottom(); break;
      case "block.pageUp": Workspace.ScrollByPage(1); break;
      case "block.pageDown": Workspace.ScrollByPage(-1); break;
      case "block.selectAll": Workspace.SelectAllInBlock(); break;
      case "block.copy": Workspace.CopyCommand.Execute(null); break;
      case "block.paste": Workspace.PasteCommand.Execute(null); break;
      case "block.toggleCompose": Workspace.ToggleComposeCommand.Execute(null); break;
      case "view.fontBigger": Shell.ApplyFontDelta(1); break;
      case "view.fontSmaller": Shell.ApplyFontDelta(-1); break;
      case "view.fontReset": Shell.ResetFontSize(); break;
      case "view.toggleSidebar":
      case "view.toggleToolbarLayout": Shell.ToggleSidebarCommand.Execute(null); break;
      case "view.toggleActivity": Shell.ToggleActivityCommand.Execute(null); break;
      case "view.switchAppearance": Shell.SwitchAppearanceCommand.Execute(null); break;
      case "view.changeTheme": OpenSettings("themes"); break;
      case "find.find": Workspace.OpenFindCommand.Execute(null); break;
      case "find.next": Workspace.FindNextCommand.Execute(null); break;
      case "find.previous": Workspace.FindPreviousCommand.Execute(null); break;
      case AppMenuActions.ThemeDark: ThemePalette.SetAppearance("Dark"); break;
      case AppMenuActions.ThemeLight: ThemePalette.SetAppearance("Light"); break;
      case AppMenuActions.ThemeAuto: ThemePalette.SetAppearance("Auto"); break;
      case AppMenuActions.ZoomIn: Shell.AdjustUiScaleCommand.Execute(0.05); break;
      case AppMenuActions.ZoomOut: Shell.AdjustUiScaleCommand.Execute(-0.05); break;
      case AppMenuActions.ResetZoom: Shell.SetUiScaleCommand.Execute(1.0); break;
      case AppMenuActions.CloseOtherSessions: Hosts.CloseOtherSessionsCommand.Execute(null); break;
      case AppMenuActions.AddRemoteHost: Shell.OpenAddHostCommand.Execute(null); break;
      case AppMenuActions.ConfigEdit:
      case AppMenuActions.ConfigOpenFolder:
      case AppMenuActions.ServerRestart:
      case AppMenuActions.ServerStop:
      case AppMenuActions.ServerStart:
      case var shell when shell.StartsWith(AppMenuActions.MenuShellPrefix, StringComparison.Ordinal):
        RunMenuActionAsync(id);
        break;
      default:
        if (id.StartsWith("menu.tabPlacement.", StringComparison.Ordinal))
          Shell.SetTabPlacementCommand.Execute(id["menu.tabPlacement.".Length..]);
        else return false;
        break;
    }
    return true;
  }

  // 命令面板选中项：设置动作与 Lua 自定义动作也在此统一处理。
  public void RunFromPalette(string id)
  {
    Shell.PaletteOpen = false;
    if (SettingActionCatalog.IsSettingAction(id))
    {
      ExecuteSettingAction(id);
      return;
    }
    if (ExecuteCommand(id)) return;
    foreach (var a in ClientLuaStore.Actions)
    {
      if (string.Equals(a.Name, id, StringComparison.Ordinal))
      {
        _ = ClientLuaBridge.PerformAction?.Invoke(id);
        return;
      }
    }
  }

  // 菜单里需要异步等待的少数动作；同步动作已由 ExecuteCommand 派发。
  public void RunMenuActionAsync(string id) => _ = RunMenuActionCoreAsync(id);

  async Task RunMenuActionCoreAsync(string id)
  {
    switch (id)
    {
      case AppMenuActions.ConfigEdit: await EditConfigFileAsync(); break;
      case AppMenuActions.ConfigOpenFolder: await RevealConfigFolderAsync(); break;
      case var shell when shell.StartsWith(AppMenuActions.MenuShellPrefix, StringComparison.Ordinal):
        await OpenNewTabWithShellAsync(shell[AppMenuActions.MenuShellPrefix.Length..]);
        break;
      case AppMenuActions.ServerRestart:
      case AppMenuActions.ServerStop:
      case AppMenuActions.ServerStart:
        await RunServerMenuActionAsync(id);
        break;
    }
  }

  public void OpenSettings(string category)
  {
    SettingsBridge.PendingCategory = category;
    Application.Current?.WindowManager?.OpenOrActivate("awaex-settings", () =>
    {
      var options = new WindowOptions
      {
        Title = "awaex · Settings",
        Size = new Size(1080, 760),
        StartupLocation = WindowStartupLocation.CenterOwner,
      };
      WindowAppearance.Configure(options);
      return new Window(options) { Content = new SettingsPage() };
    }, owner: Server.GetHostWindow());
  }

  public static IReadOnlyList<string> BuildPaletteIds()
  {
    var ids = new List<string>(CommandCatalog.All.Count + 8);
    foreach (var c in CommandCatalog.All) ids.Add(c.Id);
    foreach (var shell in ShellCatalog.Available())
      if (!string.IsNullOrEmpty(shell.Id)) ids.Add(AppMenuActions.Shell(shell.Id));
    return ids;
  }

  public async Task ReloadClientLuaAsync()
  {
    var c = Server.Controller;
    if (c is null) return;
    bool enabled = SettingsStore.GetBool("plugins.enabled");
    var scripts = ClientLuaConfig.LoadScripts(out var loadError);
    try
    {
      if (c.Client is null)
      {
        Server.PostToUi(() => ClientLuaStore.Update(scripts, null, enabled,
          loadError ?? "Not connected to a Rex session."));
        return;
      }
      var scriptResult = await c.SetScriptAsync(scripts);
      var keymap = await c.GetKeymapAsync(ClientLuaClientActions);
      var diagnostics = new List<ClientDiagnostic>(scriptResult.Diagnostics);
      diagnostics.AddRange(keymap.Diagnostics);
      Server.PostToUi(() => ClientLuaStore.Update(scripts, keymap.Bindings, keymap.Actions,
        diagnostics, enabled, loadError, DateTimeOffset.UtcNow));
    }
    catch (Exception ex)
    {
      Server.PostToUi(() => ClientLuaStore.UpdateError(loadError ?? ex.Message, enabled));
    }
  }

  public async Task RefreshClientLuaKeymapAsync()
  {
    var c = Server.Controller;
    if (c is null) return;
    var keymap = await c.GetKeymapAsync(ClientLuaClientActions);
    var scripts = ClientLuaStore.Scripts;
    Server.PostToUi(() => ClientLuaStore.Update(scripts, keymap,
      SettingsStore.GetBool("plugins.enabled"), ClientLuaStore.LastError));
  }

  // rexpkg 安装/卸载后调用：让 Rex 重读原生配置（server.config_reload），再刷新 keymap 快照。
  public async Task<string> ReloadNativeConfigAsync()
  {
    var c = Server.Controller;
    if (c?.Client is null) return "Not connected to a Rex session.";
    var diagnostics = await c.ServerConfigReloadAsync();
    var keymap = await c.GetKeymapAsync(ClientLuaClientActions);
    var error = diagnostics.FirstOrDefault(d =>
      string.Equals(d.Severity, "error", StringComparison.OrdinalIgnoreCase))?.Message;
    Server.PostToUi(() => ClientLuaStore.Update(ClientLuaStore.Scripts, keymap.Bindings, keymap.Actions,
      keymap.Diagnostics, SettingsStore.GetBool("plugins.enabled"), error, DateTimeOffset.UtcNow));
    return error ?? string.Empty;
  }

  public async Task<ServerCommandResult> StartLocalServerAsync()
  {
    var endpoint = AppPreferences.DefaultEndpoint;
    if (!RexLocalEndpoint.IsAvailable(endpoint))
    {
      var (ok, output) = await ServerProcess.RunAsync("server start");
      if (!ok) return new(false, output);
      for (int i = 0; i < 40 && !RexLocalEndpoint.IsAvailable(endpoint); i++)
        await Task.Delay(250);
      if (!RexLocalEndpoint.IsAvailable(endpoint))
        return new(false, "Rex Server did not become available after starting.");
    }
    Server.ConnectFromSettings(endpoint);
    return new(true, "Server started.");
  }

  public async Task<ServerCommandResult> RestartLocalServerAsync()
  {
    var controller = Server.Controller;
    if (controller is null) return new(false, "Server control is unavailable.");
    var stop = await controller.StopServerAsync();
    if (!stop.Ok) return stop;
    var (ok, output) = await ServerProcess.RunAsync("server start");
    if (!ok)
    {
      ServerCatalog.MarkStopped();
      return new(false, output);
    }
    var endpoint = AppPreferences.DefaultEndpoint;
    for (int i = 0; i < 40 && !RexLocalEndpoint.IsAvailable(endpoint); i++)
      await Task.Delay(250);
    if (!RexLocalEndpoint.IsAvailable(endpoint))
      return new(false, "Rex Server did not become available after starting.");
    Server.ConnectFromSettings(endpoint);
    return new(true, "Server restarted.");
  }

  string T(string source) => Server.T(source);
  string TFormat(string source, params object[] args) => Server.TFormat(source, args);

  // 设置动作：开关/下拉走 SettingActionCatalog.Execute，只读行打开设置窗口并定位。
  void ExecuteSettingAction(string id)
  {
    var action = SettingActionCatalog.Find(id);
    if (action is null) return;
    if (action.Kind != SettingActionCatalog.KindOpen && SettingActionCatalog.Execute(action))
    {
      SettingActionCatalog.Invalidate();
      var after = SettingActionCatalog.Find(id);
      Shell.ActionHint = T(action.Label) +
        (after is null || after.StateText.Length == 0 ? string.Empty : " · " + after.StateText);
      return;
    }
    string settingId = SettingActionCatalog.SettingIdOf(id);
    SettingsBridge.PendingSettingFocusId = settingId;
    OpenSettings(settingId.Split('.')[0]);
  }

  async Task EditConfigFileAsync()
  {
    try
    {
      string path = Path.GetFullPath(ClientLuaConfig.ResolveInitLuaPath());
      string? dir = Path.GetDirectoryName(path);
      if (dir is { Length: > 0 }) Directory.CreateDirectory(dir);
      if (!File.Exists(path)) await File.WriteAllTextAsync(path, string.Empty);
      var launcher = Server.GetPlatform().Launcher;
      if (launcher is { IsSupported: true })
        await launcher.LaunchUriAsync(new UriBuilder(Uri.UriSchemeFile, string.Empty, -1, path).Uri);
      else
        ToastCenter.Show(ToastKind.Info, T("Edit Config File"), path);
    }
    catch (Exception ex)
    {
      ToastCenter.Show(ToastKind.Error, T("Edit Config File"), ex.Message);
    }
  }

  async Task RevealConfigFolderAsync()
  {
    string dir = ClientLuaConfig.ResolveConfigDirectory();
    var launcher = Server.GetPlatform().Launcher;
    if (launcher is { IsSupported: true })
    {
      try { await launcher.RevealAsync(dir); return; }
      catch (Exception ex)
      {
        ToastCenter.Show(ToastKind.Error, T("Open Config File Folder"), ex.Message);
        return;
      }
    }
    ToastCenter.Show(ToastKind.Info, T("Open Config File Folder"), dir);
  }

  async Task OpenNewTabWithShellAsync(string shellId)
  {
    var shell = ShellCatalog.Find(shellId);
    var controller = Server.Controller;
    if (shell is null || controller is null)
    {
      ToastCenter.Show(ToastKind.Error, T("Open New Tab"), T("Could not open a new tab with the selected shell."));
      return;
    }
    if (shell.IsAdmin)
    {
      ToastCenter.Show(ToastKind.Info, T("Open New Tab"),
        T("Admin shells require Rex server running as administrator."));
      return;
    }
    bool hadSession = !string.IsNullOrEmpty(Server.CurrentSessionId);
    string? id = await controller.NewWindowAsync(shell.Command);
    if (hadSession && id is null)
      ToastCenter.Show(ToastKind.Error, T("Open New Tab"),
        TFormat("Could not open a new tab with {0}.", T(shell.Label)));
  }

  async Task RunServerMenuActionAsync(string id)
  {
    var action = id switch
    {
      AppMenuActions.ServerRestart => ServerBridge.Restart,
      AppMenuActions.ServerStop => ServerBridge.Stop,
      AppMenuActions.ServerStart => ServerBridge.Start,
      _ => null,
    };
    if (action is null)
    {
      ToastCenter.Show(ToastKind.Info, T("Server"), T("Server control is unavailable."));
      return;
    }
    try
    {
      var result = await action();
      ToastCenter.Show(result.Ok ? ToastKind.Info : ToastKind.Error, T("Server"), T(result.Message));
    }
    catch (Exception ex)
    {
      ToastCenter.Show(ToastKind.Error, T("Server"), ex.Message);
    }
  }
}
