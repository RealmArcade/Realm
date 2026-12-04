using Godot;
using Realm.Client.Core;
using Realm.Ecs.Components.Terrain;
using Realm.Shared.Terrain;

namespace Realm.Client.Services;

public enum WaterProfileSwapFailure
{
	None,
	SameProfile,
	NoTerrain,
	NoInstances
}

public readonly record struct WaterProfileSwapOutcome(bool Success, WaterProfileSwapFailure Failure, int ChangedCells)
{
	public static WaterProfileSwapOutcome Failed(WaterProfileSwapFailure failure) => new(false, failure, 0);

	public static WaterProfileSwapOutcome Succeeded(int changedCells) => new(true, WaterProfileSwapFailure.None, changedCells);
}

public static class EditorWaterProfileSwap
{
	public static WaterProfileSwapOutcome Apply(byte sourceProfileIndex, byte targetProfileIndex, bool swap)
	{
		if (sourceProfileIndex == targetProfileIndex)
		{
			return WaterProfileSwapOutcome.Failed(WaterProfileSwapFailure.SameProfile);
		}

		var host = GameContext.Host;
		var terrain = host?.GroundTerrain;
		if (host == null || terrain?.Cells == null)
		{
			return WaterProfileSwapOutcome.Failed(WaterProfileSwapFailure.NoTerrain);
		}

		var beforeCells = (TerrainCell[,])terrain.Cells.Clone();
		int changedCells = RewriteCells(terrain.Cells, sourceProfileIndex, targetProfileIndex, swap);
		if (changedCells == 0)
		{
			return WaterProfileSwapOutcome.Failed(WaterProfileSwapFailure.NoInstances);
		}

		var afterCells = (TerrainCell[,])terrain.Cells.Clone();
		var splatMap = terrain.SplatMap != null ? (TerrainSplatWeights[,])terrain.SplatMap.Clone() : null;
		var cliffSplatMap = terrain.CliffSplatMap != null ? (TerrainSplatWeights[,])terrain.CliffSplatMap.Clone() : null;

		EditorHistoryManager.RecordAction(new TerrainModifyAction(
			beforeCells,
			afterCells,
			splatMap,
			splatMap,
			beforeCliffSplatMap: cliffSplatMap,
			afterCliffSplatMap: cliffSplatMap));

		terrain.UpdateMeshAndPhysics(false, false, (Rect2I?)null, true);
		host.EditorHasUnsavedChanges = true;

		return WaterProfileSwapOutcome.Succeeded(changedCells);
	}

	private static int RewriteCells(TerrainCell[,] cells, byte sourceProfileIndex, byte targetProfileIndex, bool swap)
	{
		int changedCells = 0;
		int width = cells.GetLength(0);
		int depth = cells.GetLength(1);
		for (int z = 0; z < depth; z++)
		{
			for (int x = 0; x < width; x++)
			{
				if (cells[x, z].WaterMode == WaterType.None)
				{
					continue;
				}

				if (cells[x, z].WaterProfileIndex == sourceProfileIndex)
				{
					cells[x, z].WaterProfileIndex = targetProfileIndex;
					changedCells++;
					continue;
				}

				if (swap && cells[x, z].WaterProfileIndex == targetProfileIndex)
				{
					cells[x, z].WaterProfileIndex = sourceProfileIndex;
					changedCells++;
				}
			}
		}

		return changedCells;
	}
}
