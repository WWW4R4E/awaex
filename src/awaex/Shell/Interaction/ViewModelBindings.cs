using System;
using System.Collections.Generic;
using System.ComponentModel;
using AwAUI.Mvvm;
using AwAUI.UI;

namespace awaex.Shell.Interaction;

// 组件内按需创建 ObservableStateAdapter，统一在 OnUnmount 释放。
public sealed class ViewModelBindings : IDisposable
{
  readonly List<IDisposable> _adapters = [];
  readonly Dictionary<string, IDisposable> _byKey = new(StringComparer.Ordinal);

  public State<T> For<TSource, T>(TSource source, string propertyName, Func<T> read, Action<T>? write = null)
    where TSource : class
  {
    var key = source.GetType().FullName + "." + propertyName;
    if (_byKey.TryGetValue(key, out var existing)) return ((ObservableStateAdapter<T>)existing).State;
    // .awaui 语言服务看不到 ObservableObject 的 INPC 实现，转换推迟到桥接内部。
    INotifyPropertyChanged notifier = (INotifyPropertyChanged)source;
    var adapter = ObservableStateAdapter.For(notifier, propertyName,
      _ => read(),
      (_, v) => { if (write is not null) write(v); });
    _adapters.Add(adapter);
    _byKey[key] = adapter;
    return adapter.State;
  }

  public void Dispose()
  {
    foreach (var a in _adapters) a.Dispose();
    _adapters.Clear();
    _byKey.Clear();
  }
}
