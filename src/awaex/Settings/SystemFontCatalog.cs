using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AwAUI.Graphics.Text;
using AwAUI.Text;
using AwAUI.UI;

namespace awaex.Settings;

/// <summary>
/// Enumerates the fonts actually installed on the host and detects real fixed-pitch faces through
/// AwAUI's public font APIs (<see cref="DirectorySystemFontProvider"/> and
/// <see cref="FontCollection"/> / <see cref="FontRegistration.Faces"/>), never a hard-coded list of
/// family names. On AwAUI 0.3.14 <c>TextEngine.Fonts.FamilyNames</c> only lists fonts explicitly
/// registered with the engine (empty on desktop), so system font files are also inspected directly.
/// Monospace detection uses the real <see cref="FontMetrics.IsFixedPitch"/> flag from each face.
/// </summary>
public static class SystemFontCatalog
{
	/// <summary>Generic CSS family offered as the default terminal font.</summary>
	public const string DefaultFamily = "monospace";

	static readonly object Sync = new();
	static readonly IReadOnlyList<string> FallbackFamilies = BuildFallbackFamilies();
	static readonly string[] SystemFontDirectories = BuildSystemFontDirectories();

	static IReadOnlyList<string> _families = Array.Empty<string>();
	static IReadOnlyList<string> _monospace = Array.Empty<string>();
	static object? _lastManager;
	static int _lastManagerFamilyCount = -1;
	static bool _loaded;

	/// <summary>All installed family names, with the generic default first, sorted and de-duplicated.</summary>
	public static IReadOnlyList<string> Families => _loaded ? _families : FallbackFamilies;

	/// <summary>Families whose matched font face reports IsFixedPitch = true.</summary>
	public static IReadOnlyList<string> MonospaceFamilies =>
		_loaded && _monospace.Count > 0 ? _monospace : FallbackFamilies;

	/// <summary>True once real system font families have been enumerated successfully.</summary>
	public static bool IsLoaded => _loaded;

	/// <summary>
	/// Refresh from a UIRoot (main window or settings window). Retries while not loaded and whenever
	/// a new root / font manager exposes a different set of registered families; never caches the
	/// curated fallback as a successful load.
	/// </summary>
	public static void Refresh(UIRoot? root)
	{
		lock (Sync)
		{
			FontManager? manager = null;
			try { manager = root?.TextEngine?.Fonts; } catch { /* best effort */ }

			var registered = TryGetRegisteredFamilies(manager);
			var managerCount = registered.Count;
			if (_loaded && ReferenceEquals(manager, _lastManager) && managerCount == _lastManagerFamilyCount)
				return;

			var all = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			var mono = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

			// 1. Fonts registered with the running TextEngine (headless / custom hosts).
			foreach (var name in registered)
			{
				var family = name.Trim();
				if (family.Length == 0 || IsGenericName(family)) continue;
				all.Add(family);
				if (IsRegisteredFixedPitch(manager, family)) mono.Add(family);
			}

			// 2. Installed system font files via AwAUI's own directory/registry font provider.
			try
			{
				var provider = new DirectorySystemFontProvider(SystemFontDirectories);
				var files = provider.FontFiles;
				if (files is not null && files.Count > 0)
				{
					var probe = new FontCollection();
					foreach (var file in files)
					{
						FontRegistration? registration;
						try { registration = probe.RegisterFile(file, null); }
						catch { continue; } // Single unreadable font file must not break enumeration.
						if (registration?.Faces is null) continue;

						foreach (var face in registration.Faces)
						{
							string? family;
							bool fixedPitch;
							try
							{
								family = face.Descriptor.FamilyName;
								fixedPitch = face.Metrics.IsFixedPitch;
							}
							catch { continue; }

							if (string.IsNullOrWhiteSpace(family) || IsGenericName(family)) continue;
							family = family.Trim();
							all.Add(family);
							if (fixedPitch) mono.Add(family);
						}
					}
				}
			}
			catch
			{
				// Font enumeration is best-effort; the curated fallback stack stays available.
			}

			if (all.Count == 0) return; // Genuine failure: leave _loaded false so the next Refresh retries.

			// If no face reported IsFixedPitch, prefer curated monospace families that are installed.
			if (mono.Count == 0)
				foreach (var name in AppPreferences.MonospaceFonts)
					if (all.Contains(name)) mono.Add(name);

			_families = OrderWithDefaultFirst(all);
			_monospace = OrderWithDefaultFirst(mono);
			_lastManager = manager;
			_lastManagerFamilyCount = managerCount;
			_loaded = true;
		}
	}

	/// <summary>"Show all fonts" off returns measured monospace families; on returns every family.</summary>
	public static IReadOnlyList<string> FamiliesFor(bool showAll)
		=> showAll ? Families : MonospaceFamilies;

	/// <summary>True when a font family exists on this host (case-insensitive).</summary>
	public static bool Contains(string family)
	{
		if (string.IsNullOrWhiteSpace(family)) return false;
		if (string.Equals(family.Trim(), DefaultFamily, StringComparison.OrdinalIgnoreCase)) return true;
		foreach (var f in Families)
			if (string.Equals(f, family, StringComparison.OrdinalIgnoreCase)) return true;
		return false;
	}

	static string[] OrderWithDefaultFirst(IEnumerable<string> families)
	{
		var rest = families
			.Where(f => !string.Equals(f, DefaultFamily, StringComparison.OrdinalIgnoreCase))
			.OrderBy(f => f, StringComparer.OrdinalIgnoreCase);
		return [DefaultFamily, .. rest];
	}

	static IReadOnlyList<string> BuildFallbackFamilies()
		=> OrderWithDefaultFirst(AppPreferences.MonospaceFonts);

	static bool IsGenericName(string name)
		=> string.Equals(name, DefaultFamily, StringComparison.OrdinalIgnoreCase)
		   || string.Equals(name, "sans-serif", StringComparison.OrdinalIgnoreCase)
		   || string.Equals(name, "serif", StringComparison.OrdinalIgnoreCase);

	static IReadOnlyList<string> TryGetRegisteredFamilies(FontManager? manager)
	{
		try { return manager?.FamilyNames ?? Array.Empty<string>(); }
		catch { return Array.Empty<string>(); }
	}

	static bool IsRegisteredFixedPitch(FontManager? manager, string family)
	{
		if (manager is null) return false;
		try
		{
			var query = new FontQuery(new[] { family },
				FontWeight.Normal, FontStyle.Normal, FontStretch.Normal);
			var face = manager.Match(in query);
			return face is not null && face.Metrics.IsFixedPitch;
		}
		catch
		{
			return false;
		}
	}

	static string[] BuildSystemFontDirectories()
	{
		var dirs = new List<string>();
		var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

		void Add(params string[] paths)
		{
			foreach (var path in paths)
				if (!string.IsNullOrWhiteSpace(path)) dirs.Add(path);
		}

		if (OperatingSystem.IsWindows())
		{
			Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Fonts"));
			Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
				"Microsoft", "Windows", "Fonts"));
		}
		else if (OperatingSystem.IsMacOS())
		{
			Add("/System/Library/Fonts", "/System/Library/Fonts/Supplemental", "/Library/Fonts",
				Path.Combine(home, "Library", "Fonts"));
		}
		else if (OperatingSystem.IsAndroid())
		{
			Add("/system/fonts", "/system/product/fonts", "/vendor/fonts", "/data/fonts/files");
		}
		else if (OperatingSystem.IsIOS())
		{
			Add("/System/Library/Fonts", "/System/Library/Fonts/Core");
		}
		else
		{
			Add("/usr/share/fonts", "/usr/local/share/fonts",
				Path.Combine(home, ".local", "share", "fonts"), Path.Combine(home, ".fonts"));
		}

		return dirs.ToArray();
	}
}
