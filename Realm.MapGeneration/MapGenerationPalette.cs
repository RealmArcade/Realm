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

	public bool TryFindGroundMatch(float red, float green, float blue, out TerrainSwatch swatch, out float distance)
	{
		swatch = TerrainSwatch.Empty(0);
		distance = float.MaxValue;
		if (_swatches.Count == 0)
		{
			return false;
		}

		LabColour target = LabColour.FromSrgb(red, green, blue);
		int best = 0;
		float bestDistance = _swatchColours[0].DeltaE2000(target);
		for (int index = 1; index < _swatches.Count; index++)
		{
			float candidate = _swatchColours[index].DeltaE2000(target);
			if (candidate >= bestDistance)
			{
				continue;
			}

			bestDistance = candidate;
			best = index;
		}

		swatch = _swatches[best];
		distance = bestDistance;
		return true;
	}

	public bool TryFindLiquidMatch(float red, float green, float blue, out TerrainSwatch liquid, out float distance)
	{
		liquid = TerrainSwatch.Empty(0);
		distance = float.MaxValue;
		if (_liquids.Count == 0)
		{
			return false;
		}

		LabColour target = LabColour.FromSrgb(red, green, blue);
		int best = 0;
		float bestDistance = _liquidColours[0].DeltaE2000(target);
		for (int index = 1; index < _liquids.Count; index++)
		{
			float candidate = _liquidColours[index].DeltaE2000(target);
			if (candidate >= bestDistance)
			{
				continue;
			}

			bestDistance = candidate;
			best = index;
		}

		liquid = _liquids[best];
		distance = bestDistance;
		return true;
	}
}
