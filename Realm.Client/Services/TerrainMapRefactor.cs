using System;
using System.Collections.Generic;
using Realm.Client.Utils;
using Realm.Ecs.Components.Terrain;
using Realm.Shared.Terrain;

namespace Realm.Client.Services;

public enum TerrainMapLayers
{
	None = 0,
	Heights = 1,
	Water = 2,
	Textures = 4,
	Pathing = 8,
	All = Heights | Water | Textures | Pathing
}

/// <summary>
/// The settings one run of the map filters applies. Every value has a neutral default: a height scale of 1, a
/// strength of 0 and a step count of 0 leave that filter off, so an untouched dialog is a no-op.
/// </summary>
public sealed class TerrainMapFilters
{
	public TerrainMapLayers Layers = TerrainMapLayers.All;
	public float HeightScale = 1f;
	public bool ResetTexturesByHeight;
	public int QuantizeRadius;

	public float Smooth;
	public float Despeckle;
	public float Sharpen;
	public float Warp;
	public int TerraceSteps;
	public float Erosion;
	public float SlopeGain;
	public float Tilt;
	public float Radial;
	public float EdgeFalloff;

	public float FillBasins;
	public float DrainShallow;
	public int DespeckleCoast;

	public bool RepaintBySlope;
	public float SoftenSplats;
	public float BreakUpPlanes;

	public bool RebuildPathing;
}

/// <summary>
/// The map refactor filters: whole-map passes that read the terrain as one image and change heights, water,
/// pathing and textures together. Every filter is a function of the snapshot it is handed, so the dialog can
/// restore the snapshot and re-run the whole chain in a fixed order on each change instead of stacking edits.
/// </summary>
public static class TerrainMapRefactor
{
	public const float HeightRangeTolerance = 0.001f;
	public const float PlaneHeightStep = 1.0f;
	public const int TextureIndicesPerHeightStep = 2;

	/// <summary>
	/// Height difference across a cell above which the cell counts as a cliff face. Pathing rebuilds use it to
	/// clear <see cref="TerrainPathingFlags.Buildable"/> on slopes, so the threshold is a constant rather than
	/// another slider to tune.
	/// </summary>
	public const float SteepSlopeHeight = TerrainCell.TIER_HEIGHT * 0.70f;

	private const float ErosionTalusHeight = 0.6f;
	private const int ErosionMaxPasses = 8;
	private const int CoastDespeckleMaxPasses = 4;

	private readonly struct WaterCell
	{
		public readonly WaterType WaterMode;
		public readonly byte WaterProfileIndex;
		public readonly float SurfaceHeight;

		public WaterCell(TerrainCell cell)
		{
			WaterMode = cell.WaterMode;
			WaterProfileIndex = cell.WaterProfileIndex;
			SurfaceHeight = cell.MacroTier * TerrainCell.TIER_HEIGHT + (cell.WaterHeight > HeightRangeTolerance ? cell.WaterHeight : RuntimeTerrain.WATER_DELTA);
		}
	}

	/// <summary>
	/// Runs every enabled filter in the canonical order: warp, smooth, despeckle, erode, sharpen, slope gain,
	/// terrace, tilt, radial bend, edge falloff, then water, pathing and finally the texture passes. Each pass
	/// stays in place, so the chain composes without allocating a second grid per filter.
	/// </summary>
	public static void Apply(
		TerrainCell[,] cells,
		TerrainSplatWeights[,] ground,
		TerrainSplatWeights[,]? cliff,
		int[,]? pathing,
		TerrainMapFilters filters,
		IReadOnlyList<int> swatchOrder,
		byte waterProfileIndex)
	{
		int width = cells.GetLength(0);
		int depth = cells.GetLength(1);
		if (width == 0 || depth == 0) return;

		if ((filters.Layers & TerrainMapLayers.Heights) != 0)
		{
			if (MathF.Abs(filters.HeightScale - 1f) > HeightRangeTolerance)
			{
				(float lowest, float highest) = MeasureHeightSpan(cells);
				ScaleHeights(cells, (highest - lowest) * filters.HeightScale);
			}

			if (HasHeightFilter(filters))
			{
				float[,]? heights = TerrainState.CalculateHeights(width, depth, cells);
				if (heights != null)
				{
					ApplyHeightFilters(heights, filters);
					WriteCornerHeights(cells, heights);
				}
			}
		}

		if ((filters.Layers & TerrainMapLayers.Water) != 0)
		{
			if (filters.FillBasins > 0f) FillBasins(cells, filters.FillBasins, waterProfileIndex);
			if (filters.DrainShallow > 0f) DrainShallowWater(cells, filters.DrainShallow);
			if (filters.DespeckleCoast > 0) DespeckleCoast(cells, filters.DespeckleCoast);
		}

		if (filters.RebuildPathing && pathing != null && (filters.Layers & TerrainMapLayers.Pathing) != 0) RebuildPathing(cells, pathing);

		if ((filters.Layers & TerrainMapLayers.Textures) != 0)
		{
			if (filters.ResetTexturesByHeight) ResetTexturesByHeight(cells, ground, cliff, swatchOrder);
			if (filters.QuantizeRadius > 0) QuantizeTextures(cells, ground, cliff, filters.QuantizeRadius);
			if (filters.RepaintBySlope) RepaintBySlope(cells, ground, cliff, swatchOrder);
			if (filters.BreakUpPlanes > 0f) BreakUpPlanes(cells, ground, swatchOrder, filters.BreakUpPlanes);
			if (filters.SoftenSplats > 0f) SoftenSplats(ground, cliff, filters.SoftenSplats);
		}
	}

	/// <summary>
	/// Runs the filter chain over one rectangular selection only: the selected cells and their corner nodes are
	/// copied out, filtered as if they were the whole map, and copied back. Heights, water and pathing live on
	/// cells, so nothing outside the selection can move; only the selection's trailing corner row and column are
	/// written back, which is the same one-node overlap a brush stroke leaves.
	/// </summary>
	public static void ApplyToSelection(
		TerrainCell[,] cells,
		TerrainSplatWeights[,] ground,
		TerrainSplatWeights[,]? cliff,
		int[,]? pathing,
		int selectionMinimumX,
		int selectionMinimumZ,
		int selectionMaximumX,
		int selectionMaximumZ,
		TerrainMapFilters filters,
		IReadOnlyList<int> swatchOrder,
		byte waterProfileIndex)
	{
		int gridWidth = cells.GetLength(0);
		int gridDepth = cells.GetLength(1);
		if (gridWidth == 0 || gridDepth == 0) return;

		int minimumX = Math.Clamp(selectionMinimumX, 0, gridWidth - 1);
		int minimumZ = Math.Clamp(selectionMinimumZ, 0, gridDepth - 1);
		int maximumX = Math.Clamp(selectionMaximumX, minimumX, gridWidth - 1);
		int maximumZ = Math.Clamp(selectionMaximumZ, minimumZ, gridDepth - 1);

		int width = maximumX - minimumX + 1;
		int depth = maximumZ - minimumZ + 1;

		var selectionCells = new TerrainCell[width, depth];
		for (int z = 0; z < depth; z++)
		{
			for (int x = 0; x < width; x++)
			{
				selectionCells[x, z] = cells[minimumX + x, minimumZ + z];
			}
		}

		var selectionGround = new TerrainSplatWeights[width + 1, depth + 1];
		for (int z = 0; z <= depth; z++)
		{
			int sourceZ = Math.Min(minimumZ + z, ground.GetLength(1) - 1);
			for (int x = 0; x <= width; x++)
			{
				int sourceX = Math.Min(minimumX + x, ground.GetLength(0) - 1);
				selectionGround[x, z] = ground[sourceX, sourceZ];
			}
		}

		TerrainSplatWeights[,]? selectionCliff = null;
		if (cliff != null)
		{
			selectionCliff = new TerrainSplatWeights[width + 1, depth + 1];
			for (int z = 0; z <= depth; z++)
			{
				int sourceZ = Math.Min(minimumZ + z, cliff.GetLength(1) - 1);
				for (int x = 0; x <= width; x++)
				{
					int sourceX = Math.Min(minimumX + x, cliff.GetLength(0) - 1);
					selectionCliff[x, z] = cliff[sourceX, sourceZ];
				}
			}
		}

		int[,]? selectionPathing = null;
		if (pathing != null)
		{
			selectionPathing = new int[width, depth];
			for (int z = 0; z < depth; z++)
			{
				for (int x = 0; x < width; x++)
				{
					selectionPathing[x, z] = pathing[minimumX + x, minimumZ + z];
				}
			}
		}

		Apply(selectionCells, selectionGround, selectionCliff, selectionPathing, filters, swatchOrder, waterProfileIndex);

		for (int z = 0; z < depth; z++)
		{
			for (int x = 0; x < width; x++)
			{
				cells[minimumX + x, minimumZ + z] = selectionCells[x, z];
				if (pathing != null && selectionPathing != null)
				{
					pathing[minimumX + x, minimumZ + z] = selectionPathing[x, z];
				}
			}
		}

		for (int z = 0; z <= depth; z++)
		{
			int targetZ = Math.Min(minimumZ + z, ground.GetLength(1) - 1);
			for (int x = 0; x <= width; x++)
			{
				int targetX = Math.Min(minimumX + x, ground.GetLength(0) - 1);
				ground[targetX, targetZ] = selectionGround[x, z];
				if (cliff != null && selectionCliff != null)
				{
					cliff[targetX, targetZ] = selectionCliff[x, z];
				}
			}
		}
	}

	public static (float Lowest, float Highest) MeasureHeightSpan(TerrainCell[,] cells)
	{
		int width = cells.GetLength(0);
		int depth = cells.GetLength(1);
		if (width == 0 || depth == 0) return (0f, 0f);

		float lowest = float.MaxValue;
		float highest = float.MinValue;

		for (int z = 0; z < depth; z++)
		{
			for (int x = 0; x < width; x++)
			{
				TerrainCell cell = cells[x, z];
				lowest = MathF.Min(lowest, MathF.Min(MathF.Min(cell.Y_NW, cell.Y_NE), MathF.Min(cell.Y_SE, cell.Y_SW)));
				highest = MathF.Max(highest, MathF.Max(MathF.Max(cell.Y_NW, cell.Y_NE), MathF.Max(cell.Y_SE, cell.Y_SW)));
			}
		}

		if (highest < lowest) return (0f, 0f);

		return (lowest, highest);
	}

	public static void ScaleHeights(TerrainCell[,] cells, float targetRange)
	{
		(float lowest, float highest) = MeasureHeightSpan(cells);
		float originalRange = highest - lowest;

		if (originalRange <= 0f || targetRange <= 0f) return;
		if (MathF.Abs(targetRange - originalRange) <= HeightRangeTolerance) return;

		float ratio = targetRange / originalRange;

		int width = cells.GetLength(0);
		int depth = cells.GetLength(1);

		var waterCells = new WaterCell[width, depth];
		for (int z = 0; z < depth; z++)
		{
			for (int x = 0; x < width; x++)
			{
				waterCells[x, z] = new WaterCell(cells[x, z]);
			}
		}

		for (int z = 0; z < depth; z++)
		{
			for (int x = 0; x < width; x++)
			{
				TerrainCell cell = cells[x, z];
				cells[x, z] = new TerrainCell(
					ScaleHeight(cell.Y_NW, lowest, ratio),
					ScaleHeight(cell.Y_NE, lowest, ratio),
					ScaleHeight(cell.Y_SE, lowest, ratio),
					ScaleHeight(cell.Y_SW, lowest, ratio));
			}
		}

		for (int z = 0; z < depth; z++)
		{
			for (int x = 0; x < width; x++)
			{
				RestoreScaledWater(ref cells[x, z], waterCells[x, z], lowest, ratio);
			}
		}
	}

	public static void ResetTexturesByHeight(TerrainCell[,] cells, TerrainSplatWeights[,] ground, TerrainSplatWeights[,]? cliff, IReadOnlyList<int> swatchOrder)
	{
		if (swatchOrder.Count == 0) return;
		if (cells.GetLength(0) == 0 || cells.GetLength(1) == 0) return;

		Dictionary<float, int> heightRanks = BuildHeightRanks(cells);

		int width = ground.GetLength(0);
		int depth = ground.GetLength(1);
		int cliffWidth = cliff != null ? Math.Min(width, cliff.GetLength(0)) : 0;
		int cliffDepth = cliff != null ? Math.Min(depth, cliff.GetLength(1)) : 0;

		for (int z = 0; z < depth; z++)
		{
			for (int x = 0; x < width; x++)
			{
				int rank = heightRanks[SampleCellHeight(cells, x, z)];
				int groundIndex = swatchOrder[(rank * TextureIndicesPerHeightStep) % swatchOrder.Count];
				int cliffIndex = swatchOrder[(rank * TextureIndicesPerHeightStep + 1) % swatchOrder.Count];

				ground[x, z] = TerrainSplatWeights.CreateSolid(groundIndex);
				if (cliff != null && x < cliffWidth && z < cliffDepth)
				{
					cliff[x, z] = TerrainSplatWeights.CreateSolid(cliffIndex);
				}
			}
		}
	}

	public static void QuantizeTextures(TerrainCell[,] cells, TerrainSplatWeights[,] ground, TerrainSplatWeights[,]? cliff, int radius)
	{
		if (radius <= 0) return;
		if (cells.GetLength(0) == 0 || cells.GetLength(1) == 0) return;

		int width = cliff != null ? Math.Min(ground.GetLength(0), cliff.GetLength(0)) : ground.GetLength(0);
		int depth = cliff != null ? Math.Min(ground.GetLength(1), cliff.GetLength(1)) : ground.GetLength(1);
		if (width == 0 || depth == 0) return;

		int[,] planes = BuildHeightPlanes(cells, width, depth);

		int[,] quantizedGround = QuantizeLayer(ground, planes, radius, width, depth);
		int[,]? quantizedCliff = cliff != null ? QuantizeLayer(cliff, planes, radius, width, depth) : null;

		ApplyQuantizedLayer(ground, quantizedGround);
		if (cliff != null && quantizedCliff != null)
		{
			ApplyQuantizedLayer(cliff, quantizedCliff);
		}
	}

	/// <summary>
	/// Rebuilds every cell's pathing from its terrain state and clears <see cref="TerrainPathingFlags.Buildable"/>
	/// on cells steeper than <see cref="SteepSlopeHeight"/>. One pass, constant threshold.
	/// </summary>
	public static void RebuildPathing(TerrainCell[,] cells, int[,] pathing)
	{
		int width = Math.Min(cells.GetLength(0), pathing.GetLength(0));
		int depth = Math.Min(cells.GetLength(1), pathing.GetLength(1));

		for (int z = 0; z < depth; z++)
		{
			for (int x = 0; x < width; x++)
			{
				TerrainCell cell = cells[x, z];
				int code = TerrainPathing.DefaultPathingCodeByWaterType(cell.WaterMode);

				if (cell.WaterMode == WaterType.None && CornerSpan(cell) >= SteepSlopeHeight)
				{
					code &= ~(int)TerrainPathingFlags.Buildable;
				}

				pathing[x, z] = code;
			}
		}
	}

	private static bool HasHeightFilter(TerrainMapFilters filters)
	{
		return filters.Smooth > 0f
		       || filters.Despeckle > 0f
		       || filters.Sharpen > 0f
		       || filters.Warp > 0f
		       || filters.TerraceSteps > 1
		       || filters.Erosion > 0f
		       || filters.SlopeGain != 0f
		       || filters.Tilt != 0f
		       || filters.Radial != 0f
		       || filters.EdgeFalloff > 0f;
	}

	private static void ApplyHeightFilters(float[,] heights, TerrainMapFilters filters)
	{
		if (filters.Warp > 0f) WarpHeights(heights, filters.Warp);
		if (filters.Smooth > 0f) SmoothHeights(heights, filters.Smooth);
		if (filters.Despeckle > 0f) DespeckleHeights(heights, filters.Despeckle);
		if (filters.Erosion > 0f) ErodeHeights(heights, filters.Erosion);
		if (filters.Sharpen > 0f) SharpenHeights(heights, filters.Sharpen);
		if (filters.SlopeGain != 0f) ApplySlopeGain(heights, filters.SlopeGain);
		if (filters.TerraceSteps > 1) TerraceHeights(heights, filters.TerraceSteps);
		if (filters.Tilt != 0f) TiltHeights(heights, filters.Tilt);
		if (filters.Radial != 0f) BendHeightsRadially(heights, filters.Radial);
		if (filters.EdgeFalloff > 0f) LowerEdges(heights, filters.EdgeFalloff);
	}

	private static float ScaleHeight(float height, float lowest, float ratio)
	{
		return lowest + (height - lowest) * ratio;
	}

	private static float SampleCellHeight(TerrainCell[,] cells, int x, int z)
	{
		int cellX = Math.Clamp(x, 0, cells.GetLength(0) - 1);
		int cellZ = Math.Clamp(z, 0, cells.GetLength(1) - 1);

		return cells[cellX, cellZ].CenterHeight;
	}

	private static Dictionary<float, int> BuildHeightRanks(TerrainCell[,] cells)
	{
		int width = cells.GetLength(0);
		int depth = cells.GetLength(1);

		var distinctHeights = new List<float>();
		var seenHeights = new HashSet<float>();

		for (int z = 0; z < depth; z++)
		{
			for (int x = 0; x < width; x++)
			{
				float height = cells[x, z].CenterHeight;
				if (seenHeights.Add(height))
				{
					distinctHeights.Add(height);
				}
			}
		}

		distinctHeights.Sort();

		var ranks = new Dictionary<float, int>(distinctHeights.Count);
		for (int index = 0; index < distinctHeights.Count; index++)
		{
			ranks[distinctHeights[index]] = index;
		}

		return ranks;
	}

	private static void RestoreScaledWater(ref TerrainCell cell, in WaterCell water, float lowest, float ratio)
	{
		if (water.WaterMode == WaterType.None) return;

		float surfaceHeight = Math.Clamp(ScaleHeight(water.SurfaceHeight, lowest, ratio), TerrainCell.MIN_Y, TerrainCell.MAX_Y);
		float waterHeight = surfaceHeight - cell.MacroTier * TerrainCell.TIER_HEIGHT;

		if (waterHeight <= HeightRangeTolerance) return;

		cell.WaterMode = water.WaterMode;
		cell.WaterProfileIndex = water.WaterProfileIndex;
		cell.WaterHeight = waterHeight;
	}

	private static int[,] BuildHeightPlanes(TerrainCell[,] cells, int width, int depth)
	{
		var planes = new int[width, depth];
		for (int z = 0; z < depth; z++)
		{
			for (int x = 0; x < width; x++)
			{
				planes[x, z] = -1;
			}
		}

		var pending = new Queue<(int X, int Z)>();
		int plane = 0;

		for (int z = 0; z < depth; z++)
		{
			for (int x = 0; x < width; x++)
			{
				if (planes[x, z] >= 0) continue;

				planes[x, z] = plane;
				pending.Enqueue((x, z));

				while (pending.Count > 0)
				{
					(int currentX, int currentZ) = pending.Dequeue();
					float height = SampleCellHeight(cells, currentX, currentZ);

					if (currentX > 0) QueuePlaneCell(currentX - 1, currentZ, height, cells, planes, plane, pending);
					if (currentX + 1 < width) QueuePlaneCell(currentX + 1, currentZ, height, cells, planes, plane, pending);
					if (currentZ > 0) QueuePlaneCell(currentX, currentZ - 1, height, cells, planes, plane, pending);
					if (currentZ + 1 < depth) QueuePlaneCell(currentX, currentZ + 1, height, cells, planes, plane, pending);
				}

				plane++;
			}
		}

		return planes;
	}

	private static void QueuePlaneCell(int nextX, int nextZ, float height, TerrainCell[,] cells, int[,] planes, int plane, Queue<(int X, int Z)> pending)
	{
		if (planes[nextX, nextZ] >= 0) return;
		if (MathF.Abs(SampleCellHeight(cells, nextX, nextZ) - height) >= PlaneHeightStep) return;

		planes[nextX, nextZ] = plane;
		pending.Enqueue((nextX, nextZ));
	}

	private static int[,] QuantizeLayer(TerrainSplatWeights[,] layer, int[,] planes, int radius, int width, int depth)
	{
		var quantized = new int[width, depth];
		var counts = new int[TextureSwatchSlots.MaxSlots];
		var touched = new List<int>();

		for (int z = 0; z < depth; z++)
		{
			for (int x = 0; x < width; x++)
			{
				int plane = planes[x, z];
				int currentIndex = layer[x, z].GetDominantIndex();
				int bestIndex = currentIndex;
				int bestCount = 0;

				touched.Clear();

				int minX = Math.Max(0, x - radius);
				int maxX = Math.Min(width - 1, x + radius);
				int minZ = Math.Max(0, z - radius);
				int maxZ = Math.Min(depth - 1, z + radius);

				for (int sampleZ = minZ; sampleZ <= maxZ; sampleZ++)
				{
					for (int sampleX = minX; sampleX <= maxX; sampleX++)
					{
						if (planes[sampleX, sampleZ] != plane) continue;

						int sampleIndex = layer[sampleX, sampleZ].GetDominantIndex();
						if (sampleIndex < 0 || sampleIndex >= counts.Length) continue;

						if (counts[sampleIndex] == 0) touched.Add(sampleIndex);
						counts[sampleIndex]++;
					}
				}

				foreach (int candidateIndex in touched)
				{
					int candidateCount = counts[candidateIndex];
					if (candidateCount > bestCount || (candidateCount == bestCount && candidateIndex == currentIndex))
					{
						bestCount = candidateCount;
						bestIndex = candidateIndex;
					}
				}

				foreach (int candidateIndex in touched)
				{
					counts[candidateIndex] = 0;
				}

				quantized[x, z] = bestIndex;
			}
		}

		return quantized;
	}

	private static void ApplyQuantizedLayer(TerrainSplatWeights[,] layer, int[,] quantized)
	{
		int width = Math.Min(layer.GetLength(0), quantized.GetLength(0));
		int depth = Math.Min(layer.GetLength(1), quantized.GetLength(1));

		for (int z = 0; z < depth; z++)
		{
			for (int x = 0; x < width; x++)
			{
				layer[x, z] = TerrainSplatWeights.CreateSolid(quantized[x, z]);
			}
		}
	}

	private static float CornerSpan(TerrainCell cell)
	{
		float highest = MathF.Max(MathF.Max(cell.Y_NW, cell.Y_NE), MathF.Max(cell.Y_SE, cell.Y_SW));
		float lowest = MathF.Min(MathF.Min(cell.Y_NW, cell.Y_NE), MathF.Min(cell.Y_SE, cell.Y_SW));
		return highest - lowest;
	}

	private static void WriteCornerHeights(TerrainCell[,] cells, float[,] heights)
	{
		int width = cells.GetLength(0);
		int depth = cells.GetLength(1);

		for (int z = 0; z < depth; z++)
		{
			for (int x = 0; x < width; x++)
			{
				TerrainCell cell = cells[x, z];
				cells[x, z] = new TerrainCell(
					heights[x, z],
					heights[x + 1, z],
					heights[x + 1, z + 1],
					heights[x, z + 1],
					cell.WaterMode,
					cell.WaterProfileIndex,
					cell.WaterHeight);
			}
		}
	}

	private static void SmoothHeights(float[,] heights, float strength)
	{
		float amount = Math.Clamp(strength, 0f, 1f);
		if (amount <= 0f) return;

		var source = (float[,])heights.Clone();
		int width = heights.GetLength(0);
		int depth = heights.GetLength(1);

		for (int z = 0; z < depth; z++)
		{
			for (int x = 0; x < width; x++)
			{
				float sum = 0f;
				int count = 0;

				for (int dz = -1; dz <= 1; dz++)
				{
					for (int dx = -1; dx <= 1; dx++)
					{
						sum += source[Math.Clamp(x + dx, 0, width - 1), Math.Clamp(z + dz, 0, depth - 1)];
						count++;
					}
				}

				heights[x, z] = ClampHeight(source[x, z] + (sum / count - source[x, z]) * amount);
			}
		}
	}

	private static void DespeckleHeights(float[,] heights, float strength)
	{
		float amount = Math.Clamp(strength, 0f, 1f);
		if (amount <= 0f) return;

		var source = (float[,])heights.Clone();
		var samples = new float[9];
		int width = heights.GetLength(0);
		int depth = heights.GetLength(1);

		for (int z = 0; z < depth; z++)
		{
			for (int x = 0; x < width; x++)
			{
				int sample = 0;
				for (int dz = -1; dz <= 1; dz++)
				{
					for (int dx = -1; dx <= 1; dx++)
					{
						samples[sample++] = source[Math.Clamp(x + dx, 0, width - 1), Math.Clamp(z + dz, 0, depth - 1)];
					}
				}

				Array.Sort(samples);
				float median = samples[4];
				heights[x, z] = ClampHeight(source[x, z] + (median - source[x, z]) * amount);
			}
		}
	}

	private static void SharpenHeights(float[,] heights, float strength)
	{
		float amount = Math.Clamp(strength, 0f, 1f);
		if (amount <= 0f) return;

		var source = (float[,])heights.Clone();
		var blurred = (float[,])heights.Clone();
		SmoothHeights(blurred, 1f);

		int width = heights.GetLength(0);
		int depth = heights.GetLength(1);

		for (int z = 0; z < depth; z++)
		{
			for (int x = 0; x < width; x++)
			{
				heights[x, z] = ClampHeight(source[x, z] + (source[x, z] - blurred[x, z]) * amount);
			}
		}
	}

	private static void WarpHeights(float[,] heights, float amplitude)
	{
		float cells = Math.Clamp(amplitude, 0f, 4f);
		if (cells <= 0f) return;

		var source = (float[,])heights.Clone();
		int width = heights.GetLength(0);
		int depth = heights.GetLength(1);

		for (int z = 0; z < depth; z++)
		{
			for (int x = 0; x < width; x++)
			{
				float noiseX = x * 0.06f;
				float noiseZ = z * 0.06f;
				float offsetX = (ValueNoise(noiseX, noiseZ, 11) - 0.5f) * 2f * cells;
				float offsetZ = (ValueNoise(noiseX, noiseZ, 37) - 0.5f) * 2f * cells;

				heights[x, z] = ClampHeight(SampleBilinear(source, x + offsetX, z + offsetZ));
			}
		}
	}

	private static void TerraceHeights(float[,] heights, int steps)
	{
		int count = Math.Clamp(steps, 2, 40);
		(float lowest, float highest) = MeasureGridSpan(heights);
		float span = highest - lowest;
		if (span <= HeightRangeTolerance) return;

		float stepSize = span / count;
		int width = heights.GetLength(0);
		int depth = heights.GetLength(1);

		for (int z = 0; z < depth; z++)
		{
			for (int x = 0; x < width; x++)
			{
				float rank = MathF.Round((heights[x, z] - lowest) / stepSize);
				heights[x, z] = ClampHeight(lowest + rank * stepSize);
			}
		}
	}

	private static void TiltHeights(float[,] heights, float amount)
	{
		float strength = Math.Clamp(amount, -1f, 1f);
		if (MathF.Abs(strength) <= 0f) return;

		(float lowest, float highest) = MeasureGridSpan(heights);
		float span = highest - lowest;
		if (span <= HeightRangeTolerance) return;

		int width = heights.GetLength(0);
		int depth = heights.GetLength(1);

		for (int z = 0; z < depth; z++)
		{
			for (int x = 0; x < width; x++)
			{
				float ramp = (x / MathF.Max(1f, width - 1f) - 0.5f) * 2f;
				heights[x, z] = ClampHeight(heights[x, z] + ramp * span * 0.35f * strength);
			}
		}
	}

	private static void BendHeightsRadially(float[,] heights, float amount)
	{
		float strength = Math.Clamp(amount, -1f, 1f);
		if (MathF.Abs(strength) <= 0f) return;

		(float lowest, float highest) = MeasureGridSpan(heights);
		float span = highest - lowest;
		if (span <= HeightRangeTolerance) return;

		int width = heights.GetLength(0);
		int depth = heights.GetLength(1);
		float centerX = (width - 1) * 0.5f;
		float centerZ = (depth - 1) * 0.5f;
		float radiusX = MathF.Max(1f, centerX);
		float radiusZ = MathF.Max(1f, centerZ);

		for (int z = 0; z < depth; z++)
		{
			for (int x = 0; x < width; x++)
			{
				float nx = (x - centerX) / radiusX;
				float nz = (z - centerZ) / radiusZ;
				float falloff = Math.Clamp(1f - (nx * nx + nz * nz), 0f, 1f);
				heights[x, z] = ClampHeight(heights[x, z] + falloff * span * 0.35f * strength);
			}
		}
	}

	private static void LowerEdges(float[,] heights, float strength)
	{
		float amount = Math.Clamp(strength, 0f, 1f);
		if (amount <= 0f) return;

		(float lowest, float highest) = MeasureGridSpan(heights);
		if (highest - lowest <= HeightRangeTolerance) return;

		int width = heights.GetLength(0);
		int depth = heights.GetLength(1);
		float margin = MathF.Max(1f, MathF.Min(width, depth) * 0.18f);

		for (int z = 0; z < depth; z++)
		{
			for (int x = 0; x < width; x++)
			{
				float distance = MathF.Min(MathF.Min(x, width - 1 - x), MathF.Min(z, depth - 1 - z));
				float factor = Math.Clamp(distance / margin, 0f, 1f);
				factor = factor * factor * (3f - 2f * factor);

				heights[x, z] = ClampHeight(heights[x, z] - (heights[x, z] - lowest) * (1f - factor) * amount);
			}
		}
	}

	private static void ApplySlopeGain(float[,] heights, float amount)
	{
		float strength = Math.Clamp(amount, -1f, 1f);
		if (MathF.Abs(strength) <= 0f) return;

		var source = (float[,])heights.Clone();
		int width = heights.GetLength(0);
		int depth = heights.GetLength(1);

		float sum = 0f;
		for (int z = 0; z < depth; z++)
		{
			for (int x = 0; x < width; x++)
			{
				sum += source[x, z];
			}
		}

		float mean = sum / (width * depth);

		for (int z = 0; z < depth; z++)
		{
			for (int x = 0; x < width; x++)
			{
				float slope = MathF.Max(
					MathF.Max(MathF.Abs(source[x, z] - source[Math.Clamp(x - 1, 0, width - 1), z]), MathF.Abs(source[x, z] - source[Math.Clamp(x + 1, 0, width - 1), z])),
					MathF.Max(MathF.Abs(source[x, z] - source[x, Math.Clamp(z - 1, 0, depth - 1)]), MathF.Abs(source[x, z] - source[x, Math.Clamp(z + 1, 0, depth - 1)])));

				float mask = 1f - Math.Clamp(slope / SteepSlopeHeight, 0f, 1f);
				heights[x, z] = ClampHeight(mean + (source[x, z] - mean) * (1f + strength * mask));
			}
		}
	}

	private static void ErodeHeights(float[,] heights, float strength)
	{
		int passes = Math.Clamp((int)MathF.Round(Math.Clamp(strength, 0f, 1f) * ErosionMaxPasses), 0, ErosionMaxPasses);
		if (passes <= 0) return;

		int width = heights.GetLength(0);
		int depth = heights.GetLength(1);

		for (int pass = 0; pass < passes; pass++)
		{
			for (int z = 0; z < depth; z++)
			{
				for (int x = 0; x < width; x++)
				{
					float height = heights[x, z];
					int lowestX = -1;
					int lowestZ = -1;
					float lowest = height;

					ConsiderNeighbour(heights, x - 1, z, ref lowest, ref lowestX, ref lowestZ);
					ConsiderNeighbour(heights, x + 1, z, ref lowest, ref lowestX, ref lowestZ);
					ConsiderNeighbour(heights, x, z - 1, ref lowest, ref lowestX, ref lowestZ);
					ConsiderNeighbour(heights, x, z + 1, ref lowest, ref lowestX, ref lowestZ);

					float excess = height - lowest - ErosionTalusHeight;
					if (lowestX < 0 || excess <= 0f) continue;

					float moved = excess * 0.25f;
					heights[x, z] = ClampHeight(height - moved);
					heights[lowestX, lowestZ] = ClampHeight(lowest + moved);
				}
			}
		}
	}

	private static void ConsiderNeighbour(float[,] heights, int x, int z, ref float lowest, ref int lowestX, ref int lowestZ)
	{
		if (x < 0 || z < 0 || x >= heights.GetLength(0) || z >= heights.GetLength(1)) return;

		float height = heights[x, z];
		if (height >= lowest) return;

		lowest = height;
		lowestX = x;
		lowestZ = z;
	}

	private static void FillBasins(TerrainCell[,] cells, float levelFraction, byte waterProfileIndex)
	{
		int width = cells.GetLength(0);
		int depth = cells.GetLength(1);
		(float lowest, float highest) = MeasureHeightSpan(cells);
		float span = highest - lowest;
		if (span <= HeightRangeTolerance) return;

		float level = lowest + span * Math.Clamp(levelFraction, 0f, 1f);

		bool[,] drains = FindDrainedCells(cells, level);

		for (int z = 0; z < depth; z++)
		{
			for (int x = 0; x < width; x++)
			{
				if (drains[x, z]) continue;

				ref TerrainCell cell = ref cells[x, z];
				if (CornerMin(cell) >= level || cell.CenterHeight >= level) continue;

				float tierFloor = cell.MacroTier * TerrainCell.TIER_HEIGHT;
				float waterHeight = MathF.Max(RuntimeTerrain.WATER_DELTA, level - tierFloor);

				cell.WaterMode = cell.MacroTier <= -2 ? WaterType.Deep : WaterType.Shallow;
				cell.WaterProfileIndex = waterProfileIndex;
				cell.WaterHeight = waterHeight;
			}
		}
	}

	private static bool[,] FindDrainedCells(TerrainCell[,] cells, float level)
	{
		int width = cells.GetLength(0);
		int depth = cells.GetLength(1);

		var drains = new bool[width, depth];
		var pending = new Queue<(int X, int Z)>();

		for (int z = 0; z < depth; z++)
		{
			for (int x = 0; x < width; x++)
			{
				if (x != 0 && z != 0 && x != width - 1 && z != depth - 1) continue;
				if (CornerMin(cells[x, z]) >= level) continue;

				drains[x, z] = true;
				pending.Enqueue((x, z));
			}
		}

		while (pending.Count > 0)
		{
			(int currentX, int currentZ) = pending.Dequeue();
			QueueDrainedNeighbour(currentX - 1, currentZ, cells, drains, pending, level);
			QueueDrainedNeighbour(currentX + 1, currentZ, cells, drains, pending, level);
			QueueDrainedNeighbour(currentX, currentZ - 1, cells, drains, pending, level);
			QueueDrainedNeighbour(currentX, currentZ + 1, cells, drains, pending, level);
		}

		return drains;
	}

	private static void QueueDrainedNeighbour(int x, int z, TerrainCell[,] cells, bool[,] drains, Queue<(int X, int Z)> pending, float level)
	{
		if (x < 0 || z < 0 || x >= cells.GetLength(0) || z >= cells.GetLength(1)) return;
		if (drains[x, z]) return;
		if (CornerMin(cells[x, z]) >= level) return;

		drains[x, z] = true;
		pending.Enqueue((x, z));
	}

	private static void DrainShallowWater(TerrainCell[,] cells, float strength)
	{
		float maxDepth = Math.Clamp(strength, 0f, 1f) * TerrainCell.TIER_HEIGHT;
		int width = cells.GetLength(0);
		int depth = cells.GetLength(1);

		for (int z = 0; z < depth; z++)
		{
			for (int x = 0; x < width; x++)
			{
				ref TerrainCell cell = ref cells[x, z];
				if (cell.WaterMode == WaterType.None) continue;

				float waterHeight = cell.WaterHeight > HeightRangeTolerance ? cell.WaterHeight : RuntimeTerrain.WATER_DELTA;
				float surface = cell.MacroTier * TerrainCell.TIER_HEIGHT + waterHeight;
				float depthBelowSurface = surface - cell.CenterHeight;

				bool stale = depthBelowSurface <= HeightRangeTolerance;
				bool shallow = cell.WaterMode == WaterType.Shallow && depthBelowSurface <= maxDepth;
				if (!stale && !shallow) continue;

				cell.WaterMode = WaterType.None;
				cell.WaterProfileIndex = 0;
				cell.WaterHeight = 0f;
			}
		}
	}

	private static void DespeckleCoast(TerrainCell[,] cells, int passes)
	{
		int count = Math.Clamp(passes, 0, CoastDespeckleMaxPasses);
		if (count <= 0) return;

		int width = cells.GetLength(0);
		int depth = cells.GetLength(1);
		var modes = new WaterType[width, depth];

		for (int pass = 0; pass < count; pass++)
		{
			for (int z = 0; z < depth; z++)
			{
				for (int x = 0; x < width; x++)
				{
					modes[x, z] = cells[x, z].WaterMode;
				}
			}

			for (int z = 0; z < depth; z++)
			{
				for (int x = 0; x < width; x++)
				{
					WaterType current = modes[x, z];
					WaterType majority = FindNeighbourMajority(modes, x, z, out int matches);
					if (matches < 3 || majority == current) continue;

					ref TerrainCell cell = ref cells[x, z];
					cell.WaterMode = majority;
					if (majority == WaterType.None)
					{
						cell.WaterProfileIndex = 0;
						cell.WaterHeight = 0f;
					}
				}
			}
		}
	}

	private static WaterType FindNeighbourMajority(WaterType[,] modes, int x, int z, out int matches)
	{
		WaterType best = modes[x, z];
		int bestCount = 0;

		ConsiderNeighbourMode(modes, x - 1, z, x, z, ref best, ref bestCount);
		ConsiderNeighbourMode(modes, x + 1, z, x, z, ref best, ref bestCount);
		ConsiderNeighbourMode(modes, x, z - 1, x, z, ref best, ref bestCount);
		ConsiderNeighbourMode(modes, x, z + 1, x, z, ref best, ref bestCount);

		matches = bestCount;
		return best;
	}

	private static void ConsiderNeighbourMode(WaterType[,] modes, int candidateX, int candidateZ, int centerX, int centerZ, ref WaterType best, ref int bestCount)
	{
		if (candidateX < 0 || candidateZ < 0 || candidateX >= modes.GetLength(0) || candidateZ >= modes.GetLength(1)) return;

		WaterType candidate = modes[candidateX, candidateZ];
		int count = CountNeighbours(modes, centerX, centerZ, candidate);
		if (count <= bestCount) return;

		bestCount = count;
		best = candidate;
	}

	private static int CountNeighbours(WaterType[,] modes, int x, int z, WaterType target)
	{
		int count = 0;
		if (x > 0 && modes[x - 1, z] == target) count++;
		if (x + 1 < modes.GetLength(0) && modes[x + 1, z] == target) count++;
		if (z > 0 && modes[x, z - 1] == target) count++;
		if (z + 1 < modes.GetLength(1) && modes[x, z + 1] == target) count++;
		return count;
	}

	private static void RepaintBySlope(TerrainCell[,] cells, TerrainSplatWeights[,] ground, TerrainSplatWeights[,]? cliff, IReadOnlyList<int> swatchOrder)
	{
		if (swatchOrder.Count == 0) return;

		int width = ground.GetLength(0);
		int depth = ground.GetLength(1);
		int cliffWidth = cliff != null ? Math.Min(width, cliff.GetLength(0)) : 0;
		int cliffDepth = cliff != null ? Math.Min(depth, cliff.GetLength(1)) : 0;
		float bandHeight = MathF.Max(0.25f, TerrainCell.TIER_HEIGHT * 0.5f);

		for (int z = 0; z < depth; z++)
		{
			for (int x = 0; x < width; x++)
			{
				float slope = VertexSlope(cells, x, z);
				int band = Math.Clamp((int)MathF.Floor(slope / bandHeight), 0, swatchOrder.Count - 1);

				ground[x, z] = TerrainSplatWeights.CreateSolid(swatchOrder[band]);
				if (cliff != null && x < cliffWidth && z < cliffDepth)
				{
					cliff[x, z] = TerrainSplatWeights.CreateSolid(swatchOrder[(band + 1) % swatchOrder.Count]);
				}
			}
		}
	}

	private static void BreakUpPlanes(TerrainCell[,] cells, TerrainSplatWeights[,] ground, IReadOnlyList<int> swatchOrder, float strength)
	{
		float chance = Math.Clamp(strength, 0f, 1f);
		if (chance <= 0f || swatchOrder.Count < 2) return;

		int width = ground.GetLength(0);
		int depth = ground.GetLength(1);

		for (int z = 0; z < depth; z++)
		{
			for (int x = 0; x < width; x++)
			{
				if (VertexSlope(cells, x, z) > 0.1f) continue;
				if (ValueNoise(x * 0.35f, z * 0.35f, 53) >= chance) continue;

				int currentIndex = ground[x, z].GetDominantIndex();
				int position = IndexOfSwatch(swatchOrder, currentIndex);
				if (position < 0) continue;

				int step = Hash01(x, z, 17) < 0.5f ? 1 : swatchOrder.Count - 1;
				ground[x, z] = TerrainSplatWeights.CreateSolid(swatchOrder[(position + step) % swatchOrder.Count]);
			}
		}
	}

	private static void SoftenSplats(TerrainSplatWeights[,] ground, TerrainSplatWeights[,]? cliff, float strength)
	{
		float amount = Math.Clamp(strength, 0f, 1f);
		if (amount <= 0f) return;

		BlendSplatLayer(ground, amount);
		if (cliff != null) BlendSplatLayer(cliff, amount);
	}

	private static void BlendSplatLayer(TerrainSplatWeights[,] layer, float amount)
	{
		int width = layer.GetLength(0);
		int depth = layer.GetLength(1);
		var source = (TerrainSplatWeights[,])layer.Clone();

		var keys = new int[8];
		var weights = new float[8];
		var bestKeys = new int[4];
		var bestWeights = new float[4];
		var counts = new int[TextureSwatchSlots.MaxSlots];
		var touched = new List<int>();
		float keep = 1f - amount;

		for (int z = 0; z < depth; z++)
		{
			for (int x = 0; x < width; x++)
			{
				TerrainSplatWeights current = source[x, z];
				int used = 0;

				AddSplatWeight(keys, weights, ref used, current.Index0, current.Weight0 * keep);
				AddSplatWeight(keys, weights, ref used, current.Index1, current.Weight1 * keep);
				AddSplatWeight(keys, weights, ref used, current.Index2, current.Weight2 * keep);
				AddSplatWeight(keys, weights, ref used, current.Index3, current.Weight3 * keep);

				touched.Clear();
				int total = 0;

				for (int dz = -1; dz <= 1; dz++)
				{
					for (int dx = -1; dx <= 1; dx++)
					{
						int sampleX = Math.Clamp(x + dx, 0, width - 1);
						int sampleZ = Math.Clamp(z + dz, 0, depth - 1);
						int index = source[sampleX, sampleZ].GetDominantIndex();
						if (index < 0 || index >= counts.Length) continue;

						if (counts[index] == 0) touched.Add(index);
						counts[index]++;
						total++;
					}
				}

				if (total > 0)
				{
					foreach (int index in touched)
					{
						AddSplatWeight(keys, weights, ref used, index, counts[index] / (float)total * amount);
						counts[index] = 0;
					}
				}

				if (!SelectStrongest(keys, weights, used, bestKeys, bestWeights, out float weightSum) || weightSum <= 0f) continue;

				layer[x, z] = new TerrainSplatWeights
				{
					Index0 = bestKeys[0],
					Index1 = bestKeys[1],
					Index2 = bestKeys[2],
					Index3 = bestKeys[3],
					Weight0 = bestWeights[0] / weightSum,
					Weight1 = bestWeights[1] / weightSum,
					Weight2 = bestWeights[2] / weightSum,
					Weight3 = bestWeights[3] / weightSum
				};
			}
		}
	}

	private static void AddSplatWeight(int[] keys, float[] weights, ref int used, int index, float weight)
	{
		if (weight <= 0f) return;

		for (int slot = 0; slot < used; slot++)
		{
			if (keys[slot] != index) continue;

			weights[slot] += weight;
			return;
		}

		if (used >= keys.Length) return;

		keys[used] = index;
		weights[used] = weight;
		used++;
	}

	private static bool SelectStrongest(int[] keys, float[] weights, int used, int[] bestKeys, float[] bestWeights, out float weightSum)
	{
		for (int slot = 0; slot < 4; slot++)
		{
			bestKeys[slot] = -1;
			bestWeights[slot] = 0f;
		}

		for (int index = 0; index < used; index++)
		{
			float weight = weights[index];
			if (weight <= 0f) continue;

			for (int slot = 0; slot < 4; slot++)
			{
				if (weight <= bestWeights[slot]) continue;

				for (int shift = 3; shift > slot; shift--)
				{
					bestKeys[shift] = bestKeys[shift - 1];
					bestWeights[shift] = bestWeights[shift - 1];
				}

				bestKeys[slot] = keys[index];
				bestWeights[slot] = weight;
				break;
			}
		}

		weightSum = bestWeights[0] + bestWeights[1] + bestWeights[2] + bestWeights[3];
		return bestKeys[0] >= 0;
	}

	private static float VertexSlope(TerrainCell[,] cells, int x, int z)
	{
		int cellX = Math.Clamp(x, 0, cells.GetLength(0) - 1);
		int cellZ = Math.Clamp(z, 0, cells.GetLength(1) - 1);
		return CornerSpan(cells[cellX, cellZ]);
	}

	private static int IndexOfSwatch(IReadOnlyList<int> swatchOrder, int textureIndex)
	{
		for (int index = 0; index < swatchOrder.Count; index++)
		{
			if (swatchOrder[index] == textureIndex) return index;
		}

		return -1;
	}

	private static float CornerMin(TerrainCell cell)
	{
		return MathF.Min(MathF.Min(cell.Y_NW, cell.Y_NE), MathF.Min(cell.Y_SE, cell.Y_SW));
	}

	private static (float Lowest, float Highest) MeasureGridSpan(float[,] heights)
	{
		float lowest = float.MaxValue;
		float highest = float.MinValue;

		for (int z = 0; z < heights.GetLength(1); z++)
		{
			for (int x = 0; x < heights.GetLength(0); x++)
			{
				lowest = MathF.Min(lowest, heights[x, z]);
				highest = MathF.Max(highest, heights[x, z]);
			}
		}

		if (highest < lowest) return (0f, 0f);

		return (lowest, highest);
	}

	private static float ClampHeight(float height)
	{
		return Math.Clamp(height, TerrainCell.MIN_Y, TerrainCell.MAX_Y);
	}

	private static float SampleBilinear(float[,] values, float x, float z)
	{
		int width = values.GetLength(0);
		int depth = values.GetLength(1);

		float clampedX = Math.Clamp(x, 0f, width - 1f);
		float clampedZ = Math.Clamp(z, 0f, depth - 1f);

		int x0 = (int)MathF.Floor(clampedX);
		int z0 = (int)MathF.Floor(clampedZ);
		int x1 = Math.Min(x0 + 1, width - 1);
		int z1 = Math.Min(z0 + 1, depth - 1);

		float tx = clampedX - x0;
		float tz = clampedZ - z0;

		float top = Lerp(values[x0, z0], values[x1, z0], tx);
		float bottom = Lerp(values[x0, z1], values[x1, z1], tx);
		return Lerp(top, bottom, tz);
	}

	private static float Lerp(float from, float to, float amount)
	{
		return from + (to - from) * amount;
	}

	private static float ValueNoise(float x, float z, int seed)
	{
		int x0 = (int)MathF.Floor(x);
		int z0 = (int)MathF.Floor(z);
		float fx = x - x0;
		float fz = z - z0;

		fx = fx * fx * (3f - 2f * fx);
		fz = fz * fz * (3f - 2f * fz);

		float top = Lerp(Hash01(x0, z0, seed), Hash01(x0 + 1, z0, seed), fx);
		float bottom = Lerp(Hash01(x0, z0 + 1, seed), Hash01(x0 + 1, z0 + 1, seed), fx);
		return Lerp(top, bottom, fz);
	}

	private static float Hash01(int x, int z, int seed)
	{
		unchecked
		{
			int hash = x * 374761393 + z * 668265263 + seed * 1274126177;
			hash = (hash ^ (hash >> 13)) * 1274126177;
			hash ^= hash >> 16;
			return (hash & 0x7FFFFFFF) / (float)0x7FFFFFFF;
		}
	}
}
