using System;
using System.Collections.Generic;
using System.ComponentModel;
using AwAUI.Mvvm;
using AwAUI.Platform;
using Awaex;
using awaex.Notification;
using awaex.Settings;
using awaex.Shell.Interaction;
using awaex.Shell.Models;
using awaex.Shell.Services;

namespace awaex.Shell.ViewModels;

// 窗格操作、scrollback 查找与撰写缓冲（compose）；草稿按 blockId 独立保存。
public sealed class WorkspaceViewModel : ObservableObject
{
  readonly RexAppService _server;
  readonly ShellViewModel? _shell;
  readonly HostViewModel? _hosts;
  readonly Dictionary<string, string> _composeDrafts = new(StringComparer.Ordinal);
  readonly Dictionary<string, IReadOnlyList<ComposeAttachment>> _composeAttachmentDrafts = new(StringComparer.Ordinal);

  bool _findOpen;
  string _findQuery = string.Empty;
  int _findTotal;
  int _findSelected = -1;
  bool _findRegex;
  bool _findCaseSensitive;
  string _composeBlockId = string.Empty;
  string _composeText = string.Empty;
  IReadOnlyList<ComposeAttachment> _composeAttachments = [];

  public WorkspaceViewModel(RexAppService server, ShellViewModel? shell = null, HostViewModel? hosts = null)
  {
    _server = server;
    _shell = shell;
    _hosts = hosts;
    ((INotifyPropertyChanged)_server).PropertyChanged += OnServerPropertyChanged;

    SplitHorizontalCommand = new RelayCommand(() => _ = SplitAndMaybeBalanceAsync("horizontal"));
    SplitVerticalCommand = new RelayCommand(() => _ = SplitAndMaybeBalanceAsync("vertical"));
    SplitDirectionCommand = new RelayCommand<string>(direction =>
    {
      if (!string.IsNullOrEmpty(direction)) SplitDirection(direction);
    });
    ToggleBlockZoomCommand = new RelayCommand(() => _ = _server.Controller?.ZoomBlockAsync(null, null));
    LayerFocusedBlockCommand = new RelayCommand(LayerFocusedBlock);
    BalanceBlocksCommand = new RelayCommand(() => _ = BalanceBlocksAsync());
    CloseFocusedBlockOrWindowCommand = new RelayCommand(CloseFocusedBlockOrWindow);
    CloseOtherBlocksCommand = new RelayCommand(CloseOtherBlocks);
    ResizeFocusedBlockCommand = new RelayCommand<(bool, double)>(p => ResizeFocusedBlock(p.Item1, p.Item2));
    ClearFocusedTerminalCommand = new RelayCommand(ClearFocusedTerminal);
    ResetFocusedTerminalCommand = new RelayCommand(ResetFocusedTerminal);
    CopyFocusedBlockIdCommand = new RelayCommand(CopyFocusedBlockId);
    CopyCommand = new RelayCommand(() => _ = CopySelectionAsync());
    PasteCommand = new RelayCommand<string?>(blockId => _ = PasteFromClipboardAsync(blockId));
    ToggleComposeCommand = new RelayCommand(ToggleCompose);
    OpenComposeCommand = new RelayCommand<(string, string?)>(p => OpenCompose(p.Item1, p.Item2));
    CloseComposeCommand = new RelayCommand(() => CloseCompose());
    OnComposeTextChangedCommand = new RelayCommand<string>(text => OnComposeTextChanged(text ?? string.Empty));
    OnComposeAttachmentsChangedCommand = new RelayCommand<IReadOnlyList<ComposeAttachment>>(items =>
    {
      if (items is not null) OnComposeAttachmentsChanged(items);
    });
    OpenFindCommand = new RelayCommand(OpenFind);
    CloseFindCommand = new RelayCommand(CloseFind);
    FindNextCommand = new RelayCommand(FindNext);
    FindPreviousCommand = new RelayCommand(FindPrevious);
    OnFindQueryChangedCommand = new RelayCommand<string>(query => OnFindQueryChanged(query ?? string.Empty));
    OnFindRegexChangedCommand = new RelayCommand<bool>(OnFindRegexChanged);
    OnFindCaseSensitiveChangedCommand = new RelayCommand<bool>(OnFindCaseSensitiveChanged);
  }

  // ── 投影属性 ──

  public IReadOnlyList<TerminalBlock> Blocks => _server.Blocks;
  public IReadOnlyList<DividerRect> Dividers => _server.Dividers;
  public IReadOnlyList<RexLayerInfo> Layers => _server.Layers;
  public string FocusedBlockId => _server.FocusedBlockId;
  public int Rows => _server.Rows;
  public bool CanvasReady => _server.CanvasReady;
  public CommonSettings.TerminalOptions TerminalOptions => _server.TerminalOptions;
  public bool ShowBlockError => _server.ShowBlockError;

  // ── 查找与撰写状态 ──

  public bool FindOpen { get => _findOpen; set => SetProperty(ref _findOpen, value); }
  public string FindQuery { get => _findQuery; set => SetProperty(ref _findQuery, value); }
  public int FindTotal { get => _findTotal; set => SetProperty(ref _findTotal, value); }
  public int FindSelected { get => _findSelected; set => SetProperty(ref _findSelected, value); }
  public bool FindRegex { get => _findRegex; set => SetProperty(ref _findRegex, value); }
  public bool FindCaseSensitive { get => _findCaseSensitive; set => SetProperty(ref _findCaseSensitive, value); }
  public string ComposeBlockId { get => _composeBlockId; set => SetProperty(ref _composeBlockId, value); }
  public string ComposeText { get => _composeText; set => SetProperty(ref _composeText, value); }
  public IReadOnlyList<ComposeAttachment> ComposeAttachments
  {
    get => _composeAttachments;
    set => SetProperty(ref _composeAttachments, value);
  }

  // ── 命令 ──

  public RelayCommand SplitHorizontalCommand { get; }
  public RelayCommand SplitVerticalCommand { get; }
  public RelayCommand<string> SplitDirectionCommand { get; }
  public RelayCommand ToggleBlockZoomCommand { get; }
  public RelayCommand LayerFocusedBlockCommand { get; }
  public RelayCommand BalanceBlocksCommand { get; }
  public RelayCommand CloseFocusedBlockOrWindowCommand { get; }
  public RelayCommand CloseOtherBlocksCommand { get; }
  public RelayCommand<(bool, double)> ResizeFocusedBlockCommand { get; }
  public RelayCommand ClearFocusedTerminalCommand { get; }
  public RelayCommand ResetFocusedTerminalCommand { get; }
  public RelayCommand CopyFocusedBlockIdCommand { get; }
  public RelayCommand CopyCommand { get; }
  public RelayCommand<string?> PasteCommand { get; }
  public RelayCommand ToggleComposeCommand { get; }
  public RelayCommand<(string, string?)> OpenComposeCommand { get; }
  public RelayCommand CloseComposeCommand { get; }
  public RelayCommand<string> OnComposeTextChangedCommand { get; }
  public RelayCommand<IReadOnlyList<ComposeAttachment>> OnComposeAttachmentsChangedCommand { get; }
  public RelayCommand OpenFindCommand { get; }
  public RelayCommand CloseFindCommand { get; }
  public RelayCommand FindNextCommand { get; }
  public RelayCommand FindPreviousCommand { get; }
  public RelayCommand<string> OnFindQueryChangedCommand { get; }
  public RelayCommand<bool> OnFindRegexChangedCommand { get; }
  public RelayCommand<bool> OnFindCaseSensitiveChangedCommand { get; }

  // ── 窗格操作 ──

  public void SplitDirection(string direction)
  {
    if (direction != "auto") { _ = _server.Controller?.NewSplitAsync(direction); return; }
    foreach (var p in Blocks)
    {
      if (!string.Equals(p.BlockId, FocusedBlockId, StringComparison.Ordinal)) continue;
      _ = _server.Controller?.NewSplitAsync(p.Rect.W >= p.Rect.H ? "right" : "down");
      return;
    }
    _ = _server.Controller?.NewSplitAsync("right");
  }

  async Task SplitAndMaybeBalanceAsync(string direction)
  {
    var c = _server.Controller;
    if (c is null) return;
    await c.NewSplitAsync(direction);
    if (SettingsStore.GetBool("interface.autobalance_splits"))
      await c.BalanceBlocksAsync();
  }

  public void FocusDirection(string direction) => _ = _server.Controller?.FocusDirectionAsync(direction);

  public void SwapFocusedWithDirection(string direction)
  {
    var focused = FocusedBlockId;
    var blocks = Blocks;
    if (blocks.Count < 2 || string.IsNullOrEmpty(focused)) return;
    TerminalBlock? self = null;
    foreach (var p in blocks)
      if (string.Equals(p.BlockId, focused, StringComparison.Ordinal)) { self = p; break; }
    if (self is null) return;
    double cx = self.Rect.X + self.Rect.W / 2;
    double cy = self.Rect.Y + self.Rect.H / 2;
    TerminalBlock? best = null;
    double bestDist = double.MaxValue;
    foreach (var p in blocks)
    {
      if (string.Equals(p.BlockId, focused, StringComparison.Ordinal)) continue;
      double px = p.Rect.X + p.Rect.W / 2;
      double py = p.Rect.Y + p.Rect.H / 2;
      bool aligned = direction switch
      {
        "left" => px < cx - 1 && py > self.Rect.Y && py < self.Rect.Y + self.Rect.H,
        "right" => px > cx + 1 && py > self.Rect.Y && py < self.Rect.Y + self.Rect.H,
        "up" => py < cy - 1 && px > self.Rect.X && px < self.Rect.X + self.Rect.W,
        "down" => py > cy + 1 && px > self.Rect.X && px < self.Rect.X + self.Rect.W,
        _ => false,
      };
      if (!aligned) continue;
      double d = Math.Abs(px - cx) + Math.Abs(py - cy);
      if (d < bestDist) { bestDist = d; best = p; }
    }
    if (best is not null) _ = _server.Controller?.SwapBlocksAsync(focused, best.BlockId);
  }

  public void SwapFocusedWithNext()
  {
    var focused = FocusedBlockId;
    var blocks = Blocks;
    if (blocks.Count < 2 || string.IsNullOrEmpty(focused)) return;
    for (int i = 0; i < blocks.Count; i++)
    {
      if (!string.Equals(blocks[i].BlockId, focused, StringComparison.Ordinal)) continue;
      string next = blocks[(i + 1) % blocks.Count].BlockId;
      _ = _server.Controller?.SwapBlocksAsync(focused, next);
      return;
    }
  }

  public async Task BalanceBlocksAsync()
  {
    var c = _server.Controller;
    if (c is null) return;
    bool ok = await c.BalanceBlocksAsync();
    if (!ok && _shell is not null) _shell.ActionHint = "Balance Splits 失败";
  }

  public void LayerFocusedBlock()
  {
    var focused = FocusedBlockId;
    if (string.IsNullOrEmpty(focused))
    {
      if (_shell is not null) _shell.ActionHint = "没有可浮动的面板";
      return;
    }
    var block = _server.Controller?.GetBlock(focused);
    if (block is null || block.IsLayer)
    {
      if (_shell is not null) _shell.ActionHint = "当前面板已是浮动面板";
      return;
    }
    var corner = SettingsStore.GetString("interface.layer_taskbar_corner");
    double width = 0.7, height = 0.65, margin = 0.02;
    double x = corner.Contains("Left", StringComparison.OrdinalIgnoreCase) ? margin : 1 - margin - width;
    double y = corner.Contains("Top", StringComparison.OrdinalIgnoreCase) ? margin : 1 - margin - height;
    _ = _server.Controller?.LayerBlockAsync(focused, x, y, width, height);
  }

  public void CloseFocusedBlockOrWindow()
  {
    var focused = FocusedBlockId;
    if (focused.Length != 0)
    {
      var block = _server.Controller?.GetBlock(focused);
      if (block?.Layer is { LayerId: { Length: > 0 } layerId })
      {
        _ = _server.Controller?.CloseLayerAsync(layerId);
        return;
      }
      if (Blocks.Count > 1)
      {
        _ = CloseBlockAndMaybeBalanceAsync(focused);
        return;
      }
    }
    if (_hosts is not null) _ = _hosts.CloseWindowAsync(_server.ActiveWindowId);
    else _ = _server.Controller?.CloseWindowAsync(_server.ActiveWindowId);
  }

  async Task CloseBlockAndMaybeBalanceAsync(string blockId)
  {
    var c = _server.Controller;
    if (c is null) return;
    await c.CloseBlockAsync(blockId);
    if (SettingsStore.GetBool("interface.autobalance_splits"))
      await c.BalanceBlocksAsync();
  }

  public void CloseOtherBlocks()
  {
    var focused = FocusedBlockId;
    foreach (var p in Blocks)
    {
      if (string.Equals(p.BlockId, focused, StringComparison.Ordinal)) continue;
      if (p.Layer is { LayerId: { Length: > 0 } layerId })
        _ = _server.Controller?.CloseLayerAsync(layerId);
      else
        _ = _server.Controller?.CloseBlockAsync(p.BlockId);
    }
  }

  public void ResizeFocusedBlock(bool horizontal, double delta)
  {
    var focused = FocusedBlockId;
    if (string.IsNullOrEmpty(focused)) return;
    foreach (var d in Dividers)
    {
      if (d.Axis != (horizontal ? RexLayoutAxis.Horizontal : RexLayoutAxis.Vertical)) continue;
      if (!string.Equals(d.BeforeBlockId, focused, StringComparison.Ordinal) &&
          !string.Equals(d.AfterBlockId, focused, StringComparison.Ordinal)) continue;
      if (d.Index >= d.Shares.Count) continue;
      if (string.IsNullOrEmpty(d.BeforeBlockId) || string.IsNullOrEmpty(d.AfterBlockId)) continue;
      double ratio = d.Shares[d.Index];
      bool isBefore = string.Equals(d.BeforeBlockId, focused, StringComparison.Ordinal);
      double next = Math.Clamp(ratio + (isBefore ? delta : -delta), 0.05, 0.95);
      _ = _server.Controller?.ResizeBlockAsync(d.BeforeBlockId!, d.AfterBlockId!,
        horizontal ? "horizontal" : "vertical", next);
      return;
    }
  }

  public void ClearFocusedTerminal()
  {
    var focused = FocusedBlockId;
    if (focused.Length != 0) _ = _server.Controller?.ClearTerminalAsync(focused);
  }

  public void ResetFocusedTerminal()
  {
    var focused = FocusedBlockId;
    if (focused.Length != 0) _ = _server.Controller?.ResetTerminalAsync(focused);
  }

  public void CopyFocusedBlockId()
  {
    var focused = FocusedBlockId;
    if (focused.Length == 0) return;
    try { _ = _server.GetPlatform().Clipboard.SetTextAsync(focused); } catch { }
  }

  public void ScrollToTop() => _server.Controller?.ScrollToTop();
  public void ScrollToBottom() => _server.Controller?.ScrollToBottom();
  public void ScrollByPage(int sign) => _server.Controller?.ScrollBy(sign * Rows);

  public void SelectAllInBlock()
  {
    if (_shell is not null) _shell.ActionHint = string.Empty;
    var c = _server.Controller;
    c?.SelectAll();
    if (c?.HasSelection != true && _shell is not null) _shell.ActionHint = "Select All 需终端选择支持";
  }

  // ── scrollback 查找 ──

  public void OpenFind()
  {
    FindOpen = true;
    _shell?.CloseAllOverlays();
    _server.Controller?.SetSearchMode(FindRegex, FindCaseSensitive);
    RerunFind(selectFirst: true);
  }

  public void CloseFind()
  {
    FindOpen = false;
    var c = _server.Controller;
    c?.SetSearchNeedle(null);
    c?.RunSearch();
    c?.ClearSelection();
    FindTotal = 0;
    FindSelected = -1;
  }

  public void OnFindQueryChanged(string query)
  {
    FindQuery = query ?? string.Empty;
    RerunFind(selectFirst: true);
  }

  public void OnFindRegexChanged(bool regex)
  {
    FindRegex = regex;
    _server.Controller?.SetSearchMode(regex, FindCaseSensitive);
    RerunFind(selectFirst: true);
  }

  public void OnFindCaseSensitiveChanged(bool caseSensitive)
  {
    FindCaseSensitive = caseSensitive;
    _server.Controller?.SetSearchMode(FindRegex, caseSensitive);
    RerunFind(selectFirst: true);
  }

  public void FindNext() => FindStep(false);
  public void FindPrevious() => FindStep(true);

  public void FindStep(bool backwards)
  {
    var c = _server.Controller;
    if (!FindOpen)
    {
      if (FindQuery.Length == 0) { OpenFind(); return; }
      c?.SetSearchMode(FindRegex, FindCaseSensitive);
      c?.SetSearchNeedle(FindQuery);
      c?.RunSearch();
      if ((c?.SearchTotalMatches ?? 0) > 0) c?.SearchSelect(backwards);
      RefreshFindCounts();
      return;
    }
    c?.SearchSelect(backwards);
    RefreshFindCounts();
  }

  void RerunFind(bool selectFirst)
  {
    var c = _server.Controller;
    c?.SetSearchNeedle(FindQuery);
    c?.RunSearch();
    int total = c?.SearchTotalMatches ?? 0;
    int selected = c?.SearchSelectedIndex ?? -1;
    if (selectFirst && total > 0 && selected < 0) c?.SearchSelect(false);
    RefreshFindCounts();
  }

  void RefreshFindCounts()
  {
    var c = _server.Controller;
    FindTotal = c?.SearchTotalMatches ?? 0;
    FindSelected = c?.SearchSelectedIndex ?? -1;
  }

  // ── 撰写缓冲与剪贴板 ──

  public void ToggleCompose()
  {
    var blockId = FocusedBlockId;
    if (blockId.Length == 0) return;
    if (string.Equals(ComposeBlockId, blockId, StringComparison.Ordinal)) CloseCompose();
    else OpenCompose(blockId, null);
  }

  public void OpenCompose(string blockId, string? appendText)
  {
    var current = ComposeBlockId;
    if (current.Length > 0 && !string.Equals(current, blockId, StringComparison.Ordinal))
    {
      _composeDrafts[current] = ComposeText;
      _composeAttachmentDrafts[current] = ComposeAttachments;
    }
    var draft = _composeDrafts.TryGetValue(blockId, out var saved) ? saved : string.Empty;
    if (!string.IsNullOrEmpty(appendText))
      draft = draft.Length == 0 ? appendText : draft + (draft.EndsWith('\n') ? string.Empty : "\n") + appendText;
    _composeDrafts[blockId] = draft;
    ComposeText = draft;
    ComposeAttachments = _composeAttachmentDrafts.TryGetValue(blockId, out var savedAttachments)
      ? savedAttachments : [];
    ComposeBlockId = blockId;
  }

  public void CloseCompose(bool clear = false)
  {
    var blockId = ComposeBlockId;
    if (blockId.Length == 0) return;
    if (clear)
    {
      _composeDrafts.Remove(blockId);
      _composeAttachmentDrafts.Remove(blockId);
      ComposeText = string.Empty;
      ComposeAttachments = [];
    }
    else
    {
      _composeDrafts[blockId] = ComposeText;
      _composeAttachmentDrafts[blockId] = ComposeAttachments;
    }
    ComposeBlockId = string.Empty;
  }

  public void OnComposeTextChanged(string text)
  {
    ComposeText = text;
    var blockId = ComposeBlockId;
    if (blockId.Length > 0) _composeDrafts[blockId] = text;
  }

  public void OnComposeAttachmentsChanged(IReadOnlyList<ComposeAttachment> items)
  {
    ComposeAttachments = items;
    var blockId = ComposeBlockId;
    if (blockId.Length > 0) _composeAttachmentDrafts[blockId] = items;
  }

  public async Task OnComposeSend(string text)
  {
    var blockId = ComposeBlockId;
    CloseCompose(clear: true);
    var c = _server.Controller;
    if (c is null || string.IsNullOrEmpty(text)) return;
    if (string.IsNullOrEmpty(blockId))
      await c.SendPasteAsync(text);
    else
      await c.SendPasteToBlockAsync(blockId, text);
    ShowCopyPasteToast("Pasted");
  }

  // 控制字符或 OSC 序列直接粘进终端可能误触发命令/标题改写，先放进 Compose Input 检查。
  static bool IsUnsafePaste(string text)
  {
    foreach (char c in text)
      if (c < 0x20 && c is not ('\n' or '\r' or '\t')) return true;
    return text.Contains('\x1b');
  }

  public async Task PasteFromClipboardAsync(string? blockId = null)
  {
    try
    {
      var text = await _server.GetPlatform().Clipboard.GetTextAsync();
      var c = _server.Controller;
      if (string.IsNullOrEmpty(text) || c is null) return;
      var options = _server.TerminalOptions;
      if (options.TrimTrailingWhitespaceWhenPasting)
        text = text.TrimEnd();
      var target = string.IsNullOrEmpty(blockId) ? FocusedBlockId : blockId;
      var composeId = ComposeBlockId;
      if (composeId.Length > 0 && string.Equals(composeId, target, StringComparison.Ordinal))
      {
        OpenCompose(target, text);
        return;
      }
      bool unsafePaste = IsUnsafePaste(text);
      if ((options.WarnBeforePasting && (text.Contains('\n') || text.Contains('\r'))) ||
          (options.UseComposeInputOnUnsafePaste && unsafePaste))
      {
        OpenCompose(target, text);
        return;
      }
      if (string.IsNullOrEmpty(blockId))
        await c.SendPasteAsync(text);
      else
        await c.SendPasteToBlockAsync(blockId, text);
      ShowCopyPasteToast("Pasted");
    }
    catch { }
  }

  public async Task CopySelectionAsync()
  {
    try
    {
      var c = _server.Controller;
      var selected = c?.GetSelectedText();
      if (string.IsNullOrEmpty(selected))
        selected = _server.GetRoot()?.Selection?.SelectedText;
      if (!string.IsNullOrEmpty(selected))
      {
        await _server.GetPlatform().Clipboard.SetTextAsync(selected);
        c?.FlashSelection();
        ShowCopyPasteToast("Copied");
      }
    }
    catch { }
  }

  void ShowCopyPasteToast(string title)
  {
    if (!_server.TerminalOptions.ShowCopyPasteToasts) return;
    ToastCenter.PushTo(_server.ToastStore, new ToastItem(
      "clipboard-" + Guid.NewGuid().ToString("N"), ToastKind.Info, title, string.Empty, null, null,
      Environment.TickCount64));
  }

  void OnServerPropertyChanged(object? sender, PropertyChangedEventArgs e)
  {
    switch (e.PropertyName)
    {
      case nameof(RexAppService.Blocks):
      case nameof(RexAppService.Dividers):
      case nameof(RexAppService.Layers):
      case nameof(RexAppService.FocusedBlockId):
      case nameof(RexAppService.Rows):
      case nameof(RexAppService.CanvasReady):
      case nameof(RexAppService.TerminalOptions):
      case nameof(RexAppService.ShowBlockError):
        RaisePropertyChanged(e.PropertyName!);
        break;
    }
  }
}
