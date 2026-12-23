using System;
using System.IO;

namespace awaex;

/// <summary>Information about the running awaex installation, independent of the Rex server.</summary>
public static class AppInstallInfo
{
	/// <summary>Directory containing the running awaex executable.</summary>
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
