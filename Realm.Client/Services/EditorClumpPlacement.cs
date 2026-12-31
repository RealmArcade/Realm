using System;
using System.Collections.Generic;
using Godot;
using Realm.Client.Core;
using Realm.Ecs.Components.Core;

namespace Realm.Client.Services;

public static class EditorClumpPlacement
{

	public static List<EntitySpawnRequest> BuildSpawnRequests(
		Godot.Vector3 centerPos,
		EditorTool activeTool,
		string activePlaceId,
		int placeUnitPlayerIndex,
		float placementScale,
		float clumpCount,
		float clumpScale,
		float brushRadius,
		bool brushIsSquare,
		bool randomRotation,
		bool randomScale,
		float placementRotation,
		MirrorMode mirrorMode,
		float assetBaseCollisionRadius,
		IReadOnlyList<(Vector3 Position, float Radius)> separationPoints,
		Vector2 symmetryPivot,
		int symmetryFolds,
		EditorInteractionState interactionState)
	{
		if (string.IsNullOrEmpty(activePlaceId)) return new List<EntitySpawnRequest>();

		var requests = new List<EntitySpawnRequest>();
		int spawnCount = Mathf.Max(1, (int)Math.Round(clumpCount));

		ref var terrain = ref EditorService.GetTerrainState();
		float quadSize = terrain.Cells != null ? terrain.QuadSize : 1f;
		int terrainWidth = terrain.Cells != null ? terrain.Width : 0;
		int terrainDepth = terrain.Cells != null ? terrain.Depth : 0;
		float halfW = terrainWidth / 2.0f * quadSize;
		float halfD = terrainDepth / 2.0f * quadSize;

		float baseRadius = Mathf.Max(0.1f, assetBaseCollisionRadius);
		float autoClumpSpacing = Mathf.Clamp(brushRadius / (1.5f * Mathf.Sqrt(Mathf.Max(1, spawnCount))), 0.5f, 4.0f);

		int maxAttemptsPerObject = 30;

		for (int i = 0; i < spawnCount; i++)
		{
			bool placed = false;
			for (int attempt = 0; attempt < maxAttemptsPerObject; attempt++)
			{
				float dx = 0.0f;
				float dz = 0.0f;
				if (brushIsSquare)
				{
					dx = (interactionState.NextPlacementRandomFloat() * 2.0f - 1.0f) * brushRadius;
					dz = (interactionState.NextPlacementRandomFloat() * 2.0f - 1.0f) * brushRadius;
				}
				else
				{
					float r = Mathf.Sqrt(interactionState.NextPlacementRandomFloat()) * brushRadius;
					float theta = interactionState.NextPlacementRandomFloat() * Mathf.Pi * 2.0f;
					dx = r * Mathf.Cos(theta);
					dz = r * Mathf.Sin(theta);
				}

				Godot.Vector3 spawnPos = new Godot.Vector3(centerPos.X + dx, centerPos.Y, centerPos.Z + dz);
				if (terrain.Cells != null)
				{
					if (Mathf.Abs(spawnPos.X) > halfW || Mathf.Abs(spawnPos.Z) > halfD) continue;
				}

				spawnPos.Y = EditorTerrainQueries.GetHeightAt(spawnPos);

				float offsetRange = clumpScale * placementScale;
				float minScale = Mathf.Max(0.01f, placementScale - offsetRange);
				float maxScale = placementScale + offsetRange;
				float scaleVal = minScale + interactionState.NextPlacementRandomFloat() * (maxScale - minScale);

				float candidateRadius = baseRadius * scaleVal;

				bool collision = false;
				foreach (var req in requests)
				{
					float reqRadius = baseRadius * req.Scale;
					float minDist = (candidateRadius + reqRadius) * autoClumpSpacing;
					float distSq = (spawnPos.X - req.Position.X) * (spawnPos.X - req.Position.X) +
								   (spawnPos.Z - req.Position.Z) * (spawnPos.Z - req.Position.Z);
					if (distSq < minDist * minDist)
					{
						collision = true;
						break;
					}
				}

				if (collision) continue;

				foreach (var sessionPt in separationPoints)
				{
					float minDist = (candidateRadius + sessionPt.Radius) * autoClumpSpacing;
					float distSq = (spawnPos.X - sessionPt.Position.X) * (spawnPos.X - sessionPt.Position.X) +
								   (spawnPos.Z - sessionPt.Position.Z) * (spawnPos.Z - sessionPt.Position.Z);
					if (distSq < minDist * minDist)
					{
						collision = true;
						break;
					}
				}

				if (collision) continue;

				float rotY = randomRotation ? interactionState.NextPlacementRandomFloat() * 360.0f : placementRotation;
				string spawnType = activeTool == EditorTool.PlaceUnit ? "unit"
					: activeTool == EditorTool.PlaceProp ? "prop"
					: "decal";
				int playerIndex = activeTool == EditorTool.PlaceUnit ? placeUnitPlayerIndex : 0;

				requests.Add(new EntitySpawnRequest
				{
					Type = spawnType,
					Id = activePlaceId,
					Position = spawnPos,
					Rotation = rotY,
					Scale = scaleVal,
					Player = playerIndex
				});

				if (mirrorMode != MirrorMode.None)
				{
					EditorGridSnapping.AddMirroredRequests(requests, spawnType, activePlaceId, spawnPos, rotY, scaleVal, playerIndex, mirrorMode, symmetryPivot, symmetryFolds);
				}

				placed = true;
				break;
			}

			if (!placed && requests.Count > 0)
			{
			}
		}

		return requests;
	}
}
