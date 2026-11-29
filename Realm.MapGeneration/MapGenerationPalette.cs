using System;
using System.Collections.Generic;

namespace Realm.MapGeneration;

public class MapGenerationPalette
{
	private readonly List<TerrainSwatch> _swatches = new();
	private readonly List<TerrainSwatch> _liquids = new();

	public IReadOnlyList<TerrainSwatch> Swatches => _swatches;

	public IReadOnlyList<TerrainSwatch> Liquids => _liquids;

	public bool IsEmpty => _swatches.Count == 0;

	public void Add(TerrainSwatch swatch)
	{
		_swatches.Add(swatch);
	}

	public void Add(int index, string? name, int defaultPathingCode)
	{
		_swatches.Add(new TerrainSwatch(index, name ?? string.Empty, TerrainSurfaceClassifier.Classify(name), defaultPathingCode, 0.5f, 0.5f, 0.5f, false));
	}

	public void Add(int index, string? name, int defaultPathingCode, float red, float green, float blue)
	{
		_swatches.Add(new TerrainSwatch(index, name ?? string.Empty, TerrainSurfaceClassifier.Classify(name), defaultPathingCode, red, green, blue, true));
	}

	public void AddLiquid(byte profileIndex, string? name, float red, float green, float blue)
	{
		_liquids.Add(new TerrainSwatch(profileIndex, name ?? string.Empty, TerrainSurfaceKind.Water, 0, red, green, blue, true));
	}

	public TerrainSwatch FindNearestColour(float red, float green, float blue)
	{
		if (_swatches.Count == 0)
		{
			return TerrainSwatch.Empty(0);
		}

		TerrainSwatch best = _swatches[0];
		float bestDistance = best.ColourDistance(red, green, blue);
		for (int index = 1; index < _swatches.Count; index++)
		{
			float distance = _swatches[index].ColourDistance(red, green, blue);
			if (distance >= bestDistance)
			{
				continue;
			}

			bestDistance = distance;
			best = _swatches[index];
		}

		return best;
	}

	public bool TryFindLiquid(float red, float green, float blue, out TerrainSwatch liquid, out float distance)
	{
		liquid = TerrainSwatch.Empty(0);
		distance = float.MaxValue;
		for (int index = 0; index < _liquids.Count; index++)
		{
			float candidate = _liquids[index].ColourDistance(red, green, blue);
			if (candidate >= distance)
			{
				continue;
			}

			distance = candidate;
			liquid = _liquids[index];
		}

		return distance < float.MaxValue;
	}

	public bool TryFindBestMatch(float red, float green, float blue, out TerrainSwatch match, out bool isLiquid, out float distance)
	{
		match = TerrainSwatch.Empty(0);
		isLiquid = false;
		distance = float.MaxValue;
		for (int index = 0; index < _swatches.Count; index++)
		{
			float candidate = _swatches[index].ColourDistance(red, green, blue);
			if (candidate >= distance)
			{
				continue;
			}

			distance = candidate;
			match = _swatches[index];
			isLiquid = false;
		}

		for (int index = 0; index < _liquids.Count; index++)
		{
			float candidate = _liquids[index].ColourDistance(red, green, blue);
			if (candidate >= distance)
			{
				continue;
			}

			distance = candidate;
			match = _liquids[index];
			isLiquid = true;
		}

		return distance < float.MaxValue;
	}
}
