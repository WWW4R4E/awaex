using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using awaex.Settings;

namespace awaex.Plugins;

// 解析配置目录并读取用户 init.lua（及 plugins/*.lua），由主窗口经 client.set_script 发给 Rex。
public static class ClientLuaConfig
{
  public const string AppDirectoryName = "awaex";
  public const string InitFileName = "init.lua";
  public const string PluginsDirectoryName = "plugins";

  // 设置 ▸ Plugins ▸ 插件目录非空时优先；否则平台配置目录，回退 ~/.config/awaex。
  public static string ResolveConfigDirectory()
  {
    string configured = string.Empty;
    try { configured = SettingsStore.GetString("plugins.dir") ?? string.Empty; }
    catch { }

    if (!string.IsNullOrWhiteSpace(configured))
      return ExpandHome(configured.Trim());

    string? config = null;
    try { config = SettingsStore.Platform?.Paths.Config; }
    catch { }

    if (string.IsNullOrWhiteSpace(config))
      return Path.Combine(DefaultConfigRoot(), AppDirectoryName);

    config = config!.Trim();
    try
    {
      var trimmed = config.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
      var leaf = Path.GetFileName(trimmed);
      if (string.Equals(leaf, AppDirectoryName, StringComparison.OrdinalIgnoreCase))
        return config;

      // 桌面条目程序集为 "awaex.Desktop"，这会使 AppPaths.Config 指向 ~/.config/awaex.Desktop；文档中说明的配置目录为 ~/.config/awaex。
      if (leaf.StartsWith(AppDirectoryName + ".", StringComparison.OrdinalIgnoreCase)
        || leaf.StartsWith(AppDirectoryName + "-", StringComparison.OrdinalIgnoreCase))
      {
        var parent = Path.GetDirectoryName(trimmed);
        if (!string.IsNullOrEmpty(parent))
          return Path.Combine(parent, AppDirectoryName);
      }
    }
    catch { }
    return config;
  }

  public static string DefaultPluginsDirectory() => Path.Combine(ResolveConfigDirectory(), PluginsDirectoryName);

  public static string ResolveInitLuaPath()
  {
    var directory = ResolveConfigDirectory();
    if (LooksLikeLuaFile(directory)) return directory;
    return Path.Combine(directory, InitFileName);
  }

  // 插件禁用或 init.lua 缺失时返回空列表；错误经 error 输出，不抛异常。
  public static IReadOnlyList<ClientScript> LoadScripts() => LoadScripts(out _);

  public static IReadOnlyList<ClientScript> LoadScripts(out string? error)
  {
    error = null;
    var scripts = new List<ClientScript>();
    try
    {
      bool enabled = true;
      try { enabled = SettingsStore.GetBool("plugins.enabled"); }
      catch { }
      if (!enabled) return scripts;

      var directory = ResolveConfigDirectory();
      if (string.IsNullOrWhiteSpace(directory)) return scripts;

      string initPath;
      string? pluginsDirectory = null;
      if (LooksLikeLuaFile(directory))
      {
        initPath = directory;
      }
      else
      {
        initPath = Path.Combine(directory, InitFileName);
        pluginsDirectory = Path.Combine(directory, PluginsDirectoryName);
      }

      if (File.Exists(initPath))
      {
        var source = ReadText(initPath, ref error);
        if (source is not null)
          scripts.Add(new ClientScript(InitFileName, source));
      }

      if (pluginsDirectory is not null && Directory.Exists(pluginsDirectory))
      {
        string[] files;
        try { files = Directory.GetFiles(pluginsDirectory, "*.lua", SearchOption.TopDirectoryOnly); }
        catch (Exception ex)
        {
          error = AppendError(error, ex.Message);
          files = Array.Empty<string>();
        }
        Array.Sort(files, StringComparer.Ordinal);
        foreach (var file in files)
        {
          var source = ReadText(file, ref error);
          if (source is null) continue;
          var name = PluginsDirectoryName + "/" + Path.GetFileName(file);
          scripts.Add(new ClientScript(name, source));
        }
      }
    }
    catch (Exception ex)
    {
      error = AppendError(error, ex.Message);
    }
    return scripts;
  }

  public static string ExpandHome(string path)
  {
    if (string.IsNullOrWhiteSpace(path)) return path;
    var trimmed = path.Trim();
    if (trimmed == "~") return HomeDirectory();
    if (trimmed.StartsWith("~/", StringComparison.Ordinal)
      || trimmed.StartsWith("~\\", StringComparison.Ordinal))
    {
      var home = HomeDirectory();
      if (home.Length > 0)
        return Path.Combine(home, trimmed.Substring(2));
    }
    return trimmed;
  }

  static bool LooksLikeLuaFile(string path) =>
    path.EndsWith(".lua", StringComparison.OrdinalIgnoreCase) && File.Exists(path);

  static string? ReadText(string path, ref string? error)
  {
    try
    {
      return File.ReadAllText(path);
    }
    catch (Exception ex)
    {
      error = AppendError(error, ex.Message);
      return null;
    }
  }

  static string AppendError(string? current, string message) =>
    string.IsNullOrWhiteSpace(current) ? message : current + "; " + message;

  static string HomeDirectory()
  {
    try
    {
      var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
      if (!string.IsNullOrWhiteSpace(home)) return home;
    }
    catch { }
    var env = Environment.GetEnvironmentVariable("HOME");
    if (!string.IsNullOrWhiteSpace(env)) return env!;
    try { return Environment.GetFolderPath(Environment.SpecialFolder.Personal) ?? string.Empty; }
    catch { return string.Empty; }
  }

  static string DefaultConfigRoot()
  {
    try
    {
      if (OperatingSystem.IsWindows())
      {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        if (!string.IsNullOrWhiteSpace(appData)) return appData;
      }
      else if (OperatingSystem.IsMacOS())
      {
        var home = HomeDirectory();
        if (home.Length > 0) return Path.Combine(home, "Library", "Application Support");
      }
      else
      {
        var xdg = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        if (!string.IsNullOrWhiteSpace(xdg)) return xdg!;
        var home = HomeDirectory();
        if (home.Length > 0) return Path.Combine(home, ".config");
      }
      var fallback = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
      if (!string.IsNullOrWhiteSpace(fallback)) return fallback;
    }
    catch { }
    return Path.GetTempPath();
  }
}
