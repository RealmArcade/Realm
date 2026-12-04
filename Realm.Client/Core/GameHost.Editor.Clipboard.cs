using System;
using System.Collections.Generic;
using Godot;
using Realm.Client.Services;
using Realm.Client.UI;
using Realm.Client.VFX;
using Realm.Ecs.Components.Core;
using Realm.Ecs.Components.Terrain;

namespace Realm.Client.Core
{
	public partial class GameHost
	{
		private void PerformCopyArea()
		{
			if (GroundTerrain == null || GameContext.EditorService.Interaction.SelectionStart == null || GameContext.EditorService.Interaction.SelectionEnd == null) return;

			var (minX, minZ, maxX, maxZ) = GameContext.EditorService.Interaction.GetSelectionBounds();

			var candidates = new List<CopiedEntityCandidate>();
			foreach (var child in GetChildren())
			{
				if (child is not Node3D node3D || !GodotObject.IsInstanceValid(node3D)) continue;

				if (node3D is Unit3D unit)
				{
					candidates.Add(new CopiedEntityCandidate(unit.Position, "unit", unit.UnitId, unit.RotationDegrees.Y, unit.Scale.X, unit.Player));
				}
				else if (node3D is Prop3D prop)
				{
					candidates.Add(new CopiedEntityCandidate(prop.Position, "prop", prop.PropId, prop.RotationDegrees.Y, prop.Scale.X, 0));
				}
				else if (node3D is Decal decal)
				{
					string decalId = decal is Decal3D decal3D ? decal3D.DecalId : "logo";
					candidates.Add(new CopiedEntityCandidate(decal.Position, "decal", decalId, decal.RotationDegrees.Y, decal.Scale.X, 0));
				}
				else if (node3D is ProceduralVfxInstance3D vfx)
				{
					string vfxId = string.IsNullOrEmpty(vfx.VfxId) ? "vfx" : vfx.VfxId;
					candidates.Add(new CopiedEntityCandidate(vfx.Position, "vfx", vfxId, vfx.RotationDegrees.Y, vfx.Scale.X, 0));
				}
			}

			var entities = GameContext.EditorService.Clipboard.BuildCopiedEntityList(minX, minZ, maxX, maxZ, candidates, EditorBrushIsSquare);
			GameContext.EditorService.Clipboard.CopyArea(minX, minZ, maxX, maxZ, entities, EditorBrushIsSquare);

			int selWidth = maxX - minX + 1;
			int selDepth = maxZ - minZ + 1;
			GameContext.MapEditorHud?.ShowFeedbackExternal($"Copied Area: {selWidth}x{selDepth} tiles, {entities.Count} entities");
		}

		private bool IsCopiedQuadMasked(int sx, int sz)
		{
			float r = GameContext.EditorService.Tools.PasteRotation % 360.0f;
			if (r < 0) r += 360.0f;
			int rotSteps = (int)Math.Round(r / 90.0f) % 4;

			int pasteWidth = GameContext.EditorService.Clipboard.CopiedAreaWidth;
			int pasteDepth = GameContext.EditorService.Clipboard.CopiedAreaDepth;

			int origSx = sx;
			int origSz = sz;

			if (rotSteps == 1)
			{
				origSx = sz;
				origSz = pasteDepth - 1 - sx;
			}
			else if (rotSteps == 2)
			{
				origSx = pasteWidth - 1 - sx;
				origSz = pasteDepth - 1 - sz;
			}
			else if (rotSteps == 3)
			{
				origSx = pasteWidth - 1 - sz;
				origSz = sx;
			}

			int srcX = origSx;
			int srcZ = origSz;

			if (GameContext.EditorService.Tools.PasteReflectionMode == PasteReflection.Horizontal) srcX = pasteWidth - 1 - origSx;
			else if (GameContext.EditorService.Tools.PasteReflectionMode == PasteReflection.Vertical) srcZ = pasteDepth - 1 - origSz;

			return GameContext.EditorService.Clipboard.IsCopiedCellMasked(srcX, srcZ);
		}

		public void PerformCopyAreaExternal()
		{
			if (GroundTerrain == null || GameContext.EditorService.Interaction.SelectionStart == null || GameContext.EditorService.Interaction.SelectionEnd == null)
			{
				GameContext.MapEditorHud?.ShowFeedbackExternal("Nothing to Copy (select an area first)");
				return;
			}

			PerformCopyArea();
			GameContext.MapEditorHud?.ShowFeedbackExternal("Area Copied");
		}

		private List<IEditorAction> PerformPasteArea(int startX, int startZ, float rotationDegrees, PasteReflection reflection = PasteReflection.None, bool recordToHistory = true)
		{
			if (GroundTerrain?.Cells == null || GroundTerrain.SplatMap == null || !GameContext.EditorService.Clipboard.HasCopiedArea) return new List<IEditorAction>();

			var cellsBefore = (TerrainCell[,])GroundTerrain.Cells.Clone();
			var splatBefore = (TerrainSplatWeights[,])GroundTerrain.SplatMap.Clone();
			var cliffBefore = GroundTerrain.CliffSplatMap != null ? (TerrainSplatWeights[,])GroundTerrain.CliffSplatMap.Clone() : null;
			var pathingBefore = (int[,])GroundTerrain.PathingCodes.Clone();

			var pasteResult = GameContext.EditorService.BuildPasteAreaResult(
				startX, startZ, GameContext.EditorService.Tools.PasteHeights, GameContext.EditorService.Tools.PasteTextures, GameContext.EditorService.Tools.PasteEntities, PasteOptionPathing, GameContext.EditorService.Tools.PasteWater,
				EditorMirrorMode, rotationDegrees, reflection);

			ApplyPasteTerrainModifications(startX, startZ, pasteResult);
			var spawnActions = SpawnPastedEntities(pasteResult.SpawnRequests);

			return FinalizePasteActions(pasteResult.TerrainModified, cellsBefore, splatBefore, cliffBefore, pathingBefore, spawnActions, recordToHistory);
		}

		private void ApplyPasteTerrainModifications(int startX, int startZ, PasteAreaResult pasteResult)
		{
			if (!pasteResult.TerrainModified) return;

			int pasteW = Math.Max(GameContext.EditorService.Clipboard.CopiedAreaWidth, GameContext.EditorService.Clipboard.CopiedAreaDepth);
			var affectedRegions = GetAffectedRegions(startX, startZ, pasteW, pasteW);

			if (pasteResult.HeightsModified)
			{
				foreach (var aff in affectedRegions) AlignAllEntitiesToTerrain(aff);
			}

			RequireGroundTerrain().UpdateMeshAndPhysics(pasteResult.HeightsModified, false, affectedRegions, pasteResult.HeightsModified || pasteResult.WaterModified);

			if (pasteResult.PathingModified) UpdatePathingOverlay();
		}

		private List<Rect2I> GetAffectedRegions(int startX, int startZ, int pasteW, int pasteD)
		{
			var affectedRegions = new List<Rect2I> { new Rect2I(startX - 2, startZ - 2, pasteW + 4, pasteD + 4) };
			if (EditorMirrorMode == MirrorMode.None) return affectedRegions;

			var ground = RequireGroundTerrain();
			float quadSize = ground.QuadSize;
			Vector3 centerPos = new Vector3((startX + pasteW / 2.0f - ground.Width / 2.0f) * quadSize, 0, (startZ + pasteD / 2.0f - ground.Depth / 2.0f) * quadSize);
			var transforms = GameContext.EditorService.Symmetry.GetTransforms(centerPos, 0.0f, EditorMirrorMode);

			foreach (var t in transforms)
			{
				var (rcx, rcz) = EditorGridSnapping.WorldPosToCellCoords(t.Position);
				affectedRegions.Add(new Rect2I(rcx - pasteW / 2 - 2, rcz - pasteD / 2 - 2, pasteW + 4, pasteD + 4));
			}

			return affectedRegions;
		}

		private List<IEditorAction> SpawnPastedEntities(List<EntitySpawnRequest> spawnRequests)
		{
			var spawnActions = new List<IEditorAction>();
			foreach (var req in spawnRequests)
			{
				var pastedNode = SpawnPastedNode(req);
				if (pastedNode != null)
				{
					spawnActions.Add(new ObjectSpawnAction(req.Type, req.Id, req.Position, req.Rotation, req.Scale, pastedNode, req.Player));
				}
			}

			return spawnActions;
		}

		private Node? SpawnPastedNode(EntitySpawnRequest req)
		{
			if (req.Type == "unit") return SpawnUnitExternal(req.Id, req.Position, req.Rotation, req.Scale, req.Player);
			if (req.Type == "prop") return SpawnPropExternalWithParams(req.Id, req.Position, req.Rotation, req.Scale);
			if (req.Type == "decal") return SpawnDecalExternalWithParams(req.Id, req.Position, req.Rotation, req.Scale);
			if (req.Type == "vfx") return SpawnVfxExternalWithParams(req.Id, req.Position, new Vector3(0f, req.Rotation, 0f), new Vector3(req.Scale, req.Scale, req.Scale));
			return null;
		}

		private List<IEditorAction> FinalizePasteActions(bool terrainModified, TerrainCell[,] cellsBefore, TerrainSplatWeights[,] splatBefore, TerrainSplatWeights[,]? cliffBefore, int[,] pathingBefore, List<IEditorAction> spawnActions, bool recordToHistory)
		{
			var actions = new List<IEditorAction>();
			if (terrainModified)
			{
				var ground = RequireGroundTerrain();
				var cellsAfter = (TerrainCell[,])ground.Cells.Clone();
				var splatAfter = (TerrainSplatWeights[,])ground.SplatMap.Clone();
				TerrainSplatWeights[,]? cliffAfter = ground.CliffSplatMap != null ? (TerrainSplatWeights[,])ground.CliffSplatMap.Clone() : null;
				var pathingAfter = (int[,])ground.PathingCodes.Clone();
				actions.Add(new TerrainModifyAction(cellsBefore, cellsAfter, splatBefore, splatAfter, pathingBefore, pathingAfter, cliffBefore, cliffAfter));
			}

			if (spawnActions.Count > 0) actions.AddRange(spawnActions);

			if (actions.Count > 0 && recordToHistory)
			{
				EditorHistoryManager.RecordAction(new CompositeAction(actions));
				EditorHasUnsavedChanges = true;
				GameContext.MapEditorHud?.ShowFeedbackExternal("Pasted Area");
			}

			return actions;
		}
	}
}