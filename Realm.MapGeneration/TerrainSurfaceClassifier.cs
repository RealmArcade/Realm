using System;
using System.Collections.Generic;

namespace Realm.MapGeneration;

public static class TerrainSurfaceClassifier
{
	private static readonly string[] SandKeywords = { "sand", "silt", "scree", "dune", "beach", "shore", "dust", "salt" };
	private static readonly string[] SoilKeywords = { "soil", "dirt", "mud", "clay", "path", "earth", "ground", "loam", "gravel", "crumb" };
	private static readonly string[] GrassKeywords = { "grass", "moss", "fern", "jungle", "meadow", "foliage", "leaf", "tundra", "verdant", "sod" };
	private static readonly string[] RockKeywords = { "rock", "stone", "granite", "basalt", "cliff", "crag", "slate", "scab", "tuff", "crushed", "boulder", "cobble", "ore", "crystal", "trench", "abyssal", "reef", "hydro", "submerged" };
	private static readonly string[] SnowKeywords = { "snow", "ice", "frost", "glacier", "frozen", "rime" };

	public static TerrainSurfaceKind Classify(string? name)
	{
		if (string.IsNullOrWhiteSpace(name))
		{
			return TerrainSurfaceKind.Unknown;
		}

		string lowered = name.ToLowerInvariant();
		if (ContainsAny(lowered, SnowKeywords)) return TerrainSurfaceKind.Snow;
		if (ContainsAny(lowered, SandKeywords)) return TerrainSurfaceKind.Sand;
		if (ContainsAny(lowered, RockKeywords)) return TerrainSurfaceKind.Rock;
		if (ContainsAny(lowered, SoilKeywords)) return TerrainSurfaceKind.Soil;
		if (ContainsAny(lowered, GrassKeywords)) return TerrainSurfaceKind.Grass;
		return TerrainSurfaceKind.Unknown;
	}

	private static bool ContainsAny(string value, IReadOnlyList<string> keywords)
	{
		for (int index = 0; index < keywords.Count; index++)
		{
			if (value.Contains(keywords[index], StringComparison.Ordinal))
			{
				return true;
			}
		}

		return false;
	}
}
