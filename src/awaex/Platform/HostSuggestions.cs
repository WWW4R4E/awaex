using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Awaex;
using awaex.Settings.Catalogs;

namespace awaex.Platform;

public enum HostSuggestionKind
{
  History,
  Saved,
  SshConfig,
}

public readonly record struct HostSuggestion(string Label, string Endpoint, string Text, HostSuggestionKind Kind);

// 浮层输入建议：历史成功连接优先，其次 Rex 已保存主机与 ~/.ssh/config 的 Host 别名。
// 只提供候选文本，不触网；按端点去重，避免同一个目标在来源之间重复出现。
public static class HostSuggestions
{
  static (string Path, DateTime Stamp, long Length, IReadOnlyList<HostSuggestion> Entries) _sshCache;

  public static IReadOnlyList<HostSuggestion> All()
  {
    var list = new List<HostSuggestion>();
    foreach (var entry in ConnectHistory.Entries)
      Add(list, new HostSuggestion(LabelOf(entry), ConnectHistory.EndpointOf(entry), entry, HostSuggestionKind.History));

    foreach (var host in ManagedHostCatalog.Hosts)
      AddHost(list, host);
    foreach (var host in HostCatalog.Hosts)
      AddHost(list, host);

    foreach (var ssh in SshConfigEntries())
      Add(list, ssh);
    return list;
  }

  static void AddHost(List<HostSuggestion> list, RexHostInfo host)
  {
    var endpoint = HostCatalog.PreferredEndpoint(host);
    if (string.IsNullOrWhiteSpace(endpoint)) return;
    var label = string.IsNullOrWhiteSpace(host.Label) ? RemoteTargetParser.DeriveLabel(endpoint) : host.Label;
    Add(list, new HostSuggestion(label, endpoint, label + "=" + endpoint, HostSuggestionKind.Saved));
  }

  static void Add(List<HostSuggestion> list, HostSuggestion candidate)
  {
    if (string.IsNullOrWhiteSpace(candidate.Endpoint)) return;
    foreach (var item in list)
      if (RexManagement.SameEndpoint(item.Endpoint, candidate.Endpoint)) return;
    list.Add(candidate);
  }

  static string LabelOf(string entry)
  {
    int eq = entry.IndexOf('=');
    var label = eq > 0 ? entry[..eq].Trim() : entry.Trim();
    return label.Length > 0 ? label : RemoteTargetParser.DeriveLabel(ConnectHistory.EndpointOf(entry));
  }

  static IReadOnlyList<HostSuggestion> SshConfigEntries()
  {
    string home;
    try { home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile); }
    catch { return Array.Empty<HostSuggestion>(); }
    if (string.IsNullOrEmpty(home)) return Array.Empty<HostSuggestion>();

    string path = Path.Combine(home, ".ssh", "config");
    if (!File.Exists(path)) return Array.Empty<HostSuggestion>();
    DateTime stamp;
    long length;
    try
    {
      var info = new FileInfo(path);
      stamp = info.LastWriteTimeUtc;
      length = info.Length;
    }
    catch { return Array.Empty<HostSuggestion>(); }

    var cached = _sshCache;
    if (string.Equals(cached.Path, path, StringComparison.OrdinalIgnoreCase) &&
        cached.Stamp == stamp && cached.Length == length)
      return cached.Entries;

    var entries = ParseSshConfig(path);
    _sshCache = (path, stamp, length, entries);
    return entries;
  }

  static IReadOnlyList<HostSuggestion> ParseSshConfig(string path)
  {
    var list = new List<HostSuggestion>();
    string? alias = null;
    string? user = null;
    string? portText = null;

    void Flush()
    {
      if (alias is null) return;
      if (alias.Length > 0 && !alias.Contains('*') && !alias.Contains('?') && !alias.StartsWith('!'))
      {
        int port = int.TryParse(portText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var p) ? p : 0;
        string endpoint = "ssh://" + (string.IsNullOrEmpty(user) ? string.Empty : user + "@") + alias +
          (port > 0 && port != 22 ? ":" + port.ToString(CultureInfo.InvariantCulture) : string.Empty);
        list.Add(new HostSuggestion(alias, endpoint, alias + "=" + endpoint, HostSuggestionKind.SshConfig));
      }
      alias = null;
      user = null;
      portText = null;
    }

    try
    {
      foreach (var raw in File.ReadLines(path))
      {
        var line = raw.Trim();
        if (line.Length == 0 || line[0] == '#') continue;
        int sep = line.IndexOfAny([' ', '\t', '=']);
        if (sep <= 0) continue;
        string key = line[..sep].Trim();
        string value = line[(sep + 1)..].Trim();
        int comment = value.IndexOf('#');
        if (comment >= 0) value = value[..comment].Trim();
        if (value.Length == 0) continue;

        if (key.Equals("Host", StringComparison.OrdinalIgnoreCase))
        {
          Flush();
          foreach (var part in value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
          {
            if (part.Contains('*') || part.Contains('?') || part.StartsWith('!')) continue;
            alias = part;
            break;
          }
          continue;
        }
        if (alias is null) continue;
        if (key.Equals("User", StringComparison.OrdinalIgnoreCase)) user = value.Trim('"');
        else if (key.Equals("Port", StringComparison.OrdinalIgnoreCase)) portText = value.Trim('"');
      }
      Flush();
    }
    catch { }
    return list;
  }
}
