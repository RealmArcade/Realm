using System;
using System.Collections.Generic;

namespace Realm.MapGeneration;

public static partial class TerrainTutorialPlanner
{
	private struct CameraRotationDecision
	{
		public bool ShouldRotate;
		public bool BlockedByThrottle;
		public float TargetYaw;
		public double Seconds;
		public float PivotX;
		public float PivotY;
		public float PivotZ;
	}

	private enum PendingActionKind
	{
		Vertex,
		WaterCell,
		Prop
	}

	private struct PendingActionToken
	{
		public PendingActionKind Kind;
		public int Index;
	}

	private static readonly float[] CameraCandidateYaws = { 0f, 90f, 180f, 270f };

	private static void EmitCameraRotationEvent(BuildContext context, PlannedEdit edit, CameraRotationDecision rotation)
	{
		context.Replay.Events.Add(new TerrainTutorialEvent
		{
			Kind = "camera_rotate",
			Time = context.Timeline.Time,
			Tool = edit.Tool,
			ToolConfigHash = context.Timeline.Config.ComputeHashString(),
			SwatchIndex = -1,
			GroundSwatchIndex = -1,
			CliffSwatchIndex = -1,
			WaterProfileIndex = -1,
			PaintChannel = string.Empty,
			BrushRadius = edit.BrushRadius,
			WorldX = rotation.PivotX,
			WorldY = rotation.PivotY,
			WorldZ = rotation.PivotZ,
			CameraYaw = rotation.TargetYaw,
			CameraRotationDuration = (float)rotation.Seconds,
			CameraPivotX = rotation.PivotX,
			CameraPivotY = rotation.PivotY,
			CameraPivotZ = rotation.PivotZ
		});
	}

	private static CameraRotationDecision PlanCameraRotation(BuildContext context, in TimelineSimulation timeline, PlannedEdit edit)
	{
		var decision = new CameraRotationDecision
		{
			ShouldRotate = false,
			BlockedByThrottle = false,
			TargetYaw = timeline.CameraYaw
		};
		GetEditVisibilityCounts(context, edit, timeline.CameraYaw, out int totalCount, out int currentVisibleCount);
		if (totalCount <= 0 || currentVisibleCount * 2 >= totalCount)
		{
			return decision;
		}

		float normalizedCurrentYaw = NormalizeCameraYaw(timeline.CameraYaw);
		float bestYaw = normalizedCurrentYaw;
		float bestAngle = 0f;
		int bestVisibleCount = currentVisibleCount;
		bool bestMajorityVisible = false;
		bool foundCandidate = false;
		for (int candidateIndex = 0; candidateIndex < CameraCandidateYaws.Length; candidateIndex++)
		{
			float candidateYaw = CameraCandidateYaws[candidateIndex];
			float angle = CameraAngularDistance(normalizedCurrentYaw, candidateYaw);
			if (angle < 0.5f)
			{
				continue;
			}

			GetEditVisibilityCounts(context, edit, candidateYaw, out _, out int candidateVisibleCount);
			if (candidateVisibleCount <= currentVisibleCount)
			{
				continue;
			}

			bool majorityVisible = candidateVisibleCount * 2 > totalCount;
			bool better;
			if (!foundCandidate)
			{
				better = true;
			}
			else if (majorityVisible != bestMajorityVisible)
			{
				better = majorityVisible;
			}
			else if (majorityVisible)
			{
				better = angle < bestAngle - 0.01f
				         || (MathF.Abs(angle - bestAngle) <= 0.01f && candidateVisibleCount > bestVisibleCount);
			}
			else
			{
				better = candidateVisibleCount > bestVisibleCount
				         || (candidateVisibleCount == bestVisibleCount && angle < bestAngle - 0.01f);
			}

			if (!better)
			{
				continue;
			}

			foundCandidate = true;
			bestYaw = candidateYaw;
			bestAngle = angle;
			bestVisibleCount = candidateVisibleCount;
			bestMajorityVisible = majorityVisible;
		}

		if (!foundCandidate || MathF.Abs(CameraAngularDistance(normalizedCurrentYaw, bestYaw)) < 0.5f)
		{
			return decision;
		}

		bool throttled = !double.IsNegativeInfinity(timeline.LastCameraRotationWallTime)
		                 && timeline.WallTime - timeline.LastCameraRotationWallTime < CameraRotationThrottleSeconds;
		if (throttled && HasAnyVisiblePendingActionAtCurrentRotation(context, timeline, edit))
		{
			decision.BlockedByThrottle = true;
			return decision;
		}

		decision.ShouldRotate = true;
		decision.TargetYaw = bestYaw;
		decision.Seconds = Math.Max(CameraRotationMinimumSeconds, bestAngle / ReplayCameraRotationDegreesPerSecond);
		decision.PivotX = edit.WorldX;
		decision.PivotY = SampleCurrentHeight(context, edit.WorldX, edit.WorldZ);
		decision.PivotZ = edit.WorldZ;
		return decision;
	}

	private static void GetEditVisibilityCounts(
		BuildContext context,
		PlannedEdit edit,
		float yaw,
		out int totalCount,
		out int visibleCount)
	{
		int yawIndex = GetCameraYawIndex(yaw);
		if (edit.VisibilityTerrainVersion != context.TerrainGeometryVersion
		    || edit.VisibilityVisibleCounts == null
		    || edit.VisibilityTotalCounts == null)
		{
			edit.VisibilityTerrainVersion = context.TerrainGeometryVersion;
			edit.VisibilityVisibleCounts = new[] { -1, -1, -1, -1 };
			edit.VisibilityTotalCounts = new[] { -1, -1, -1, -1 };
		}

		if (edit.VisibilityTotalCounts[yawIndex] >= 0 && edit.VisibilityVisibleCounts[yawIndex] >= 0)
		{
			totalCount = edit.VisibilityTotalCounts[yawIndex];
			visibleCount = edit.VisibilityVisibleCounts[yawIndex];
			return;
		}

		var allVertices = new List<int>();
		CollectEditAffectedVertices(context, edit, allVertices);
		if (allVertices.Count == 0)
		{
			for (int index = 0; index < edit.VisibilityTotalCounts.Length; index++)
			{
				edit.VisibilityTotalCounts[index] = 0;
				edit.VisibilityVisibleCounts[index] = 0;
			}

			totalCount = 0;
			visibleCount = 0;
			return;
		}

		int sampleCount = Math.Min(allVertices.Count, CameraVisibilitySampleLimit);
		var sampledVertices = new int[sampleCount];
		for (int sampleIndex = 0; sampleIndex < sampleCount; sampleIndex++)
		{
			int sourceIndex = sampleCount == allVertices.Count
				? sampleIndex
				: (int)((long)sampleIndex * allVertices.Count / sampleCount);
			sampledVertices[sampleIndex] = allVertices[sourceIndex];
		}

		totalCount = sampleCount;
		visibleCount = CountVisibleVerticesFromCamera(context, edit, sampledVertices, yaw);
		edit.VisibilityTotalCounts[yawIndex] = totalCount;
		edit.VisibilityVisibleCounts[yawIndex] = visibleCount;
	}

	private static int CountVisibleVerticesFromCamera(
		BuildContext context,
		PlannedEdit edit,
		int[] vertices,
		float yaw)
	{
		float centerWorldX = edit.WorldX;
		float centerWorldZ = edit.WorldZ;
		float centerWorldY = SampleCurrentHeight(context, centerWorldX, centerWorldZ);
		float cameraHeight = ComputeCursorZoomHeight(context, edit.BrushRadius);
		float pitchRadians = CameraPitchDegrees * MathF.PI / 180f;
		float horizontalDistance = cameraHeight / MathF.Max(0.001f, MathF.Tan(pitchRadians));
		float yawRadians = yaw * MathF.PI / 180f;
		float eyeX = centerWorldX + MathF.Sin(yawRadians) * horizontalDistance;
		float eyeY = centerWorldY + cameraHeight;
		float eyeZ = centerWorldZ + MathF.Cos(yawRadians) * horizontalDistance;
		int visibleCount = 0;
		for (int index = 0; index < vertices.Length; index++)
		{
			int vertex = vertices[index];
			int vertexX = vertex % context.Stride;
			int vertexZ = vertex / context.Stride;
			float worldX = (vertexX - context.Width * 0.5f) * QuadSize;
			float worldZ = (vertexZ - context.Depth * 0.5f) * QuadSize;
			float worldY = context.CurrentHeights[vertex] + 0.05f;
			if (IsWorldPointVisibleFromCamera(context, eyeX, eyeY, eyeZ, worldX, worldY, worldZ))
			{
				visibleCount++;
			}
		}

		return visibleCount;
	}

	private static bool IsWorldPointVisibleFromCamera(
		BuildContext context,
		float eyeX,
		float eyeY,
		float eyeZ,
		float targetX,
		float targetY,
		float targetZ)
	{
		float deltaX = targetX - eyeX;
		float deltaY = targetY - eyeY;
		float deltaZ = targetZ - eyeZ;
		float distance = MathF.Sqrt(deltaX * deltaX + deltaY * deltaY + deltaZ * deltaZ);
		if (distance < 0.01f)
		{
			return true;
		}

		float step = MathF.Max(CameraRaycastMaximumStepWorld, distance / CameraRaycastMaximumSteps);
		float endDistance = distance - 0.35f;
		for (float sampleDistance = step; sampleDistance < endDistance; sampleDistance += step)
		{
			float fraction = sampleDistance / distance;
			float sampleX = eyeX + deltaX * fraction;
			float sampleY = eyeY + deltaY * fraction;
			float sampleZ = eyeZ + deltaZ * fraction;
			if (TrySampleTerrainHeight(context, sampleX, sampleZ, out float terrainHeight)
			    && terrainHeight > sampleY + 0.05f)
			{
				return false;
			}

			if (IsRayBlockedByCurrentProps(context, sampleX, sampleY, sampleZ))
			{
				return false;
			}
		}

		return true;
	}

	private static bool IsRayBlockedByCurrentProps(BuildContext context, float worldX, float worldY, float worldZ)
	{
		for (int index = 0; index < context.CurrentProps.Count; index++)
		{
			MapPlacedProp prop = context.CurrentProps[index];
			float scale = MathF.Max(0.5f, prop.Scale);
			float radius = 1.5f * scale;
			float deltaX = worldX - prop.X;
			float deltaZ = worldZ - prop.Z;
			if (deltaX * deltaX + deltaZ * deltaZ > radius * radius)
			{
				continue;
			}

			float topHeight = prop.Y + 4f * scale;
			if (worldY >= prop.Y - 0.5f && worldY <= topHeight)
			{
				return true;
			}
		}

		return false;
	}

	private static bool TrySampleTerrainHeight(BuildContext context, float worldX, float worldZ, out float height)
	{
		height = 0f;
		float gridX = worldX / QuadSize + context.Width * 0.5f;
		float gridZ = worldZ / QuadSize + context.Depth * 0.5f;
		if (gridX < 0f || gridZ < 0f || gridX > context.Width || gridZ > context.Depth)
		{
			return false;
		}

		int baseX = Math.Min((int)MathF.Floor(gridX), context.Width - 1);
		int baseZ = Math.Min((int)MathF.Floor(gridZ), context.Depth - 1);
		float fractionX = gridX - baseX;
		float fractionZ = gridZ - baseZ;
		int vertex = baseZ * context.Stride + baseX;
		float northWest = context.CurrentHeights[vertex];
		float northEast = context.CurrentHeights[vertex + 1];
		float southWest = context.CurrentHeights[vertex + context.Stride];
		float southEast = context.CurrentHeights[vertex + context.Stride + 1];
		float north = northWest + (northEast - northWest) * fractionX;
		float south = southWest + (southEast - southWest) * fractionX;
		height = north + (south - north) * fractionZ;
		return true;
	}

	private static void CollectEditAffectedVertices(BuildContext context, PlannedEdit edit, List<int> vertices)
	{
		vertices.Clear();
		bool textureTool = edit.Tool == "PaintTexture" || edit.Tool == "FloodFill";
		PaintChannel visibilityChannel = edit.Channel;
		if (edit.AffectedVertices != null && edit.AffectedVertices.Length > 0)
		{
			for (int index = 0; index < edit.AffectedVertices.Length; index++)
			{
				int vertex = edit.AffectedVertices[index];
				if (vertex < 0 || vertex >= context.VertexCount)
				{
					continue;
				}

				if (textureTool && !context.IsTextureVertexVisible(visibilityChannel, vertex))
				{
					continue;
				}

				vertices.Add(vertex);
			}

			return;
		}

		if (edit.CellWidth > 0 && edit.CellDepth > 0)
		{
			int minimumX = Math.Max(0, edit.CellX);
			int maximumX = Math.Min(context.Width, edit.CellX + edit.CellWidth);
			int minimumZ = Math.Max(0, edit.CellZ);
			int maximumZ = Math.Min(context.Depth, edit.CellZ + edit.CellDepth);
			for (int vertexZ = minimumZ; vertexZ <= maximumZ; vertexZ++)
			{
				int row = vertexZ * context.Stride;
				for (int vertexX = minimumX; vertexX <= maximumX; vertexX++)
				{
					int vertex = row + vertexX;
					if (textureTool && !context.IsTextureVertexVisible(visibilityChannel, vertex))
					{
						continue;
					}

					vertices.Add(vertex);
				}
			}

			return;
		}

		float reach = MathF.Max(2f, edit.BrushRadius);
		float minimumWorldX = edit.WorldX - reach;
		float maximumWorldX = edit.WorldX + reach;
		float minimumWorldZ = edit.WorldZ - reach;
		float maximumWorldZ = edit.WorldZ + reach;
		int nodeMinimumX = Math.Clamp((int)MathF.Floor(minimumWorldX / QuadSize + context.Width * 0.5f), 0, context.Width);
		int nodeMaximumX = Math.Clamp((int)MathF.Ceiling(maximumWorldX / QuadSize + context.Width * 0.5f), 0, context.Width);
		int nodeMinimumZ = Math.Clamp((int)MathF.Floor(minimumWorldZ / QuadSize + context.Depth * 0.5f), 0, context.Depth);
		int nodeMaximumZ = Math.Clamp((int)MathF.Ceiling(maximumWorldZ / QuadSize + context.Depth * 0.5f), 0, context.Depth);
		for (int vertexZ = nodeMinimumZ; vertexZ <= nodeMaximumZ; vertexZ++)
		{
			float nodeWorldZ = (vertexZ - context.Depth * 0.5f) * QuadSize;
			int row = vertexZ * context.Stride;
			for (int vertexX = nodeMinimumX; vertexX <= nodeMaximumX; vertexX++)
			{
				float nodeWorldX = (vertexX - context.Width * 0.5f) * QuadSize;
				float deltaX = nodeWorldX - edit.WorldX;
				float deltaZ = nodeWorldZ - edit.WorldZ;
				bool inside = edit.Square
					? MathF.Abs(deltaX) <= reach && MathF.Abs(deltaZ) <= reach
					: deltaX * deltaX + deltaZ * deltaZ <= reach * reach;
				if (!inside)
				{
					continue;
				}

				int vertex = row + vertexX;
				if (textureTool && !context.IsTextureVertexVisible(visibilityChannel, vertex))
				{
					continue;
				}

				vertices.Add(vertex);
			}
		}
	}

	private static bool HasAnyVisiblePendingActionAtCurrentRotation(
		BuildContext context,
		in TimelineSimulation timeline,
		PlannedEdit currentEdit)
	{
		float yaw = NormalizeCameraYaw(timeline.CameraYaw);
		float brushRadius = timeline.Config.BrushRadius;
		var excludedVertices = new HashSet<int>();
		var editVertices = new List<int>();
		CollectEditAffectedVertices(context, currentEdit, editVertices);
		for (int index = 0; index < editVertices.Count; index++)
		{
			excludedVertices.Add(editVertices[index]);
		}

		HashSet<int>? excludedCells = null;
		if (currentEdit.Kind == EditKind.Water && currentEdit.AffectedCells != null)
		{
			excludedCells = new HashSet<int>();
			for (int index = 0; index < currentEdit.AffectedCells.Length; index++)
			{
				excludedCells.Add(currentEdit.AffectedCells[index]);
			}
		}

		for (int index = context.PendingVisibleWitnesses.Count - 1; index >= 0; index--)
		{
			PendingActionToken witness = context.PendingVisibleWitnesses[index];
			if (IsPendingActionExcluded(context, currentEdit, witness, excludedVertices, excludedCells))
			{
				continue;
			}

			if (!IsPendingActionStillVisible(context, witness, yaw, brushRadius))
			{
				context.PendingVisibleWitnesses.RemoveAt(index);
				continue;
			}

			return true;
		}

		for (int vertex = 0; vertex < context.VertexCount; vertex++)
		{
			if (excludedVertices.Contains(vertex) || !IsPendingVertexMismatch(context, vertex))
			{
				continue;
			}

			if (IsVertexVisibleAsActionLocation(context, vertex, yaw, brushRadius))
			{
				context.PendingVisibleWitnesses.Add(new PendingActionToken { Kind = PendingActionKind.Vertex, Index = vertex });
				return true;
			}
		}

		int cellCount = context.Width * context.Depth;
		for (int cell = 0; cell < cellCount; cell++)
		{
			if (excludedCells != null && excludedCells.Contains(cell))
			{
				continue;
			}

			if (!IsPendingWaterCellMismatch(context, cell))
			{
				continue;
			}

			int cellX = cell % context.Width;
			int cellZ = cell / context.Width;
			float worldX = (cellX + 0.5f - context.Width * 0.5f) * QuadSize;
			float worldZ = (cellZ + 0.5f - context.Depth * 0.5f) * QuadSize;
			float worldY = SampleCurrentHeight(context, worldX, worldZ) + 0.05f;
			if (IsWorldPointVisibleFromCameraAtLocation(context, worldX, worldY, worldZ, yaw, brushRadius))
			{
				context.PendingVisibleWitnesses.Add(new PendingActionToken { Kind = PendingActionKind.WaterCell, Index = cell });
				return true;
			}
		}

		for (int propIndex = 0; propIndex < context.Target.Props.Count; propIndex++)
		{
			MapPlacedProp targetProp = context.Target.Props[propIndex];
			if (IsPropAlreadyPlaced(context, targetProp))
			{
				continue;
			}

			if (currentEdit.Kind == EditKind.Prop && currentEdit.Prop != null && PropMatchesTarget(targetProp, currentEdit.Prop))
			{
				continue;
			}

			if (IsWorldPointVisibleFromCameraAtLocation(context, targetProp.X, targetProp.Y + 0.5f, targetProp.Z, yaw, brushRadius))
			{
				context.PendingVisibleWitnesses.Add(new PendingActionToken { Kind = PendingActionKind.Prop, Index = propIndex });
				return true;
			}
		}

		return false;
	}

	private static bool IsPendingActionExcluded(
		BuildContext context,
		PlannedEdit currentEdit,
		PendingActionToken token,
		HashSet<int> excludedVertices,
		HashSet<int>? excludedCells)
	{
		if (token.Kind == PendingActionKind.Vertex)
		{
			return excludedVertices.Contains(token.Index);
		}

		if (token.Kind == PendingActionKind.WaterCell)
		{
			return excludedCells != null && excludedCells.Contains(token.Index);
		}

		if (token.Kind == PendingActionKind.Prop)
		{
			if (token.Index < 0 || token.Index >= context.Target.Props.Count)
			{
				return false;
			}

			MapPlacedProp targetProp = context.Target.Props[token.Index];
			return currentEdit.Kind == EditKind.Prop && currentEdit.Prop != null && PropMatchesTarget(targetProp, currentEdit.Prop);
		}

		return false;
	}

	private static bool IsPendingActionStillVisible(
		BuildContext context,
		PendingActionToken token,
		float yaw,
		float brushRadius)
	{
		if (token.Kind == PendingActionKind.Vertex)
		{
			if (token.Index < 0 || token.Index >= context.VertexCount || !IsPendingVertexMismatch(context, token.Index))
			{
				return false;
			}

			return IsVertexVisibleAsActionLocation(context, token.Index, yaw, brushRadius);
		}

		if (token.Kind == PendingActionKind.WaterCell)
		{
			if (!IsPendingWaterCellMismatch(context, token.Index))
			{
				return false;
			}

			int cellX = token.Index % context.Width;
			int cellZ = token.Index / context.Width;
			float worldX = (cellX + 0.5f - context.Width * 0.5f) * QuadSize;
			float worldZ = (cellZ + 0.5f - context.Depth * 0.5f) * QuadSize;
			float worldY = SampleCurrentHeight(context, worldX, worldZ) + 0.05f;
			return IsWorldPointVisibleFromCameraAtLocation(context, worldX, worldY, worldZ, yaw, brushRadius);
		}

		if (token.Index < 0 || token.Index >= context.Target.Props.Count)
		{
			return false;
		}

		MapPlacedProp targetProp = context.Target.Props[token.Index];
		if (IsPropAlreadyPlaced(context, targetProp))
		{
			return false;
		}

		return IsWorldPointVisibleFromCameraAtLocation(context, targetProp.X, targetProp.Y + 0.5f, targetProp.Z, yaw, brushRadius);
	}

	private static bool IsPendingVertexMismatch(BuildContext context, int vertex)
	{
		bool heightMismatch = MathF.Abs(context.TargetHeights[vertex] - context.CurrentHeights[vertex]) > 0.25f;
		bool groundMismatch = context.IsTextureVertexVisible(PaintChannel.Ground, vertex)
		                      && context.CurrentGround[vertex] != context.TargetGround[vertex];
		bool cliffMismatch = context.IsTextureVertexVisible(PaintChannel.Cliff, vertex)
		                     && context.CurrentCliff[vertex] != context.TargetCliff[vertex];
		return heightMismatch || groundMismatch || cliffMismatch;
	}

	private static bool IsPendingWaterCellMismatch(BuildContext context, int cell)
	{
		if (cell < 0 || cell >= context.Width * context.Depth)
		{
			return false;
		}

		bool targetWater = context.TargetWaterModes.Length > cell && context.TargetWaterModes[cell] > 0;
		bool currentWater = context.CurrentWaterModes.Length > cell && context.CurrentWaterModes[cell] > 0;
		if (!targetWater && !currentWater)
		{
			return false;
		}

		float targetField = context.TargetWaterFields.Length > cell ? context.TargetWaterFields[cell] : 0f;
		float currentField = context.CurrentWaterFields.Length > cell ? context.CurrentWaterFields[cell] : 0f;
		return targetWater != currentWater || MathF.Abs(targetField - currentField) > 0.06f;
	}

	private static bool IsPropAlreadyPlaced(BuildContext context, MapPlacedProp targetProp)
	{
		for (int currentIndex = 0; currentIndex < context.CurrentProps.Count; currentIndex++)
		{
			if (PropMatchesPlacement(context.CurrentProps[currentIndex], targetProp))
			{
				return true;
			}
		}

		return false;
	}

	private static bool PropMatchesPlacement(MapPlacedProp currentProp, MapPlacedProp targetProp)
	{
		return string.Equals(currentProp.TemplateId, targetProp.TemplateId, StringComparison.OrdinalIgnoreCase)
		       && MathF.Abs(currentProp.X - targetProp.X) <= 0.05f
		       && MathF.Abs(currentProp.Y - targetProp.Y) <= 0.05f
		       && MathF.Abs(currentProp.Z - targetProp.Z) <= 0.05f;
	}

	private static bool PropMatchesTarget(MapPlacedProp targetProp, TerrainTutorialPropPlacement prop)
	{
		return string.Equals(prop.TemplateId, targetProp.TemplateId, StringComparison.OrdinalIgnoreCase)
		       && MathF.Abs(prop.X - targetProp.X) <= 0.05f
		       && MathF.Abs(prop.Y - targetProp.Y) <= 0.05f
		       && MathF.Abs(prop.Z - targetProp.Z) <= 0.05f;
	}

	private static bool IsVertexVisibleAsActionLocation(
		BuildContext context,
		int vertex,
		float yaw,
		float brushRadius)
	{
		int vertexX = vertex % context.Stride;
		int vertexZ = vertex / context.Stride;
		float worldX = (vertexX - context.Width * 0.5f) * QuadSize;
		float worldZ = (vertexZ - context.Depth * 0.5f) * QuadSize;
		float worldY = context.CurrentHeights[vertex] + 0.05f;
		return IsWorldPointVisibleFromCameraAtLocation(context, worldX, worldY, worldZ, yaw, brushRadius);
	}

	private static bool IsWorldPointVisibleFromCameraAtLocation(
		BuildContext context,
		float worldX,
		float worldY,
		float worldZ,
		float yaw,
		float brushRadius)
	{
		float cameraHeight = ComputeCursorZoomHeight(context, brushRadius);
		float pitchRadians = CameraPitchDegrees * MathF.PI / 180f;
		float horizontalDistance = cameraHeight / MathF.Max(0.001f, MathF.Tan(pitchRadians));
		float yawRadians = yaw * MathF.PI / 180f;
		float baseY = SampleCurrentHeight(context, worldX, worldZ);
		float eyeX = worldX + MathF.Sin(yawRadians) * horizontalDistance;
		float eyeY = baseY + cameraHeight;
		float eyeZ = worldZ + MathF.Cos(yawRadians) * horizontalDistance;
		return IsWorldPointVisibleFromCamera(context, eyeX, eyeY, eyeZ, worldX, worldY, worldZ);
	}

	private static int GetCameraYawIndex(float yaw)
	{
		int index = (int)MathF.Round(NormalizeCameraYaw(yaw) / 90f);
		return ((index % 4) + 4) % 4;
	}

	private static float NormalizeCameraYaw(float yaw)
	{
		float normalized = yaw % 360f;
		return normalized < 0f ? normalized + 360f : normalized;
	}

	private static float CameraAngularDistance(float firstYaw, float secondYaw)
	{
		float difference = MathF.Abs(NormalizeCameraYaw(firstYaw) - NormalizeCameraYaw(secondYaw));
		return difference > 180f ? 360f - difference : difference;
	}
}
