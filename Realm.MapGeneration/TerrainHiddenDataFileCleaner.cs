using System;
using System.IO;
using System.Collections.Generic;
using Realm.Ecs.Components.Terrain;
using Realm.Shared.Maps;
using Realm.Shared.Metadata;
using Realm.Shared.Services;
using Realm.Shared.Terrain;
using Realm.Shared.Textures;

namespace Realm.MapGeneration;

public static class TerrainHiddenDataFileCleaner
{
	public const string ReadingTerrainFilesStatus = "Reading terrain files...";
	public const string CleaningWaterDataStatus = "Cleaning water data...";
	public const string CleaningGroundSplatDataStatus = "Cleaning ground splat data...";
	public const string CleaningCliffSplatDataStatus = "Cleaning cliff splat data...";
	public const string CleaningPathingImageStatus = "Cleaning pathing image...";
	public const string WritingCleanedTerrainFilesStatus = "Writing cleaned terrain files...";
	public const string TerrainHiddenDataCleanedStatus = "Terrain hidden data cleaned.";

	public const float SplatWeightVisibilityThreshold = 0.0001f;
	public const float WaterHeightVisibilityThreshold = 0.001f;

	private const int FallbackGroundTextureIndex = 0;
	private const int FallbackCliffTextureIndex = 1;

	public static (int Ground, int Cliff) ResolveDefaultSwatchIndices(string folderPath)
	{
		if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
		{
			return (FallbackGroundTextureIndex, FallbackCliffTextureIndex);
		}

		string metadataPath = Path.Combine(folderPath, "metadata.json");
		if (!File.Exists(metadataPath))
		{
			return (FallbackGroundTextureIndex, FallbackCliffTextureIndex);
		}

		MapMetadata metadata = MapFileService.LoadMetadata(folderPath);
		var swatchIndices = new SortedSet<int>();
		foreach (TextureMetadata texture in metadata.Textures.Values)
		{
			if (texture.SwatchIndex >= 0)
			{
				swatchIndices.Add(texture.SwatchIndex);
			}
		}

		if (swatchIndices.Count == 0)
		{
			return (FallbackGroundTextureIndex, FallbackCliffTextureIndex);
		}

		int groundIndex = 0;
		int cliffIndex = 0;
		int swatchPosition = 0;
		foreach (int swatchIndex in swatchIndices)
		{
			if (swatchPosition == 0)
			{
				groundIndex = swatchIndex;
			}

			if (swatchPosition == 1)
			{
				cliffIndex = swatchIndex;
				return (groundIndex, cliffIndex);
			}

			swatchPosition++;
		}

		return (groundIndex, groundIndex);
	}

	public static (int Ground, int Cliff) ResolveDefaultSwatchIndices(MapFolderTerrain terrain)
	{
		if (terrain == null)
		{
			throw new ArgumentNullException(nameof(terrain));
		}

		if (!string.IsNullOrWhiteSpace(terrain.FolderPath)
		    && Directory.Exists(terrain.FolderPath)
		    && File.Exists(Path.Combine(terrain.FolderPath, "metadata.json")))
		{
			return ResolveDefaultSwatchIndices(terrain.FolderPath);
		}

		var swatchIndices = new SortedSet<int>();
		foreach (MapTextureSource texture in terrain.Textures)
		{
			if (texture.SwatchIndex >= 0)
			{
				swatchIndices.Add(texture.SwatchIndex);
			}
		}

		if (swatchIndices.Count == 0)
		{
			return (FallbackGroundTextureIndex, FallbackCliffTextureIndex);
		}

		int groundIndex = 0;
		int cliffIndex = 0;
		int swatchPosition = 0;
		foreach (int swatchIndex in swatchIndices)
		{
			if (swatchPosition == 0)
			{
				groundIndex = swatchIndex;
			}

			if (swatchPosition == 1)
			{
				cliffIndex = swatchIndex;
				return (groundIndex, cliffIndex);
			}

			swatchPosition++;
		}

		return (groundIndex, groundIndex);
	}

	public static void CanonicalizeHiddenSplatData(MapFolderTerrain terrain)
	{
		if (terrain == null)
		{
			throw new ArgumentNullException(nameof(terrain));
		}

		int width = terrain.Width;
		int depth = terrain.Depth;
		int stride = width + 1;
		int vertexCount = stride * (depth + 1);
		if (terrain.SplatIndices.Length < vertexCount || terrain.CliffSplatIndices.Length < vertexCount)
		{
			return;
		}

		bool[] groundVertexVisible = terrain.GroundVertexVisible;
		bool[] cliffVertexVisible = terrain.CliffVertexVisible;
		if (groundVertexVisible.Length < vertexCount || cliffVertexVisible.Length < vertexCount)
		{
			return;
		}

		(int defaultGround, int defaultCliff) = ResolveDefaultSwatchIndices(terrain);
		for (int vertex = 0; vertex < vertexCount; vertex++)
		{
			if (!groundVertexVisible[vertex])
			{
				terrain.SplatIndices[vertex] = defaultGround;
			}

			if (!cliffVertexVisible[vertex])
			{
				terrain.CliffSplatIndices[vertex] = defaultCliff;
			}
		}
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

		progress?.Report((5.0, ReadingTerrainFilesStatus));

		(int defaultGroundTextureIndex, int defaultCliffTextureIndex) = ResolveDefaultSwatchIndices(folderPath);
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

			progress?.Report((15.0, CleaningWaterDataStatus));
			waterChanged = CleanWaterImage(water, width, depth, out waterCellsReset, out waterUnusedChannelsReset, out waterCanonicalValuesReset);
		}

		progress?.Report((30.0, CleaningGroundSplatDataStatus));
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
				defaultGroundTextureIndex,
				false,
				out groundNodesReset,
				out groundSlotsReset,
				out groundCanonicalValuesReset,
				out bool indicesChanged,
				out bool weightsChanged);
			groundIndicesChanged = imageChanged && indicesChanged;
			groundWeightsChanged = imageChanged && weightsChanged;
		}

		progress?.Report((55.0, CleaningCliffSplatDataStatus));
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
				defaultCliffTextureIndex,
				true,
				out cliffNodesReset,
				out cliffSlotsReset,
				out cliffCanonicalValuesReset,
				out bool indicesChanged,
				out bool weightsChanged);
			cliffIndicesChanged = imageChanged && indicesChanged;
			cliffWeightsChanged = imageChanged && weightsChanged;
		}

		progress?.Report((75.0, CleaningPathingImageStatus));
		byte[]? pathing = MapTerrainFiles.TryReadPathing(folderPath, out int pathingWidth, out int pathingHeight);
		int pathingUnusedChannelsReset = 0;
		bool pathingChanged = false;
		if (pathing != null)
		{
			pathingChanged = CleanPathingImage(pathing, out pathingUnusedChannelsReset);
		}

		progress?.Report((90.0, WritingCleanedTerrainFilesStatus));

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

		progress?.Report((100.0, TerrainHiddenDataCleanedStatus));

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

	public static void BuildVisibilityMasks(
		TerrainCell[,] cells,
		int width,
		int depth,
		out bool[] groundVertexVisible,
		out bool[] cliffVertexVisible)
	{
		bool[,] cliffQuadMask = BuildCliffQuadMask(cells, width, depth);
		int stride = width + 1;
		groundVertexVisible = new bool[stride * (depth + 1)];
		cliffVertexVisible = new bool[stride * (depth + 1)];
		for (int nodeZ = 0; nodeZ <= depth; nodeZ++)
		{
			for (int nodeX = 0; nodeX <= width; nodeX++)
			{
				int vertex = nodeZ * stride + nodeX;
				groundVertexVisible[vertex] = IsGroundNodeVisible(nodeX, nodeZ, cliffQuadMask, width, depth);
				cliffVertexVisible[vertex] = IsCliffNodeVisible(nodeX, nodeZ, cliffQuadMask, width, depth);
			}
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
				cliffQuadMask[x, z] = CalculateQuadCliffWeight(x, z, cell.MacroTier, cells, width, depth, heights) > 0.5f;
			}
		}

		return cliffQuadMask;
	}

	private static float CalculateQuadCliffWeight(int x, int z, sbyte currentTier, TerrainCell[,] cells, int width, int depth, (float hNW, float hNE, float hSE, float hSW, float hC) heights)
	{
		bool bordersDifferentTier = CheckBordersDifferentTier(x, z, currentTier, cells, width, depth);

		float maxDelta = Math.Max(
			Math.Max(Math.Abs(heights.hNW - heights.hNE), Math.Abs(heights.hNE - heights.hSE)),
			Math.Max(Math.Abs(heights.hSE - heights.hSW), Math.Abs(heights.hSW - heights.hNW))
		);
		float maxCenterDelta = Math.Max(
			Math.Max(Math.Abs(heights.hC - heights.hNW), Math.Abs(heights.hC - heights.hNE)),
			Math.Max(Math.Abs(heights.hC - heights.hSE), Math.Abs(heights.hC - heights.hSW))
		);
		float totalQuadDelta = Math.Max(maxDelta, maxCenterDelta);

		float tierStepThreshold = TerrainCell.TIER_HEIGHT * 0.70f;
		bool isCliffQuad = (bordersDifferentTier && totalQuadDelta >= tierStepThreshold * 0.5f) || totalQuadDelta >= tierStepThreshold;

		return isCliffQuad ? 1.0f : 0.0f;
	}

	private static bool CheckBordersDifferentTier(int x, int z, sbyte currentTier, TerrainCell[,] cells, int width, int depth)
	{
		if (x > 0 && Math.Abs(cells[x - 1, z].MacroTier - currentTier) >= 1) return true;
		if (x < width - 1 && Math.Abs(cells[x + 1, z].MacroTier - currentTier) >= 1) return true;
		if (z > 0 && Math.Abs(cells[x, z - 1].MacroTier - currentTier) >= 1) return true;
		if (z < depth - 1 && Math.Abs(cells[x, z + 1].MacroTier - currentTier) >= 1) return true;
		return false;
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

			int dominantSlot = 0;
			float dominantWeight = weights[baseIndex];
			for (int slot = 1; slot < 4; slot++)
			{
				float candidateWeight = weights[baseIndex + slot];
				if (candidateWeight > dominantWeight)
				{
					dominantWeight = candidateWeight;
					dominantSlot = slot;
				}
			}

			if (!(dominantWeight > SplatWeightVisibilityThreshold))
			{
				dominantSlot = 0;
			}

			int roundedDominantIndex = (int)MathF.Round(indices[baseIndex + dominantSlot]);
			float canonicalDominantIndex = roundedDominantIndex;
			for (int slot = 0; slot < 4; slot++)
			{
				int channelIndex = baseIndex + slot;
				float rawIndex = indices[channelIndex];
				bool slotChanged = false;
				if (rawIndex != canonicalDominantIndex)
				{
					indices[channelIndex] = canonicalDominantIndex;
					indicesChanged = true;
					int roundedRawIndex = (int)MathF.Round(rawIndex);
					if (rawIndex != (float)roundedRawIndex)
					{
						canonicalValuesReset++;
					}

					if (roundedRawIndex != roundedDominantIndex)
					{
						slotChanged = true;
					}
				}

				if (slot == 0)
				{
					if (weights[channelIndex] != 1f)
					{
						weights[channelIndex] = 1f;
						weightsChanged = true;
						slotChanged = true;
					}
				}
				else if (BitConverter.SingleToInt32Bits(weights[channelIndex]) != 0)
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
