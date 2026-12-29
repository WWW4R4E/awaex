using System;
using System.Threading;
using System.Threading.Tasks;
using Awaex;
using Awaex.Protocol;

namespace awaex.Platform;

// 订阅本机 home 服务的 hosts_changed，让官方客户端连接/断开主机时 awaex 的目录同步变化。
public sealed class ManagedHostWatcher : IAsyncDisposable
{
  readonly string _endpoint;
  readonly Action _onChanged;
  readonly CancellationTokenSource _cts = new();
  RexApi? _api;

  public ManagedHostWatcher(string endpoint, Action onChanged)
  {
    _endpoint = endpoint;
    _onChanged = onChanged;
    _ = RunAsync();
  }

  async Task RunAsync()
  {
    while (!_cts.IsCancellationRequested)
    {
      RexApi? api = null;
      try
      {
        api = new RexApi();
        api.Control.EventReceived += OnEvent;
        var dropped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        api.Control.StateChanged += (state, _) =>
        {
          if (state is RexConnectionState.Disconnected or RexConnectionState.Error) dropped.TrySetResult();
        };
        await api.ConnectAsync(_endpoint, _cts.Token).ConfigureAwait(false);
        await api.AttachAllAsync("all", _cts.Token).ConfigureAwait(false);
        _api = api;
        Diag.Write("WATCHER attached");
        // 只靠事件驱动；连接掉了再重连，不轮询 hosts.list。
        await dropped.Task.WaitAsync(_cts.Token).ConfigureAwait(false);
      }
      catch (OperationCanceledException) when (_cts.IsCancellationRequested) { break; }
      catch
      {
        if (api is not null)
        {
          api.Control.EventReceived -= OnEvent;
          try { await api.DisposeAsync().ConfigureAwait(false); } catch { }
        }
        _api = null;
        try { await Task.Delay(2000, _cts.Token).ConfigureAwait(false); } catch { break; }
      }
    }
  }

  void OnEvent(RexControlEvent ev)
  {
    if (ev.InnerType == "hosts_changed")
    {
      Diag.Write("WATCHER hosts_changed");
      try { _onChanged(); } catch { }
    }
  }

  public async ValueTask DisposeAsync()
  {
    _cts.Cancel();
    var api = _api;
    _api = null;
    if (api is not null)
    {
      api.Control.EventReceived -= OnEvent;
      try { await api.DisposeAsync().ConfigureAwait(false); } catch { }
    }
    _cts.Dispose();
  }
}
