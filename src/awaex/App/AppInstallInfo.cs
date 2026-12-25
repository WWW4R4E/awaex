using System;
using System.IO;

namespace awaex;

public static class AppInstallInfo
{
  public static string Location
  {
    get
    {
      try
      {
        var path = Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(path))
          return Path.GetDirectoryName(Path.GetFullPath(path)) ?? AppContext.BaseDirectory;
      }
      catch { }
      return AppContext.BaseDirectory;
    }
  }
}
