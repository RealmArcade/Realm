using System;
using System.Collections.Generic;

namespace Realm.MapGeneration;

public static partial class TerrainTutorialPlanner
{
	private const float CompositeHeightTolerance = 0.35f;
	private const int CompositeSearchIterations = 16;

	private class TextureBorderFloodClick
	{
		public float GridX;
		public float GridZ;
		public List<int> Vertices = new();
	}

	private class TextureBorderFloodPlan
	{
		public PaintChannel Channel;
		public int Swatch;
		public int InteriorSwatch;
		public List<FloodFillHeightStroke> Strokes = new();
		public List<TextureBorderFloodClick> Clicks = new();
		public int EstimatedBlockActions;
	}

	private static void SearchAndApplyPathingFloodStamps(BuildContext context)
	{
		int width = context.Width;
		int depth = context.Depth;
		int stride = context.Stride;
		int cellCount = width * depth;
		for (int iteration = 0; iteration < 32; iteration++)
		{
			int bestSeed = -1;
			int bestMask = 0;
			bool bestAdd = true;
			int bestFixedCount = 0;
			List<int>? bestCells = null;
			var visitedSeeds = new bool[cellCount];
			for (int seed = 0; seed < cellCount; seed++)
			{
				if (visitedSeeds[seed] || context.CurrentPathing[seed] == context.TargetPathing[seed])
				{
					continue;
				}

				int seedX = seed % width;
				int seedZ = seed / width;
				float seedHeight = GetCellCenterHeight(context.CurrentHeights, stride, width, seedX, seedZ);
				byte seedWaterMode = context.CurrentWaterModes[seed];
				int dominant = context.CurrentGround[seedZ * stride + seedX];
				var component = new List<int>();
				var queue = new Queue<int>();
				var componentVisited = new bool[cellCount];
				queue.Enqueue(seed);
				componentVisited[seed] = true;
				while (queue.Count > 0)
				{
					int cell = queue.Dequeue();
					component.Add(cell);
					int cellX = cell % width;
					int cellZ = cell / width;
					for (int direction = 0; direction < 4; direction++)
					{
						int nextX = cellX + (direction == 0 ? -1 : direction == 1 ? 1 : 0);
						int nextZ = cellZ + (direction == 0 || direction == 1 ? 0 : direction == 2 ? -1 : 1);
						if (nextX < 0 || nextZ < 0 || nextX >= width || nextZ >= depth)
						{
							continue;
						}

						int next = nextZ * width + nextX;
						if (componentVisited[next])
						{
							continue;
						}

						if (context.CurrentGround[nextZ * stride + nextX] != dominant
						    || context.CurrentWaterModes[next] != seedWaterMode)
						{
							continue;
						}

						float nextHeight = GetCellCenterHeight(context.CurrentHeights, stride, width, nextX, nextZ);
						if (MathF.Abs(nextHeight - seedHeight) >= 3.0f)
						{
							continue;
						}

						componentVisited[next] = true;
						queue.Enqueue(next);
					}
				}

				for (int cellIndex = 0; cellIndex < component.Count; cellIndex++)
				{
					visitedSeeds[component[cellIndex]] = true;
				}

				int addMask = context.TargetPathing[seed] & ~context.CurrentPathing[seed];
				int removeMask = context.CurrentPathing[seed] & ~context.TargetPathing[seed];
				if (addMask != 0)
				{
					int fixedCount = 0;
					bool valid = true;
					for (int index = 0; index < component.Count; index++)
					{
						int cell = component[index];
						int before = context.CurrentPathing[cell];
						int after = before | addMask;
						if (after != context.TargetPathing[cell])
						{
							valid = false;
							break;
						}

						if (after != before)
						{
							fixedCount++;
						}
					}

					if (valid && fixedCount > bestFixedCount && fixedCount >= 8)
					{
						bestSeed = seed;
						bestMask = addMask;
						bestAdd = true;
						bestFixedCount = fixedCount;
						bestCells = new List<int>(component);
					}
				}

				if (removeMask != 0)
				{
					int fixedCount = 0;
					bool valid = true;
					for (int index = 0; index < component.Count; index++)
					{
						int cell = component[index];
						int before = context.CurrentPathing[cell];
						int after = before & ~removeMask;
						if (after != context.TargetPathing[cell])
						{
							valid = false;
							break;
						}

						if (after != before)
						{
							fixedCount++;
						}
					}

					if (valid && fixedCount > bestFixedCount && fixedCount >= 8)
					{
						bestSeed = seed;
						bestMask = removeMask;
						bestAdd = false;
						bestFixedCount = fixedCount;
						bestCells = new List<int>(component);
					}
				}
			}

			if (bestSeed < 0 || bestCells == null)
			{
				break;
			}

			int seedCellX = bestSeed % width;
			int seedCellZ = bestSeed / width;
			int minimumCellX = int.MaxValue;
			int minimumCellZ = int.MaxValue;
			int maximumCellX = int.MinValue;
			int maximumCellZ = int.MinValue;
			for (int index = 0; index < bestCells.Count; index++)
			{
				int cell = bestCells[index];
				int cellX = cell % width;
				int cellZ = cell / width;
				minimumCellX = Math.Min(minimumCellX, cellX);
				minimumCellZ = Math.Min(minimumCellZ, cellZ);
				maximumCellX = Math.Max(maximumCellX, cellX);
				maximumCellZ = Math.Max(maximumCellZ, cellZ);
				context.CurrentPathing[cell] = (byte)(bestAdd
					? context.CurrentPathing[cell] | bestMask
					: context.CurrentPathing[cell] & ~bestMask);
			}

			TerrainTutorialPatch patch = BuildNodePatch(
				context,
				minimumCellX,
				minimumCellZ,
				maximumCellX + 1,
				maximumCellZ + 1,
				includeHeights: false,
				includeGround: false,
				includeCliff: false,
				includePathing: true);
			float worldX = (seedCellX + 0.5f - width * 0.5f) * QuadSize;
			float worldZ = (seedCellZ + 0.5f - depth * 0.5f) * QuadSize;
			float worldY = SampleCurrentHeight(context, worldX, worldZ);
			var edit = new PlannedEdit
			{
				Kind = EditKind.Pathing,
				Tool = "FloodFillPathing",
				ToolFamily = "FloodFillPathing",
				BlockMode = false,
				BlockLevelHeight = 2f,
				BrushRadius = context.Timeline.Config.BrushRadius,
				BrushStrength = context.Timeline.Config.BrushStrength,
				Square = context.Timeline.Config.Square,
				ExactHeight = context.Timeline.Config.ExactHeight,
				HeightFillRaises = context.Timeline.Config.HeightFillRaises,
				SwatchIndex = -1,
				GroundSwatchIndex = -1,
				CliffSwatchIndex = -1,
				WorldX = worldX,
				WorldY = worldY,
				WorldZ = worldZ,
				Sequence = NextSequence(context),
				PseudoTool = MapPseudoToolCatalog.PathingFloodStamp
			};
			EmitRawEvent(context, new TerrainTutorialEvent
			{
				Kind = "patch",
				Tool = "FloodFillPathing",
				PseudoTool = MapPseudoToolCatalog.PathingFloodStamp,
				SwatchIndex = -1,
				GroundSwatchIndex = -1,
				CliffSwatchIndex = -1,
				WaterProfileIndex = -1,
				PaintChannel = string.Empty,
				BlockMode = false,
				BlockLevelHeight = 2f,
				BrushRadius = edit.BrushRadius,
				BrushStrength = edit.BrushStrength,
				Square = edit.Square,
				ExactHeight = edit.ExactHeight,
				HeightFillRaises = edit.HeightFillRaises,
				WorldX = worldX,
				WorldY = worldY,
				WorldZ = worldZ,
				PathingMask = bestMask,
				PathingAdd = bestAdd,
				Patch = patch
			}, edit);
			UpdateCursor(context.Cursor, edit);
		}
	}

	private static float GetCellCenterHeight(float[] heights, int stride, int width, int cellX, int cellZ)
	{
		int vertex = cellZ * stride + cellX;
		return (heights[vertex] + heights[vertex + 1] + heights[vertex + stride + 1] + heights[vertex + stride]) * 0.25f;
	}

	private static void SearchAndApplyTextureBorderFloodStamps(BuildContext context)
	{
		if (!context.AllowPaintTexture || !context.AllowFloodFillTexture)
		{
			return;
		}

		for (int iteration = 0; iteration < 16; iteration++)
		{
			TextureBorderFloodPlan? groundPlan = FindBestTextureBorderFloodPlan(context, PaintChannel.Ground);
			TextureBorderFloodPlan? cliffPlan = FindBestTextureBorderFloodPlan(context, PaintChannel.Cliff);
			TextureBorderFloodPlan? best = null;
			int bestBenefit = int.MinValue;
			if (groundPlan != null)
			{
				int benefit = groundPlan.EstimatedBlockActions - (groundPlan.Strokes.Count + groundPlan.Clicks.Count);
				if (benefit >= 0 && benefit > bestBenefit)
				{
					best = groundPlan;
					bestBenefit = benefit;
				}
			}

			if (cliffPlan != null)
			{
				int benefit = cliffPlan.EstimatedBlockActions - (cliffPlan.Strokes.Count + cliffPlan.Clicks.Count);
				if (benefit >= 0 && benefit > bestBenefit)
				{
					best = cliffPlan;
					bestBenefit = benefit;
				}
			}

			if (best == null)
			{
				break;
			}

			ApplyTextureBorderFloodPlan(context, best);
		}
	}

	private static TextureBorderFloodPlan? FindBestTextureBorderFloodPlan(BuildContext context, PaintChannel channel)
	{
		if (context.ChannelTargetIsUniform(channel))
		{
			return null;
		}

		int width = context.Width;
		int depth = context.Depth;
		int stride = context.Stride;
		int vertexCount = context.VertexCount;
		int[] currentMaterials = channel == PaintChannel.Ground ? context.CurrentGround : context.CurrentCliff;
		int[] targetMaterials = channel == PaintChannel.Ground ? context.TargetGround : context.TargetCliff;
		var visited = new bool[vertexCount];
		var queue = new Queue<int>();
		var component = new List<int>();
		TextureBorderFloodPlan? bestPlan = null;
		int bestBenefit = int.MinValue;
		for (int seed = 0; seed < vertexCount; seed++)
		{
			if (visited[seed])
			{
				continue;
			}

			int targetSwatch = targetMaterials[seed];
			int interiorSwatch = currentMaterials[seed];
			visited[seed] = true;
			if (!context.IsTextureVertexVisible(channel, seed) || targetSwatch == interiorSwatch)
			{
				continue;
			}

			component.Clear();
			queue.Clear();
			queue.Enqueue(seed);
			int minimumX = int.MaxValue;
			int minimumZ = int.MaxValue;
			int maximumX = int.MinValue;
			int maximumZ = int.MinValue;
			bool validComponent = true;
			while (queue.Count > 0)
			{
				int vertex = queue.Dequeue();
				component.Add(vertex);
				if (targetMaterials[vertex] != targetSwatch || currentMaterials[vertex] != interiorSwatch)
				{
					validComponent = false;
					break;
				}

				int vertexX = vertex % stride;
				int vertexZ = vertex / stride;
				minimumX = Math.Min(minimumX, vertexX);
				minimumZ = Math.Min(minimumZ, vertexZ);
				maximumX = Math.Max(maximumX, vertexX);
				maximumZ = Math.Max(maximumZ, vertexZ);
				for (int direction = 0; direction < 4; direction++)
				{
					int neighborX = vertexX + (direction == 0 ? -1 : direction == 1 ? 1 : 0);
					int neighborZ = vertexZ + (direction == 0 || direction == 1 ? 0 : direction == 2 ? -1 : 1);
					if (neighborX < 0 || neighborX > width || neighborZ < 0 || neighborZ > depth)
					{
						continue;
					}

					int neighbor = neighborZ * stride + neighborX;
					if (visited[neighbor])
					{
						continue;
					}

					if (targetMaterials[neighbor] != targetSwatch || currentMaterials[neighbor] != interiorSwatch)
					{
						continue;
					}

					visited[neighbor] = true;
					queue.Enqueue(neighbor);
				}
			}

			if (!validComponent || component.Count < 25)
			{
				continue;
			}

			int boundingWidth = maximumX - minimumX + 1;
			int boundingDepth = maximumZ - minimumZ + 1;
			bool irregular = component.Count * 100 < boundingWidth * boundingDepth * 70;
			if (!irregular && boundingWidth <= 4 && boundingDepth <= 4)
			{
				continue;
			}

			TextureBorderFloodPlan? plan = BuildTextureBorderFloodPlan(
				context,
				channel,
				targetMaterials,
				currentMaterials,
				component,
				targetSwatch,
				interiorSwatch,
				minimumX,
				minimumZ,
				maximumX,
				maximumZ);
			if (plan == null)
			{
				continue;
			}

			int actions = plan.Strokes.Count + plan.Clicks.Count;
			int benefit = plan.EstimatedBlockActions - actions;
			if (benefit >= 0 && benefit > bestBenefit)
			{
				bestBenefit = benefit;
				bestPlan = plan;
			}
		}

		return bestPlan;
	}

	private static TextureBorderFloodPlan? BuildTextureBorderFloodPlan(
		BuildContext context,
		PaintChannel channel,
		int[] targetMaterials,
		int[] currentMaterials,
		List<int> component,
		int targetSwatch,
		int interiorSwatch,
		int minimumX,
		int minimumZ,
		int maximumX,
		int maximumZ)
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

		var ringMask = new bool[vertexCount];
		var ringVertices = new List<int>();
		for (int index = 0; index < component.Count; index++)
		{
			int vertex = component[index];
			int vertexX = vertex % stride;
			int vertexZ = vertex / stride;
			bool isRing = false;
			for (int direction = 0; direction < 4; direction++)
			{
				int neighborX = vertexX + (direction == 0 ? -1 : direction == 1 ? 1 : 0);
				int neighborZ = vertexZ + (direction == 0 || direction == 1 ? 0 : direction == 2 ? -1 : 1);
				if (neighborX < 0 || neighborX > width || neighborZ < 0 || neighborZ > depth)
				{
					continue;
				}

				if (!componentMask[neighborZ * stride + neighborX])
				{
					isRing = true;
					break;
				}
			}

			if (isRing)
			{
				ringMask[vertex] = true;
				ringVertices.Add(vertex);
			}
		}

		if (ringVertices.Count == 0)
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

		var interiorVertices = new List<int>();
		var interiorMask = new bool[vertexCount];
		for (int index = 0; index < component.Count; index++)
		{
			int vertex = component[index];
			if (paintedMask[vertex])
			{
				continue;
			}

			interiorVertices.Add(vertex);
			interiorMask[vertex] = true;
		}

		if (interiorVertices.Count == 0)
		{
			return null;
		}

		var simulatedMaterials = (int[])currentMaterials.Clone();
		for (int index = 0; index < component.Count; index++)
		{
			int vertex = component[index];
			if (paintedMask[vertex])
			{
				simulatedMaterials[vertex] = targetSwatch;
			}
		}

		var clicks = new List<TextureBorderFloodClick>();
		var covered = new bool[vertexCount];
		for (int index = 0; index < interiorVertices.Count; index++)
		{
			int seed = interiorVertices[index];
			if (covered[seed])
			{
				continue;
			}

			int seedX = seed % stride;
			int seedZ = seed / stride;
			if (!TryFindFloodFillClickNode(context, channel, seedX, seedZ, out float clickGridX, out float clickGridZ))
			{
				return null;
			}

			var flooded = new List<int>();
			var queue = new Queue<int>();
			var visited = new bool[vertexCount];
			queue.Enqueue(seed);
			visited[seed] = true;
			bool spilled = false;
			while (queue.Count > 0)
			{
				int vertex = queue.Dequeue();
				flooded.Add(vertex);
				if (!interiorMask[vertex])
				{
					spilled = true;
					break;
				}

				int vertexX = vertex % stride;
				int vertexZ = vertex / stride;
				for (int direction = 0; direction < 4; direction++)
				{
					int neighborX = vertexX + (direction == 0 ? -1 : direction == 1 ? 1 : 0);
					int neighborZ = vertexZ + (direction == 0 || direction == 1 ? 0 : direction == 2 ? -1 : 1);
					if (neighborX < 0 || neighborX > width || neighborZ < 0 || neighborZ > depth)
					{
						continue;
					}

					int neighbor = neighborZ * stride + neighborX;
					if (visited[neighbor] || simulatedMaterials[neighbor] != interiorSwatch)
					{
						continue;
					}

					if (channel == PaintChannel.Ground
					    && MathF.Abs(context.CurrentHeights[neighbor] - context.CurrentHeights[vertex]) >= 1.0f)
					{
						continue;
					}

					visited[neighbor] = true;
					queue.Enqueue(neighbor);
				}
			}

			if (spilled)
			{
				return null;
			}

			var click = new TextureBorderFloodClick
			{
				GridX = clickGridX,
				GridZ = clickGridZ,
				Vertices = flooded
			};
			clicks.Add(click);
			for (int floodedIndex = 0; floodedIndex < flooded.Count; floodedIndex++)
			{
				covered[flooded[floodedIndex]] = true;
			}
		}

		for (int index = 0; index < interiorVertices.Count; index++)
		{
			if (!covered[interiorVertices[index]])
			{
				return null;
			}
		}

		return new TextureBorderFloodPlan
		{
			Channel = channel,
			Swatch = targetSwatch,
			InteriorSwatch = interiorSwatch,
			Strokes = strokes,
			Clicks = clicks,
			EstimatedBlockActions = EstimateHeightBlockActionsForRegion(component.Count, maximumX - minimumX + 1, maximumZ - minimumZ + 1)
		};
	}

	private static void ApplyTextureBorderFloodPlan(BuildContext context, TextureBorderFloodPlan plan)
	{
		for (int index = 0; index < plan.Strokes.Count; index++)
		{
			FloodFillHeightStroke stroke = plan.Strokes[index];
			TerrainTutorialPatch? strokePatch = ApplyExactBlockPaintTool(
				context,
				plan.Channel,
				stroke.MinimumNodeX,
				stroke.MinimumNodeZ,
				stroke.Radius,
				plan.Swatch,
				out _);
			if (strokePatch != null && context.Replay.Events.Count > 0)
			{
				context.Replay.Events[context.Replay.Events.Count - 1].PseudoTool = MapPseudoToolCatalog.TextureBorderFloodStamp;
			}
		}

		int[] materials = plan.Channel == PaintChannel.Ground ? context.CurrentGround : context.CurrentCliff;
		for (int clickIndex = 0; clickIndex < plan.Clicks.Count; clickIndex++)
		{
			TextureBorderFloodClick click = plan.Clicks[clickIndex];
			int minimumX = int.MaxValue;
			int minimumZ = int.MaxValue;
			int maximumX = int.MinValue;
			int maximumZ = int.MinValue;
			int stride = context.Stride;
			for (int index = 0; index < click.Vertices.Count; index++)
			{
				int vertex = click.Vertices[index];
				materials[vertex] = plan.Swatch;
				int vertexX = vertex % stride;
				int vertexZ = vertex / stride;
				minimumX = Math.Min(minimumX, vertexX);
				minimumZ = Math.Min(minimumZ, vertexZ);
				maximumX = Math.Max(maximumX, vertexX);
				maximumZ = Math.Max(maximumZ, vertexZ);
			}

			var floodPlan = new FloodFillPlan
			{
				Swatch = plan.Swatch,
				MinimumX = minimumX,
				MinimumZ = minimumZ,
				MaximumX = maximumX,
				MaximumZ = maximumZ,
				ClickGridX = click.GridX,
				ClickGridZ = click.GridZ,
				Vertices = click.Vertices.ToArray()
			};
			EmitFloodFillPatch(context, plan.Channel, floodPlan);
			if (context.Replay.Events.Count > 0)
			{
				context.Replay.Events[context.Replay.Events.Count - 1].PseudoTool = MapPseudoToolCatalog.TextureBorderFloodStamp;
			}
		}
	}

	private static void SearchAndApplyHeightRampStrokes(BuildContext context)
	{
		if (!context.AllowRamp)
		{
			return;
		}

		(int DeltaX, int DeltaZ)[] directions =
		{
			(1, 0),
			(0, 1),
			(1, 1),
			(1, -1)
		};
		float[] radii = { 2f, 4f, 6f };
		for (int iteration = 0; iteration < 6; iteration++)
		{
			var candidateStartVertices = new List<int>();
			var candidateStartMarked = new bool[context.VertexCount];
			for (int vertex = 0; vertex < context.VertexCount; vertex++)
			{
				if (MathF.Abs(context.CurrentHeights[vertex] - context.TargetHeights[vertex]) <= CompositeHeightTolerance)
				{
					continue;
				}

				int vertexX = vertex % context.Stride;
				int vertexZ = vertex / context.Stride;
				for (int neighborDirection = 0; neighborDirection < 4; neighborDirection++)
				{
					int neighborX = vertexX + (neighborDirection == 0 ? -1 : neighborDirection == 1 ? 1 : 0);
					int neighborZ = vertexZ + (neighborDirection == 0 || neighborDirection == 1 ? 0 : neighborDirection == 2 ? -1 : 1);
					if (neighborX < 0 || neighborX > context.Width || neighborZ < 0 || neighborZ > context.Depth)
					{
						continue;
					}

					int neighbor = neighborZ * context.Stride + neighborX;
					if (!candidateStartMarked[neighbor])
					{
						candidateStartMarked[neighbor] = true;
						candidateStartVertices.Add(neighbor);
					}
				}

				if (!candidateStartMarked[vertex])
				{
					candidateStartMarked[vertex] = true;
					candidateStartVertices.Add(vertex);
				}
			}

			if (candidateStartVertices.Count == 0)
			{
				break;
			}

			int candidateSampleStep = Math.Max(1, candidateStartVertices.Count / 96);
			int bestStartVertex = 0;
			int bestEndVertex = 0;
			float bestRadius = 0f;
			int bestGroundSwatch = 0;
			int bestCliffSwatch = 0;
			double bestScore = 0.0;
			List<RampVertexChange>? bestChanges = null;
			double bestDirectEstimate = 0.0;
			for (int candidateIndex = 0; candidateIndex < candidateStartVertices.Count; candidateIndex += candidateSampleStep)
			{
				int startVertex = candidateStartVertices[candidateIndex];
				int startX = startVertex % context.Stride;
				int startZ = startVertex / context.Stride;
				for (int directionIndex = 0; directionIndex < directions.Length; directionIndex++)
				{
					(int deltaX, int deltaZ) = directions[directionIndex];
					for (int length = 4; length <= 16; length++)
					{
						int endX = startX + (length - 1) * deltaX;
						int endZ = startZ + (length - 1) * deltaZ;
						if (endX < 0 || endX > context.Width || endZ < 0 || endZ > context.Depth)
						{
							break;
						}

						int endVertex = endZ * context.Stride + endX;
						float startTarget = context.TargetHeights[startVertex];
						float endTarget = context.TargetHeights[endVertex];
						if (MathF.Abs(startTarget - endTarget) < 0.5f)
						{
							continue;
						}

						for (int radiusIndex = 0; radiusIndex < radii.Length; radiusIndex++)
						{
							float radius = radii[radiusIndex];
							if (!TryBuildRampCandidate(
								    context,
								    startX,
								    startZ,
								    endX,
								    endZ,
								    radius,
								    out List<RampVertexChange> changes,
								    out int groundSwatch,
								    out int cliffSwatch,
								    out double combinedReduction,
								    out double directEstimate))
							{
								continue;
							}

							double score = combinedReduction / (directEstimate > 0.0 ? directEstimate : 1.0);
							if (score <= bestScore)
							{
								continue;
							}

							bestScore = score;
							bestStartVertex = startVertex;
							bestEndVertex = endVertex;
							bestRadius = radius;
							bestGroundSwatch = groundSwatch;
							bestCliffSwatch = cliffSwatch;
							bestChanges = changes;
							bestDirectEstimate = directEstimate;
						}
					}
				}
			}

			if (bestChanges == null || bestScore <= 0.0)
			{
				break;
			}

			if (bestDirectEstimate < 2.0)
			{
				break;
			}

			ApplyRampStroke(
				context,
				bestStartVertex,
				bestEndVertex,
				bestRadius,
				bestGroundSwatch,
				bestCliffSwatch,
				bestChanges);
		}
	}

	private readonly record struct RampVertexChange(int Vertex, float Height);

	private static bool TryBuildRampCandidate(
		BuildContext context,
		int startX,
		int startZ,
		int endX,
		int endZ,
		float radius,
		out List<RampVertexChange> changes,
		out int groundSwatch,
		out int cliffSwatch,
		out double combinedReduction,
		out double directEstimate)
	{
		changes = new List<RampVertexChange>();
		groundSwatch = context.Timeline.Config.GroundSwatchIndex;
		cliffSwatch = context.Timeline.Config.CliffSwatchIndex;
		combinedReduction = 0.0;
		directEstimate = 0.0;
		float startWorldX = (startX - context.Width * 0.5f) * QuadSize;
		float startWorldZ = (startZ - context.Depth * 0.5f) * QuadSize;
		float endWorldX = (endX - context.Width * 0.5f) * QuadSize;
		float endWorldZ = (endZ - context.Depth * 0.5f) * QuadSize;
		float startHeight = context.CurrentHeights[startZ * context.Stride + startX];
		float endHeight = context.CurrentHeights[endZ * context.Stride + endX];
		if (MathF.Abs(startHeight - endHeight) < 0.5f)
		{
			return false;
		}

		float segmentLengthSquared = (endWorldX - startWorldX) * (endWorldX - startWorldX)
		                             + (endWorldZ - startWorldZ) * (endWorldZ - startWorldZ);
		if (segmentLengthSquared <= 0.0001f)
		{
			return false;
		}

		int startVertex = startZ * context.Stride + startX;
		int endVertex = endZ * context.Stride + endX;
		float startTargetHeight = context.TargetHeights[startVertex];
		float endTargetHeight = context.TargetHeights[endVertex];
		if (MathF.Abs(startTargetHeight - endTargetHeight) < 0.5f)
		{
			return false;
		}

		float targetProfileError = 0f;
		float targetProfileMaxError = 0f;
		var temporary = new List<RampVertexChange>();
		int minimumX = int.MaxValue;
		int minimumZ = int.MaxValue;
		int maximumX = int.MinValue;
		int maximumZ = int.MinValue;
		int minimumGridX = Math.Clamp((int)MathF.Floor((MathF.Min(startWorldX, endWorldX) - radius) / QuadSize + context.Width * 0.5f), 0, context.Width);
		int maximumGridX = Math.Clamp((int)MathF.Ceiling((MathF.Max(startWorldX, endWorldX) + radius) / QuadSize + context.Width * 0.5f), 0, context.Width);
		int minimumGridZ = Math.Clamp((int)MathF.Floor((MathF.Min(startWorldZ, endWorldZ) - radius) / QuadSize + context.Depth * 0.5f), 0, context.Depth);
		int maximumGridZ = Math.Clamp((int)MathF.Ceiling((MathF.Max(startWorldZ, endWorldZ) + radius) / QuadSize + context.Depth * 0.5f), 0, context.Depth);
		for (int gridZ = minimumGridZ; gridZ <= maximumGridZ; gridZ++)
		{
			float worldZ = (gridZ - context.Depth * 0.5f) * QuadSize;
			for (int gridX = minimumGridX; gridX <= maximumGridX; gridX++)
			{
				float worldX = (gridX - context.Width * 0.5f) * QuadSize;
				float interpolation = ((worldX - startWorldX) * (endWorldX - startWorldX)
				                       + (worldZ - startWorldZ) * (endWorldZ - startWorldZ)) / segmentLengthSquared;
				interpolation = Math.Clamp(interpolation, 0f, 1f);
				float projectedX = startWorldX + interpolation * (endWorldX - startWorldX);
				float projectedZ = startWorldZ + interpolation * (endWorldZ - startWorldZ);
				float distance = MathF.Sqrt((worldX - projectedX) * (worldX - projectedX) + (worldZ - projectedZ) * (worldZ - projectedZ));
				if (distance > radius)
				{
					continue;
				}

				float targetHeight = startHeight + (endHeight - startHeight) * interpolation;
				float innerRadius = radius * 0.7f;
				int vertex = gridZ * context.Stride + gridX;
				float oldHeight = context.CurrentHeights[vertex];
				float newHeight = targetHeight;
				if (distance > innerRadius)
				{
					float edgeFactor = 1.0f - ((distance - innerRadius) / MathF.Max(0.001f, radius - innerRadius));
					edgeFactor = MathF.Sin(edgeFactor * MathF.PI * 0.5f);
					newHeight = oldHeight + (targetHeight - oldHeight) * edgeFactor;
				}

				if (MathF.Abs(newHeight - oldHeight) <= 0.001f)
				{
					continue;
				}

				float targetProfileDeviation = MathF.Abs(context.TargetHeights[vertex] - (startTargetHeight + (endTargetHeight - startTargetHeight) * interpolation));
				targetProfileError += targetProfileDeviation;
				targetProfileMaxError = MathF.Max(targetProfileMaxError, targetProfileDeviation);
				temporary.Add(new RampVertexChange(vertex, newHeight));
				minimumX = Math.Min(minimumX, gridX);
				minimumZ = Math.Min(minimumZ, gridZ);
				maximumX = Math.Max(maximumX, gridX);
				maximumZ = Math.Max(maximumZ, gridZ);
			}
		}

		if (temporary.Count < 4 || targetProfileError > temporary.Count * 0.2f || targetProfileMaxError > 0.5f)
		{
			return false;
		}

		bool writeGroundTexture = context.ShouldUseHeightTextureWrites(PaintChannel.Ground);
		bool writeCliffTexture = context.ShouldUseHeightTextureWrites(PaintChannel.Cliff);
		var groundCounts = new Dictionary<int, int>();
		var cliffCounts = new Dictionary<int, int>();
		for (int index = 0; index < temporary.Count; index++)
		{
			int vertex = temporary[index].Vertex;
			if (writeGroundTexture && context.IsTextureVertexVisible(PaintChannel.Ground, vertex))
			{
				IncrementCount(groundCounts, context.TargetGround[vertex]);
			}

			if (writeCliffTexture && context.IsTextureVertexVisible(PaintChannel.Cliff, vertex))
			{
				IncrementCount(cliffCounts, context.TargetCliff[vertex]);
			}
		}

		groundSwatch = writeGroundTexture && groundCounts.Count > 0 ? SelectMostCommon(groundCounts) : context.Timeline.Config.GroundSwatchIndex;
		cliffSwatch = writeCliffTexture && cliffCounts.Count > 0 ? SelectMostCommon(cliffCounts) : context.Timeline.Config.CliffSwatchIndex;
		double oldHeightError = 0.0;
		double newHeightError = 0.0;
		int fixedCount = 0;
		for (int index = 0; index < temporary.Count; index++)
		{
			int vertex = temporary[index].Vertex;
			float oldError = MathF.Abs(context.CurrentHeights[vertex] - context.TargetHeights[vertex]);
			float newError = MathF.Abs(temporary[index].Height - context.TargetHeights[vertex]);
			oldHeightError += oldError;
			newHeightError += newError;
			if (oldError > CompositeHeightTolerance && newError <= CompositeHeightTolerance)
			{
				fixedCount++;
			}

			if (newError - oldError > 0.75f)
			{
				return false;
			}
		}

		if (fixedCount < 4 || newHeightError > oldHeightError - 0.75)
		{
			return false;
		}

		int oldGroundMismatch = 0;
		int newGroundMismatch = 0;
		int oldCliffMismatch = 0;
		int newCliffMismatch = 0;
		for (int index = 0; index < temporary.Count; index++)
		{
			int vertex = temporary[index].Vertex;
			if (writeGroundTexture && context.IsTextureVertexVisible(PaintChannel.Ground, vertex))
			{
				if (context.CurrentGround[vertex] != context.TargetGround[vertex]) oldGroundMismatch++;
				if (groundSwatch != context.TargetGround[vertex]) newGroundMismatch++;
			}

			if (writeCliffTexture && context.IsTextureVertexVisible(PaintChannel.Cliff, vertex))
			{
				if (context.CurrentCliff[vertex] != context.TargetCliff[vertex]) oldCliffMismatch++;
				if (cliffSwatch != context.TargetCliff[vertex]) newCliffMismatch++;
			}
		}

		if (newGroundMismatch + newCliffMismatch > oldGroundMismatch + oldCliffMismatch + Math.Max(4, fixedCount / 2))
		{
			return false;
		}

		double oldCombined = oldHeightError + 0.15 * (oldGroundMismatch + oldCliffMismatch);
		double newCombined = newHeightError + 0.15 * (newGroundMismatch + newCliffMismatch);
		if (newCombined >= oldCombined - 0.5)
		{
			return false;
		}

		changes = temporary;
		combinedReduction = oldCombined - newCombined;
		directEstimate = Math.Max(2.0, temporary.Count / 48.0);
		return true;
	}

	private static int SelectMostCommon(Dictionary<int, int> counts)
	{
		int selected = 0;
		int selectedCount = -1;
		foreach (KeyValuePair<int, int> entry in counts)
		{
			if (entry.Value > selectedCount || (entry.Value == selectedCount && entry.Key < selected))
			{
				selected = entry.Key;
				selectedCount = entry.Value;
			}
		}

		return selected;
	}

	private static void ApplyRampStroke(
		BuildContext context,
		int startVertex,
		int endVertex,
		float brushRadius,
		int groundSwatch,
		int cliffSwatch,
		List<RampVertexChange> changes)
	{
		int startX = startVertex % context.Stride;
		int startZ = startVertex / context.Stride;
		int endX = endVertex % context.Stride;
		int endZ = endVertex / context.Stride;
		float startWorldX = (startX - context.Width * 0.5f) * QuadSize;
		float startWorldZ = (startZ - context.Depth * 0.5f) * QuadSize;
		float endWorldX = (endX - context.Width * 0.5f) * QuadSize;
		float endWorldZ = (endZ - context.Depth * 0.5f) * QuadSize;
		float startWorldY = SampleCurrentHeight(context, startWorldX, startWorldZ);
		float endWorldY = SampleCurrentHeight(context, endWorldX, endWorldZ);
		bool writeGroundTexture = context.ShouldUseHeightTextureWrites(PaintChannel.Ground);
		bool writeCliffTexture = context.ShouldUseHeightTextureWrites(PaintChannel.Cliff);
		PaintChannel toolChannel = writeGroundTexture && writeCliffTexture
			? PaintChannel.Both
			: writeGroundTexture
				? PaintChannel.Ground
				: writeCliffTexture
					? PaintChannel.Cliff
					: PaintChannel.None;
		int minimumX = int.MaxValue;
		int minimumZ = int.MaxValue;
		int maximumX = int.MinValue;
		int maximumZ = int.MinValue;
		for (int index = 0; index < changes.Count; index++)
		{
			int vertex = changes[index].Vertex;
			context.CurrentHeights[vertex] = changes[index].Height;
			if (writeGroundTexture && context.IsTextureVertexVisible(PaintChannel.Ground, vertex))
			{
				context.CurrentGround[vertex] = groundSwatch;
			}

			if (writeCliffTexture && context.IsTextureVertexVisible(PaintChannel.Cliff, vertex))
			{
				context.CurrentCliff[vertex] = cliffSwatch;
			}

			int vertexX = vertex % context.Stride;
			int vertexZ = vertex / context.Stride;
			minimumX = Math.Min(minimumX, vertexX);
			minimumZ = Math.Min(minimumZ, vertexZ);
			maximumX = Math.Max(maximumX, vertexX);
			maximumZ = Math.Max(maximumZ, vertexZ);
		}

		TerrainTutorialPatch patch = BuildNodePatch(
			context,
			minimumX,
			minimumZ,
			maximumX,
			maximumZ,
			includeHeights: true,
			includeGround: writeGroundTexture,
			includeCliff: writeCliffTexture);
		for (int clickIndex = 0; clickIndex < 2; clickIndex++)
		{
			float worldX = clickIndex == 0 ? startWorldX : endWorldX;
			float worldZ = clickIndex == 0 ? startWorldZ : endWorldZ;
			float worldY = clickIndex == 0 ? startWorldY : endWorldY;
			var edit = new PlannedEdit
			{
				Kind = EditKind.HeightExact,
				Tool = "Ramp",
				ToolFamily = "Ramp",
				BlockMode = false,
				BlockLevelHeight = 2f,
				BrushRadius = brushRadius,
				BrushStrength = 1f,
				Square = false,
				Channel = toolChannel,
				GroundSwatchIndex = groundSwatch,
				CliffSwatchIndex = cliffSwatch,
				MaterialSwatch = groundSwatch,
				SwatchIndex = groundSwatch,
				ExactHeight = context.Timeline.Config.ExactHeight,
				HeightFillRaises = context.Timeline.Config.HeightFillRaises,
				WorldX = worldX,
				WorldY = worldY,
				WorldZ = worldZ,
				DragPhase = clickIndex == 0 ? "start" : "end",
				Sequence = NextSequence(context),
				PseudoTool = MapPseudoToolCatalog.HeightRampStroke
			};
			if (clickIndex == 0)
			{
				EmitRawEvent(context, new TerrainTutorialEvent
				{
					Kind = "patch",
					Tool = "Ramp",
					PseudoTool = MapPseudoToolCatalog.HeightRampStroke,
					SwatchIndex = groundSwatch,
					GroundSwatchIndex = groundSwatch,
					CliffSwatchIndex = cliffSwatch,
					WaterProfileIndex = -1,
					PaintChannel = PaintChannelName(toolChannel),
					BlockMode = false,
					BlockLevelHeight = 2f,
					BrushRadius = brushRadius,
					BrushStrength = 1f,
					Square = false,
					ExactHeight = edit.ExactHeight,
					HeightFillRaises = edit.HeightFillRaises,
					WorldX = worldX,
					WorldY = worldY,
					WorldZ = worldZ,
					DragPhase = "start"
				}, edit);
			}
			else
			{
				EmitPatch(context, edit, patch);
			}

			UpdateCursor(context.Cursor, edit);
		}
	}

	private static void SearchAndApplySmoothBlendPasses(BuildContext context)
	{
		if (!context.AllowSmooth)
		{
			return;
		}

		float[] radii = { 4f, 8f, 12f };
		const int tickCount = 3;
		for (int iteration = 0; iteration < 8; iteration++)
		{
			var mismatchVertices = new List<int>();
			for (int vertex = 0; vertex < context.VertexCount; vertex++)
			{
				if (MathF.Abs(context.CurrentHeights[vertex] - context.TargetHeights[vertex]) > CompositeHeightTolerance)
				{
					mismatchVertices.Add(vertex);
				}
			}

			if (mismatchVertices.Count == 0)
			{
				break;
			}

			int sampleStep = Math.Max(1, mismatchVertices.Count / 48);
			int bestCenterX = -1;
			int bestCenterZ = -1;
			float bestRadius = 0f;
			double bestReduction = 0.0;
			int bestFixed = 0;
			for (int sampleIndex = 0; sampleIndex < mismatchVertices.Count; sampleIndex += sampleStep)
			{
				int vertex = mismatchVertices[sampleIndex];
				int vertexX = vertex % context.Stride;
				int vertexZ = vertex / context.Stride;
				for (int radiusIndex = 0; radiusIndex < radii.Length; radiusIndex++)
				{
					float radius = radii[radiusIndex];
					float[] simulated = (float[])context.CurrentHeights.Clone();
					for (int tick = 0; tick < tickCount; tick++)
					{
						ApplySmoothTick(context, simulated, vertexX, vertexZ, radius, 1f);
					}

					double oldError = 0.0;
					double newError = 0.0;
					int fixedCount = 0;
					int brokenCount = 0;
					int minimumX = Math.Max(0, (int)MathF.Floor(vertexX - radius / QuadSize));
					int maximumX = Math.Min(context.Width, (int)MathF.Ceiling(vertexX + radius / QuadSize));
					int minimumZ = Math.Max(0, (int)MathF.Floor(vertexZ - radius / QuadSize));
					int maximumZ = Math.Min(context.Depth, (int)MathF.Ceiling(vertexZ + radius / QuadSize));
					for (int checkZ = minimumZ; checkZ <= maximumZ; checkZ++)
					{
						int row = checkZ * context.Stride;
						for (int checkX = minimumX; checkX <= maximumX; checkX++)
						{
							int checkVertex = row + checkX;
							float oldDifference = MathF.Abs(context.CurrentHeights[checkVertex] - context.TargetHeights[checkVertex]);
							float newDifference = MathF.Abs(simulated[checkVertex] - context.TargetHeights[checkVertex]);
							oldError += oldDifference;
							newError += newDifference;
							if (oldDifference > CompositeHeightTolerance && newDifference <= CompositeHeightTolerance)
							{
								fixedCount++;
							}
							else if (oldDifference <= CompositeHeightTolerance && newDifference > CompositeHeightTolerance)
							{
								brokenCount++;
							}
						}
					}

					double reduction = oldError - newError;
					if (reduction <= 0.5 || fixedCount < 8 || fixedCount <= brokenCount * 2 || fixedCount <= tickCount * 2)
					{
						continue;
					}

					if (reduction > bestReduction)
					{
						bestReduction = reduction;
						bestCenterX = vertexX;
						bestCenterZ = vertexZ;
						bestRadius = radius;
						bestFixed = fixedCount;
					}
				}
			}

			if (bestCenterX < 0 || bestFixed < 8)
			{
				break;
			}

			float worldX = (bestCenterX - context.Width * 0.5f) * QuadSize;
			float worldZ = (bestCenterZ - context.Depth * 0.5f) * QuadSize;
			int radiusCells = Math.Max(1, (int)MathF.Ceiling(bestRadius / QuadSize));
			int minimumNodeX = Math.Max(0, bestCenterX - radiusCells);
			int maximumNodeX = Math.Min(context.Width, bestCenterX + radiusCells);
			int minimumNodeZ = Math.Max(0, bestCenterZ - radiusCells);
			int maximumNodeZ = Math.Min(context.Depth, bestCenterZ + radiusCells);
			for (int tick = 0; tick < tickCount; tick++)
			{
				float worldY = SampleCurrentHeight(context, worldX, worldZ);
				ApplySmoothTick(context, context.CurrentHeights, bestCenterX, bestCenterZ, bestRadius, 1f);
				TerrainTutorialPatch patch = BuildNodePatch(
					context,
					minimumNodeX,
					minimumNodeZ,
					maximumNodeX,
					maximumNodeZ,
					includeHeights: true,
					includeGround: false,
					includeCliff: false);
				var edit = new PlannedEdit
				{
					Kind = EditKind.HeightExact,
					Tool = "Smooth",
					ToolFamily = "Smooth",
					BlockMode = false,
					BlockLevelHeight = 2f,
					BrushRadius = bestRadius,
					BrushStrength = 1f,
					Square = true,
					ExactHeight = context.Timeline.Config.ExactHeight,
					HeightFillRaises = context.Timeline.Config.HeightFillRaises,
					WorldX = worldX,
					WorldY = worldY,
					WorldZ = worldZ,
					DragPhase = tick == 0 ? "start" : tick == tickCount - 1 ? "end" : "drag",
					Sequence = NextSequence(context),
					PseudoTool = MapPseudoToolCatalog.SmoothBlendPass
				};
				EmitPatch(context, edit, patch);
				UpdateCursor(context.Cursor, edit);
			}
		}
	}

	private static void ApplySmoothTick(BuildContext context, float[] heights, int centerVertexX, int centerVertexZ, float radius, float strength)
	{
		float centerWorldX = (centerVertexX - context.Width * 0.5f) * QuadSize;
		float centerWorldZ = (centerVertexZ - context.Depth * 0.5f) * QuadSize;
		int radiusCells = Math.Max(1, (int)MathF.Ceiling(radius / QuadSize));
		int minimumX = Math.Max(0, centerVertexX - radiusCells);
		int maximumX = Math.Min(context.Width, centerVertexX + radiusCells);
		int minimumZ = Math.Max(0, centerVertexZ - radiusCells);
		int maximumZ = Math.Min(context.Depth, centerVertexZ + radiusCells);
		for (int vertexZ = minimumZ; vertexZ <= maximumZ; vertexZ++)
		{
			float worldZ = (vertexZ - context.Depth * 0.5f) * QuadSize;
			int row = vertexZ * context.Stride;
			for (int vertexX = minimumX; vertexX <= maximumX; vertexX++)
			{
				float worldX = (vertexX - context.Width * 0.5f) * QuadSize;
				float distance = MathF.Max(MathF.Abs(worldX - centerWorldX), MathF.Abs(worldZ - centerWorldZ));
				if (distance > radius)
				{
					continue;
				}

				float falloff = MathF.Sin((1.0f - distance / radius) * MathF.PI * 0.5f);
				float average = 0f;
				int count = 0;
				for (int neighborZ = -1; neighborZ <= 1; neighborZ++)
				{
					int sampleZ = vertexZ + neighborZ;
					if (sampleZ < 0 || sampleZ > context.Depth)
					{
						continue;
					}

					for (int neighborX = -1; neighborX <= 1; neighborX++)
					{
						int sampleX = vertexX + neighborX;
						if (sampleX < 0 || sampleX > context.Width)
						{
							continue;
						}

						average += heights[sampleZ * context.Stride + sampleX];
						count++;
					}
				}

				if (count <= 0)
				{
					continue;
				}

				average /= count;
				float factor = Math.Clamp((strength * 15f + 5f) * falloff * ContinuousTickSeconds, 0f, 1f);
				float oldHeight = heights[row + vertexX];
				float newHeight = Math.Clamp(oldHeight + (average - oldHeight) * factor, ContinuousMinimumHeight, ContinuousMaximumHeight);
				if (MathF.Abs(newHeight - oldHeight) > 0.001f)
				{
					heights[row + vertexX] = newHeight;
				}
			}
		}
	}

	private static void SearchAndApplyPlateauFlattenPasses(BuildContext context)
	{
		if (!context.AllowPlateau || !context.AllowHeight)
		{
			return;
		}

		int width = context.Width;
		int depth = context.Depth;
		int stride = context.Stride;
		int vertexCount = context.VertexCount;
		for (int iteration = 0; iteration < 8; iteration++)
		{
			var visited = new bool[vertexCount];
			var queue = new Queue<int>();
			var component = new List<int>();
			bool applied = false;
			for (int seed = 0; seed < vertexCount && !applied; seed++)
			{
				if (visited[seed])
				{
					continue;
				}

				float targetLevel = RoundToStep(context.TargetHeights[seed], 0.5f);
				visited[seed] = true;
				if (MathF.Abs(context.TargetHeights[seed] - targetLevel) > CompositeHeightTolerance)
				{
					continue;
				}

				component.Clear();
				queue.Clear();
				queue.Enqueue(seed);
				int minimumX = int.MaxValue;
				int minimumZ = int.MaxValue;
				int maximumX = int.MinValue;
				int maximumZ = int.MinValue;
				int mismatchedCount = 0;
				bool valid = true;
				while (queue.Count > 0)
				{
					int vertex = queue.Dequeue();
					component.Add(vertex);
					if (MathF.Abs(context.TargetHeights[vertex] - targetLevel) > CompositeHeightTolerance)
					{
						valid = false;
						break;
					}

					if (MathF.Abs(context.CurrentHeights[vertex] - targetLevel) > CompositeHeightTolerance)
					{
						mismatchedCount++;
					}

					int vertexX = vertex % stride;
					int vertexZ = vertex / stride;
					minimumX = Math.Min(minimumX, vertexX);
					minimumZ = Math.Min(minimumZ, vertexZ);
					maximumX = Math.Max(maximumX, vertexX);
					maximumZ = Math.Max(maximumZ, vertexZ);
					for (int direction = 0; direction < 4; direction++)
					{
						int neighborX = vertexX + (direction == 0 ? -1 : direction == 1 ? 1 : 0);
						int neighborZ = vertexZ + (direction == 0 || direction == 1 ? 0 : direction == 2 ? -1 : 1);
						if (neighborX < 0 || neighborX > width || neighborZ < 0 || neighborZ > depth)
						{
							continue;
						}

						int neighbor = neighborZ * stride + neighborX;
						if (visited[neighbor])
						{
							continue;
						}

						if (MathF.Abs(context.TargetHeights[neighbor] - targetLevel) > CompositeHeightTolerance)
						{
							continue;
						}

						visited[neighbor] = true;
						queue.Enqueue(neighbor);
					}
				}

				if (!valid || component.Count < 25 || mismatchedCount < 8)
				{
					continue;
				}

				if (TryApplyPlateauFlattenPass(context, component, targetLevel, minimumX, minimumZ, maximumX, maximumZ))
				{
					applied = true;
				}
			}

			if (!applied)
			{
				break;
			}
		}
	}

	private static bool TryApplyPlateauFlattenPass(
		BuildContext context,
		List<int> component,
		float targetLevel,
		int minimumX,
		int minimumZ,
		int maximumX,
		int maximumZ)
	{
		int width = context.Width;
		int depth = context.Depth;
		int stride = context.Stride;
		int anchorX = -1;
		int anchorZ = -1;
		float anchorError = float.MaxValue;
		for (int index = 0; index < component.Count; index++)
		{
			int vertex = component[index];
			int vertexX = vertex % stride;
			int vertexZ = vertex / stride;
			if (vertexX >= width || vertexZ >= depth)
			{
				continue;
			}

			int cornerNorthWest = vertexZ * stride + vertexX;
			if (MathF.Abs(context.TargetHeights[cornerNorthWest] - targetLevel) > CompositeHeightTolerance
			    || MathF.Abs(context.TargetHeights[cornerNorthWest + 1] - targetLevel) > CompositeHeightTolerance
			    || MathF.Abs(context.TargetHeights[cornerNorthWest + stride + 1] - targetLevel) > CompositeHeightTolerance
			    || MathF.Abs(context.TargetHeights[cornerNorthWest + stride] - targetLevel) > CompositeHeightTolerance)
			{
				continue;
			}

			float error = MathF.Abs(context.CurrentHeights[vertex] - targetLevel);
			if (error < anchorError)
			{
				anchorError = error;
				anchorX = vertexX;
				anchorZ = vertexZ;
			}
		}

		if (anchorX < 0)
		{
			return false;
		}

		for (int cellZ = Math.Max(0, minimumZ - 1); cellZ <= Math.Min(depth - 1, maximumZ); cellZ++)
		{
			for (int cellX = Math.Max(0, minimumX - 1); cellX <= Math.Min(width - 1, maximumX); cellX++)
			{
				int cellIndex = cellZ * width + cellX;
				if (context.CurrentWaterModes[cellIndex] != 0 || context.TargetWaterModes[cellIndex] != 0)
				{
					return false;
				}
			}
		}

		int anchorVertex = anchorZ * stride + anchorX;
		float anchorCurrent = context.CurrentHeights[anchorVertex];
		bool needsSeed = MathF.Abs(anchorCurrent - targetLevel) > CompositeHeightTolerance;
		double oldComponentError = 0.0;
		for (int index = 0; index < component.Count; index++)
		{
			int vertex = component[index];
			oldComponentError += MathF.Abs(context.CurrentHeights[vertex] - targetLevel);
		}

		float brushRadius = MathF.Max(2f, MathF.Min(8f, MathF.Max(maximumX - minimumX, maximumZ - minimumZ) * QuadSize * 0.35f));
		int stepCells = Math.Max(1, (int)MathF.Floor(brushRadius / QuadSize * 0.75f));
		var positions = new List<(int X, int Z)>
		{
			(anchorX, anchorZ)
		};
		for (int z = minimumZ; z <= maximumZ; z += stepCells)
		{
			for (int x = minimumX; x <= maximumX; x += stepCells)
			{
				if (x == anchorX && z == anchorZ)
				{
					continue;
				}

				positions.Add((x, z));
			}
		}

		if (positions.Count == 0)
		{
			return false;
		}

		int ticksPerPosition = 2;
		int estimatedDirectActions = EstimateHeightBlockActionsForRegion(component.Count, maximumX - minimumX + 1, maximumZ - minimumZ + 1);
		int plannedEventCount = (needsSeed ? 1 : 0) + positions.Count * ticksPerPosition;
		if (plannedEventCount + 1 >= estimatedDirectActions)
		{
			return false;
		}

		float[] simulatedHeights = (float[])context.CurrentHeights.Clone();
		int[] simulatedCliff = (int[])context.CurrentCliff.Clone();
		float plateauHeight = targetLevel;
		bool writeCliffTexture = context.ShouldUseHeightTextureWrites(PaintChannel.Cliff);
		var cliffCounts = new Dictionary<int, int>();
		if (writeCliffTexture)
		{
			for (int index = 0; index < component.Count; index++)
			{
				int vertex = component[index];
				if (context.IsTextureVertexVisible(PaintChannel.Cliff, vertex))
				{
					IncrementCount(cliffCounts, context.TargetCliff[vertex]);
				}
			}
		}

		int cliffSwatch = writeCliffTexture && cliffCounts.Count > 0
			? SelectMostCommon(cliffCounts)
			: context.Timeline.Config.CliffSwatchIndex;
		for (int positionIndex = 0; positionIndex < positions.Count; positionIndex++)
		{
			for (int tick = 0; tick < ticksPerPosition; tick++)
			{
				ApplyPlateauTick(context, simulatedHeights, simulatedCliff, positions[positionIndex].X, positions[positionIndex].Z, brushRadius, plateauHeight, cliffSwatch, writeCliffTexture);
			}
		}

		double newComponentError = 0.0;
		int fixedCount = 0;
		for (int index = 0; index < component.Count; index++)
		{
			int vertex = component[index];
			float oldError = MathF.Abs(context.CurrentHeights[vertex] - targetLevel);
			float newError = MathF.Abs(simulatedHeights[vertex] - targetLevel);
			newComponentError += newError;
			if (oldError > CompositeHeightTolerance && newError <= CompositeHeightTolerance)
			{
				fixedCount++;
			}
		}

		if (fixedCount < 8 || newComponentError >= oldComponentError * 0.8)
		{
			return false;
		}

		if (needsSeed)
		{
			var seedPlan = new BlockHeightPlan
			{
				Level = targetLevel,
				Span = 1,
				Square = true,
				CursorVertexX = anchorX,
				CursorVertexZ = anchorZ
			};
			TerrainTutorialPatch? seedPatch = SimulateHeightBlock(context, seedPlan, out PaintChannel paintChannel, out int groundSwatchIndex, out int cliffSwatchIndex);
			if (seedPatch != null)
			{
				float worldX = (anchorX - width * 0.5f) * QuadSize;
				float worldZ = (anchorZ - depth * 0.5f) * QuadSize;
				var seedEdit = new PlannedEdit
				{
					Kind = EditKind.HeightUniform,
					Tool = "Height",
					ToolFamily = "Height",
					BlockMode = false,
					BlockLevelHeight = 2f,
					BrushRadius = 1f,
					BrushStrength = 1f,
					Square = true,
					ExactHeight = targetLevel,
					Channel = paintChannel,
					GroundSwatchIndex = groundSwatchIndex,
					CliffSwatchIndex = cliffSwatchIndex,
					WorldX = worldX,
					WorldY = context.CurrentHeights[anchorVertex],
					WorldZ = worldZ,
					Sequence = NextSequence(context),
					PseudoTool = MapPseudoToolCatalog.PlateauFlattenPass
				};
				EmitPatch(context, seedEdit, seedPatch);
				UpdateCursor(context.Cursor, seedEdit);
			}
		}

		for (int positionIndex = 0; positionIndex < positions.Count; positionIndex++)
		{
			for (int tick = 0; tick < ticksPerPosition; tick++)
			{
				float worldX = (positions[positionIndex].X - width * 0.5f) * QuadSize;
				float worldZ = (positions[positionIndex].Z - depth * 0.5f) * QuadSize;
				float worldY = SampleCurrentHeight(context, worldX, worldZ);
				ApplyPlateauTick(context, context.CurrentHeights, context.CurrentCliff, positions[positionIndex].X, positions[positionIndex].Z, brushRadius, plateauHeight, cliffSwatch, writeCliffTexture);
				int radiusCells = Math.Max(1, (int)MathF.Ceiling(brushRadius / QuadSize));
				int patchMinimumX = Math.Max(0, positions[positionIndex].X - radiusCells - 2);
				int patchMaximumX = Math.Min(width, positions[positionIndex].X + radiusCells + 1);
				int patchMinimumZ = Math.Max(0, positions[positionIndex].Z - radiusCells - 2);
				int patchMaximumZ = Math.Min(depth, positions[positionIndex].Z + radiusCells + 1);
				TerrainTutorialPatch patch = BuildNodePatch(
					context,
					patchMinimumX,
					patchMinimumZ,
					patchMaximumX,
					patchMaximumZ,
					includeHeights: true,
					includeGround: false,
					includeCliff: writeCliffTexture);
				var edit = new PlannedEdit
				{
					Kind = EditKind.HeightExact,
					Tool = "Plateau",
					ToolFamily = "Plateau",
					BlockMode = false,
					BlockLevelHeight = 2f,
					BrushRadius = brushRadius,
					BrushStrength = 1f,
					Square = true,
					ExactHeight = context.Timeline.Config.ExactHeight,
					HeightFillRaises = context.Timeline.Config.HeightFillRaises,
					SwatchIndex = cliffSwatch,
					CliffSwatchIndex = cliffSwatch,
					WorldX = worldX,
					WorldY = worldY,
					WorldZ = worldZ,
					DragPhase = positionIndex == 0 && tick == 0 ? "start" : positionIndex == positions.Count - 1 && tick == ticksPerPosition - 1 ? "end" : "drag",
					Sequence = NextSequence(context),
					PseudoTool = MapPseudoToolCatalog.PlateauFlattenPass
				};
				EmitPatch(context, edit, patch);
				UpdateCursor(context.Cursor, edit);
			}
		}

		return true;
	}

	private static void ApplyPlateauTick(
		BuildContext context,
		float[] heights,
		int[] cliff,
		int centerVertexX,
		int centerVertexZ,
		float radius,
		float targetHeight,
		int cliffSwatch,
		bool writeCliffTexture)
	{
		float centerWorldX = (centerVertexX - context.Width * 0.5f) * QuadSize;
		float centerWorldZ = (centerVertexZ - context.Depth * 0.5f) * QuadSize;
		int radiusCells = Math.Max(1, (int)MathF.Ceiling(radius / QuadSize));
		int minimumX = Math.Max(0, centerVertexX - radiusCells);
		int maximumX = Math.Min(context.Width, centerVertexX + radiusCells);
		int minimumZ = Math.Max(0, centerVertexZ - radiusCells);
		int maximumZ = Math.Min(context.Depth, centerVertexZ + radiusCells);
		for (int vertexZ = minimumZ; vertexZ <= maximumZ; vertexZ++)
		{
			float worldZ = (vertexZ - context.Depth * 0.5f) * QuadSize;
			int row = vertexZ * context.Stride;
			for (int vertexX = minimumX; vertexX <= maximumX; vertexX++)
			{
				float worldX = (vertexX - context.Width * 0.5f) * QuadSize;
				float distance = MathF.Max(MathF.Abs(worldX - centerWorldX), MathF.Abs(worldZ - centerWorldZ));
				if (distance > radius)
				{
					continue;
				}

				float falloff = MathF.Sin((1.0f - distance / radius) * MathF.PI * 0.5f);
				int vertex = row + vertexX;
				float oldHeight = heights[vertex];
				float newHeight = Math.Clamp(oldHeight + (targetHeight - oldHeight) * falloff, ContinuousMinimumHeight, ContinuousMaximumHeight);
				if (MathF.Abs(newHeight - oldHeight) <= 0.001f)
				{
					continue;
				}

				heights[vertex] = newHeight;
				if (!writeCliffTexture)
				{
					continue;
				}

				int cliffMinimumX = Math.Max(0, vertexX - 2);
				int cliffMaximumX = Math.Min(context.Width - 1, vertexX + 1);
				int cliffMinimumZ = Math.Max(0, vertexZ - 2);
				int cliffMaximumZ = Math.Min(context.Depth - 1, vertexZ + 1);
				for (int cliffZ = cliffMinimumZ; cliffZ <= cliffMaximumZ; cliffZ++)
				{
					int cliffRow = cliffZ * context.Stride;
					for (int cliffX = cliffMinimumX; cliffX <= cliffMaximumX; cliffX++)
					{
						int cliffVertex = cliffRow + cliffX;
						if (context.IsTextureVertexVisible(PaintChannel.Cliff, cliffVertex))
						{
							cliff[cliffVertex] = cliffSwatch;
						}
					}
				}
			}
		}
	}
}

