using System;
using System.IO;
using System.Threading;
using awaex.Platform;
using awaex.Settings.Catalogs;

namespace awaex.Settings;

// 监视 config.ini 与 themes/ 目录：外部钩子改写主题配色或主题选择后自动生效。
// 防抖合并连续写入；配置变化通过 SettingsStore.Changed 的既有订阅者
// （SessionController / 设置页）刷新，主题文件变化则直接 ApplyLive。
public static class ConfigWatcher
{
  const int DebounceMs = 300;
  static FileSystemWatcher? _configWatcher;
  static FileSystemWatcher? _themesWatcher;
  static Timer? _timer;
  static int _pending; // bit0 配置、bit1 主题目录

  public static void Start()
  {
    if (_configWatcher is not null || _themesWatcher is not null) return;
    try
    {
      _timer = new Timer(_ => Flush(), null, Timeout.Infinite, Timeout.Infinite);

      var configPath = SettingsStore.FilePath;
      var configDir = Path.GetDirectoryName(configPath);
      if (!string.IsNullOrEmpty(configDir))
      {
        Directory.CreateDirectory(configDir);
        _configWatcher = new FileSystemWatcher(configDir, Path.GetFileName(configPath))
        {
          NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName | NotifyFilters.CreationTime,
          EnableRaisingEvents = true,
        };
        _configWatcher.Changed += OnConfigEvent;
        _configWatcher.Created += OnConfigEvent;
        _configWatcher.Renamed += OnConfigEvent;
        _configWatcher.Deleted += OnConfigEvent;
      }

      var themesDir = ThemeStore.DirectoryPath();
      Directory.CreateDirectory(themesDir);
      _themesWatcher = new FileSystemWatcher(themesDir)
      {
        NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName | NotifyFilters.CreationTime,
        EnableRaisingEvents = true,
      };
      _themesWatcher.Changed += OnThemeEvent;
      _themesWatcher.Created += OnThemeEvent;
      _themesWatcher.Deleted += OnThemeEvent;
      _themesWatcher.Renamed += OnThemeEvent;
    }
    catch (Exception ex) { Diag.Write($"config-watch: start failed: {ex.Message}"); }
  }

  static void OnConfigEvent(object sender, FileSystemEventArgs e) => Schedule(1);
  static void OnThemeEvent(object sender, FileSystemEventArgs e) => Schedule(2);

  static void Schedule(int bit)
  {
    Interlocked.Or(ref _pending, bit);
    try { _timer?.Change(DebounceMs, Timeout.Infinite); } catch { }
  }

  static void Flush()
  {
    int pending = Interlocked.Exchange(ref _pending, 0);
    if (pending == 0) return;
    Apply(pending);
  }

  // 供外部钩子路径（AppInstance 的 --reload-theme 参数）复用：bit1 主题、bit0 配置。
  public static void Apply(int pendingBits)
  {
    try
    {
      if ((pendingBits & 2) != 0)
      {
        ThemeStore.Reload();
        ThemePalette.ApplyLive();
        return;
      }
      if ((pendingBits & 1) != 0)
      {
        SettingsStore.Reload();
        ThemePalette.ApplyLive();
      }
    }
    catch (Exception ex) { Diag.Write($"config-watch: reload failed: {ex.Message}"); }
  }
}
