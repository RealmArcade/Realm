using System;
using System.IO;
using Godot;
using Realm.Ecs.Components.Terrain;
using Realm.Shared.Maps;
using Realm.Shared.Services;
using Realm.Shared.Terrain;
using Realm.Shared.Textures;

namespace Realm.Client.Services;

public readonly record struct TerrainHiddenDataCleanupSummary(
	int WaterCellsReset,
	int GroundSplatNodesReset,
	int GroundSplatSlotsReset,
	int CliffSplatNodesReset,
	int CliffSplatSlotsReset,
	int UnusedChannelsReset,
	int CanonicalValuesReset)
{
	public int TotalResets =>
		WaterCellsReset +
		GroundSplatNodesReset +
		GroundSplatSlotsReset +
		CliffSplatNodesReset +
		CliffSplatSlotsReset +
		UnusedChannelsReset +
		CanonicalValuesReset;

	public bool HasChanges => TotalResets > 0;
}

public static class TerrainHiddenDataCleaner
{
	public const float SplatWeightVisibilityThreshold = 0.0001f;
	public const float WaterHeightVisibilityThreshold = 0.001f;

	private const int DefaultGroundTextureIndex = 0;
	private const int DefaultCliffTextureIndex = 1;

	public static TerrainHiddenDataCleanupSummary CleanRuntimeTerrain(RuntimeTerrain terrain)
	{
		if (terrain == null)
		{
			return default;
		}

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
			CleanSplatLayerLive(terrain.SplatMap, cells, cliffQuadMask, width, depth, DefaultGroundTextureIndex, false, out groundNodesReset, out groundSlotsReset);
		}

		int cliffNodesReset = 0;
		int cliffSlotsReset = 0;
		if (terrain.CliffSplatMap != null)
		{
			CleanSplatLayerLive(terrain.CliffSplatMap, cells, cliffQuadMask, width, depth, DefaultCliffTextureIndex, true, out cliffNodesReset, out cliffSlotsReset);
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
		if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
		{
			throw new DirectoryNotFoundException($"The map folder '{folderPath}' does not exist.");
		}

		string terrainJsonPath = Path.Combine(folderPath, "terrain.json");
		if (!File.Exists(terrainJsonPath))
		{
			throw new FileNotFoundException($"The map folder '{folderPath}' has no terrain.json.", terrainJsonPath);
		}

		progress?.Report((5.0, TranslationServer.Translate("Reading terrain files...")));

		MapSaveData saveData = MapFileService.LoadTerrain(folderPath);
		int width = saveData.Width;
		int depth = saveData.Depth;
		if (width <= 0 || depth <= 0)
		{
			throw new InvalidDataException("terrain.json does not declare a valid terrain grid size.");
		}

		float[]? heights = MapTerrainFiles.TryReadHeights(folderPath, out int heightsWidth, out int heightsHeight);
		if (heights == null)
		{
			throw new FileNotFoundException($"The map folder '{folderPath}' has no terrain height image.", MapTerrainFiles.HeightsPath(folderPath));
		}

		if (heightsWidth != width || heightsHeight != depth)
		{
			throw new InvalidDataException($"The terrain height image is {heightsWidth}x{heightsHeight}, but terrain.json declares {width}x{depth}.");
		}

		int heightsCanonicalValuesReset = 0;
		bool heightsChanged = CleanHeightValues(heights, out heightsCanonicalValuesReset);
		TerrainCell[,] cells = MapTerrainFiles.CellsFromHeights(heights, width, depth);
		bool[,] cliffQuadMask = BuildCliffQuadMask(cells, width, depth);

		int waterCellsReset = 0;
		int waterUnusedChannelsReset = 0;
		int waterCanonicalValuesReset = 0;
		float[]? water = MapTerrainFiles.TryReadWater(folderPath, out int waterWidth, out int waterHeight);
		bool waterChanged = false;
		if (water != null)
		{
			if (waterWidth != width || waterHeight != depth)
			{
				throw new InvalidDataException($"The terrain water image is {waterWidth}x{waterHeight}, but terrain.json declares {width}x{depth}.");
			}

			progress?.Report((15.0, TranslationServer.Translate("Cleaning water data...")));
			waterChanged = CleanWaterImage(water, width, depth, out waterCellsReset, out waterUnusedChannelsReset, out waterCanonicalValuesReset);
		}

		progress?.Report((30.0, TranslationServer.Translate("Cleaning ground splat data...")));
		int groundNodesReset = 0;
		int groundSlotsReset = 0;
		int groundCanonicalValuesReset = 0;
		float[]? groundIndices = MapTerrainFiles.TryReadSplatIndices(folderPath, MapTerrainFiles.SplatPrefix, out int groundIndicesWidth, out int groundIndicesHeight);
		float[]? groundWeights = MapTerrainFiles.TryReadSplatWeights(folderPath, MapTerrainFiles.SplatPrefix, out int groundWeightsWidth, out int groundWeightsHeight);
		bool groundIndicesChanged = false;
		bool groundWeightsChanged = false;
		if (groundIndices != null && groundWeights != null)
		{
			ValidateSplatImagePair(groundIndicesWidth, groundIndicesHeight, groundWeightsWidth, groundWeightsHeight, "ground");
			bool imageChanged = CleanSplatImageArrays(
				groundIndices,
				groundWeights,
				groundIndicesWidth,
				groundIndicesHeight,
				width,
				depth,
				cliffQuadMask,
				DefaultGroundTextureIndex,
				false,
				out groundNodesReset,
				out groundSlotsReset,
				out groundCanonicalValuesReset,
				out bool indicesChanged,
				out bool weightsChanged);
			groundIndicesChanged = imageChanged && indicesChanged;
			groundWeightsChanged = imageChanged && weightsChanged;
		}

		progress?.Report((55.0, TranslationServer.Translate("Cleaning cliff splat data...")));
		int cliffNodesReset = 0;
		int cliffSlotsReset = 0;
		int cliffCanonicalValuesReset = 0;
		float[]? cliffIndices = MapTerrainFiles.TryReadSplatIndices(folderPath, MapTerrainFiles.CliffSplatPrefix, out int cliffIndicesWidth, out int cliffIndicesHeight);
		float[]? cliffWeights = MapTerrainFiles.TryReadSplatWeights(folderPath, MapTerrainFiles.CliffSplatPrefix, out int cliffWeightsWidth, out int cliffWeightsHeight);
		bool cliffIndicesChanged = false;
		bool cliffWeightsChanged = false;
		if (cliffIndices != null && cliffWeights != null)
		{
			ValidateSplatImagePair(cliffIndicesWidth, cliffIndicesHeight, cliffWeightsWidth, cliffWeightsHeight, "cliff");
			bool imageChanged = CleanSplatImageArrays(
				cliffIndices,
				cliffWeights,
				cliffIndicesWidth,
				cliffIndicesHeight,
				width,
				depth,
				cliffQuadMask,
				DefaultCliffTextureIndex,
				true,
				out cliffNodesReset,
				out cliffSlotsReset,
				out cliffCanonicalValuesReset,
				out bool indicesChanged,
				out bool weightsChanged);
			cliffIndicesChanged = imageChanged && indicesChanged;
			cliffWeightsChanged = imageChanged && weightsChanged;
		}

		progress?.Report((75.0, TranslationServer.Translate("Cleaning pathing image...")));
		byte[]? pathing = MapTerrainFiles.TryReadPathing(folderPath, out int pathingWidth, out int pathingHeight);
		int pathingUnusedChannelsReset = 0;
		bool pathingChanged = false;
		if (pathing != null)
		{
			pathingChanged = CleanPathingImage(pathing, out pathingUnusedChannelsReset);
		}

		progress?.Report((90.0, TranslationServer.Translate("Writing cleaned terrain files...")));

		if (heightsChanged)
		{
			ExrImageCodec.EncodeRgbaFloat(MapTerrainFiles.HeightsPath(folderPath), heights, heightsWidth, heightsHeight);
		}

		if (waterChanged && water != null)
		{
			ExrImageCodec.EncodeRgbaFloat(MapTerrainFiles.WaterPath(folderPath), water, waterWidth, waterHeight);
		}

		if (groundIndicesChanged && groundIndices != null)
		{
			ExrImageCodec.EncodeRgbaFloat(MapTerrainFiles.SplatIndicesPath(folderPath, MapTerrainFiles.SplatPrefix), groundIndices, groundIndicesWidth, groundIndicesHeight);
		}

		if (groundWeightsChanged && groundWeights != null)
		{
			ExrImageCodec.EncodeRgbaFloat(MapTerrainFiles.SplatWeightsPath(folderPath, MapTerrainFiles.SplatPrefix), groundWeights, groundWeightsWidth, groundWeightsHeight);
		}

		if (cliffIndicesChanged && cliffIndices != null)
		{
			ExrImageCodec.EncodeRgbaFloat(MapTerrainFiles.SplatIndicesPath(folderPath, MapTerrainFiles.CliffSplatPrefix), cliffIndices, cliffIndicesWidth, cliffIndicesHeight);
		}

		if (cliffWeightsChanged && cliffWeights != null)
		{
			ExrImageCodec.EncodeRgbaFloat(MapTerrainFiles.SplatWeightsPath(folderPath, MapTerrainFiles.CliffSplatPrefix), cliffWeights, cliffWeightsWidth, cliffWeightsHeight);
		}

		if (pathingChanged && pathing != null)
		{
			PngImageCodec.EncodeRgba8(MapTerrainFiles.PathingPath(folderPath), pathing, pathingWidth, pathingHeight);
		}

		progress?.Report((100.0, TranslationServer.Translate("Terrain hidden data cleaned.")));

		return new TerrainHiddenDataCleanupSummary(
			waterCellsReset,
			groundNodesReset,
			groundSlotsReset,
			cliffNodesReset,
			cliffSlotsReset,
			waterUnusedChannelsReset + pathingUnusedChannelsReset,
			heightsCanonicalValuesReset + waterCanonicalValuesReset + groundCanonicalValuesReset + cliffCanonicalValuesReset);
	}

	private static bool CleanHeightValues(float[] heights, out int canonicalValuesReset)
	{
		canonicalValuesReset = 0;
		bool changed = false;

		for (int index = 0; index < heights.Length; index++)
		{
			float height = heights[index];
			if (height < TerrainCell.MIN_Y)
			{
				heights[index] = TerrainCell.MIN_Y;
				changed = true;
				canonicalValuesReset++;
			}
			else if (height > TerrainCell.MAX_Y)
			{
				heights[index] = TerrainCell.MAX_Y;
				changed = true;
				canonicalValuesReset++;
			}
		}

		return changed;
	}

	private static void ValidateSplatImagePair(int indicesWidth, int indicesHeight, int weightsWidth, int weightsHeight, string layerName)
	{
		if (indicesWidth != weightsWidth || indicesHeight != weightsHeight)
		{
			throw new InvalidDataException($"The {layerName} splat index image is {indicesWidth}x{indicesHeight}, but its weight image is {weightsWidth}x{weightsHeight}.");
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
				bool isPerimeterCell = cellX == 0 || cellZ == 0 || cellX == width - 1 || cellZ == depth - 1;
				if (cliffQuadMask[cellX, cellZ] || isPerimeterCell)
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

	private static bool CleanWaterImage(float[] water, int width, int depth, out int cellsReset, out int unusedChannelsReset, out int canonicalValuesReset)
	{
		cellsReset = 0;
		unusedChannelsReset = 0;
		canonicalValuesReset = 0;
		bool changed = false;
		int cellCount = width * depth;

		for (int cellIndex = 0; cellIndex < cellCount; cellIndex++)
		{
			int baseIndex = cellIndex * MapTerrainFiles.ChannelsPerTexel;
			bool cellChanged = false;

			float rawMode = water[baseIndex];
			int modeValue = Math.Clamp((int)MathF.Round(rawMode), 0, 2);
			float canonicalMode = modeValue;
			if (rawMode != canonicalMode)
			{
				water[baseIndex] = canonicalMode;
				cellChanged = true;
				changed = true;
				canonicalValuesReset++;
			}

			if (modeValue == 0)
			{
				if (BitConverter.SingleToInt32Bits(water[baseIndex + 1]) != 0)
				{
					water[baseIndex + 1] = 0f;
					cellChanged = true;
					changed = true;
				}

				if (BitConverter.SingleToInt32Bits(water[baseIndex + 2]) != 0)
				{
					water[baseIndex + 2] = 0f;
					cellChanged = true;
					changed = true;
				}
			}
			else
			{
				float rawProfile = water[baseIndex + 1];
				int profileValue = Math.Clamp((int)MathF.Round(rawProfile), 0, 255);
				float canonicalProfile = profileValue;
				if (rawProfile != canonicalProfile)
				{
					water[baseIndex + 1] = canonicalProfile;
					cellChanged = true;
					changed = true;
					canonicalValuesReset++;
				}

				float rawHeight = water[baseIndex + 2];
				if (!(rawHeight > WaterHeightVisibilityThreshold) && BitConverter.SingleToInt32Bits(rawHeight) != 0)
				{
					water[baseIndex + 2] = 0f;
					cellChanged = true;
					changed = true;
				}
			}

			if (cellChanged)
			{
				cellsReset++;
			}

			if (water[baseIndex + 3] != 1f)
			{
				water[baseIndex + 3] = 1f;
				changed = true;
				unusedChannelsReset++;
			}
		}

		return changed;
	}

	private static bool CleanSplatImageArrays(
		float[] indices,
		float[] weights,
		int splatWidth,
		int splatDepth,
		int width,
		int depth,
		bool[,] cliffQuadMask,
		int defaultTextureIndex,
		bool cliffLayer,
		out int nodesReset,
		out int slotsReset,
		out int canonicalValuesReset,
		out bool indicesChanged,
		out bool weightsChanged)
	{
		nodesReset = 0;
		slotsReset = 0;
		canonicalValuesReset = 0;
		indicesChanged = false;
		weightsChanged = false;

		bool[] sourceHidden = new bool[splatWidth * splatDepth];
		Array.Fill(sourceHidden, true);

		int lastSourceX = Math.Max(0, splatWidth - 1);
		int lastSourceZ = Math.Max(0, splatDepth - 1);
		bool exactWidth = splatWidth == width + 1;
		bool exactDepth = splatDepth == depth + 1;

		for (int targetZ = 0; targetZ <= depth; targetZ++)
		{
			int sourceZ = exactDepth ? targetZ : Math.Clamp(targetZ * lastSourceZ / depth, 0, lastSourceZ);
			for (int targetX = 0; targetX <= width; targetX++)
			{
				int sourceX = exactWidth ? targetX : Math.Clamp(targetX * lastSourceX / width, 0, lastSourceX);
				bool visible = cliffLayer
					? IsCliffNodeVisible(targetX, targetZ, cliffQuadMask, width, depth)
					: IsGroundNodeVisible(targetX, targetZ, cliffQuadMask, width, depth);
				if (visible)
				{
					sourceHidden[sourceZ * splatWidth + sourceX] = false;
				}
			}
		}

		int nodeCount = splatWidth * splatDepth;
		for (int nodeIndex = 0; nodeIndex < nodeCount; nodeIndex++)
		{
			int baseIndex = nodeIndex * MapTerrainFiles.ChannelsPerTexel;
			if (sourceHidden[nodeIndex])
			{
				bool nodeChanged = false;
				for (int slot = 0; slot < 4; slot++)
				{
					if (indices[baseIndex + slot] != defaultTextureIndex)
					{
						indices[baseIndex + slot] = defaultTextureIndex;
						indicesChanged = true;
						nodeChanged = true;
					}
				}

				if (weights[baseIndex] != 1f)
				{
					weights[baseIndex] = 1f;
					weightsChanged = true;
					nodeChanged = true;
				}

				for (int slot = 1; slot < 4; slot++)
				{
					if (BitConverter.SingleToInt32Bits(weights[baseIndex + slot]) != 0)
					{
						weights[baseIndex + slot] = 0f;
						weightsChanged = true;
						nodeChanged = true;
					}
				}

				if (nodeChanged)
				{
					nodesReset++;
				}

				continue;
			}

			bool hasAccumulatedWeight =
				weights[baseIndex] > SplatWeightVisibilityThreshold ||
				weights[baseIndex + 1] > SplatWeightVisibilityThreshold ||
				weights[baseIndex + 2] > SplatWeightVisibilityThreshold ||
				weights[baseIndex + 3] > SplatWeightVisibilityThreshold;

			for (int slot = 0; slot < 4; slot++)
			{
				int channelIndex = baseIndex + slot;
				float rawWeight = weights[channelIndex];
				float rawIndex = indices[channelIndex];

				if (rawWeight == 0f)
				{
					bool slotChanged = false;
					if (slot == 0 && !hasAccumulatedWeight)
					{
						int roundedIndex = (int)MathF.Round(rawIndex);
						float canonicalIndex = roundedIndex;
						if (rawIndex != canonicalIndex)
						{
							indices[channelIndex] = canonicalIndex;
							indicesChanged = true;
							canonicalValuesReset++;
						}
					}
					else
					{
						if (rawIndex != defaultTextureIndex)
						{
							indices[channelIndex] = defaultTextureIndex;
							indicesChanged = true;
							slotChanged = true;
						}
					}

					if (BitConverter.SingleToInt32Bits(rawWeight) != 0)
					{
						weights[channelIndex] = 0f;
						weightsChanged = true;
						slotChanged = true;
					}

					if (slotChanged)
					{
						slotsReset++;
					}
				}
				else
				{
					int roundedIndex = (int)MathF.Round(rawIndex);
					float canonicalIndex = roundedIndex;
					if (rawIndex != canonicalIndex)
					{
						indices[channelIndex] = canonicalIndex;
						indicesChanged = true;
						canonicalValuesReset++;
					}
				}
			}
		}

		return indicesChanged || weightsChanged;
	}

	private static bool CleanPathingImage(byte[] pathing, out int unusedChannelsReset)
	{
		unusedChannelsReset = 0;
		bool changed = false;

		for (int baseIndex = 0; baseIndex < pathing.Length; baseIndex += PngImageCodec.BytesPerPixel)
		{
			if (pathing[baseIndex + 1] != 0)
			{
				pathing[baseIndex + 1] = 0;
				changed = true;
				unusedChannelsReset++;
			}

			if (pathing[baseIndex + 2] != 0)
			{
				pathing[baseIndex + 2] = 0;
				changed = true;
				unusedChannelsReset++;
			}

			if (pathing[baseIndex + 3] != 255)
			{
				pathing[baseIndex + 3] = 255;
				changed = true;
				unusedChannelsReset++;
			}
		}

		return changed;
	}
}
