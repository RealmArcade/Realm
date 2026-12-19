using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace Realm.Client.UI;

public static class MapTagCatalog
{
	public const string AssetPackTag = "Asset Pack";

	private const string LegacyAssetPackTag = "AssetPack";

	public static readonly string[] MapFilters =
	{
		"Arena",
		AssetPackTag,
		"Campaign",
		"Co-Op",
		"Melee RTS",
		"Moba",
		"Naval",
		"Puzzle",
		"PvE",
		"PvP",
		"Racing",
		"RPG",
		"Shooter",
		"Simulation",
		"Strategy",
		"Survival",
		"Tower Defense",
		"Tutorial"
	};

	public static readonly string[] AssetPackCategories =
	{
		"3D Models",
		"Audio",
		"Code Scripts",
		"Map Template",
		"Terrain",
		"UI Components"
	};

	public static string NormalizeTag(string? tag)
	{
		string trimmed = (tag ?? string.Empty).Trim();
		if (trimmed.Length == 0) return string.Empty;
		if (string.Equals(trimmed, LegacyAssetPackTag, StringComparison.OrdinalIgnoreCase)) return AssetPackTag;
		if (string.Equals(trimmed, "Melee", StringComparison.OrdinalIgnoreCase)) return "Melee RTS";
		return trimmed;
	}

	public static bool IsAssetPackTag(string? tag)
	{
		string normalized = NormalizeTag(tag);
		return string.Equals(normalized, AssetPackTag, StringComparison.OrdinalIgnoreCase);
	}

	public static bool TagsEqual(string? left, string? right)
	{
		string normalizedLeft = NormalizeTag(left);
		string normalizedRight = NormalizeTag(right);
		return normalizedLeft.Length > 0 && string.Equals(normalizedLeft, normalizedRight, StringComparison.OrdinalIgnoreCase);
	}

	public static bool ContainsTag(IEnumerable<string>? tags, string? tag)
	{
		if (tags == null || string.IsNullOrWhiteSpace(tag)) return false;

		foreach (string existing in tags)
		{
			if (TagsEqual(existing, tag)) return true;
		}

		return false;
	}

	public static bool MatchesAnyTag(IEnumerable<string>? mapTags, IEnumerable<string>? requiredTags)
	{
		if (mapTags == null || requiredTags == null) return false;

		foreach (string mapTag in mapTags)
		{
			if (string.IsNullOrWhiteSpace(mapTag)) continue;

			foreach (string requiredTag in requiredTags)
			{
				if (TagsEqual(mapTag, requiredTag)) return true;
			}
		}

		return false;
	}

	public static List<string> SortTags(IEnumerable<string>? tags)
	{
		if (tags == null) return new List<string>();

		var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		var normalized = new List<string>();
		foreach (string tag in tags)
		{
			string clean = NormalizeTag(tag);
			if (clean.Length > 0 && seen.Add(clean)) normalized.Add(clean);
		}

		normalized.Sort(StringComparer.OrdinalIgnoreCase);
		return normalized;
	}

	public static string GetDisplayName(string tag)
	{
		string normalized = NormalizeTag(tag);
		return normalized.Length == 0 ? string.Empty : TranslationServer.Translate(normalized);
	}

	public static string FormatCsv(IEnumerable<string>? tags, bool translate = true)
	{
		List<string> sorted = SortTags(tags);
		return string.Join(", ", sorted.Select(tag => translate ? GetDisplayName(tag) : tag));
	}
}
