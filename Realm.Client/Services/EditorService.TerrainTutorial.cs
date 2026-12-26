using System;
using System.Collections.Generic;
using Godot;
using Realm.Client.Core;
using Realm.Ecs.Components.Core;
using Realm.Ecs.Components.Terrain;
using Realm.Shared.Terrain;

namespace Realm.Client.Services;

public readonly record struct TutorialWaterCellData(int X, int Z, byte Mode, byte Profile, float WaterHeight, int PathingCode);

/// <summary>
/// Batched terrain edits used by the terrain tutorial harness. Block-mode clicks go through the normal editor tool
/// path; these helpers group the exact fine-tune, basin fill and pathing writes so each click updates a whole area.
/// </summary>
public partial class EditorService
{
	public void TutorialSetHeightRegion(int minGx, int minGz, int maxGx, int maxGz, float[] targetHeights, int nodesX)
	{
		ref TerrainState terrain = ref GetTerrainState();
		if (terrain.Cells == null || targetHeights.Length == 0) return;
		for (int gz = minGz; gz <= maxGz; gz++)
		{
			for (int gx = minGx; gx <= maxGx; gx++)
			{
				EditorTerrainGeometry.SetGridNodeHeight(ref terrain, gx, gz, targetHeights[gz * nodesX + gx]);
			}
		}

		MarkTutorialFlush(new Rect2I(minGx - 1, minGz - 1, maxGx - minGx + 3, maxGz - minGz + 3), heights: true, pathing: false);
		FlushTutorialEdit(rebuildWater: false);
	}

	private static List<(int MinX, int MinZ, int MaxX, int MaxZ)> TutorialMirrorNodeRegions(MirrorMode mirrorMode, int minGx, int minGz, int maxGx, int maxGz, int mapWidth, int mapDepth)
	{
		var regions = new List<(int, int, int, int)> { (minGx, minGz, maxGx, maxGz) };
		if (mirrorMode == MirrorMode.Horizontal || mirrorMode == MirrorMode.Both)
			regions.Add((mapWidth - maxGx, minGz, mapWidth - minGx, maxGz));
		if (mirrorMode == MirrorMode.Vertical || mirrorMode == MirrorMode.Both)
			regions.Add((minGx, mapDepth - maxGz, maxGx, mapDepth - minGz));
		if (mirrorMode == MirrorMode.Both)
			regions.Add((mapWidth - maxGx, mapDepth - maxGz, mapWidth - minGx, mapDepth - minGz));
		var unique = new List<(int, int, int, int)>();
		var seen = new HashSet<(int, int, int, int)>();
		foreach (var region in regions)
		{
			if (seen.Add(region)) unique.Add(region);
		}
		return unique;
	}

	public void TutorialSetHeightRegionMirror(int minGx, int minGz, int maxGx, int maxGz, float[] targetHeights, int nodesX, MirrorMode mirrorMode, int mapWidth, int mapDepth)
	{
		ref TerrainState terrain = ref GetTerrainState();
		if (terrain.Cells == null || targetHeights.Length == 0) return;
		foreach (var region in TutorialMirrorNodeRegions(mirrorMode, minGx, minGz, maxGx, maxGz, mapWidth, mapDepth))
		{
			for (int gz = region.MinZ; gz <= region.MaxZ; gz++)
			{
				for (int gx = region.MinX; gx <= region.MaxX; gx++)
				{
					EditorTerrainGeometry.SetGridNodeHeight(ref terrain, gx, gz, targetHeights[gz * nodesX + gx]);
				}
			}
			MarkTutorialFlush(new Rect2I(region.MinX - 1, region.MinZ - 1, region.MaxX - region.MinX + 3, region.MaxZ - region.MinZ + 3), heights: true, pathing: false);
		}
		FlushTutorialEdit(rebuildWater: false);
	}

	public void TutorialSetSplatRegionMirror(int minGx, int minGz, int maxGx, int maxGz, int[] groundIndices, int[] cliffIndices, int nodesX, MirrorMode mirrorMode, int mapWidth, int mapDepth)
	{
		RuntimeTerrain? ground = GameContext.Host?.GroundTerrain;
		if (ground?.SplatMap == null) return;
		_surface.SplatMap ??= ground.SplatMap;
		if (ground.CliffSplatMap != null) _surface.CliffSplatMap ??= ground.CliffSplatMap;
		foreach (var region in TutorialMirrorNodeRegions(mirrorMode, minGx, minGz, maxGx, maxGz, mapWidth, mapDepth))
		{
			for (int gz = region.MinZ; gz <= region.MaxZ; gz++)
			{
				for (int gx = region.MinX; gx <= region.MaxX; gx++)
				{
					int index = gz * nodesX + gx;
					if (gx < ground.SplatMap.GetLength(0) && gz < ground.SplatMap.GetLength(1) && index < groundIndices.Length)
					{
						TerrainSplatWeights groundWeights = TerrainSplatWeights.CreateSolid(groundIndices[index]);
						ground.SplatMap[gx, gz] = groundWeights;
						if (_surface.SplatMap != null && gx < _surface.SplatMap.GetLength(0) && gz < _surface.SplatMap.GetLength(1)) _surface.SplatMap[gx, gz] = groundWeights;
					}

					if (ground.CliffSplatMap != null && gx < ground.CliffSplatMap.GetLength(0) && gz < ground.CliffSplatMap.GetLength(1) && index < cliffIndices.Length)
					{
						TerrainSplatWeights cliffWeights = TerrainSplatWeights.CreateSolid(cliffIndices[index]);
						ground.CliffSplatMap[gx, gz] = cliffWeights;
						if (_surface.CliffSplatMap != null && gx < _surface.CliffSplatMap.GetLength(0) && gz < _surface.CliffSplatMap.GetLength(1)) _surface.CliffSplatMap[gx, gz] = cliffWeights;
					}
				}
			}
			MarkTutorialFlush(new Rect2I(region.MinX - 1, region.MinZ - 1, region.MaxX - region.MinX + 3, region.MaxZ - region.MinZ + 3), heights: false, pathing: false);
		}
		FlushTutorialEdit(rebuildWater: false);
	}

	public void TutorialSetCellHeights(int cellX, int cellZ, float northWest, float northEast, float southEast, float southWest)
	{
		ref TerrainState terrain = ref GetTerrainState();
		if (terrain.Cells == null || cellX < 0 || cellZ < 0 || cellX >= terrain.Width || cellZ >= terrain.Depth) return;
		EditorTerrainGeometry.SetGridNodeHeight(ref terrain, cellX, cellZ, northWest);
		EditorTerrainGeometry.SetGridNodeHeight(ref terrain, cellX + 1, cellZ, northEast);
		EditorTerrainGeometry.SetGridNodeHeight(ref terrain, cellX + 1, cellZ + 1, southEast);
		EditorTerrainGeometry.SetGridNodeHeight(ref terrain, cellX, cellZ + 1, southWest);
		MarkTutorialFlush(new Rect2I(cellX - 2, cellZ - 2, 5, 5), heights: true, pathing: false);
		FlushTutorialEdit(rebuildWater: false);
	}

	/// <summary>Applies one water-fill click for a whole basin, matching the target mode, profile, height and pathing.</summary>
	public void TutorialFillWaterBasin(IReadOnlyList<TutorialWaterCellData> cells)
	{
		if (cells == null || cells.Count == 0) return;
		ref TerrainState terrain = ref GetTerrainState();
		if (terrain.Cells == null) return;
		int minX = int.MaxValue, minZ = int.MaxValue, maxX = int.MinValue, maxZ = int.MinValue;
		foreach (TutorialWaterCellData data in cells)
		{
			if (data.X < 0 || data.Z < 0 || data.X >= terrain.Width || data.Z >= terrain.Depth) continue;
			ref TerrainCell cell = ref terrain.Cells[data.X, data.Z];
			cell.WaterMode = (WaterType)Math.Clamp((int)data.Mode, 0, 2);
			cell.WaterProfileIndex = data.Profile;
			cell.WaterHeight = data.WaterHeight;
			if (terrain.PathingCodes != null) terrain.PathingCodes[data.X, data.Z] = data.PathingCode;
			minX = Math.Min(minX, data.X);
			minZ = Math.Min(minZ, data.Z);
			maxX = Math.Max(maxX, data.X);
			maxZ = Math.Max(maxZ, data.Z);
		}

		if (minX > maxX || minZ > maxZ) return;
		MarkTutorialFlush(new Rect2I(minX - 1, minZ - 1, maxX - minX + 3, maxZ - minZ + 3), heights: false, pathing: true);
		FlushTutorialEdit(rebuildWater: true);
	}

	public void TutorialSetHeightAtNode(int gx, int gz, float height)
	{
		ref TerrainState terrain = ref GetTerrainState();
		if (terrain.Cells == null) return;
		EditorTerrainGeometry.SetGridNodeHeight(ref terrain, gx, gz, height);
		MarkTutorialFlush(new Rect2I(gx - 2, gz - 2, 4, 4), heights: true, pathing: false);
		FlushTutorialEdit(rebuildWater: false);
	}

	public void TutorialSetSplatAtNode(int gx, int gz, int groundIndex, int cliffIndex, int targetPathingCode)
	{
		RuntimeTerrain? ground = GameContext.Host?.GroundTerrain;
		if (ground?.SplatMap == null) return;
		if (gx < 0 || gz < 0 || gx >= ground.SplatMap.GetLength(0) || gz >= ground.SplatMap.GetLength(1)) return;

		TerrainSplatWeights groundWeights = TerrainSplatWeights.CreateSolid(groundIndex);
		ground.SplatMap[gx, gz] = groundWeights;
		_surface.SplatMap ??= ground.SplatMap;
		if (_surface.SplatMap != null && gx < _surface.SplatMap.GetLength(0) && gz < _surface.SplatMap.GetLength(1))
		{
			_surface.SplatMap[gx, gz] = groundWeights;
		}

		if (ground.CliffSplatMap != null && gx < ground.CliffSplatMap.GetLength(0) && gz < ground.CliffSplatMap.GetLength(1))
		{
			TerrainSplatWeights cliffWeights = TerrainSplatWeights.CreateSolid(cliffIndex);
			ground.CliffSplatMap[gx, gz] = cliffWeights;
			_surface.CliffSplatMap ??= ground.CliffSplatMap;
			if (_surface.CliffSplatMap != null && gx < _surface.CliffSplatMap.GetLength(0) && gz < _surface.CliffSplatMap.GetLength(1))
			{
				_surface.CliffSplatMap[gx, gz] = cliffWeights;
			}
		}

		ref TerrainState terrain = ref GetTerrainState();
		if (terrain.PathingCodes != null)
		{
			int cellX = Math.Clamp(gx, 0, terrain.Width - 1);
			int cellZ = Math.Clamp(gz, 0, terrain.Depth - 1);
			terrain.PathingCodes[cellX, cellZ] = targetPathingCode;
		}

		MarkTutorialFlush(new Rect2I(gx - 1, gz - 1, 3, 3), heights: false, pathing: false);
		FlushTutorialEdit(rebuildWater: false);
	}

	public void TutorialSetSplatRegion(int minGx, int minGz, int maxGx, int maxGz, int[] groundIndices, int[] cliffIndices, int nodesX)
	{
		RuntimeTerrain? ground = GameContext.Host?.GroundTerrain;
		if (ground?.SplatMap == null) return;
		_surface.SplatMap ??= ground.SplatMap;
		if (ground.CliffSplatMap != null) _surface.CliffSplatMap ??= ground.CliffSplatMap;
		for (int gz = minGz; gz <= maxGz; gz++)
		{
			for (int gx = minGx; gx <= maxGx; gx++)
			{
				int index = gz * nodesX + gx;
				if (gx < ground.SplatMap.GetLength(0) && gz < ground.SplatMap.GetLength(1) && index < groundIndices.Length)
				{
					TerrainSplatWeights groundWeights = TerrainSplatWeights.CreateSolid(groundIndices[index]);
					ground.SplatMap[gx, gz] = groundWeights;
					if (_surface.SplatMap != null && gx < _surface.SplatMap.GetLength(0) && gz < _surface.SplatMap.GetLength(1))
					{
						_surface.SplatMap[gx, gz] = groundWeights;
					}
				}

				if (ground.CliffSplatMap != null && gx < ground.CliffSplatMap.GetLength(0) && gz < ground.CliffSplatMap.GetLength(1) && index < cliffIndices.Length)
				{
					TerrainSplatWeights cliffWeights = TerrainSplatWeights.CreateSolid(cliffIndices[index]);
					ground.CliffSplatMap[gx, gz] = cliffWeights;
					if (_surface.CliffSplatMap != null && gx < _surface.CliffSplatMap.GetLength(0) && gz < _surface.CliffSplatMap.GetLength(1))
					{
						_surface.CliffSplatMap[gx, gz] = cliffWeights;
					}
				}
			}
		}

		MarkTutorialFlush(new Rect2I(minGx - 1, minGz - 1, maxGx - minGx + 3, maxGz - minGz + 3), heights: false, pathing: false);
		FlushTutorialEdit(rebuildWater: false);
	}

	public void TutorialSetWaterAtCell(int x, int z, byte mode, byte profileIndex, float waterHeight, int targetPathingCode)
	{
		ref TerrainState terrain = ref GetTerrainState();
		if (terrain.Cells == null || x < 0 || z < 0 || x >= terrain.Width || z >= terrain.Depth) return;

		ref TerrainCell cell = ref terrain.Cells[x, z];
		cell.WaterMode = (WaterType)Math.Clamp((int)mode, 0, 2);
		cell.WaterProfileIndex = profileIndex;
		cell.WaterHeight = waterHeight;
		if (terrain.PathingCodes != null)
		{
			terrain.PathingCodes[x, z] = targetPathingCode;
		}

		MarkTutorialFlush(new Rect2I(x - 1, z - 1, 3, 3), heights: false, pathing: true);
		FlushTutorialEdit(rebuildWater: true);
	}

	public void TutorialApplyPathing(byte[] targetPathing)
	{
		ref TerrainState terrain = ref GetTerrainState();
		if (terrain.Cells == null || terrain.PathingCodes == null) return;
		int width = terrain.Width;
		int depth = terrain.Depth;
		if (targetPathing.Length != width * depth) return;

		for (int z = 0; z < depth; z++)
		{
			for (int x = 0; x < width; x++)
			{
				terrain.PathingCodes[x, z] = targetPathing[z * width + x];
			}
		}

		RuntimeTerrain? ground = GameContext.Host?.GroundTerrain;
		if (ground?.PathingCodes != null && ground.PathingCodes.GetLength(0) >= width && ground.PathingCodes.GetLength(1) >= depth)
		{
			for (int z = 0; z < depth; z++)
			{
				for (int x = 0; x < width; x++)
				{
					ground.PathingCodes[x, z] = targetPathing[z * width + x];
				}
			}
		}

		MarkTutorialFlush(new Rect2I(0, 0, width, depth), heights: false, pathing: true);
		FlushTutorialEdit(rebuildWater: false);
	}

	private void MarkTutorialFlush(Rect2I region, bool heights, bool pathing)
	{
		Tools.TerrainFlushRegion = Tools.TerrainFlushRegion.HasValue ? Tools.TerrainFlushRegion.Value.Merge(region) : region;
		_terrainGeometryDirty = true;
		if (heights) _terrainHeightsDirty = true;
		if (pathing) _terrainPathingDirty = true;
	}

	private void FlushTutorialEdit(bool rebuildWater)
	{
		GameHost? host = GameContext.Host;
		if (host == null || !_terrainGeometryDirty || !Tools.TerrainFlushRegion.HasValue || host.GroundTerrain == null) return;

		Rect2I flushRegion = Tools.TerrainFlushRegion.Value;
		host.EditorHasUnsavedChanges = true;
		host.GroundTerrain.UpdateMeshAndPhysics(false, false, flushRegion, rebuildWater);
		if (_terrainHeightsDirty)
		{
			host.AlignAllEntitiesToTerrainExternal(flushRegion);
		}

		if (_terrainPathingDirty)
		{
			host.UpdatePathingOverlay();
		}

		ClearPendingTerrainFlushState();
		_lastTerrainMeshRebuildMilliseconds = 0;
	}
}
