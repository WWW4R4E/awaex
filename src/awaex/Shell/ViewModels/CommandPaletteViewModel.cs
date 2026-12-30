using System;
using System.ComponentModel;
using AwAUI.Mvvm;
using awaex.Shell.Interaction;
using awaex.Shell.Services;

namespace awaex.Shell.ViewModels;

// 命令面板候选投影：按输入过滤命令 id，执行委托给 MainViewModel 统一派发。
public sealed class CommandPaletteViewModel : ObservableObject
{
  readonly RexAppService _server;
  readonly Action<string>? _onRun;
  CollectionView<string> _commandsView;
  string _query = string.Empty;

  public CommandPaletteViewModel(RexAppService server, Action<string>? onRun = null)
  {
    _server = server;
    _onRun = onRun;
    _commandsView = BuildView();
    ((INotifyPropertyChanged)_server).PropertyChanged += OnServerPropertyChanged;
    RunCommandCommand = new RelayCommand<string>(id =>
    {
      if (!string.IsNullOrEmpty(id)) _onRun?.Invoke(id);
    });
  }

  public string Query
  {
    get => _query;
    set
    {
      if (SetProperty(ref _query, value ?? string.Empty))
        _commandsView.Refresh();
    }
  }

  public CollectionView<string> CommandsView => _commandsView;
  public RelayCommand<string> RunCommandCommand { get; }

  public static string DescribeChord(string id) => UiPresentation.DescribeChord(id);

  CollectionView<string> BuildView() =>
    new(_server.PaletteCommandIds ?? []) { Filter = MatchesQuery };

  bool MatchesQuery(string id) =>
    Query.Length == 0 || id.Contains(Query, StringComparison.OrdinalIgnoreCase);

  void OnServerPropertyChanged(object? sender, PropertyChangedEventArgs e)
  {
    if (e.PropertyName != nameof(RexAppService.PaletteCommandIds)) return;
    var old = _commandsView;
    _commandsView = BuildView();
    old.Dispose();
    RaisePropertyChanged(nameof(CommandsView));
  }
}
