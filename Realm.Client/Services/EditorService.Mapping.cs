using System;
using System.Collections.Generic;
using Godot;
using Realm.Client.Core;
using Realm.Ecs.Components.Terrain;
using Realm.EditorAPI;
using Realm.Shared.Metadata;
using Realm.Shared.Terrain;

namespace Realm.Client.Services;

public partial class EditorService
{
	public TerrainGridInfo GetTerrainGridInfo() => EditorMappingOperations.GetTerrainGridInfo();

	public void RebuildTerrain() => EditorMappingOperations.RebuildTerrain();

	public void RefreshEditorAfterTerrainChange(bool regenerateMinimap) => EditorMappingOperations.RefreshEditorAfterTerrainChange(regenerateMinimap);

	public void MarkDocumentModified() => EditorMappingOperations.MarkDocumentModified();

	public bool PlaceProp(string propId, float x, float y, float z, float rotationY, float scale) =>
		EditorMappingOperations.PlaceProp(propId, x, y, z, rotationY, scale);

	public bool PlaceItem(string itemId, float x, float y, float z) =>
		EditorMappingOperations.PlaceItem(itemId, x, y, z);

	public List<string> ResolvePropAssetIds(string[] keywords, bool includeResources) =>
		EditorMappingOperations.ResolvePropAssetIds(keywords, includeResources);

	public List<string> GetPropAssetIds() => EditorMappingOperations.GetPropAssetIds();

	public string GetPropModelPath(string templateId)
	{
		string path = PropModelPathResolver.ResolveRegistered(templateId);
		if (string.IsNullOrEmpty(path))
		{
			return string.Empty;
		}

		return path.StartsWith("res://", StringComparison.Ordinal) ? ProjectSettings.GlobalizePath(path) : path;
	}

	public TerrainMaterialPalette GetTerrainMaterialPalette()
	{
		int swatchCount = Swatches.DisplayNames.Count;
		if (swatchCount <= 0)
		{
			return new TerrainMaterialPalette(0, 0, 0, 0);
		}

		var usedMaterials = new HashSet<int>();
		int water = ResolveMaterialIndex(new[] { "water", "ocean", "sea", "river", "lake", "swamp", "marsh", "trench", "mud" }, 0, usedMaterials);
		int ground = ResolveMaterialIndex(new[] { "grass", "moss", "jungle", "plain", "soil", "dirt", "forest", "meadow", "sand" }, Tools.PaintTextureIndex, usedMaterials);
		int rock = ResolveMaterialIndex(new[] { "rock", "granite", "stone", "basin", "mountain", "cobble", "boulder" }, FindNextUnusedMaterial(2, usedMaterials), usedMaterials);
		int cliff = ResolveMaterialIndex(new[] { "cliff", "crag", "basalt", "scarp", "plateau" }, Tools.CliffPaintTextureIndex, usedMaterials);

		return new TerrainMaterialPalette(ClampMaterialIndex(water), ClampMaterialIndex(ground), ClampMaterialIndex(rock), ClampMaterialIndex(cliff));
	}

	private int ResolveMaterialIndex(string[] keywords, int fallbackIndex, HashSet<int> usedMaterials)
	{
		for (int materialIndex = 0; materialIndex < Swatches.DisplayNames.Count; materialIndex++)
		{
			string displayName = Swatches.DisplayNames[materialIndex] ?? string.Empty;
			for (int keywordIndex = 0; keywordIndex < keywords.Length; keywordIndex++)
			{
				if (displayName.Contains(keywords[keywordIndex], StringComparison.OrdinalIgnoreCase) && !usedMaterials.Contains(materialIndex))
				{
					usedMaterials.Add(materialIndex);
					return materialIndex;
				}
			}
		}

		int resolved = ClampMaterialIndex(fallbackIndex);
		if (usedMaterials.Contains(resolved))
		{
			resolved = FindNextUnusedMaterial(resolved, usedMaterials);
		}

		usedMaterials.Add(resolved);
		return resolved;
	}

	private int FindNextUnusedMaterial(int startIndex, HashSet<int> usedMaterials)
	{
		int swatchCount = Swatches.DisplayNames.Count;
		for (int offset = 0; offset < swatchCount; offset++)
		{
			int candidate = (startIndex + offset) % swatchCount;
			if (!usedMaterials.Contains(candidate))
			{
				return candidate;
			}
		}

		return ClampMaterialIndex(startIndex);
	}

	private int ClampMaterialIndex(int materialIndex)
	{
		if (Swatches.DisplayNames.Count <= 0)
		{
			return 0;
		}

		return Math.Clamp(materialIndex, 0, Swatches.DisplayNames.Count - 1);
	}

	public int GetSelectedCliffTextureIndex()
	{
		return ClampMaterialIndex(Tools.CliffPaintTextureIndex);
	}

	public TerrainTextureInfo[] GetTerrainTextureInfo()
	{
		int swatchCount = Swatches.DisplayNames.Count;
		var textures = new TerrainTextureInfo[swatchCount];
		for (int swatchIndex = 0; swatchIndex < swatchCount; swatchIndex++)
		{
			string name = Swatches.DisplayNames[swatchIndex] ?? string.Empty;
			string path = swatchIndex < Swatches.Paths.Count ? Swatches.Paths[swatchIndex] ?? string.Empty : string.Empty;
			textures[swatchIndex] = new TerrainTextureInfo(swatchIndex, name, path);
		}

		return textures;
	}

	public WaterProfileInfo[] GetWaterProfiles()
	{
		IReadOnlyDictionary<byte, WaterProfileSaveData>? profiles = GameContext.Terrain?.GetWaterProfiles();
		if (profiles == null || profiles.Count == 0)
		{
			return Array.Empty<WaterProfileInfo>();
		}

		var orderedIndices = new List<byte>(profiles.Keys);
		orderedIndices.Sort();
		var infos = new WaterProfileInfo[orderedIndices.Count];
		for (int index = 0; index < orderedIndices.Count; index++)
		{
			WaterProfileSaveData profile = profiles[orderedIndices[index]];
			infos[index] = new WaterProfileInfo(profile.ProfileIndex, profile.Name, profile.ShallowColorHex, profile.DeepColorHex);
		}

		return infos;
	}

	public bool ApplyReconstructedTerrain(int width, int depth, ReadOnlySpan<float> nodeHeights, ReadOnlySpan<int> groundMaterials, ReadOnlySpan<int> cliffMaterials, ReadOnlySpan<byte> waterModes, ReadOnlySpan<float> waterSurfaces, int waterProfileIndex)
	{
		var profiles = new byte[width * depth];
		Array.Fill(profiles, (byte)Math.Clamp(waterProfileIndex, 0, 255));
		return ApplyReconstructedTerrain(width, depth, nodeHeights, groundMaterials, cliffMaterials, waterModes, waterSurfaces, profiles);
	}

	public bool ApplyReconstructedTerrain(int width, int depth, ReadOnlySpan<float> nodeHeights, ReadOnlySpan<int> groundMaterials, ReadOnlySpan<int> cliffMaterials, ReadOnlySpan<byte> waterModes, ReadOnlySpan<float> waterSurfaces, ReadOnlySpan<byte> waterProfiles)
	{
		return ApplyReconstructedTerrainData(width, depth, nodeHeights, groundMaterials, cliffMaterials, waterModes, waterSurfaces, waterProfiles, true, true, true);
	}

	public EditorOperationResult ApplyReconstructedTerrainPreview(int width, int depth, ReadOnlySpan<float> nodeHeights, ReadOnlySpan<int> groundMaterials, ReadOnlySpan<int> cliffMaterials, ReadOnlySpan<byte> waterModes, ReadOnlySpan<float> waterSurfaces, ReadOnlySpan<byte> waterProfiles)
	{
		return ApplyReconstructedTerrainData(width, depth, nodeHeights, groundMaterials, cliffMaterials, waterModes, waterSurfaces, waterProfiles, false, false, false)
			? EditorOperationResult.Succeeded()
			: EditorOperationResult.Failed("The reconstructed terrain grid does not match the live editor grid.");
	}

	public EditorOperationResult ClearPlacedEntities()
	{
		GameHost? host = GameContext.Host;
		if (host?.GroundTerrain == null)
		{
			return EditorOperationResult.Failed("The editor has no map open to clear placements from.");
		}

		host.ClearPlacedEntitiesExternal();
		return EditorOperationResult.Succeeded();
	}

	private bool ApplyReconstructedTerrainData(int width, int depth, ReadOnlySpan<float> nodeHeights, ReadOnlySpan<int> groundMaterials, ReadOnlySpan<int> cliffMaterials, ReadOnlySpan<byte> waterModes, ReadOnlySpan<float> waterSurfaces, ReadOnlySpan<byte> waterProfiles, bool rebuildPhysics, bool rebuildNavMesh, bool updatePathingVisuals)
	{
		RuntimeTerrain? terrain = GameContext.Host?.GroundTerrain;
		if (terrain == null || width <= 0 || depth <= 0)
		{
			return false;
		}

		if (terrain.Width != width || terrain.Depth != depth)
		{
			GameLog.LogError($"[EditorService] Reconstructed terrain grid {width}x{depth} does not match the live grid {terrain.Width}x{terrain.Depth}.");
			return false;
		}

		int nodeCount = (width + 1) * (depth + 1);
		int cellCount = width * depth;
		if (nodeHeights.Length != nodeCount || groundMaterials.Length != nodeCount || cliffMaterials.Length != nodeCount ||
		    waterModes.Length != cellCount || waterSurfaces.Length != cellCount || waterProfiles.Length != cellCount)
		{
			GameLog.LogError("[EditorService] Reconstructed terrain arrays do not match the live grid layout.");
			return false;
		}

		var cells = new TerrainCell[width, depth];
		var pathingCodes = new int[width, depth];
		var splatMap = new TerrainSplatWeights[width + 1, depth + 1];
		var cliffSplatMap = new TerrainSplatWeights[width + 1, depth + 1];

		for (int z = 0; z < depth; z++)
		{
			for (int x = 0; x < width; x++)
			{
				var cell = new TerrainCell(
					nodeHeights[z * (width + 1) + x],
					nodeHeights[z * (width + 1) + x + 1],
					nodeHeights[(z + 1) * (width + 1) + x + 1],
					nodeHeights[(z + 1) * (width + 1) + x]);

				byte waterMode = waterModes[z * width + x];
				if (waterMode > 0)
				{
					float waterHeightAboveTier = waterSurfaces[z * width + x] - cell.MacroTier * TerrainCell.TIER_HEIGHT;
					if (waterHeightAboveTier > 0.001f)
					{
						cell.WaterMode = (WaterType)waterMode;
						cell.WaterProfileIndex = waterProfiles[z * width + x];
						cell.WaterHeight = waterHeightAboveTier;
					}
				}

				cells[x, z] = cell;
				pathingCodes[x, z] = RuntimeTerrain.GetDefaultPathingCode(cell.WaterMode);
			}
		}

		for (int nodeZ = 0; nodeZ <= depth; nodeZ++)
		{
			for (int nodeX = 0; nodeX <= width; nodeX++)
			{
				int nodeIndex = nodeZ * (width + 1) + nodeX;
				splatMap[nodeX, nodeZ] = TerrainSplatWeights.CreateSolid(ClampMaterialIndex(groundMaterials[nodeIndex]));
				cliffSplatMap[nodeX, nodeZ] = TerrainSplatWeights.CreateSolid(ClampMaterialIndex(cliffMaterials[nodeIndex]));
			}
		}

		terrain.Cells = cells;
		terrain.PathingCodes = pathingCodes;
		terrain.SplatMap = splatMap;
		terrain.CliffSplatMap = cliffSplatMap;
		Surface.AttachSplatMaps(splatMap, cliffSplatMap);

		terrain.UpdateMeshAndPhysics(rebuildPhysics, rebuildNavMesh);
		if (updatePathingVisuals)
		{
			terrain.UpdatePathingTexture();
			GameContext.Host?.UpdatePathingOverlay();
		}
		else
		{
			terrain.SetPathingVisible(false);
		}

		EditorWorkspaceWatcher.UpdateWatchedFileTimestamps();
		return true;
	}

	public EditorOperationResult ApplyAutomaticPathing()
	{
		RuntimeTerrain? terrain = GameContext.Host?.GroundTerrain;
		if (terrain?.Cells == null || terrain.PathingCodes == null)
		{
			return EditorOperationResult.Failed("The editor has no terrain to derive pathing from.");
		}

		for (int z = 0; z < terrain.Depth; z++)
		{
			for (int x = 0; x < terrain.Width; x++)
			{
				terrain.PathingCodes[x, z] = TerrainPathing.AutomaticPathingCode(terrain.Cells[x, z].WaterMode);
			}
		}

		terrain.UpdatePathingTexture();
		GameContext.Host?.UpdatePathingOverlay();
		EditorWorkspaceWatcher.UpdateWatchedFileTimestamps();
		return EditorOperationResult.Succeeded();
	}

	public EditorOperationResult CleanupTerrainHiddenData()
	{
		RuntimeTerrain? terrain = GameContext.Host?.GroundTerrain;
		if (terrain == null || terrain.Cells == null || terrain.SplatMap == null)
		{
			return EditorOperationResult.Failed("The editor has no terrain to clean up.");
		}

		TerrainHiddenDataCleanupSummary summary = TerrainHiddenDataCleaner.CleanRuntimeTerrain(terrain);
		if (!summary.HasChanges)
		{
			return EditorOperationResult.Succeeded();
		}

		terrain.UpdateMeshAndPhysics(false, false);
		MarkDocumentModified();
		return EditorOperationResult.Succeeded();
	}

	public void ResetMapToBlank()
	{
		ResetToBlankMapDomain();
	}

	public bool ApplyGeneratedTerrain(int width, int depth, ReadOnlySpan<sbyte> tiers, ReadOnlySpan<int> groundMaterials, int cliffMaterialIndex)
	{
		RuntimeTerrain? terrain = GameContext.Host?.GroundTerrain;
		if (terrain == null || width <= 0 || depth <= 0)
		{
			return false;
		}

		if (terrain.Width != width || terrain.Depth != depth)
		{
			GameLog.LogError($"[EditorService] Generated terrain grid {width}x{depth} does not match the live grid {terrain.Width}x{terrain.Depth}.");
			return false;
		}

		int cellCount = width * depth;
		if (tiers.Length != cellCount || groundMaterials.Length != cellCount)
		{
			GameLog.LogError($"[EditorService] Generated terrain arrays do not match {cellCount} cells.");
			return false;
		}

		int clampedCliffMaterial = ClampMaterialIndex(cliffMaterialIndex);
		var cells = new TerrainCell[width, depth];
		var pathingCodes = new int[width, depth];
		var splatMap = new TerrainSplatWeights[width + 1, depth + 1];
		var cliffSplatMap = new TerrainSplatWeights[width + 1, depth + 1];
		float[,] nodeHeights = BuildWeldedNodeHeights(width, depth, tiers);

		for (int z = 0; z < depth; z++)
		{
			int rowOffset = z * width;
			for (int x = 0; x < width; x++)
			{
				int cellIndex = rowOffset + x;
				var cell = new TerrainCell(nodeHeights[x, z], nodeHeights[x + 1, z], nodeHeights[x + 1, z + 1], nodeHeights[x, z + 1]);
				cells[x, z] = cell;
				pathingCodes[x, z] = RuntimeTerrain.GetDefaultPathingCode(WaterType.None);
			}
		}

		FillGeneratedSplatMaps(width, depth, groundMaterials, clampedCliffMaterial, splatMap, cliffSplatMap);

		terrain.Cells = cells;
		terrain.PathingCodes = pathingCodes;
		terrain.SplatMap = splatMap;
		terrain.CliffSplatMap = cliffSplatMap;
		Surface.AttachSplatMaps(splatMap, cliffSplatMap);

		terrain.UpdateMeshAndPhysics(true, true);
		terrain.UpdatePathingTexture();
		GameContext.Host?.UpdatePathingOverlay();
		EditorWorkspaceWatcher.UpdateWatchedFileTimestamps();
		return true;
	}

	private static float[,] BuildWeldedNodeHeights(int width, int depth, ReadOnlySpan<sbyte> tiers)
	{
		var nodeHeights = new float[width + 1, depth + 1];
		for (int nodeZ = 0; nodeZ <= depth; nodeZ++)
		{
			for (int nodeX = 0; nodeX <= width; nodeX++)
			{
				int shallowestBasinTier = int.MinValue;
				int lowestLandTier = int.MaxValue;

				for (int offsetZ = -1; offsetZ <= 0; offsetZ++)
				{
					int cellZ = nodeZ + offsetZ;
					if (cellZ < 0 || cellZ >= depth) continue;

					for (int offsetX = -1; offsetX <= 0; offsetX++)
					{
						int cellX = nodeX + offsetX;
						if (cellX < 0 || cellX >= width) continue;

						int tier = Math.Clamp(tiers[cellZ * width + cellX], (sbyte)-4, TerrainCell.MAX_MACRO_TIER);
						if (tier < 0)
						{
							shallowestBasinTier = Math.Max(shallowestBasinTier, tier);
						}
						else
						{
							lowestLandTier = Math.Min(lowestLandTier, tier);
						}
					}
				}

				int nodeTier = shallowestBasinTier != int.MinValue ? shallowestBasinTier : lowestLandTier;
				nodeHeights[nodeX, nodeZ] = nodeTier * TerrainCell.TIER_HEIGHT;
			}
		}

		return nodeHeights;
	}

	private static void FillGeneratedSplatMaps(int width, int depth, ReadOnlySpan<int> groundMaterials, int cliffMaterialIndex, TerrainSplatWeights[,] splatMap, TerrainSplatWeights[,] cliffSplatMap)
	{
		for (int z = 0; z <= depth; z++)
		{
			int sourceZ = Math.Min(z, depth - 1);
			for (int x = 0; x <= width; x++)
			{
				int sourceX = Math.Min(x, width - 1);
				int materialIndex = groundMaterials[sourceZ * width + sourceX];
				splatMap[x, z] = TerrainSplatWeights.CreateSolid(materialIndex);
				cliffSplatMap[x, z] = TerrainSplatWeights.CreateSolid(cliffMaterialIndex);
			}
		}
	}

	public void ResetWorkspaceFileWatchTimestamps()
	{
		EditorWorkspaceWatcher.UpdateWatchedFileTimestamps();
	}
}
