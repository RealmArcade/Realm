using System;
using Godot;
using Realm.Ecs.Components.Terrain;
using Realm.MapGeneration;
using Realm.Shared.Terrain;

namespace Realm.Client.Services;

public static class TerrainHiddenDataCleaner
{
	public const float SplatWeightVisibilityThreshold = TerrainHiddenDataFileCleaner.SplatWeightVisibilityThreshold;
	public const float WaterHeightVisibilityThreshold = TerrainHiddenDataFileCleaner.WaterHeightVisibilityThreshold;

	public static TerrainHiddenDataCleanupSummary CleanRuntimeTerrain(RuntimeTerrain terrain)
	{
		if (terrain == null)
		{
			return default;
		}

		string activeWorkspacePath = MapWorkspaceService.GetActiveWorkspacePath();
		(int defaultGroundTextureIndex, int defaultCliffTextureIndex) = TerrainHiddenDataFileCleaner.ResolveDefaultSwatchIndices(activeWorkspacePath);

		int width = terrain.Width;
		int depth = terrain.Depth;
		TerrainCell[,]? cells = terrain.Cells;
		if (cells != null && (width <= 0 || depth <= 0 || cells.GetLength(0) != width || cells.GetLength(1) != depth))
		{
			cells = null;
		}

		bool[,]? cliffQuadMask = cells != null ? BuildCliffQuadMask(cells, width, depth) : null;

		int waterCellsReset = cells != null ? CleanWaterCells(cells, width, depth) : 0;

		int groundNodesReset = 0;
		int groundSlotsReset = 0;
		if (terrain.SplatMap != null)
		{
			CleanSplatLayerLive(terrain.SplatMap, cells, cliffQuadMask, width, depth, defaultGroundTextureIndex, false, out groundNodesReset, out groundSlotsReset);
		}

		int cliffNodesReset = 0;
		int cliffSlotsReset = 0;
		if (terrain.CliffSplatMap != null)
		{
			CleanSplatLayerLive(terrain.CliffSplatMap, cells, cliffQuadMask, width, depth, defaultCliffTextureIndex, true, out cliffNodesReset, out cliffSlotsReset);
		}

		return new TerrainHiddenDataCleanupSummary(
			waterCellsReset,
			groundNodesReset,
			groundSlotsReset,
			cliffNodesReset,
			cliffSlotsReset,
			0,
			0);
	}

	public static TerrainHiddenDataCleanupSummary CleanFolder(string folderPath, IProgress<(double Progress, string Status)>? progress = null)
	{
		IProgress<(double Progress, string Status)>? translatedProgress = progress == null
			? null
			: new TranslatingCleanupProgress(progress);
		return TerrainHiddenDataFileCleaner.CleanFolder(folderPath, translatedProgress);
	}

	private static string TranslateCleanupStatus(string status)
	{
		return status switch
		{
			TerrainHiddenDataFileCleaner.ReadingTerrainFilesStatus => TranslationServer.Translate("Reading terrain files..."),
			TerrainHiddenDataFileCleaner.CleaningWaterDataStatus => TranslationServer.Translate("Cleaning water data..."),
			TerrainHiddenDataFileCleaner.CleaningGroundSplatDataStatus => TranslationServer.Translate("Cleaning ground splat data..."),
			TerrainHiddenDataFileCleaner.CleaningCliffSplatDataStatus => TranslationServer.Translate("Cleaning cliff splat data..."),
			TerrainHiddenDataFileCleaner.CleaningPathingImageStatus => TranslationServer.Translate("Cleaning pathing image..."),
			TerrainHiddenDataFileCleaner.WritingCleanedTerrainFilesStatus => TranslationServer.Translate("Writing cleaned terrain files..."),
			TerrainHiddenDataFileCleaner.TerrainHiddenDataCleanedStatus => TranslationServer.Translate("Terrain hidden data cleaned."),
			_ => status
		};
	}

	private class TranslatingCleanupProgress : IProgress<(double Progress, string Status)>
	{
		private readonly IProgress<(double Progress, string Status)> _inner;

		public TranslatingCleanupProgress(IProgress<(double Progress, string Status)> inner)
		{
			_inner = inner;
		}

		public void Report((double Progress, string Status) value)
		{
			_inner.Report((value.Progress, TranslateCleanupStatus(value.Status)));
		}
	}

	private static bool[,] BuildCliffQuadMask(TerrainCell[,] cells, int width, int depth)
	{
		var cliffQuadMask = new bool[width, depth];
		for (int z = 0; z < depth; z++)
		{
			for (int x = 0; x < width; x++)
			{
				TerrainCell cell = cells[x, z];
				(float hNW, float hNE, float hSE, float hSW, float hC) heights = (cell.Y_NW, cell.Y_NE, cell.Y_SE, cell.Y_SW, cell.CenterHeight);
				cliffQuadMask[x, z] = RuntimeTerrain.CalculateQuadCliffWeight(x, z, cell, cells, width, depth, heights) > 0.5f;
			}
		}

		return cliffQuadMask;
	}

	private static bool IsGroundNodeVisible(int nodeX, int nodeZ, bool[,] cliffQuadMask, int width, int depth)
	{
		int minCellX = Math.Max(0, nodeX - 1);
		int maxCellX = Math.Min(nodeX, width - 1);
		int minCellZ = Math.Max(0, nodeZ - 1);
		int maxCellZ = Math.Min(nodeZ, depth - 1);

		for (int cellZ = minCellZ; cellZ <= maxCellZ; cellZ++)
		{
			for (int cellX = minCellX; cellX <= maxCellX; cellX++)
			{
				if (!cliffQuadMask[cellX, cellZ])
				{
					return true;
				}
			}
		}

		return false;
	}

	private static bool IsCliffNodeVisible(int nodeX, int nodeZ, bool[,] cliffQuadMask, int width, int depth)
	{
		int minCellX = Math.Max(0, nodeX - 1);
		int maxCellX = Math.Min(nodeX, width - 1);
		int minCellZ = Math.Max(0, nodeZ - 1);
		int maxCellZ = Math.Min(nodeZ, depth - 1);

		for (int cellZ = minCellZ; cellZ <= maxCellZ; cellZ++)
		{
			for (int cellX = minCellX; cellX <= maxCellX; cellX++)
			{
				if (cliffQuadMask[cellX, cellZ])
				{
					return true;
				}
			}
		}

		return false;
	}

	private static int CleanWaterCells(TerrainCell[,] cells, int width, int depth)
	{
		int resetCount = 0;
		for (int z = 0; z < depth; z++)
		{
			for (int x = 0; x < width; x++)
			{
				TerrainCell cell = cells[x, z];
				if (cell.WaterMode == WaterType.None)
				{
					if (cell.WaterProfileIndex != 0 || BitConverter.SingleToInt32Bits(cell.WaterHeight) != 0)
					{
						cell.WaterProfileIndex = 0;
						cell.WaterHeight = 0f;
						cells[x, z] = cell;
						resetCount++;
					}
				}
				else if (!(cell.WaterHeight > WaterHeightVisibilityThreshold))
				{
					if (BitConverter.SingleToInt32Bits(cell.WaterHeight) != 0)
					{
						cell.WaterHeight = 0f;
						cells[x, z] = cell;
						resetCount++;
					}
				}
			}
		}

		return resetCount;
	}

	private static void CleanSplatLayerLive(
		TerrainSplatWeights[,] splatMap,
		TerrainCell[,]? cells,
		bool[,]? cliffQuadMask,
		int width,
		int depth,
		int defaultTextureIndex,
		bool cliffLayer,
		out int nodesReset,
		out int slotsReset)
	{
		nodesReset = 0;
		slotsReset = 0;

		int mapWidth = splatMap.GetLength(0);
		int mapDepth = splatMap.GetLength(1);
		bool canClassify = cells != null && cliffQuadMask != null;

		for (int nodeZ = 0; nodeZ < mapDepth; nodeZ++)
		{
			for (int nodeX = 0; nodeX < mapWidth; nodeX++)
			{
				bool isHidden = canClassify && (nodeX > width || nodeZ > depth ||
					(cliffLayer
						? !IsCliffNodeVisible(nodeX, nodeZ, cliffQuadMask!, width, depth)
						: !IsGroundNodeVisible(nodeX, nodeZ, cliffQuadMask!, width, depth)));

				TerrainSplatWeights splat = splatMap[nodeX, nodeZ];
				if (isHidden)
				{
					TerrainSplatWeights canonical = TerrainSplatWeights.CreateSolid(defaultTextureIndex);
					if (!splat.Equals(canonical))
					{
						splatMap[nodeX, nodeZ] = canonical;
						nodesReset++;
					}
				}
				else
				{
					int resets = CleanVisibleSplatSlots(ref splat, defaultTextureIndex);
					if (resets > 0)
					{
						splatMap[nodeX, nodeZ] = splat;
						slotsReset += resets;
					}
				}
			}
		}
	}

	private static int CleanVisibleSplatSlots(ref TerrainSplatWeights splat, int defaultTextureIndex)
	{
		bool hasAccumulatedWeight =
			splat.Weight0 > SplatWeightVisibilityThreshold ||
			splat.Weight1 > SplatWeightVisibilityThreshold ||
			splat.Weight2 > SplatWeightVisibilityThreshold ||
			splat.Weight3 > SplatWeightVisibilityThreshold;

		int resets = 0;
		CleanSplatSlot(ref splat.Index0, ref splat.Weight0, !hasAccumulatedWeight, defaultTextureIndex, ref resets);
		CleanSplatSlot(ref splat.Index1, ref splat.Weight1, false, defaultTextureIndex, ref resets);
		CleanSplatSlot(ref splat.Index2, ref splat.Weight2, false, defaultTextureIndex, ref resets);
		CleanSplatSlot(ref splat.Index3, ref splat.Weight3, false, defaultTextureIndex, ref resets);
		return resets;
	}

	private static void CleanSplatSlot(ref int index, ref float weight, bool protectIndex, int defaultTextureIndex, ref int resets)
	{
		if (weight != 0f)
		{
			return;
		}

		bool changed = false;
		if (!protectIndex && index != defaultTextureIndex)
		{
			index = defaultTextureIndex;
			changed = true;
		}

		if (BitConverter.SingleToInt32Bits(weight) != 0)
		{
			weight = 0f;
			changed = true;
		}

		if (changed)
		{
			resets++;
		}
	}
}
