using System;
using System.Collections.Generic;

namespace Realm.MapGeneration;

public static partial class TerrainTutorialPlanner
{
	private const float FloodFillRegionHeightTolerance = 0.05f;
	private const int FloodFillRegionMinimumVertexCount = 64;
	private const int FloodFillRegionIrregularMinimumVertexCount = 100;
	private const int FloodFillRegionSearchIterations = 32;
	private const int FloodFillRegionDensityPercent = 80;
	private const float FloodFillRegionIrregularDensityThreshold = 0.7f;

	private class FloodFillHeightStroke
	{
		public int MinimumNodeX;
		public int MinimumNodeZ;
		public int Radius;
	}

	private class FloodFillHeightRegionPlan
	{
		public List<int> ComponentVertices = new();
		public List<int> FloodVertices = new();
		public List<FloodFillHeightStroke> Strokes = new();
		public int Swatch;
		public int HeightFillClicks;
		public bool HeightFillRaises = true;
		public float ClickGridX;
		public float ClickGridZ;
		public int EstimatedBlockActions;
	}

	private static void SearchAndApplyFloodFillHeightRegions(BuildContext context)
	{
		for (int iteration = 0; iteration < FloodFillRegionSearchIterations; iteration++)
		{
			FloodFillHeightRegionPlan? bestPlan = FindBestFloodFillHeightRegionPlan(context);
			if (bestPlan == null)
			{
				break;
			}

			ApplyFloodFillHeightRegionPlan(context, bestPlan);
		}
	}

	private static FloodFillHeightRegionPlan? FindBestFloodFillHeightRegionPlan(BuildContext context)
	{
		int width = context.Width;
		int depth = context.Depth;
		int stride = context.Stride;
		int vertexCount = context.VertexCount;
		var visited = new bool[vertexCount];
		var queue = new Queue<int>();
		var component = new List<int>();
		FloodFillHeightRegionPlan? bestPlan = null;
		int bestBenefit = int.MinValue;
		for (int seed = 0; seed < vertexCount; seed++)
		{
			if (visited[seed])
			{
				continue;
			}

			visited[seed] = true;
			float baseCurrentHeight = context.CurrentHeights[seed];
			float baseTargetHeight = context.TargetHeights[seed];
			float heightDelta = baseTargetHeight - baseCurrentHeight;
			int heightFillClicks = (int)MathF.Round(heightDelta);
			bool heightFillRaises = heightDelta > 0f;
			if (MathF.Abs(heightDelta) < 0.75f || heightFillClicks < 1 || MathF.Abs(heightDelta - heightFillClicks) > 0.26f)
			{
				continue;
			}

			if (!context.AllowHeightFill)
			{
				continue;
			}

			component.Clear();
			queue.Clear();
			queue.Enqueue(seed);
			int minimumX = int.MaxValue;
			int maximumX = int.MinValue;
			int minimumZ = int.MaxValue;
			int maximumZ = int.MinValue;
			while (queue.Count > 0)
			{
				int vertex = queue.Dequeue();
				component.Add(vertex);
				int vertexX = vertex % stride;
				int vertexZ = vertex / stride;
				minimumX = Math.Min(minimumX, vertexX);
				maximumX = Math.Max(maximumX, vertexX);
				minimumZ = Math.Min(minimumZ, vertexZ);
				maximumZ = Math.Max(maximumZ, vertexZ);
				for (int neighborDirection = 0; neighborDirection < 4; neighborDirection++)
				{
					int neighborX = vertexX + (neighborDirection == 0 ? -1 : neighborDirection == 1 ? 1 : 0);
					int neighborZ = vertexZ + (neighborDirection == 0 || neighborDirection == 1 ? 0 : (neighborDirection == 2 ? -1 : 1));
					if (neighborX < 0 || neighborX > width || neighborZ < 0 || neighborZ > depth)
					{
						continue;
					}

					int neighbor = neighborZ * stride + neighborX;
					if (visited[neighbor])
					{
						continue;
					}

					if (MathF.Abs(context.CurrentHeights[neighbor] - baseCurrentHeight) > FloodFillRegionHeightTolerance
					    || MathF.Abs(context.TargetHeights[neighbor] - baseTargetHeight) > FloodFillRegionHeightTolerance)
					{
						continue;
					}

					visited[neighbor] = true;
					queue.Enqueue(neighbor);
				}
			}

			if (component.Count < FloodFillRegionMinimumVertexCount)
			{
				continue;
			}

			int boundingWidth = maximumX - minimumX + 1;
			int boundingDepth = maximumZ - minimumZ + 1;
			bool exceedsCursorShape = boundingWidth > MaxBlockBrushSpan + 1 || boundingDepth > MaxBlockBrushSpan + 1;
			bool irregular = component.Count * 100 < boundingWidth * boundingDepth * FloodFillRegionDensityPercent;
			if (!exceedsCursorShape && !(irregular && component.Count >= FloodFillRegionIrregularMinimumVertexCount))
			{
				continue;
			}

			if (ContainsWaterInBounds(context, minimumX, minimumZ, maximumX, maximumZ))
			{
				continue;
			}

			int estimatedBlockActions = EstimateHeightBlockActionsForRegion(component.Count, boundingWidth, boundingDepth);
			FloodFillHeightRegionPlan? plan = TryBuildFloodFillHeightRegionPlan(
				context,
				component,
				heightFillClicks,
				heightFillRaises,
				minimumX,
				minimumZ,
				maximumX,
				maximumZ,
				estimatedBlockActions);
			if (plan == null)
			{
				continue;
			}

			int actionCount = plan.Strokes.Count + 1 + plan.HeightFillClicks;
			int benefit = plan.EstimatedBlockActions - actionCount;
			if (benefit < 0)
			{
				continue;
			}

			if (benefit > bestBenefit)
			{
				bestPlan = plan;
				bestBenefit = benefit;
			}
		}

		return bestPlan;
	}

	private static bool ContainsWaterInBounds(BuildContext context, int minimumX, int minimumZ, int maximumX, int maximumZ)
	{
		int width = context.Width;
		int depth = context.Depth;
		int minimumCellX = Math.Max(0, minimumX - 1);
		int maximumCellX = Math.Min(width - 1, maximumX);
		int minimumCellZ = Math.Max(0, minimumZ - 1);
		int maximumCellZ = Math.Min(depth - 1, maximumZ);
		for (int cellZ = minimumCellZ; cellZ <= maximumCellZ; cellZ++)
		{
			for (int cellX = minimumCellX; cellX <= maximumCellX; cellX++)
			{
				int cell = cellZ * width + cellX;
				if ((context.Target.WaterModes.Length > cell && context.Target.WaterModes[cell] > 0)
				    || (context.Start.WaterModes.Length > cell && context.Start.WaterModes[cell] > 0))
				{
					return true;
				}
			}
		}

		return false;
	}

	private static int EstimateHeightBlockActionsForRegion(int vertexCount, int boundingWidth, int boundingDepth)
	{
		int maximumBlockVertexCount = (MaxBlockBrushSpan + 1) * (MaxBlockBrushSpan + 1);
		int blockActions = Math.Max(1, (int)Math.Ceiling(vertexCount / (float)maximumBlockVertexCount));
		float density = vertexCount / (float)(boundingWidth * boundingDepth);
		if (density < FloodFillRegionIrregularDensityThreshold)
		{
			blockActions = (int)MathF.Ceiling(blockActions * 1.5f);
		}

		return blockActions;
	}

	private static FloodFillHeightRegionPlan? TryBuildFloodFillHeightRegionPlan(
		BuildContext context,
		List<int> component,
		int heightFillClicks,
		bool heightFillRaises,
		int minimumX,
		int minimumZ,
		int maximumX,
		int maximumZ,
		int estimatedBlockActions)
	{
		int width = context.Width;
		int depth = context.Depth;
		int stride = context.Stride;
		int vertexCount = context.VertexCount;
		var componentMask = new bool[vertexCount];
		for (int index = 0; index < component.Count; index++)
		{
			componentMask[component[index]] = true;
		}

		var targetSwatchCounts = new Dictionary<int, int>();
		for (int index = 0; index < component.Count; index++)
		{
			IncrementCount(targetSwatchCounts, context.TargetGround[component[index]]);
		}

		int targetSwatch = 0;
		int targetSwatchCount = -1;
		foreach (KeyValuePair<int, int> entry in targetSwatchCounts)
		{
			if (entry.Value > targetSwatchCount || (entry.Value == targetSwatchCount && entry.Key < targetSwatch))
			{
				targetSwatch = entry.Key;
				targetSwatchCount = entry.Value;
			}
		}

		var ringMask = new bool[vertexCount];
		var ringVertices = new List<int>();
		int interiorSwatch = -1;
		for (int index = 0; index < component.Count; index++)
		{
			int vertex = component[index];
			int vertexX = vertex % stride;
			int vertexZ = vertex / stride;
			bool isRing = false;
			for (int neighborDirection = 0; neighborDirection < 4; neighborDirection++)
			{
				int neighborX = vertexX + (neighborDirection == 0 ? -1 : neighborDirection == 1 ? 1 : 0);
				int neighborZ = vertexZ + (neighborDirection == 0 || neighborDirection == 1 ? 0 : (neighborDirection == 2 ? -1 : 1));
				if (neighborX < 0 || neighborX > width || neighborZ < 0 || neighborZ > depth)
				{
					continue;
				}

				int neighbor = neighborZ * stride + neighborX;
				if (!componentMask[neighbor])
				{
					isRing = true;
					if (context.CurrentGround[neighbor] == targetSwatch)
					{
						return null;
					}
				}
			}

			if (isRing)
			{
				ringMask[vertex] = true;
				ringVertices.Add(vertex);
				continue;
			}

			int currentSwatch = context.CurrentGround[vertex];
			if (interiorSwatch < 0)
			{
				interiorSwatch = currentSwatch;
			}
			else if (interiorSwatch != currentSwatch)
			{
				return null;
			}
		}

		if (ringVertices.Count == 0 || interiorSwatch < 0 || interiorSwatch == targetSwatch)
		{
			return null;
		}

		var strokes = new List<FloodFillHeightStroke>();
		var paintedMask = new bool[vertexCount];
		var remainingRingMask = (bool[])ringMask.Clone();
		int remainingRingCount = ringVertices.Count;
		int prefixStride = width + 2;
		int[] componentPrefix = BuildVertexMaskPrefix(componentMask, width, depth, stride);
		while (remainingRingCount > 0)
		{
			int[] ringPrefix = BuildVertexMaskPrefix(remainingRingMask, width, depth, stride);
			int bestStrokeX = -1;
			int bestStrokeZ = -1;
			int bestStrokeRadius = 0;
			int bestCoveredRing = 0;
			int maximumRadius = Math.Min(MaxBlockBrushSpan, Math.Min(maximumX - minimumX + 1, maximumZ - minimumZ + 1));
			for (int radius = maximumRadius; radius >= 1; radius--)
			{
				for (int candidateZ = minimumZ; candidateZ <= maximumZ - radius + 1; candidateZ++)
				{
					for (int candidateX = minimumX; candidateX <= maximumX - radius + 1; candidateX++)
					{
						if (QueryVertexMaskPrefix(componentPrefix, prefixStride, candidateX, candidateZ, radius) != radius * radius)
						{
							continue;
						}

						int coveredRing = QueryVertexMaskPrefix(ringPrefix, prefixStride, candidateX, candidateZ, radius);
						if (coveredRing <= 0)
						{
							continue;
						}

						if (coveredRing > bestCoveredRing
						    || (coveredRing == bestCoveredRing && bestStrokeRadius > 0 && radius < bestStrokeRadius))
						{
							bestCoveredRing = coveredRing;
							bestStrokeX = candidateX;
							bestStrokeZ = candidateZ;
							bestStrokeRadius = radius;
						}
					}
				}
			}

			if (bestStrokeX < 0)
			{
				return null;
			}

			strokes.Add(new FloodFillHeightStroke
			{
				MinimumNodeX = bestStrokeX,
				MinimumNodeZ = bestStrokeZ,
				Radius = bestStrokeRadius
			});
			for (int paintZ = bestStrokeZ; paintZ < bestStrokeZ + bestStrokeRadius; paintZ++)
			{
				for (int paintX = bestStrokeX; paintX < bestStrokeX + bestStrokeRadius; paintX++)
				{
					int vertex = paintZ * stride + paintX;
					paintedMask[vertex] = true;
					if (remainingRingMask[vertex])
					{
						remainingRingMask[vertex] = false;
						remainingRingCount--;
					}
				}
			}
		}

		var floodVertices = new List<int>();
		for (int index = 0; index < component.Count; index++)
		{
			int vertex = component[index];
			if (paintedMask[vertex])
			{
				continue;
			}

			if (context.CurrentGround[vertex] != interiorSwatch)
			{
				return null;
			}

			floodVertices.Add(vertex);
		}

		if (floodVertices.Count == 0)
		{
			return null;
		}

		var remainingInteriorMask = new bool[vertexCount];
		for (int index = 0; index < floodVertices.Count; index++)
		{
			remainingInteriorMask[floodVertices[index]] = true;
		}

		if (!IsSingleConnectedComponent(remainingInteriorMask, floodVertices[0], floodVertices.Count, width, depth, stride))
		{
			return null;
		}

		int clickVertex = floodVertices[0];
		int clickVertexX = clickVertex % stride;
		int clickVertexZ = clickVertex / stride;
		bool foundClick = TryFindFloodFillClickNode(context, PaintChannel.Ground, clickVertexX, clickVertexZ, out float clickGridX, out float clickGridZ);
		if (!foundClick)
		{
			for (int index = 1; index < floodVertices.Count; index++)
			{
				int candidateVertex = floodVertices[index];
				int candidateX = candidateVertex % stride;
				int candidateZ = candidateVertex / stride;
				if (TryFindFloodFillClickNode(context, PaintChannel.Ground, candidateX, candidateZ, out clickGridX, out clickGridZ))
				{
					clickVertex = candidateVertex;
					foundClick = true;
					break;
				}
			}
		}

		if (!foundClick)
		{
			return null;
		}

		return new FloodFillHeightRegionPlan
		{
			ComponentVertices = component,
			FloodVertices = floodVertices,
			Strokes = strokes,
			Swatch = targetSwatch,
			HeightFillClicks = heightFillClicks,
			HeightFillRaises = heightFillRaises,
			ClickGridX = clickGridX,
			ClickGridZ = clickGridZ,
			EstimatedBlockActions = estimatedBlockActions * 2
		};
	}

	private static int[] BuildVertexMaskPrefix(bool[] mask, int width, int depth, int stride)
	{
		int prefixStride = width + 2;
		var prefix = new int[(depth + 2) * prefixStride];
		for (int vertexZ = 0; vertexZ <= depth; vertexZ++)
		{
			int rowSum = 0;
			int previousRow = vertexZ * prefixStride;
			int currentRow = (vertexZ + 1) * prefixStride;
			int vertexRow = vertexZ * stride;
			for (int vertexX = 0; vertexX <= width; vertexX++)
			{
				if (mask[vertexRow + vertexX])
				{
					rowSum++;
				}

				prefix[currentRow + vertexX + 1] = prefix[previousRow + vertexX + 1] + rowSum;
			}
		}

		return prefix;
	}

	private static int QueryVertexMaskPrefix(int[] prefix, int prefixStride, int startX, int startZ, int sideLength)
	{
		int endX = startX + sideLength;
		int endZ = startZ + sideLength;
		return prefix[endZ * prefixStride + endX]
		       - prefix[startZ * prefixStride + endX]
		       - prefix[endZ * prefixStride + startX]
		       + prefix[startZ * prefixStride + startX];
	}

	private static bool IsSingleConnectedComponent(bool[] mask, int startVertex, int expectedCount, int width, int depth, int stride)
	{
		var visited = new bool[mask.Length];
		var queue = new Queue<int>();
		queue.Enqueue(startVertex);
		visited[startVertex] = true;
		int reachedCount = 0;
		while (queue.Count > 0)
		{
			int vertex = queue.Dequeue();
			reachedCount++;
			int vertexX = vertex % stride;
			int vertexZ = vertex / stride;
			for (int neighborDirection = 0; neighborDirection < 4; neighborDirection++)
			{
				int neighborX = vertexX + (neighborDirection == 0 ? -1 : neighborDirection == 1 ? 1 : 0);
				int neighborZ = vertexZ + (neighborDirection == 0 || neighborDirection == 1 ? 0 : (neighborDirection == 2 ? -1 : 1));
				if (neighborX < 0 || neighborX > width || neighborZ < 0 || neighborZ > depth)
				{
					continue;
				}

				int neighbor = neighborZ * stride + neighborX;
				if (!mask[neighbor] || visited[neighbor])
				{
					continue;
				}

				visited[neighbor] = true;
				queue.Enqueue(neighbor);
			}
		}

		return reachedCount == expectedCount;
	}

	private static void ApplyFloodFillHeightRegionPlan(BuildContext context, FloodFillHeightRegionPlan plan)
	{
		for (int index = 0; index < plan.Strokes.Count; index++)
		{
			FloodFillHeightStroke stroke = plan.Strokes[index];
			TerrainTutorialPatch? strokePatch = ApplyExactBlockPaintTool(
				context,
				PaintChannel.Ground,
				stroke.MinimumNodeX,
				stroke.MinimumNodeZ,
				stroke.Radius,
				plan.Swatch,
				out _);
			if (strokePatch != null && context.Replay.Events.Count > 0)
			{
				context.Replay.Events[context.Replay.Events.Count - 1].PseudoTool = MapPseudoToolCatalog.StampedHeightAdjustment;
			}
		}

		int stride = context.Stride;
		int floodMinimumX = int.MaxValue;
		int floodMinimumZ = int.MaxValue;
		int floodMaximumX = int.MinValue;
		int floodMaximumZ = int.MinValue;
		for (int index = 0; index < plan.FloodVertices.Count; index++)
		{
			int vertex = plan.FloodVertices[index];
			context.CurrentGround[vertex] = plan.Swatch;
			int vertexX = vertex % stride;
			int vertexZ = vertex / stride;
			floodMinimumX = Math.Min(floodMinimumX, vertexX);
			floodMinimumZ = Math.Min(floodMinimumZ, vertexZ);
			floodMaximumX = Math.Max(floodMaximumX, vertexX);
			floodMaximumZ = Math.Max(floodMaximumZ, vertexZ);
		}

		var floodPlan = new FloodFillPlan
		{
			Swatch = plan.Swatch,
			MinimumX = floodMinimumX,
			MinimumZ = floodMinimumZ,
			MaximumX = floodMaximumX,
			MaximumZ = floodMaximumZ,
			ClickGridX = plan.ClickGridX,
			ClickGridZ = plan.ClickGridZ,
			Vertices = plan.FloodVertices.ToArray()
		};
		EmitFloodFillPatch(context, PaintChannel.Ground, floodPlan);
		if (context.Replay.Events.Count > 0)
		{
			context.Replay.Events[context.Replay.Events.Count - 1].PseudoTool = MapPseudoToolCatalog.StampedHeightAdjustment;
		}

		int componentMinimumX = int.MaxValue;
		int componentMinimumZ = int.MaxValue;
		int componentMaximumX = int.MinValue;
		int componentMaximumZ = int.MinValue;
		for (int index = 0; index < plan.ComponentVertices.Count; index++)
		{
			int vertex = plan.ComponentVertices[index];
			int vertexX = vertex % stride;
			int vertexZ = vertex / stride;
			componentMinimumX = Math.Min(componentMinimumX, vertexX);
			componentMinimumZ = Math.Min(componentMinimumZ, vertexZ);
			componentMaximumX = Math.Max(componentMaximumX, vertexX);
			componentMaximumZ = Math.Max(componentMaximumZ, vertexZ);
		}

		float worldX = (plan.ClickGridX - context.Width * 0.5f) * QuadSize;
		float worldZ = (plan.ClickGridZ - context.Depth * 0.5f) * QuadSize;
		for (int click = 0; click < plan.HeightFillClicks; click++)
		{
			float worldY = SampleCurrentHeight(context, worldX, worldZ);
			float heightStep = plan.HeightFillRaises ? 1f : -1f;
			for (int index = 0; index < plan.ComponentVertices.Count; index++)
			{
				int vertex = plan.ComponentVertices[index];
				context.CurrentHeights[vertex] = Math.Clamp(
					context.CurrentHeights[vertex] + heightStep,
					TerrainMinimumHeight,
					TerrainMaximumHeight);
			}

			TerrainTutorialPatch patch = BuildNodePatch(
				context,
				componentMinimumX,
				componentMinimumZ,
				componentMaximumX,
				componentMaximumZ,
				includeHeights: true,
				includeGround: false,
				includeCliff: false);
			var edit = new PlannedEdit
			{
				Kind = EditKind.HeightFill,
				Tool = "HeightFill",
				ToolFamily = "HeightFill",
				BlockMode = false,
				BlockLevelHeight = 2f,
				BrushRadius = context.Timeline.Config.BrushRadius,
				BrushStrength = context.Timeline.Config.BrushStrength,
				Square = context.Timeline.Config.Square,
				HeightFillRaises = plan.HeightFillRaises,
				ExactHeight = context.Timeline.Config.ExactHeight,
				PseudoTool = MapPseudoToolCatalog.StampedHeightAdjustment,
				CellX = patch.CellX,
				CellZ = patch.CellZ,
				CellWidth = patch.CellWidth,
				CellDepth = patch.CellDepth,
				WorldX = worldX,
				WorldY = worldY,
				WorldZ = worldZ,
				Sequence = NextSequence(context)
			};
			EmitPatch(context, edit, patch);
			UpdateCursor(context.Cursor, edit);
		}
	}
}
