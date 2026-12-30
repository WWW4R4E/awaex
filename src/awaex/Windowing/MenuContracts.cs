using System;
using System.Collections.Generic;
using Awaex;

namespace awaex.Windowing;

public sealed record NativeMenuState(
  IReadOnlyList<RexWindowInfo> Windows,
  IReadOnlyList<RexSessionEntryInfo> Sessions,
  string ActiveWindowId,
  string CurrentSessionId,
  Func<string, string> DescribeChord,
  bool UpdateAvailable);

public interface INativeMenuTarget
{
  NativeMenuState MenuState { get; }
  void RunMenuCommand(string id);
  void SelectWindow(string id);
  void SelectSession(string id);
  void CheckForUpdates();
  void DownloadUpdate();
}
