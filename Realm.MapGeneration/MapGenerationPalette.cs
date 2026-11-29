using System.Collections.Generic;

namespace Realm.MapGeneration;

public class MapGenerationPalette
{
	private readonly List<TerrainSwatch> _swatches = new();
	private readonly List<LabColour> _swatchColours = new();
	private readonly List<TerrainSwatch> _liquids = new();
	private readonly List<LabColour> _liquidColours = new();

	public IReadOnlyList<TerrainSwatch> Swatches => _swatches;

	public IReadOnlyList<TerrainSwatch> Liquids => _liquids;

	public bool IsEmpty => _swatches.Count == 0;

	public void Add(TerrainSwatch swatch)
	{
		_swatches.Add(swatch);
		_swatchColours.Add(LabColour.FromSrgb(swatch.Red, swatch.Green, swatch.Blue));
	}

	public void Add(int index, string? name, int defaultPathingCode)
	{
		Add(new TerrainSwatch(index, name ?? string.Empty, TerrainSurfaceClassifier.Classify(name), defaultPathingCode, 0.5f, 0.5f, 0.5f, false));
	}

	public void Add(int index, string? name, int defaultPathingCode, float red, float green, float blue)
	{
		Add(new TerrainSwatch(index, name ?? string.Empty, TerrainSurfaceClassifier.Classify(name), defaultPathingCode, red, green, blue, true));
	}

	public void AddLiquid(byte profileIndex, string? name, float red, float green, float blue)
	{
		_liquids.Add(new TerrainSwatch(profileIndex, name ?? string.Empty, TerrainSurfaceKind.Water, 0, red, green, blue, true));
		_liquidColours.Add(LabColour.FromSrgb(red, green, blue));
	}

	public TerrainSwatch FindNearestColour(float red, float green, float blue)
	{
		if (_swatches.Count == 0)
		{
			return TerrainSwatch.Empty(0);
		}

		LabColour target = LabColour.FromSrgb(red, green, blue);
		int best = 0;
		float bestDistance = _swatchColours[0].SquaredDeltaE2000(target);
		for (int index = 1; index < _swatches.Count; index++)
		{
			float distance = _swatchColours[index].SquaredDeltaE2000(target);
			if (distance >= bestDistance)
			{
				continue;
			}

			bestDistance = distance;
			best = index;
		}

		return _swatches[best];
	}

	public bool TryFindLiquid(float red, float green, float blue, out TerrainSwatch liquid, out float distance)
	{
		liquid = TerrainSwatch.Empty(0);
		distance = float.MaxValue;
		LabColour target = LabColour.FromSrgb(red, green, blue);
		for (int index = 0; index < _liquids.Count; index++)
		{
			float candidate = _liquidColours[index].SquaredDeltaE2000(target);
			if (candidate >= distance)
			{
				continue;
			}

			distance = candidate;
			liquid = _liquids[index];
		}

		if (distance == float.MaxValue)
		{
			return false;
		}

		distance *= TerrainSwatch.SquaredDistanceScale;
		return true;
	}

	public bool TryFindBestMatch(float red, float green, float blue, out TerrainSwatch match, out bool isLiquid, out float distance)
	{
		match = TerrainSwatch.Empty(0);
		isLiquid = false;
		LabColour target = LabColour.FromSrgb(red, green, blue);
		float best = float.MaxValue;
		for (int index = 0; index < _swatches.Count; index++)
		{
			float candidate = _swatchColours[index].SquaredDeltaE2000(target);
			if (candidate >= best)
			{
				continue;
			}

			best = candidate;
			match = _swatches[index];
			isLiquid = false;
		}

		for (int index = 0; index < _liquids.Count; index++)
		{
			float candidate = _liquidColours[index].SquaredDeltaE2000(target);
			if (candidate >= best)
			{
				continue;
			}

			best = candidate;
			match = _liquids[index];
			isLiquid = true;
		}

		if (best == float.MaxValue)
		{
			distance = float.MaxValue;
			return false;
		}

		distance = best * TerrainSwatch.SquaredDistanceScale;
		return true;
	}
}
