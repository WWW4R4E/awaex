using System;
using System.Collections.Generic;
using AwAUI;
using AwAUI.Platform;
using Awaex;
using awaex.Notification;
using awaex.Settings;
using awaex.Shell.Interaction;
using awaex.Windowing;
using AwAUI.UI;

namespace awaex.Shell.Services;

// 统一处理 OSC 7501 活动状态与终端 OSC 9/777 通知；系统通知在不支持的宿主上尽力而为。
public sealed class ActivityNotifier(
  RexAppService store,
  PlatformServices platform,
  Func<Window?> getHostWindow,
  Action<Action> postToUi)
{
  string _lastNotifiedTone = string.Empty;
  string? _lastNotifiedBlock;

  public void HandleActivity(RexActivityState state)
  {
    ShowActivityToast(state);
    _ = NotifyActivityAsync(state);
    postToUi(UpdateTaskbarBadge);
  }

  public void ShowTerminalNotification(string title, string body)
  {
    if (!NotificationSettings.ShouldShowTerminalNotifications()) return;
    postToUi(() =>
    {
      ToastCenter.Show(ToastKind.Info, title, body);
      _ = ShowTerminalOsNotificationAsync(title, body);
    });
  }

  // OSC 7501 状态转发到应用内 toast，开关与系统通知相互独立。
  void ShowActivityToast(RexActivityState state)
  {
    if (string.IsNullOrEmpty(state.Tone) || !ToastCenter.ShouldToast(state.Tone)) return;
    var title = "awaex · " + char.ToUpperInvariant(state.Tone[0]) + state.Tone[1..];
    var body = string.IsNullOrEmpty(state.Brief) ? ProgramStatusCatalog.Summary(state) : state.Brief!;
    postToUi(() => ToastCenter.Show(state.Tone, title, body, state.BlockId, state.WindowId));
  }

  // 同一 tone + blockId 不重复提醒。
  async Task NotifyActivityAsync(RexActivityState state)
  {
    if (!ProgramStatusCatalog.ShouldNotify(state.Tone)) return;
    if (state.Tone == _lastNotifiedTone && state.BlockId == _lastNotifiedBlock) return;
    _lastNotifiedTone = state.Tone;
    _lastNotifiedBlock = state.BlockId;
    try
    {
      var svc = platform.Notifications;
      if (svc is null || !svc.IsSupported) return;
      var permission = await svc.GetPermissionAsync();
      if (permission == NotificationPermission.Denied) return;
      await svc.RegisterChannelAsync(new NotificationChannel("awaex.activity", "awaex Agent activity"));
      await svc.ShowAsync(new NotificationRequest
      {
        Id = "awaex-activity-" + (state.BlockId ?? "session"),
        Title = "awaex · " + char.ToUpperInvariant(state.Tone[0]) + state.Tone[1..],
        Body = string.IsNullOrEmpty(state.Brief) ? ProgramStatusCatalog.Summary(state) : state.Brief!,
        ChannelId = "awaex.activity",
        Silent = !ToastCenter.ShouldPlaySystemSound(state.Tone),
      });
      if (ToastCenter.ShouldPlaySystemSound(state.Tone))
        AppServices.PlayNotificationSound?.Invoke(NotificationSettings.SoundForTone(state.Tone));
    }
    catch { /* Notifications are best-effort on headless / unsupported hosts. */ }
  }

  async Task ShowTerminalOsNotificationAsync(string title, string body)
  {
    try
    {
      var svc = platform.Notifications;
      if (svc is null || !svc.IsSupported) return;
      if (await svc.GetPermissionAsync() == NotificationPermission.Denied) return;
      await svc.RegisterChannelAsync(new NotificationChannel("awaex.activity", "awaex Agent activity"));
      bool silent = !NotificationSettings.ShouldPlaySound("working");
      await svc.ShowAsync(new NotificationRequest
      {
        Id = "awaex-terminal-" + Environment.TickCount64.ToString(System.Globalization.CultureInfo.InvariantCulture),
        Title = string.IsNullOrWhiteSpace(title) ? "awaex · Terminal" : title,
        Body = body,
        ChannelId = "awaex.activity",
        Silent = silent,
      });
      if (!silent) AppServices.PlayNotificationSound?.Invoke("Attention");
    }
    catch { /* Notifications are best-effort on headless / unsupported hosts. */ }
  }

  public void UpdateTaskbarBadge()
  {
    _ = store.NotificationSettingsVersion;
    try
    {
      string title = UiPresentation.ActivityBadgeText(store.Windows) + "awaex";
      if (getHostWindow() is { } window) window.Title = title;
    }
    catch { /* Title is best-effort on headless / unsupported hosts. */ }
  }
}
