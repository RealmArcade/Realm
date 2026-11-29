using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using Godot;
using Realm.Client.Services;
using Realm.EditorAPI;
using Realm.Client.UI;
using Realm.Client.VFX;
using Realm.Ecs.Components.Core;
using Realm.Ecs.Components.Meta;
using Realm.Ecs.Components.Terrain;
using Realm.Ecs.Services;

namespace Realm.Client.Core
{
	public partial class GameHost
	{
		public Decal SpawnDecalExternal(Vector3 position)
		{
			if (GameContext.World is not { } world)
				throw new InvalidOperationException("Cannot spawn a decal without a running simulation.");

			var entity = world.Create();
			var decal = new Decal3D();
			decal.Name = "Decal_Decal3D";
			decal.Entity = entity;
			decal.DecalId = "logo";
			decal.TextureAlbedo = GD.Load<Texture2D>("res://icon.svg");
			decal.Size = new Vector3(6.0f, 20.0f, 6.0f);
			decal.AlbedoMix = 1.0f;
			decal.CullMask = RuntimeTerrain.TerrainDecalCullMask;
			AddChild(decal);
			AllDecals.Add(decal);

			position.Y = GetTerrainHeightAt(position);
			decal.Position = position;

			world.Add(entity, new Position(new System.Numerics.Vector3(position.X, position.Y, position.Z)));
			world.Add(entity, new RotationY(0.0f));
			world.Add(entity, new ModelScale(1.0f));

			if (GameContext.SessionState.IsMapEditorMode)
			{
				decal.RotationDegrees = new Vector3(0.0f, GameContext.EditorService.Tools.PlacementRotation, 0.0f);
				decal.Size = new Vector3(6.0f, 20.0f, 6.0f) * (EditorPlacementScale <= 0.001f ? 1.0f : EditorPlacementScale);
				decal.Scale = Vector3.One;
				world.Set(entity, new RotationY(GameContext.EditorService.Tools.PlacementRotation));
				world.Set(entity, new ModelScale(EditorPlacementScale));
			}

			return decal;
		}

		public float GetTerrainHeightAt(Vector3 worldPos)
		{
			var groundTerrain = GroundTerrain;
			if (groundTerrain != null && groundTerrain.Cells != null)
			{
				groundTerrain.GetHeightAndNormal(worldPos.X, worldPos.Z, out float height, out _);
				return height;
			}

			return GameContext.EditorService.GetTerrainHeightAt(worldPos);
		}

		private void AlignAllEntitiesToTerrain(Rect2I? affectedRegion = null)
		{
			float quadSize = GroundTerrain != null ? GroundTerrain.QuadSize : EditableTerrain.DefaultQuadSize;
			float halfW = GroundTerrain != null ? GroundTerrain.Width / 2.0f * quadSize : 0f;
			float halfD = GroundTerrain != null ? GroundTerrain.Depth / 2.0f * quadSize : 0f;

			AlignUnitsToTerrain(affectedRegion, quadSize, halfW, halfD);
			bool anyPropMoved = AlignPropsAndDecalsToTerrain(affectedRegion, quadSize, halfW, halfD);

			if (!affectedRegion.HasValue && anyPropMoved)
			{
				GameContext.PropMultiMesh?.MarkAllDirty();
			}
		}

		private bool IsPositionInRegion(Vector3 pos, Rect2I? affectedRegion, float quadSize, float halfW, float halfD)
		{
			if (!affectedRegion.HasValue) return true;
			var region = affectedRegion.Value;
			float gridX = pos.X / quadSize + halfW / quadSize;
			float gridZ = pos.Z / quadSize + halfD / quadSize;
			int x = (int)Mathf.Round(gridX);
			int z = (int)Mathf.Round(gridZ);
			return x >= region.Position.X - 2 && x <= region.Position.X + region.Size.X + 2 &&
			       z >= region.Position.Y - 2 && z <= region.Position.Y + region.Size.Y + 2;
		}

		private void AlignUnitsToTerrain(Rect2I? affectedRegion, float quadSize, float halfW, float halfD)
		{
			foreach (var unit in AllUnits)
			{
				if (!GodotObject.IsInstanceValid(unit)) continue;
				var pos = unit.GlobalPosition;
				if (!IsPositionInRegion(pos, affectedRegion, quadSize, halfW, halfD)) continue;

				float targetY = GetTerrainHeightAt(pos);
				if (MathF.Abs(pos.Y - targetY) > 0.001f)
				{
					pos.Y = targetY;
					unit.GlobalPosition = pos;
					if (GameContext.World is { } world && world.IsAlive(unit.Entity))
					{
						world.Set(unit.Entity, new Position(new System.Numerics.Vector3(pos.X, pos.Y, pos.Z)));
					}
				}
			}
		}

		private bool AlignPropsAndDecalsToTerrain(Rect2I? affectedRegion, float quadSize, float halfW, float halfD)
		{
			bool anyPropMoved = false;
			foreach (var child in GetChildren())
			{
				if (child is Prop3D prop && GodotObject.IsInstanceValid(prop))
				{
					anyPropMoved |= TryAlignProp(prop, affectedRegion, quadSize, halfW, halfD);
				}
				else if (child is Decal decal && GodotObject.IsInstanceValid(decal))
				{
					TryAlignDecal(decal, affectedRegion, quadSize, halfW, halfD);
				}
			}

			return anyPropMoved;
		}

		private bool TryAlignProp(Prop3D prop, Rect2I? affectedRegion, float quadSize, float halfW, float halfD)
		{
			var pos = prop.GlobalPosition;
			if (!IsPositionInRegion(pos, affectedRegion, quadSize, halfW, halfD)) return false;

			float targetY = GetTerrainHeightAt(pos);
			if (MathF.Abs(pos.Y - targetY) <= 0.001f) return false;

			pos.Y = targetY;
			prop.GlobalPosition = pos;
			GameContext.PropMultiMesh?.MarkDirty(prop.PropId);
			return true;
		}

		private void TryAlignDecal(Decal decal, Rect2I? affectedRegion, float quadSize, float halfW, float halfD)
		{
			var pos = decal.GlobalPosition;
			if (!IsPositionInRegion(pos, affectedRegion, quadSize, halfW, halfD)) return;

			float targetY = GetTerrainHeightAt(pos);
			if (MathF.Abs(pos.Y - targetY) <= 0.001f) return;

			pos.Y = targetY;
			decal.GlobalPosition = pos;
		}

		private readonly Dictionary<Vector2I, List<Node>> _waterProceduralNodes = new();
		private readonly Dictionary<Vector2I, List<Node>> _terrainProceduralNodes = new();

		public void ApplyProceduralSpawns(int x, int z, ReadOnlySpan<ProceduralSpawnDescriptor> descriptors, ProceduralSpawnLayer layer)
		{
			ClearProceduralSpawns(x, z, layer);
			if (descriptors.Length == 0) return;

			var spawnedNodes = new List<Node>(descriptors.Length);
			for (int index = 0; index < descriptors.Length; index++)
			{
				ProceduralSpawnDescriptor descriptor = descriptors[index];
				Vector3 rotationDegrees = new Vector3(0f, descriptor.RotationYDegrees, 0f);

				Node spawnedNode = descriptor.Kind == ProceduralSpawnKind.Vfx
					? SpawnVfxExternalWithParams(descriptor.Id, descriptor.Position, rotationDegrees, new Vector3(descriptor.Scale, descriptor.Scale, descriptor.Scale))
					: SpawnDecalExternalWithParams(descriptor.Id, descriptor.Position, rotationDegrees, descriptor.Scale);

				if (spawnedNode != null) spawnedNodes.Add(spawnedNode);
			}

			if (spawnedNodes.Count == 0) return;

			Dictionary<Vector2I, List<Node>> store = layer == ProceduralSpawnLayer.Water ? _waterProceduralNodes : _terrainProceduralNodes;
			store[new Vector2I(x, z)] = spawnedNodes;
		}

		public void ClearProceduralSpawns(int x, int z, ProceduralSpawnLayer layer)
		{
			Dictionary<Vector2I, List<Node>> store = layer == ProceduralSpawnLayer.Water ? _waterProceduralNodes : _terrainProceduralNodes;
			var key = new Vector2I(x, z);
			if (!store.TryGetValue(key, out var nodes)) return;

			for (int index = 0; index < nodes.Count; index++)
			{
				ClearProceduralSpawnNode(nodes[index]);
			}

			store.Remove(key);
		}

		private void ClearProceduralSpawnNode(Node node)
		{
			if (node == null || !GodotObject.IsInstanceValid(node)) return;

			if (node is Decal3D decal)
			{
				AllDecals.Remove(decal);
				if (GameContext.World != null && GameContext.World.IsAlive(decal.Entity)) GameContext.World.Destroy(decal.Entity);
			}
			else if (node is ProceduralVfxInstance3D vfx)
			{
				AllVfx.Remove(vfx);
				if (GameContext.World != null && GameContext.World.IsAlive(vfx.Entity)) GameContext.World.Destroy(vfx.Entity);
			}

			node.QueueFree();
		}

		public Decal SpawnDecalExternalWithParams(string decalId, Vector3 position, Vector3 rotationDegrees, float scale)
		{
			if (GameContext.World is not { } world)
				throw new InvalidOperationException("Cannot spawn a decal without a running simulation.");

			var entity = world.Create();
			var decal = new Decal3D();
			decal.Name = "Decal_Decal3D";
			decal.Entity = entity;
			decal.DecalId = string.IsNullOrEmpty(decalId) ? "logo" : decalId;
			decal.TextureAlbedo = LoadDecalTexture(decalId);
			decal.Size = new Vector3(6.0f, 20.0f, 6.0f) * (scale <= 0.001f ? 1.0f : scale);
			decal.AlbedoMix = 1.0f;
			decal.CullMask = RuntimeTerrain.TerrainDecalCullMask;
			AddChild(decal);
			AllDecals.Add(decal);

			decal.Position = position;
			decal.RotationDegrees = rotationDegrees;
			decal.Scale = Vector3.One;

			world.Add(entity, new Position(new System.Numerics.Vector3(position.X, position.Y, position.Z)));
			world.Add(entity, new Rotation3D(new System.Numerics.Vector3(rotationDegrees.X, rotationDegrees.Y, rotationDegrees.Z)));
			world.Add(entity, new RotationY(rotationDegrees.Y));
			world.Add(entity, new ModelScale(scale));

			ApplyDecalPropertiesFromMetadata(decal, decalId);

			return decal;
		}

		public Decal SpawnDecalExternalWithParams(string decalId, Vector3 position, float rotationY, float scale)
		{
			Vector3 pos = position;
			pos.Y = GetTerrainHeightAt(pos);
			return SpawnDecalExternalWithParams(decalId, pos, new Vector3(0.0f, rotationY, 0.0f), scale);
		}

		public Vector3 GetTerrainNormalAt(Vector3 pos)
		{
			float step = 0.5f;
			float hL = GetTerrainHeightAt(new Vector3(pos.X - step, 0f, pos.Z));
			float hR = GetTerrainHeightAt(new Vector3(pos.X + step, 0f, pos.Z));
			float hD = GetTerrainHeightAt(new Vector3(pos.X, 0f, pos.Z - step));
			float hU = GetTerrainHeightAt(new Vector3(pos.X, 0f, pos.Z + step));
			return new Vector3(hL - hR, 2f * step, hD - hU).Normalized();
		}

		public void AlignAllEntitiesToTerrainExternal(Rect2I? affectedRegion = null)
		{
			AlignAllEntitiesToTerrain(affectedRegion);
		}

		private float GetMinHeightInBrushBounds(Vector3 worldPos)
		{
			return GameContext.EditorService.GetMinHeightInBrushBounds(worldPos, EditorBrushRadius, EditorBrushIsSquare);
		}

		public void SwapTexturesExternal(int indexA, int indexB)
		{
			if (GroundTerrain == null) return;
			if (GroundTerrain.SplatMap == null) return;
			if (indexA == indexB) return;

			TerrainSplatWeights[,] splatBefore = (TerrainSplatWeights[,])GroundTerrain.SplatMap.Clone();
			TerrainSplatWeights[,]? cliffBefore = null;

			if (GroundTerrain.CliffSplatMap != null)
			{
				cliffBefore = (TerrainSplatWeights[,])GroundTerrain.CliffSplatMap.Clone();
			}

			bool anyChanged = SwapAllSplats(GroundTerrain.SplatMap, indexA, indexB);
			anyChanged |= SwapAllSplats(GroundTerrain.CliffSplatMap, indexA, indexB);

			if (!anyChanged) return;

			TerrainSplatWeights[,] splatAfter = (TerrainSplatWeights[,])GroundTerrain.SplatMap.Clone();
			TerrainSplatWeights[,]? cliffAfter = null;

			if (GroundTerrain.CliffSplatMap != null)
			{
				cliffAfter = (TerrainSplatWeights[,])GroundTerrain.CliffSplatMap.Clone();
			}

			var action = new TerrainModifyAction((TerrainCell[,]?)null, (TerrainCell[,]?)null, splatBefore, splatAfter, null, null, cliffBefore, cliffAfter);
			EditorHistoryManager.RecordAction(action);
			EditorHasUnsavedChanges = true;

			GroundTerrain.UpdateMeshAndPhysics(false, false);

			if (GameContext.MapEditorHud != null)
			{
				GameContext.MapEditorHud.ShowFeedbackExternal("Textures swapped successfully!");
			}
		}

		private bool SwapAllSplats(TerrainSplatWeights[,]? map, int indexA, int indexB)
		{
			if (map == null) return false;

			bool anyChanged = false;
			int w = map.GetLength(0);
			int d = map.GetLength(1);

			for (int z = 0; z < d; z++)
			{
				for (int x = 0; x < w; x++)
				{
					anyChanged |= TrySwapSplat(map, x, z, indexA, indexB);
				}
			}

			return anyChanged;
		}

		private bool TrySwapSplat(TerrainSplatWeights[,] map, int x, int z, int indexA, int indexB)
		{
			var s = map[x, z];
			if (!NeedsSwap(s, indexA, indexB)) return false;

			map[x, z] = new TerrainSplatWeights
			{
				Index0 = SwapIndex(s.Index0, indexA, indexB),
				Index1 = SwapIndex(s.Index1, indexA, indexB),
				Index2 = SwapIndex(s.Index2, indexA, indexB),
				Index3 = SwapIndex(s.Index3, indexA, indexB),
				Weight0 = s.Weight0,
				Weight1 = s.Weight1,
				Weight2 = s.Weight2,
				Weight3 = s.Weight3
			};
			return true;
		}

		private bool NeedsSwap(TerrainSplatWeights s, int indexA, int indexB)
		{
			if (s.Index0 == indexA || s.Index0 == indexB) return true;
			if (s.Index1 == indexA || s.Index1 == indexB) return true;
			if (s.Index2 == indexA || s.Index2 == indexB) return true;
			if (s.Index3 == indexA || s.Index3 == indexB) return true;
			return false;
		}

		private int SwapIndex(int current, int indexA, int indexB)
		{
			if (current == indexA) return indexB;
			if (current == indexB) return indexA;
			return current;
		}

		public void AlignTerrainSplatMapExternal()
		{
			if (GroundTerrain != null)
			{
				GameContext.EditorService.Surface.AttachSplatMaps(GroundTerrain.SplatMap, GroundTerrain.CliffSplatMap);
			}
		}

		public void ResizeMapExternal(int newWidth, int newDepth)
		{
			if (GroundTerrain == null) return;

			newWidth = Math.Clamp((int)Math.Round(newWidth / 32.0) * 32, 32, 512);
			newDepth = Math.Clamp((int)Math.Round(newDepth / 32.0) * 32, 32, 512);

			if (MapStateSnapshot.CreateSnapshot() is not { } before) return;

			int oldWidth = GroundTerrain.Width;
			int oldDepth = GroundTerrain.Depth;
			float quadSize = GroundTerrain.QuadSize;

			MapCameraBounds oldMapBounds = MapCameraBounds.FromTerrain(oldWidth, oldDepth, quadSize);
			MapCameraBounds newMapBounds = MapCameraBounds.FromTerrain(newWidth, newDepth, quadSize);
			MapCameraBounds resizedCameraBounds = new MapCameraBounds(EditorCameraBoundsLeft, EditorCameraBoundsRight, EditorCameraBoundsTop, EditorCameraBoundsBottom).MapTo(oldMapBounds, newMapBounds);
			GameContext.EditorService.SetCameraBounds(GameContext.Simulation.WorldEntity, resizedCameraBounds);

			GroundTerrain.ResizeTerrain(newWidth, newDepth);

			GameContext.EditorService.Surface.AttachSplatMaps(GroundTerrain.SplatMap, GroundTerrain.CliffSplatMap);
			DeleteEntitiesOutsideBounds();
			GameContext.PropMultiMesh?.RebuildAll();

			RebuildCameraBoundsOverlay();
			GameContext.MapEditorHud?.UpdateCameraBoundsUI();
			GameContext.MapEditorHud?.RegenerateMinimap();

			GameContext.EditorService.UpdateScaleMetadata(newWidth, newDepth, resizedCameraBounds);

			EditorHasUnsavedChanges = true;
			GameContext.MapEditorHud?.ShowFeedbackExternal($"Map resized to {newWidth}x{newDepth}");

			if (MapStateSnapshot.CreateSnapshot() is { } after)
			{
				EditorHistoryManager.RecordAction(new MapResizeAction(before, after));
			}
		}

		public void PerformFloodFillPathing(Vector3 clickPos, int pathingMask, bool pathingAdd)
		{
			if (GroundTerrain == null || GroundTerrain.PathingCodes == null) return;

			var result = GameContext.EditorService.PerformFloodFillPathing(clickPos, pathingMask, pathingAdd, EditorMirrorMode);

			if (result.Before != null && result.After != null)
			{
				GroundTerrain.UpdateMeshAndPhysics(false, false);
				var action = new TerrainModifyAction((TerrainCell[,]?)null, (TerrainCell[,]?)null, null, null, result.Before, result.After);
				EditorHistoryManager.RecordAction(action);
				EditorHasUnsavedChanges = true;
				GameContext.MapEditorHud?.ShowFeedbackExternal("Flood filled pathing area");
				UpdatePathingOverlay();
			}
		}

		public void PerformHeightFill(Vector3 clickPos)
		{
			if (GroundTerrain == null || GroundTerrain.Cells == null || GroundTerrain.SplatMap == null) return;

			if (GroundTerrain.CliffSplatMap == null)
			{
				GroundTerrain.CliffSplatMap = new TerrainSplatWeights[GroundTerrain.Width + 1, GroundTerrain.Depth + 1];
			}

			bool raises = GameContext.EditorService.Tools.HeightFillRaises;
			var result = GameContext.EditorService.PerformHeightFill(
				clickPos,
				raises ? EditorToolSettings.HeightFillStep : -EditorToolSettings.HeightFillStep,
				GameContext.EditorService.Tools.PaintTextureIndex,
				GameContext.EditorService.Tools.CliffPaintTextureIndex,
				EditorMirrorMode);

			if (result.AfterCells == null) return;

			GroundTerrain.UpdateMeshAndPhysics(rebuildPhysics: false, rebuildNavMesh: false, affectedRegions: null, rebuildWater: true);
			AlignAllEntitiesToTerrainExternal();

			var action = new TerrainModifyAction(result.BeforeCells, result.AfterCells, result.BeforeSplatMap, result.AfterSplatMap, null, null, result.BeforeCliffSplatMap, result.AfterCliffSplatMap);
			EditorHistoryManager.RecordAction(action);
			EditorHasUnsavedChanges = true;
			GameContext.MapEditorHud?.ShowFeedbackExternal(raises
				? TranslationServer.Translate("Raised texture area by 1m")
				: TranslationServer.Translate("Lowered texture area by 1m"));
		}

		public void PerformWaterFloodFill(Vector3 clickPos, bool isRemoveAction = false)
		{
			if (GroundTerrain == null || GroundTerrain.Cells == null) return;

			WaterType activeMode = EditorWaterMode;
			byte activeProfile = ActiveWaterProfileIndex;
			float waterHeight = GameContext.EditorService.Tools.WaterHeight;

			var result = GameContext.EditorService.PerformWaterFloodFill(clickPos, activeMode, activeProfile, waterHeight, EditorMirrorMode, isRemoveAction);
			if (result.BeforeCells == null || result.AfterCells == null) return;

			GroundTerrain.UpdateMeshAndPhysics(rebuildPhysics: false, rebuildNavMesh: true, affectedRegions: null, rebuildWater: true);

			var action = new TerrainModifyAction(result.BeforeCells, result.AfterCells, null, null, result.BeforePathing, result.AfterPathing);
			EditorHistoryManager.RecordAction(action);
			EditorHasUnsavedChanges = true;

			string statusMsg = result.WasAdded ? "Water added via flood fill" : "Water removed via flood fill";
			GameContext.MapEditorHud?.ShowFeedbackExternal(statusMsg);
		}

		private const float HighlightWaterClearance = 0.15f;

		private Vector3[] GenerateGridMeshVertices(int minX, int minZ, int selWidth, int selDepth, float yOffset, bool aboveWater = false)
		{
			int vertexCount = selWidth * selDepth;
			var vertices = new Vector3[vertexCount];
			var ground = RequireGroundTerrain();
			int width = ground.Width;
			int depth = ground.Depth;
			float quadSize = ground.QuadSize;
			var cells = ground.Cells;
			float halfW = width * 0.5f;
			float halfD = depth * 0.5f;

			for (int sz = 0; sz < selDepth; sz++)
			{
				int mapZ = minZ + sz;
				float lz = (mapZ - halfD) * quadSize;
				int rowOffset = sz * selWidth;
				for (int sx = 0; sx < selWidth; sx++)
				{
					int mapX = minX + sx;
					float lx = (mapX - halfW) * quadSize;
					float h = EditableTerrain.GetGridNodeHeight(mapX, mapZ, cells, width, depth) + yOffset;
					if (aboveWater)
					{
						h = MathF.Max(h, GetWaterSurfaceAtNode(mapX, mapZ, cells, width, depth) + HighlightWaterClearance);
					}

					vertices[rowOffset + sx] = new Vector3(lx, h, lz);
				}
			}

			return vertices;
		}

		private Vector3[] BuildHighlightMeshVertices(int selWidth, int selDepth, int minX, int minZ)
		{
			return GenerateGridMeshVertices(minX, minZ, selWidth, selDepth, 0.05f, aboveWater: true);
		}

		private static float GetWaterSurfaceAtNode(int nodeX, int nodeZ, TerrainCell[,] cells, int width, int depth)
		{
			float surface = float.NegativeInfinity;
			for (int dz = -1; dz <= 0; dz++)
			{
				for (int dx = -1; dx <= 0; dx++)
				{
					int cellX = Math.Clamp(nodeX + dx, 0, width - 1);
					int cellZ = Math.Clamp(nodeZ + dz, 0, depth - 1);
					var cell = cells[cellX, cellZ];
					if (cell.WaterMode == WaterType.None) continue;

					float waterHeight = cell.WaterHeight > 0.001f ? cell.WaterHeight : RuntimeTerrain.WATER_DELTA;
					surface = MathF.Max(surface, cell.MacroTier * TerrainCell.TIER_HEIGHT + waterHeight);
				}
			}

			return surface;
		}

		private void AddQuadIndices(int[] indices, ref int iIdx, int row0, int row1, int sx)
		{
			int v00 = row0 + sx;
			int v10 = row0 + (sx + 1);
			int v01 = row1 + sx;
			int v11 = row1 + (sx + 1);

			indices[iIdx++] = v00;
			indices[iIdx++] = v10;
			indices[iIdx++] = v01;
			indices[iIdx++] = v10;
			indices[iIdx++] = v11;
			indices[iIdx++] = v01;
		}

		private void RebuildCoordinateMeshInstance(MeshInstance3D? meshInstance, int minX, int minZ, int maxX, int maxZ, Color color, float yOffset = 0.15f)
		{
			if (meshInstance == null || GroundTerrain?.Cells == null) return;

			int selWidth = maxX - minX + 1;
			int selDepth = maxZ - minZ + 1;
			if (selWidth < 2 || selDepth < 2)
			{
				meshInstance.Visible = false;
				return;
			}

			int vertexCount = selWidth * selDepth;
			var vertices = GenerateGridMeshVertices(minX, minZ, selWidth, selDepth, yOffset);
			var indices = GenerateCoordinateIndices(selWidth, selDepth);
			var colors = new Color[vertexCount];
			Array.Fill(colors, color);

			var arrays = new Godot.Collections.Array();
			arrays.Resize((int)Mesh.ArrayType.Max);
			arrays[(int)Mesh.ArrayType.Vertex] = vertices;
			arrays[(int)Mesh.ArrayType.Index] = indices;
			arrays[(int)Mesh.ArrayType.Color] = colors;

			var arrayMesh = new ArrayMesh();
			arrayMesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
			meshInstance.Mesh = arrayMesh;
			meshInstance.Visible = true;
		}

		private int[] GenerateCoordinateIndices(int selWidth, int selDepth)
		{
			int cellWidth = selWidth - 1;
			int cellDepth = selDepth - 1;
			var indices = new int[cellWidth * cellDepth * 6];
			int iIdx = 0;

			for (int sz = 0; sz < cellDepth; sz++)
			{
				int row0 = sz * selWidth;
				int row1 = (sz + 1) * selWidth;
				for (int sx = 0; sx < cellWidth; sx++)
				{
					int v00 = row0 + sx;
					int v10 = row0 + (sx + 1);
					int v01 = row1 + sx;
					int v11 = row1 + (sx + 1);

					indices[iIdx++] = v00;
					indices[iIdx++] = v10;
					indices[iIdx++] = v01;
					indices[iIdx++] = v10;
					indices[iIdx++] = v11;
					indices[iIdx++] = v01;
				}
			}

			return indices;
		}

		/// <summary>
		///     Seats a player in one of the board's authored coordinates, which is the region that player's match begins
		///     inside. The anchor is stored beside the coordinates in the same terrain file, and passing an empty coordinate
		///     name takes the player's anchor away.
		/// </summary>
		/// <param name="player">The player the anchor seats.</param>
		/// <param name="coordinateName">The authored coordinate the player begins inside, or empty to clear the anchor.</param>
		public EditorOperationResult CommitSpawnAnchorExternal(int player, string coordinateName)
		{
			if (GroundTerrain == null) return EditorOperationResult.Failed("No map is open in the editor.");
			if (player < 0 || player >= EcsWorld.MAX_PLAYERS) return EditorOperationResult.Failed($"Player {player} is outside the players a match can hold.");

			string safeName = coordinateName?.Trim() ?? string.Empty;
			if (safeName.Length > 0 && FindCoordinate(safeName) == null)
				return EditorOperationResult.Failed($"No coordinate named '{safeName}' is authored on this board.");

			if (safeName.Length == 0) return DeleteSpawnAnchorExternal(player);

			var oldAnchors = new List<EditorSpawnAnchor>(GameContext.EditorService.EditorSpawnAnchors);
			var anchor = new EditorSpawnAnchor { Player = player, CoordinateName = safeName };

			bool moved = false;
			for (int index = 0; index < GameContext.EditorService.EditorSpawnAnchors.Count; index++)
			{
				if (GameContext.EditorService.EditorSpawnAnchors[index].Player != player) continue;

				GameContext.EditorService.EditorSpawnAnchors[index] = anchor;
				moved = true;
				break;
			}

			if (!moved) GameContext.EditorService.EditorSpawnAnchors.Add(anchor);

			GameContext.EditorService.EditorSpawnAnchors.Sort((left, right) => left.Player.CompareTo(right.Player));
			RebuildAllSpawnAnchorMeshes();

			var newAnchors = new List<EditorSpawnAnchor>(GameContext.EditorService.EditorSpawnAnchors);
			EditorHistoryManager.RecordAction(new SpawnAnchorAction(oldAnchors, newAnchors));
			EditorHasUnsavedChanges = true;

			return EditorOperationResult.Succeeded();
		}

		/// <summary>
		///     Removes the spawn anchor of a player, so that player is no longer seated in a coordinate of this board.
		/// </summary>
		/// <param name="player">The player whose anchor is removed.</param>
		public EditorOperationResult DeleteSpawnAnchorExternal(int player)
		{
			if (GroundTerrain == null) return EditorOperationResult.Failed("No map is open in the editor.");

			var oldAnchors = new List<EditorSpawnAnchor>(GameContext.EditorService.EditorSpawnAnchors);
			int removed = GameContext.EditorService.EditorSpawnAnchors.RemoveAll(anchor => anchor.Player == player);
			if (removed == 0) return EditorOperationResult.Failed($"No spawn anchor is placed for player {player}.");

			RebuildAllSpawnAnchorMeshes();

			var newAnchors = new List<EditorSpawnAnchor>(GameContext.EditorService.EditorSpawnAnchors);
			EditorHistoryManager.RecordAction(new SpawnAnchorAction(oldAnchors, newAnchors));
			EditorHasUnsavedChanges = true;

			return EditorOperationResult.Succeeded();
		}

		/// <summary>
		///     Focuses the camera on the coordinate a player's spawn anchor seats them in.
		/// </summary>
		/// <param name="player">The player whose anchor is focused.</param>
		public EditorOperationResult SelectSpawnAnchorExternal(int player)
		{
			EditorSpawnAnchor? anchor = GameContext.EditorService.FindSpawnAnchor(player);
			if (!anchor.HasValue) return EditorOperationResult.Failed($"No spawn anchor is placed for player {player}.");
			if (string.IsNullOrEmpty(anchor.Value.CoordinateName)) return EditorOperationResult.Failed($"The spawn anchor for player {player} names no coordinate.");

			SelectCoordinateExternal(anchor.Value.CoordinateName);
			GameContext.MapEditorHud?.ShowFeedbackExternal(string.Format(TranslationServer.Translate("Focused on the spawn anchor for player {0}"), player));

			return EditorOperationResult.Succeeded();
		}

		/// <summary>
		///     Draws a marker in the centre of the coordinate each seat is assigned to, tinted with the colour that seat plays
		///     as, so the board's seats are visible on the terrain the same way its coordinates are. An anchor naming no
		///     coordinate, or one this board does not author, draws nothing: where that seat would begin is only decided when
		///     a match starts.
		/// </summary>
		public void RebuildAllSpawnAnchorMeshes()
		{
			foreach (var mesh in _spawnAnchorMeshes)
			{
				if (!GodotObject.IsInstanceValid(mesh)) continue;

				RemoveChild(mesh);
				mesh.QueueFree();
			}

			_spawnAnchorMeshes.Clear();

			if (!GameContext.SessionState.IsMapEditorMode || GroundTerrain == null) return;

			foreach (var anchor in GameContext.EditorService.EditorSpawnAnchors)
			{
				if (string.IsNullOrEmpty(anchor.CoordinateName)) continue;

				EditorCoordinate? coordinate = FindCoordinate(anchor.CoordinateName);
				if (!coordinate.HasValue) continue;

				float centreX = (coordinate.Value.MinX + coordinate.Value.MaxX) * 0.5f;
				float centreZ = (coordinate.Value.MinZ + coordinate.Value.MaxZ) * 0.5f;
				Color tint = PlayerColorConfig.GetColor(anchor.Player);

				var disc = new MeshInstance3D();
				disc.Name = $"SpawnAnchor_{anchor.Player}";
				disc.Mesh = new CylinderMesh { TopRadius = 1.6f, BottomRadius = 1.6f, Height = 0.15f, RadialSegments = 24 };
				disc.Position = new Vector3(centreX, GetTerrainHeightAt(new Vector3(centreX, 0f, centreZ)) + 0.1f, centreZ);
				disc.MaterialOverride = CreateUnshadedAnchorMaterial(new Color(tint.R, tint.G, tint.B, 0.55f));
				AddChild(disc);
				_spawnAnchorMeshes.Add(disc);

				var pole = new MeshInstance3D();
				pole.Name = $"SpawnAnchorPole_{anchor.Player}";
				pole.Mesh = new CylinderMesh { TopRadius = 0.12f, BottomRadius = 0.12f, Height = 3.5f, RadialSegments = 8 };
				pole.Position = new Vector3(centreX, disc.Position.Y + 1.75f, centreZ);
				pole.MaterialOverride = CreateUnshadedAnchorMaterial(tint);
				AddChild(pole);
				_spawnAnchorMeshes.Add(pole);
			}
		}

		private static StandardMaterial3D CreateUnshadedAnchorMaterial(Color color)
		{
			var material = new StandardMaterial3D();
			material.AlbedoColor = color;
			material.ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded;
			if (color.A < 1f) material.Transparency = BaseMaterial3D.TransparencyEnum.Alpha;

			return material;
		}

		public bool CommitCoordinateExternal(string coordinateName, int minX, int minZ, int maxX, int maxZ)
		{
			if (GroundTerrain == null) return false;
			string safeName = coordinateName.Trim();
			if (string.IsNullOrEmpty(safeName)) return false;

			var oldCoordinates = new List<EditorCoordinate>(GameContext.EditorService.EditorCoordinates);

			int width = GroundTerrain.Width;
			int depth = GroundTerrain.Depth;
			float quadSize = GroundTerrain.QuadSize;

			float worldMinX = (minX - width / 2.0f) * quadSize;
			float worldMinZ = (minZ - depth / 2.0f) * quadSize;
			float worldMaxX = (maxX - width / 2.0f) * quadSize;
			float worldMaxZ = (maxZ - depth / 2.0f) * quadSize;

			bool committed = false;
			for (int i = 0; i < GameContext.EditorService.EditorCoordinates.Count; i++)
			{
				if (GameContext.EditorService.EditorCoordinates[i].Name == safeName)
				{
					GameContext.EditorService.EditorCoordinates[i] = new EditorCoordinate { Name = safeName, MinX = worldMinX, MinZ = worldMinZ, MaxX = worldMaxX, MaxZ = worldMaxZ };
					committed = true;
					break;
				}
			}

			if (!committed)
			{
				GameContext.EditorService.EditorCoordinates.Add(new EditorCoordinate { Name = safeName, MinX = worldMinX, MinZ = worldMinZ, MaxX = worldMaxX, MaxZ = worldMaxZ });
			}

			RebuildAllCoordinatePersistentMeshes();

			var newCoordinates = new List<EditorCoordinate>(GameContext.EditorService.EditorCoordinates);
			var action = new CoordinateAction(oldCoordinates, newCoordinates);
			EditorHistoryManager.RecordAction(action);
			EditorHasUnsavedChanges = true;

			return true;
		}

		private List<IEditorAction> PerformEraseArea(bool recordToHistory = true)
		{
			if (!CanEraseArea())
			{
				GameContext.MapEditorHud?.ShowFeedbackExternal("Nothing to Erase (select an area first)");
				return new List<IEditorAction>();
			}

			var bounds = GameContext.EditorService.Interaction.GetSelectionBounds();
			var terrainSnapshotBefore = CreateTerrainSnapshot();

			var eraseTargets = new List<Node3D>();
			var candidatePositions = new List<Vector3>();
			foreach (var child in GetChildren())
			{
				if (child is not Node3D node3D || !GodotObject.IsInstanceValid(node3D)) continue;
				if (node3D == _editorPreviewNode) continue;
				if (node3D is not (Unit3D or Prop3D or Decal or ProceduralVfxInstance3D)) continue;

				eraseTargets.Add(node3D);
				candidatePositions.Add(node3D.Position);
			}

			var eraseResult = GameContext.EditorService.Surface.EraseArea(
				bounds.Item1, bounds.Item2, bounds.Item3, bounds.Item4,
				GameContext.EditorService.Tools.PasteHeights, GameContext.EditorService.Tools.PasteTextures, GameContext.EditorService.Tools.PasteEntities, PasteOptionPathing, GameContext.EditorService.Tools.PasteWater,
				CollectionsMarshal.AsSpan(candidatePositions), EditorBrushIsSquare);

			ApplyEraseResultTerrainModifications(eraseResult, bounds.Item1, bounds.Item2, bounds.Item3, bounds.Item4);

			var actions = BuildEraseActions(eraseResult, terrainSnapshotBefore, eraseTargets);

			if (actions.Count > 0 && recordToHistory)
			{
				EditorHistoryManager.RecordAction(new CompositeAction(actions));
				EditorHasUnsavedChanges = true;
				GameContext.MapEditorHud?.ShowFeedbackExternal("Area Erased");
			}

			return actions;
		}

		private bool CanEraseArea()
		{
			return GroundTerrain is { Cells: not null, SplatMap: not null } &&
			       GameContext.EditorService.Interaction.SelectionStart != null &&
			       GameContext.EditorService.Interaction.SelectionEnd != null;
		}

		private (TerrainCell[,] Cells, TerrainSplatWeights[,] Splat, int[,] Pathing, TerrainSplatWeights[,]? Cliff) CreateTerrainSnapshot()
		{
			var ground = RequireGroundTerrain();
			return (
				(TerrainCell[,])ground.Cells.Clone(),
				(TerrainSplatWeights[,])ground.SplatMap.Clone(),
				(int[,])ground.PathingCodes.Clone(),
				ground.CliffSplatMap != null ? (TerrainSplatWeights[,])ground.CliffSplatMap.Clone() : null
			);
		}

		private void ApplyEraseResultTerrainModifications(EraseAreaResult eraseResult, int minX, int minZ, int maxX, int maxZ)
		{
			if (!eraseResult.TerrainModified) return;

			Rect2I affected = new Rect2I(minX - 2, minZ - 2, maxX - minX + 4, maxZ - minZ + 4);
			if (eraseResult.HeightsModified)
			{
				AlignAllEntitiesToTerrain(affected);
			}

			RequireGroundTerrain().UpdateMeshAndPhysics(eraseResult.HeightsModified, false, affected, eraseResult.HeightsModified || eraseResult.WaterModified);
			if (eraseResult.PathingModified)
			{
				UpdatePathingOverlay();
			}
		}

		private List<IEditorAction> BuildEraseActions(EraseAreaResult eraseResult, (TerrainCell[,] Cells, TerrainSplatWeights[,] Splat, int[,] Pathing, TerrainSplatWeights[,]? Cliff) snapshotBefore, List<Node3D> eraseTargets)
		{
			var actions = new List<IEditorAction>();

			if (eraseResult.TerrainModified)
			{
				var ground = RequireGroundTerrain();
				var cellsAfter = (TerrainCell[,])ground.Cells.Clone();
				var splatAfter = (TerrainSplatWeights[,])ground.SplatMap.Clone();
				var pathingAfter = (int[,])ground.PathingCodes.Clone();
				var cliffAfter = ground.CliffSplatMap != null ? (TerrainSplatWeights[,])ground.CliffSplatMap.Clone() : null;

				var action = new TerrainModifyAction(snapshotBefore.Cells, cellsAfter, snapshotBefore.Splat, splatAfter, snapshotBefore.Pathing, pathingAfter, snapshotBefore.Cliff, cliffAfter);
				actions.Add(action);
			}

			foreach (int index in eraseResult.ErasedCandidateIndices)
			{
				if (index < 0 || index >= eraseTargets.Count) continue;

				Node3D node = eraseTargets[index];
				if (node == null || !GodotObject.IsInstanceValid(node)) continue;

				var act = DeleteObjectAtWithUndo(node, node.Position);
				if (act != null) actions.Add(act);
			}

			return actions;
		}
	}
}