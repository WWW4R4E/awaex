using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.Json;

namespace awaex.Settings;

/// <summary>
/// Built-in JSON-driven visibility switch for settings categories, sections and rows.
///
/// IDs are hierarchical: <c>category</c>, <c>category.section</c>, <c>category.section.item</c>.
/// Hiding a prefix hides everything under it, so a whole section or category can be switched
/// off with a single entry. Used by both the settings pages and the settings search index,
/// so hidden items never show up in search results either.
/// </summary>
public static class SettingsVisibility
{
	public const string ResourceName = "awaex.Settings.settings-visibility.json";

	static readonly HashSet<string> Hidden = new(StringComparer.OrdinalIgnoreCase);
	static readonly Dictionary<string, string> Reasons = new(StringComparer.OrdinalIgnoreCase);

	static SettingsVisibility() => LoadEmbedded();

	public static bool IsVisible(string id)
	{
		if (string.IsNullOrWhiteSpace(id)) return true;
		var current = id.Trim();
		while (true)
		{
			if (Hidden.Contains(current)) return false;
			int dot = current.LastIndexOf('.');
			if (dot < 0) return true;
			current = current[..dot];
		}
	}

	/// <summary>IDs explicitly listed in the manifest (ancestors are not expanded).</summary>
	public static IReadOnlyCollection<string> HiddenIds => Hidden;

	/// <summary>Optional reason recorded for an ID in the manifest.</summary>
	public static string? Reason(string id) => Reasons.TryGetValue(id, out var reason) ? reason : null;

	/// <summary>Load the embedded <c>settings-visibility.json</c> manifest.</summary>
	public static void LoadEmbedded()
	{
		using var stream = typeof(SettingsVisibility).Assembly.GetManifestResourceStream(ResourceName);
		if (stream is null) return;
		using var reader = new StreamReader(stream);
		Load(reader.ReadToEnd());
	}

	/// <summary>
	/// Parse a manifest JSON string. Accepts <c>"hidden"</c> as either an object mapping
	/// ID -&gt; reason (recommended, keeps the reason next to the switch) or an array of IDs.
	/// Unknown fields (such as <c>"$comment"</c>) are ignored. A malformed manifest leaves
	/// the current visibility unchanged.
	/// </summary>
	public static void Load(string json)
	{
		if (string.IsNullOrWhiteSpace(json)) return;
		try
		{
			using var doc = JsonDocument.Parse(json);
			var root = doc.RootElement;
			if (root.ValueKind != JsonValueKind.Object) return;
			if (!root.TryGetProperty("hidden", out var hidden)) return;

			var next = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			var nextReasons = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
			switch (hidden.ValueKind)
			{
				case JsonValueKind.Array:
					foreach (var item in hidden.EnumerateArray())
					{
						if (item.ValueKind == JsonValueKind.String && item.GetString() is { Length: > 0 } id)
							next.Add(id.Trim());
					}
					break;
				case JsonValueKind.Object:
					foreach (var prop in hidden.EnumerateObject())
					{
						if (string.IsNullOrWhiteSpace(prop.Name)) continue;
						next.Add(prop.Name.Trim());
						if (prop.Value.ValueKind == JsonValueKind.String)
							nextReasons[prop.Name.Trim()] = prop.Value.GetString() ?? string.Empty;
					}
					break;
			}
			lock (Hidden)
			{
				Hidden.Clear();
				Reasons.Clear();
				foreach (var id in next) Hidden.Add(id);
				foreach (var pair in nextReasons) Reasons[pair.Key] = pair.Value;
			}
		}
		catch (JsonException) { }
	}
}
