using System;
using System.Collections.Generic;
using awaex.Settings;

namespace awaex.Platform;

// 连接成功的「标签=连接串」按使用时间排序，只作为浮层候选与预填，不参与拨号；
// 清单一律写进 config.ini，口令仍然单独走平台安全存储。
public static class ConnectHistory
{
  public const string Key = "remote_hosts.history";
  const int MaxEntries = 8;

  public static IReadOnlyList<string> Entries
  {
    get
    {
      var raw = SettingsStore.GetString(Key);
      if (raw.Length == 0) return Array.Empty<string>();
      var list = new List<string>(MaxEntries);
      foreach (var item in raw.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        list.Add(item);
      return list;
    }
  }

  // 同一目标（忽略标签差异）只保留最近一次，避免候选里堆重复端点。
  public static void Record(string label, string endpoint)
  {
    if (string.IsNullOrWhiteSpace(endpoint)) return;
    var entry = (string.IsNullOrWhiteSpace(label) ? endpoint : label.Trim() + "=" + endpoint.Trim());
    var kept = new List<string>(MaxEntries) { entry };
    foreach (var item in Entries)
    {
      if (kept.Count >= MaxEntries) break;
      if (SameTarget(item, endpoint)) continue;
      kept.Add(item);
    }
    SettingsStore.SetString(Key, string.Join('\n', kept));
  }

  public static void Remove(string endpoint)
  {
    if (string.IsNullOrWhiteSpace(endpoint)) return;
    var kept = new List<string>(MaxEntries);
    foreach (var item in Entries)
      if (!SameTarget(item, endpoint)) kept.Add(item);
    SettingsStore.SetString(Key, string.Join('\n', kept));
  }

  // 候选项里等号右边就是 endpoint；裸地址没有等号，整串即 endpoint。
  public static string EndpointOf(string entry)
  {
    int eq = entry.IndexOf('=');
    return eq >= 0 ? entry[(eq + 1)..].Trim() : entry.Trim();
  }

  static bool SameTarget(string entry, string endpoint)
    => string.Equals(EndpointOf(entry), endpoint.Trim(), StringComparison.OrdinalIgnoreCase);
}
