using System;
using System.Collections.Generic;

namespace Realm.MapGeneration;

public static partial class TerrainTutorialPlanner
{
	private const float HeightCoverMargin = 0.33f;
	private const int MaxBlockBrushSpan = 20;
	private const int HeightCoverRefreshInterval = 1;
	private const int RoundCandidateOffsetRadius = 1;
	private const float TerrainMinimumHeight = -48f;
	private const float TerrainMaximumHeight = 48f;
	private const float ContinuousMinimumHeight = -10f;
	private const float ContinuousMaximumHeight = 50f;
	private const float ContinuousTickSeconds = 1f / 60f;
	private const float ContinuousRaiseStrength = 10f;
	private const float ContinuousBrushRadius = 2f;
	private const int HeightBlockGainWeight = 10;
	private const int HeightBlockCollateralAllowance = 8;
	private const int HeightBlockSparseLevelMaximumVertices = 64;
	private const float CoarseSmoothHeightTolerance = 0.28f;
	private const float CoarseFlatTargetTolerance = 0.05f;
	private const int CoarsePeakMinimumComponentVertices = 64;
	private const float CoarseBaseMinimumShare = 0.35f;

	private class BlockBrushShape
	{
		public int Span;
		public int MinCellOffset;
		public int[] RoundCellDx = Array.Empty<int>();
		public int[] RoundCellDz = Array.Empty<int>();
		public int[] RoundVertexDx = Array.Empty<int>();
		public int[] RoundVertexDz = Array.Empty<int>();
	}

	private class BlockHeightPlan
	{
		public float Level;
		public int Span;
		public bool Square;
		public int CursorVertexX;
		public int CursorVertexZ;
	}

	private class HeightCoverWorkspace
	{
		public float[] Heights = Array.Empty<float>();
		public float[] TargetHeights = Array.Empty<float>();
		public bool[] Need = Array.Empty<bool>();
		public bool[] Good = Array.Empty<bool>();
		public bool[] Fixed = Array.Empty<bool>();
		public bool PenalizeCollateral;
		public bool[] BadCell = Array.Empty<bool>();
		public int[] BadPrefix = Array.Empty<int>();
		public int[] GoodPrefix = Array.Empty<int>();
		public int[] CollateralPrefix = Array.Empty<int>();
		public BlockBrushShape[] Shapes = Array.Empty<BlockBrushShape>();
		public int Width;
		public int Depth;
		public int Stride;
		public int VertexCount;
		public float Margin;

		public void RebuildGoodPrefix()
		{
			int prefixStride = Width + 2;
			Array.Clear(GoodPrefix);
			for (int z = 0; z <= Depth; z++)
			{
				int rowSum = 0;
				int previousRow = z * prefixStride;
				int currentRow = (z + 1) * prefixStride;
				int vertexRow = z * Stride;
				for (int x = 0; x <= Width; x++)
				{
					if (Good[vertexRow + x])
					{
						rowSum++;
					}

					GoodPrefix[currentRow + x + 1] = GoodPrefix[previousRow + x + 1] + rowSum;
				}
			}
		}

		public void BuildBadPrefix(float level)
		{
			int prefixStride = Width + 1;
			Array.Clear(BadPrefix);
			Array.Clear(BadCell);
			float threshold = level - Margin;
			for (int z = 0; z < Depth; z++)
			{
				int rowSum = 0;
				int previousRow = z * prefixStride;
				int currentRow = (z + 1) * prefixStride;
				int vertexRow = z * Stride;
				for (int x = 0; x < Width; x++)
				{
					int vertex = vertexRow + x;
					int northWestVertex = vertex;
					int northEastVertex = vertex + 1;
					int southWestVertex = vertex + Stride;
					int southEastVertex = vertex + Stride + 1;
					float northWest = Heights[northWestVertex];
					float northEast = Heights[northEastVertex];
					float southWest = Heights[southWestVertex];
					float southEast = Heights[southEastVertex];
					float minimumCorner = MathF.Min(MathF.Min(northWest, northEast), MathF.Min(southWest, southEast));
					bool fixedMismatch = (Fixed[northWestVertex] && MathF.Abs(TargetHeights[northWestVertex] - level) > Margin)
					                     || (Fixed[northEastVertex] && MathF.Abs(TargetHeights[northEastVertex] - level) > Margin)
					                     || (Fixed[southWestVertex] && MathF.Abs(TargetHeights[southWestVertex] - level) > Margin)
					                     || (Fixed[southEastVertex] && MathF.Abs(TargetHeights[southEastVertex] - level) > Margin);
					if (minimumCorner < threshold || fixedMismatch)
					{
						BadCell[z * Width + x] = true;
						rowSum++;
					}

					BadPrefix[currentRow + x + 1] = BadPrefix[previousRow + x + 1] + rowSum;
				}
			}
		}

		public int CountBadCells(int startX, int startZ, int endX, int endZ)
		{
			int prefixStride = Width + 1;
			int topRight = BadPrefix[startZ * prefixStride + endX];
			int bottomRight = BadPrefix[endZ * prefixStride + endX];
			int topLeft = BadPrefix[startZ * prefixStride + startX];
			int bottomLeft = BadPrefix[endZ * prefixStride + startX];
			return bottomRight - topRight - bottomLeft + topLeft;
		}

		public int CountGoodVertices(int startX, int startZ, int endX, int endZ)
		{
			int prefixStride = Width + 2;
			int topRight = GoodPrefix[startZ * prefixStride + endX + 1];
			int bottomRight = GoodPrefix[(endZ + 1) * prefixStride + endX + 1];
			int topLeft = GoodPrefix[startZ * prefixStride + startX];
			int bottomLeft = GoodPrefix[(endZ + 1) * prefixStride + startX];
			return bottomRight - topRight - bottomLeft + topLeft;
		}

		public void BuildCollateralPrefix(float level)
		{
			int prefixStride = Width + 2;
			Array.Clear(CollateralPrefix);
			for (int z = 0; z <= Depth; z++)
			{
				int rowSum = 0;
				int previousRow = z * prefixStride;
				int currentRow = (z + 1) * prefixStride;
				int vertexRow = z * Stride;
				for (int x = 0; x <= Width; x++)
				{
					if (MathF.Abs(Heights[vertexRow + x] - level) > Margin)
					{
						rowSum++;
					}

					CollateralPrefix[currentRow + x + 1] = CollateralPrefix[previousRow + x + 1] + rowSum;
				}
			}
		}

		public int CountCollateralVertices(int startX, int startZ, int endX, int endZ)
		{
			int prefixStride = Width + 2;
			int topRight = CollateralPrefix[startZ * prefixStride + endX + 1];
			int bottomRight = CollateralPrefix[(endZ + 1) * prefixStride + endX + 1];
			int topLeft = CollateralPrefix[startZ * prefixStride + startX];
			int bottomLeft = CollateralPrefix[(endZ + 1) * prefixStride + startX];
			return bottomRight - topRight - bottomLeft + topLeft;
		}
	}

	private const float HeightFillHeightTolerance = 0.30f;
	private const int HeightFillMinimumComponentVertices = 16;
	private const float HeightFillMinimumNodesPerEvent = 8f;
	private const int HeightFillMaximumClicks = 48;
	private const int HeightFillLeftoverVertexCost = 8;

	private class HeightFillOffset
	{
		public int Dx;
		public int Dz;
	}

	private class HeightFillPaintShape
	{
		public int HalfSpan;
		public int BrushRadius;
		public bool Square;
		public HeightFillOffset[] Offsets = Array.Empty<HeightFillOffset>();
	}

	private class HeightFillPaintOperation
	{
		public HeightFillPaintShape Shape = null!;
		public int CenterX;
		public int CenterZ;
	}

	private class HeightFillComponent
	{
		public int Level;
		public List<int> Nodes = new();
		public List<HeightFillPaintOperation> Operations = new();
		public float Efficiency;
		public int Color = -1;
		public int RequiredColor = -1;
		public int Order;
		public int OutlineFloodClickVertex = -1;
	}

	private class HeightFillFloodFillPlan
	{
		public HeightFillComponent Component = null!;
		public int ClickVertex;
		public int ClickX;
		public int ClickZ;
		public int MinimumX;
		public int MaximumX;
		public int MinimumZ;
		public int MaximumZ;
	}

	private class HeightFillRegionPlan
	{
		public HeightFillComponent Component = null!;
		public List<int> Region = new();
		public int ClickVertex;
		public int ClickX;
		public int ClickZ;
		public int MinimumX;
		public int MaximumX;
		public int MinimumZ;
		public int MaximumZ;
	}

	private static HeightFillPaintShape[] CreateHeightFillPaintShapes()
	{
		var shapes = new List<HeightFillPaintShape>();
		for (int halfSpan = 0; halfSpan <= 10; halfSpan++)
		{
			var squareOffsets = new List<HeightFillOffset>();
			if (halfSpan == 0)
			{
				squareOffsets.Add(new HeightFillOffset());
			}
			else
			{
				for (int dz = -halfSpan; dz <= halfSpan; dz++)
				{
					for (int dx = -halfSpan; dx <= halfSpan; dx++)
					{
						squareOffsets.Add(new HeightFillOffset { Dx = dx, Dz = dz });
					}
				}
			}

			shapes.Add(new HeightFillPaintShape
			{
				HalfSpan = halfSpan,
				BrushRadius = halfSpan == 0 ? 1 : halfSpan * 2,
				Square = true,
				Offsets = squareOffsets.ToArray()
			});
			if (halfSpan == 0)
			{
				continue;
			}

			var roundOffsets = new List<HeightFillOffset>();
			float radius = halfSpan + 0.0005f;
			float radiusSquared = radius * radius;
			for (int dz = -halfSpan; dz <= halfSpan; dz++)
			{
				for (int dx = -halfSpan; dx <= halfSpan; dx++)
				{
					if (dx * dx + dz * dz <= radiusSquared)
					{
						roundOffsets.Add(new HeightFillOffset { Dx = dx, Dz = dz });
					}
				}
			}

			shapes.Add(new HeightFillPaintShape
			{
				HalfSpan = halfSpan,
				BrushRadius = halfSpan * 2,
				Square = false,
				Offsets = roundOffsets.ToArray()
			});
		}

		return shapes.ToArray();
	}

	private static void ApplyHeightFillPrepass(
		BuildContext context,
		float[] planningHeights,
		float minimumEfficiency,
		int startingEventCount,
		out int prepassWork,
		out int heightFillClicks)
	{
		prepassWork = 0;
		heightFillClicks = 0;
		int width = context.Width;
		int depth = context.Depth;
		int stride = context.Stride;
		int vertexCount = context.VertexCount;
		int paletteCount = 1;
		for (int textureIndex = 0; textureIndex < context.Target.Textures.Count; textureIndex++)
		{
			paletteCount = Math.Max(paletteCount, context.Target.Textures[textureIndex].SwatchIndex + 1);
		}

		if (paletteCount <= 1)
		{
			return;
		}

		int[] levels = new int[vertexCount];
		bool[] eligible = new bool[vertexCount];
		for (int vertex = 0; vertex < vertexCount; vertex++)
		{
			if (!context.GroundVisible[vertex])
			{
				continue;
			}

			float planningHeight = planningHeights[vertex];
			int level = (int)MathF.Round(planningHeight);
			if (level == 0 || MathF.Abs(level) > HeightFillMaximumClicks)
			{
				continue;
			}

			if (MathF.Abs(planningHeight - level) > HeightFillHeightTolerance)
			{
				continue;
			}

			if (MathF.Abs(context.TargetHeights[vertex] - level) > HeightFillHeightTolerance)
			{
				continue;
			}

			levels[vertex] = level;
			eligible[vertex] = true;
		}


		HeightFillPaintShape[] shapes = CreateHeightFillPaintShapes();
		int prefixStride = width + 2;
		int[] badPrefix = new int[(width + 2) * (depth + 2)];
		int[] uncoveredPrefix = new int[(width + 2) * (depth + 2)];
		int[] mark = new int[vertexCount];
		bool[] visited = new bool[vertexCount];
		bool[] covered = new bool[vertexCount];
		bool[] outlinePainted = new bool[vertexCount];
		var queue = new Queue<int>();
		var candidates = new List<HeightFillComponent>();
		int generation = 0;
		for (int start = 0; start < vertexCount; start++)
		{
			if (!eligible[start] || visited[start])
			{
				continue;
			}

			int level = levels[start];
			generation++;
			var nodes = new List<int>();
			queue.Clear();
			queue.Enqueue(start);
			visited[start] = true;
			mark[start] = generation;
			while (queue.Count > 0)
			{
				int vertex = queue.Dequeue();
				nodes.Add(vertex);
				int vertexX = vertex % stride;
				int vertexZ = vertex / stride;
				if (vertexX > 0)
				{
					TryEnqueueHeightFillComponent(vertex - 1, level, eligible, levels, visited, mark, generation, queue);
				}

				if (vertexX < width)
				{
					TryEnqueueHeightFillComponent(vertex + 1, level, eligible, levels, visited, mark, generation, queue);
				}

				if (vertexZ > 0)
				{
					TryEnqueueHeightFillComponent(vertex - stride, level, eligible, levels, visited, mark, generation, queue);
				}

				if (vertexZ < depth)
				{
					TryEnqueueHeightFillComponent(vertex + stride, level, eligible, levels, visited, mark, generation, queue);
				}
			}

			if (nodes.Count < HeightFillMinimumComponentVertices)
			{
				continue;
			}

			int targetMaterial = context.TargetGround[nodes[0]];
			if (targetMaterial <= 0 || targetMaterial >= paletteCount)
			{
				continue;
			}

			bool uniformTargetMaterial = true;
			for (int index = 1; index < nodes.Count; index++)
			{
				if (context.TargetGround[nodes[index]] != targetMaterial)
				{
					uniformTargetMaterial = false;
					break;
				}
			}

			if (!uniformTargetMaterial)
			{
				continue;
			}

			int clickCount = Math.Abs(level);
			int minimumOperationCount = (nodes.Count + 440) / 441;
			if (nodes.Count / (float)(minimumOperationCount + clickCount) < minimumEfficiency)
			{
				continue;
			}

			Array.Clear(covered);
			List<HeightFillPaintOperation> operations = BuildHeightFillPaintOperations(
				context,
				mark,
				generation,
				nodes,
				shapes,
				covered,
				badPrefix,
				uncoveredPrefix,
				prefixStride);
			if (operations.Count == 0)
			{
				continue;
			}

			int outlineFloodClickVertex = -1;
			if (operations.Count > 1)
			{
				List<HeightFillPaintOperation>? outlineOperations = BuildHeightFillOutlineOperations(
					context,
					context.GroundVisible,
					mark,
					generation,
					nodes,
					shapes,
					covered,
					outlinePainted,
					badPrefix,
					uncoveredPrefix,
					prefixStride,
					queue,
					out int outlineClickVertex);
				if (outlineOperations != null)
				{
					int outlineEventCount = outlineOperations.Count + (outlineClickVertex >= 0 ? 1 : 0);
					if (outlineEventCount < operations.Count)
					{
						operations = outlineOperations;
						outlineFloodClickVertex = outlineClickVertex;
					}
				}
			}

			int operationEventCount = operations.Count + (outlineFloodClickVertex >= 0 ? 1 : 0);
			float efficiency = nodes.Count / (float)(operationEventCount + clickCount);

			if (efficiency < minimumEfficiency)
			{
				continue;
			}

			candidates.Add(new HeightFillComponent
			{
				Level = level,
				Nodes = nodes,
				Operations = operations,
				Efficiency = efficiency,
				RequiredColor = targetMaterial,
				OutlineFloodClickVertex = outlineFloodClickVertex
			});
		}

		if (candidates.Count == 0)
		{
			return;
		}

		candidates.Sort((first, second) => second.Efficiency.CompareTo(first.Efficiency));
		int[] selectedAtVertex = new int[vertexCount];
		for (int candidateIndex = 0; candidateIndex < candidates.Count; candidateIndex++)
		{
			HeightFillComponent candidate = candidates[candidateIndex];
			candidate.Order = candidateIndex + 1;
			var usedColors = new bool[paletteCount];
			for (int nodeIndex = 0; nodeIndex < candidate.Nodes.Count; nodeIndex++)
			{
				int vertex = candidate.Nodes[nodeIndex];
				int vertexX = vertex % stride;
				int vertexZ = vertex / stride;
				CollectNeighborHeightFillColor(vertexX > 0 ? vertex - 1 : -1, selectedAtVertex, candidates, usedColors);
				CollectNeighborHeightFillColor(vertexX < width ? vertex + 1 : -1, selectedAtVertex, candidates, usedColors);
				CollectNeighborHeightFillColor(vertexZ > 0 ? vertex - stride : -1, selectedAtVertex, candidates, usedColors);
				CollectNeighborHeightFillColor(vertexZ < depth ? vertex + stride : -1, selectedAtVertex, candidates, usedColors);
			}

			int chosenColor = candidate.RequiredColor;
			if (chosenColor <= 0 || chosenColor >= paletteCount || usedColors[chosenColor])
			{
				continue;
			}

			candidate.Color = chosenColor;
			for (int nodeIndex = 0; nodeIndex < candidate.Nodes.Count; nodeIndex++)
			{
				selectedAtVertex[candidate.Nodes[nodeIndex]] = candidate.Order;
			}
		}

		bool[] floodFillComponents = new bool[candidates.Count];
		for (int candidateIndex = 0; candidateIndex < candidates.Count; candidateIndex++)
		{
			HeightFillComponent candidate = candidates[candidateIndex];
			if (candidate.Color <= 0)
			{
				continue;
			}

			bool enclosed = true;
			bool adjacentToFloodFillComponent = false;
			for (int nodeIndex = 0; nodeIndex < candidate.Nodes.Count && enclosed && !adjacentToFloodFillComponent; nodeIndex++)
			{
				int vertex = candidate.Nodes[nodeIndex];
				int vertexX = vertex % stride;
				int vertexZ = vertex / stride;
				CheckHeightFillBoundary(vertexX > 0 ? vertex - 1 : -1, candidate.Order, selectedAtVertex, floodFillComponents, ref enclosed, ref adjacentToFloodFillComponent);
				CheckHeightFillBoundary(vertexX < width ? vertex + 1 : -1, candidate.Order, selectedAtVertex, floodFillComponents, ref enclosed, ref adjacentToFloodFillComponent);
				CheckHeightFillBoundary(vertexZ > 0 ? vertex - stride : -1, candidate.Order, selectedAtVertex, floodFillComponents, ref enclosed, ref adjacentToFloodFillComponent);
				CheckHeightFillBoundary(vertexZ < depth ? vertex + stride : -1, candidate.Order, selectedAtVertex, floodFillComponents, ref enclosed, ref adjacentToFloodFillComponent);
			}

			if (enclosed && !adjacentToFloodFillComponent)
			{
				floodFillComponents[candidateIndex] = true;
			}
		}

		bool[] paintCovered = new bool[vertexCount];
		var paintEdits = new List<PlannedEdit>();
		for (int candidateIndex = 0; candidateIndex < candidates.Count; candidateIndex++)
		{
			if (floodFillComponents[candidateIndex])
			{
				continue;
			}

			HeightFillComponent component = candidates[candidateIndex];
			if (component.Color <= 0)
			{
				continue;
			}

			foreach (HeightFillPaintOperation operation in component.Operations)
			{
				float worldX = (operation.CenterX - width * 0.5f) * QuadSize;
				float worldZ = (operation.CenterZ - depth * 0.5f) * QuadSize;
				paintEdits.Add(new PlannedEdit
				{
					Kind = EditKind.PaintUniform,
					Tool = "PaintTexture",
					ToolFamily = "PaintTexture",
					BlockMode = true,
					BlockLevelHeight = 2f,
					BrushRadius = operation.Shape.BrushRadius,
					BrushStrength = 10f,
					Square = operation.Shape.Square,
					Channel = PaintChannel.Ground,
					MaterialSwatch = component.Color,
					SwatchIndex = component.Color,
					CliffSwatchIndex = context.DefaultCliff,
					CellX = Math.Clamp(operation.CenterX - operation.Shape.HalfSpan, 0, width - 1),
					CellZ = Math.Clamp(operation.CenterZ - operation.Shape.HalfSpan, 0, depth - 1),
					CellWidth = Math.Max(1, operation.Shape.HalfSpan * 2),
					CellDepth = Math.Max(1, operation.Shape.HalfSpan * 2),
					WorldX = worldX,
					WorldY = SampleCurrentHeight(context, worldX, worldZ),
					WorldZ = worldZ,
					Sequence = NextSequence(context)
				});
			}
		}

		List<PlannedEdit> sortedPaintEdits = SortEdits(context, paintEdits);
		foreach (PlannedEdit paintEdit in sortedPaintEdits)
		{
			TerrainTutorialPatch? paintPatch = ApplyBlockPaintTool(context, paintEdit, paintCovered);
			if (paintPatch == null)
			{
				continue;
			}

			EmitPatch(context, paintEdit, paintPatch);
			UpdateCursor(context.Cursor, paintEdit);
		}

		var floodPlans = new List<HeightFillFloodFillPlan>();
		for (int candidateIndex = 0; candidateIndex < candidates.Count; candidateIndex++)
		{
			HeightFillComponent component = candidates[candidateIndex];
			if (!floodFillComponents[candidateIndex] && component.OutlineFloodClickVertex < 0)
			{
				continue;
			}

			int minimumX = int.MaxValue;
			int maximumX = int.MinValue;
			int minimumZ = int.MaxValue;
			int maximumZ = int.MinValue;
			double centroidX = 0.0;
			double centroidZ = 0.0;
			for (int nodeIndex = 0; nodeIndex < component.Nodes.Count; nodeIndex++)
			{
				int vertex = component.Nodes[nodeIndex];
				int vertexX = vertex % stride;
				int vertexZ = vertex / stride;
				minimumX = Math.Min(minimumX, vertexX);
				maximumX = Math.Max(maximumX, vertexX);
				minimumZ = Math.Min(minimumZ, vertexZ);
				maximumZ = Math.Max(maximumZ, vertexZ);
				centroidX += vertexX;
				centroidZ += vertexZ;
			}

			int clickVertex;
			if (component.OutlineFloodClickVertex >= 0)
			{
				clickVertex = component.OutlineFloodClickVertex;
			}
			else
			{
				centroidX /= component.Nodes.Count;
				centroidZ /= component.Nodes.Count;
				clickVertex = component.Nodes[0];
				double clickDistance = double.MaxValue;
				for (int nodeIndex = 0; nodeIndex < component.Nodes.Count; nodeIndex++)
				{
					int vertex = component.Nodes[nodeIndex];
					double deltaX = vertex % stride - centroidX;
					double deltaZ = vertex / stride - centroidZ;
					double distance = deltaX * deltaX + deltaZ * deltaZ;
					if (distance < clickDistance)
					{
						clickDistance = distance;
						clickVertex = vertex;
					}
				}
			}

			floodPlans.Add(new HeightFillFloodFillPlan
			{
				Component = component,
				ClickVertex = clickVertex,
				ClickX = clickVertex % stride,
				ClickZ = clickVertex / stride,
				MinimumX = minimumX,
				MaximumX = maximumX,
				MinimumZ = minimumZ,
				MaximumZ = maximumZ
			});
		}

		var sortedFloodPlans = new List<HeightFillFloodFillPlan>(floodPlans.Count);
		var usedFloodPlan = new bool[floodPlans.Count];
		float floodReferenceWorldX = context.Cursor.HasState ? context.Cursor.WorldX : 0f;
		float floodReferenceWorldZ = context.Cursor.HasState ? context.Cursor.WorldZ : 0f;
		for (int step = 0; step < floodPlans.Count; step++)
		{
			int bestPlanIndex = -1;
			double bestDistance = double.MaxValue;
			for (int planIndex = 0; planIndex < floodPlans.Count; planIndex++)
			{
				if (usedFloodPlan[planIndex])
				{
					continue;
				}

				HeightFillFloodFillPlan candidatePlan = floodPlans[planIndex];
				float candidateWorldX = (candidatePlan.ClickX - width * 0.5f) * QuadSize;
				float candidateWorldZ = (candidatePlan.ClickZ - depth * 0.5f) * QuadSize;
				double deltaX = candidateWorldX - floodReferenceWorldX;
				double deltaZ = candidateWorldZ - floodReferenceWorldZ;
				double distance = deltaX * deltaX + deltaZ * deltaZ;
				if (distance < bestDistance)
				{
					bestDistance = distance;
					bestPlanIndex = planIndex;
				}
			}

			usedFloodPlan[bestPlanIndex] = true;
			HeightFillFloodFillPlan chosenPlan = floodPlans[bestPlanIndex];
			sortedFloodPlans.Add(chosenPlan);
			floodReferenceWorldX = (chosenPlan.ClickX - width * 0.5f) * QuadSize;
			floodReferenceWorldZ = (chosenPlan.ClickZ - depth * 0.5f) * QuadSize;
		}

		foreach (HeightFillFloodFillPlan floodPlan in sortedFloodPlans)
		{
			HeightFillComponent component = floodPlan.Component;
			int clickVertex = floodPlan.ClickVertex;
			int clickX = floodPlan.ClickX;
			int clickZ = floodPlan.ClickZ;
			float worldX = (clickX - width * 0.5f) * QuadSize;
			float worldZ = (clickZ - depth * 0.5f) * QuadSize;
			var floodEdit = new PlannedEdit
			{
				Kind = EditKind.PaintFloodFill,
				Tool = "FloodFill",
				ToolFamily = "FloodFill",
				BlockMode = false,
				BlockLevelHeight = 2f,
				BrushRadius = context.Cursor.BrushRadius,
				BrushStrength = context.Cursor.BrushStrength,
				Square = context.Cursor.Square,
				Channel = PaintChannel.Ground,
				MaterialSwatch = component.Color,
				SwatchIndex = component.Color,
				CliffSwatchIndex = 0,
				CellX = floodPlan.MinimumX,
				CellZ = floodPlan.MinimumZ,
				CellWidth = floodPlan.MaximumX - floodPlan.MinimumX,
				CellDepth = floodPlan.MaximumZ - floodPlan.MinimumZ,
				WorldX = worldX,
				WorldY = context.CurrentHeights[clickVertex],
				WorldZ = worldZ,
				Sequence = NextSequence(context)
			};
			TerrainTutorialPatch? floodPatch = ApplyPaintFloodFill(context, floodEdit, component.Nodes, paintCovered);
			if (floodPatch == null)
			{
				continue;
			}

			EmitPatch(context, floodEdit, floodPatch);
			UpdateCursor(context.Cursor, floodEdit);
		}

		bool[] regionVisited = new bool[vertexCount];
		var regionQueue = new Queue<int>();
		var regions = new List<HeightFillRegionPlan>();
		foreach (HeightFillComponent component in candidates)
		{
			if (component.Color <= 0)
			{
				continue;
			}

			for (int nodeIndex = 0; nodeIndex < component.Nodes.Count; nodeIndex++)
			{
				int startVertex = component.Nodes[nodeIndex];
				if (regionVisited[startVertex] || context.CurrentGround[startVertex] != component.Color)
				{
					continue;
				}

				var region = new List<int>();
				regionQueue.Clear();
				regionQueue.Enqueue(startVertex);
				regionVisited[startVertex] = true;
				while (regionQueue.Count > 0)
				{
					int vertex = regionQueue.Dequeue();
					region.Add(vertex);
					int vertexX = vertex % stride;
					int vertexZ = vertex / stride;
					if (vertexX > 0)
					{
						TryEnqueueHeightFillRegion(vertex - 1, vertex, component.Color, context, regionVisited, regionQueue);
					}

					if (vertexX < width)
					{
						TryEnqueueHeightFillRegion(vertex + 1, vertex, component.Color, context, regionVisited, regionQueue);
					}

					if (vertexZ > 0)
					{
						TryEnqueueHeightFillRegion(vertex - stride, vertex, component.Color, context, regionVisited, regionQueue);
					}

					if (vertexZ < depth)
					{
						TryEnqueueHeightFillRegion(vertex + stride, vertex, component.Color, context, regionVisited, regionQueue);
					}
				}

				if (region.Count == 0)
				{
					continue;
				}

				double centroidX = 0.0;
				double centroidZ = 0.0;
				int minimumX = int.MaxValue;
				int maximumX = int.MinValue;
				int minimumZ = int.MaxValue;
				int maximumZ = int.MinValue;
				for (int regionIndex = 0; regionIndex < region.Count; regionIndex++)
				{
					int vertex = region[regionIndex];
					int vertexX = vertex % stride;
					int vertexZ = vertex / stride;
					centroidX += vertexX;
					centroidZ += vertexZ;
					minimumX = Math.Min(minimumX, vertexX);
					maximumX = Math.Max(maximumX, vertexX);
					minimumZ = Math.Min(minimumZ, vertexZ);
					maximumZ = Math.Max(maximumZ, vertexZ);
				}

				centroidX /= region.Count;
				centroidZ /= region.Count;
				int clickVertex = region[0];
				double clickDistance = double.MaxValue;
				for (int regionIndex = 0; regionIndex < region.Count; regionIndex++)
				{
					int vertex = region[regionIndex];
					double deltaX = vertex % stride - centroidX;
					double deltaZ = vertex / stride - centroidZ;
					double distance = deltaX * deltaX + deltaZ * deltaZ;
					if (distance < clickDistance)
					{
						clickDistance = distance;
						clickVertex = vertex;
					}
				}

				regions.Add(new HeightFillRegionPlan
				{
					Component = component,
					Region = region,
					ClickVertex = clickVertex,
					ClickX = clickVertex % stride,
					ClickZ = clickVertex / stride,
					MinimumX = minimumX,
					MaximumX = maximumX,
					MinimumZ = minimumZ,
					MaximumZ = maximumZ
				});
			}
		}

		var sortedRegions = new List<HeightFillRegionPlan>(regions.Count);
		var usedRegion = new bool[regions.Count];
		float referenceWorldX = context.Cursor.HasState ? context.Cursor.WorldX : 0f;
		float referenceWorldZ = context.Cursor.HasState ? context.Cursor.WorldZ : 0f;
		for (int step = 0; step < regions.Count; step++)
		{
			int bestRegionIndex = -1;
			double bestDistance = double.MaxValue;
			for (int regionIndex = 0; regionIndex < regions.Count; regionIndex++)
			{
				if (usedRegion[regionIndex])
				{
					continue;
				}

				HeightFillRegionPlan candidateRegion = regions[regionIndex];
				float candidateWorldX = (candidateRegion.ClickX - width * 0.5f) * QuadSize;
				float candidateWorldZ = (candidateRegion.ClickZ - depth * 0.5f) * QuadSize;
				double deltaX = candidateWorldX - referenceWorldX;
				double deltaZ = candidateWorldZ - referenceWorldZ;
				double distance = deltaX * deltaX + deltaZ * deltaZ;
				if (distance < bestDistance)
				{
					bestDistance = distance;
					bestRegionIndex = regionIndex;
				}
			}

			usedRegion[bestRegionIndex] = true;
			HeightFillRegionPlan chosenRegion = regions[bestRegionIndex];
			sortedRegions.Add(chosenRegion);
			referenceWorldX = (chosenRegion.ClickX - width * 0.5f) * QuadSize;
			referenceWorldZ = (chosenRegion.ClickZ - depth * 0.5f) * QuadSize;
		}

		foreach (HeightFillRegionPlan regionPlan in sortedRegions)
		{
			HeightFillComponent component = regionPlan.Component;
			int clickVertex = regionPlan.ClickVertex;
			int clickX = regionPlan.ClickX;
			int clickZ = regionPlan.ClickZ;
			int clickCount = Math.Abs(component.Level);
			float delta = component.Level > 0 ? 1f : -1f;
			for (int click = 0; click < clickCount; click++)
			{
				float oldHeight = context.CurrentHeights[clickVertex];
				for (int regionIndex = 0; regionIndex < regionPlan.Region.Count; regionIndex++)
				{
					int vertex = regionPlan.Region[regionIndex];
					context.CurrentHeights[vertex] = Math.Clamp(
						context.CurrentHeights[vertex] + delta,
						TerrainMinimumHeight,
						TerrainMaximumHeight);
				}

				int patchCellX = Math.Min(regionPlan.MinimumX, width - 1);
				int patchCellZ = Math.Min(regionPlan.MinimumZ, depth - 1);
				int patchWidth = Math.Max(1, regionPlan.MaximumX - patchCellX);
				int patchDepth = Math.Max(1, regionPlan.MaximumZ - patchCellZ);
				int vertexWidth = patchWidth + 1;
				int vertexDepth = patchDepth + 1;
				var vertexHeights = new float[vertexWidth * vertexDepth];
				for (int localZ = 0; localZ < vertexDepth; localZ++)
				{
					int globalZ = patchCellZ + localZ;
					int vertexRow = globalZ * stride;
					for (int localX = 0; localX < vertexWidth; localX++)
					{
						vertexHeights[localZ * vertexWidth + localX] = context.CurrentHeights[vertexRow + patchCellX + localX];
					}
				}

				var heightPatch = new TerrainTutorialPatch
				{
					CellX = patchCellX,
					CellZ = patchCellZ,
					CellWidth = patchWidth,
					CellDepth = patchDepth,
					VertexHeights = vertexHeights
				};
				var heightEdit = new PlannedEdit
				{
					Kind = EditKind.HeightFill,
					Tool = "HeightFill",
					ToolFamily = "HeightFill",
					BlockMode = false,
					HeightFillRaises = component.Level > 0,
					BlockLevelHeight = context.Timeline.Config.BlockLevelHeight,
					BrushRadius = LargeCursorBrushRadius,
					BrushStrength = context.Timeline.Config.BrushStrength,
					Square = context.Timeline.Config.Square,
					ExactHeight = context.Timeline.Config.ExactHeight,
					CellX = patchCellX,
					CellZ = patchCellZ,
					CellWidth = patchWidth,
					CellDepth = patchDepth,
					WorldX = (clickX - width * 0.5f) * QuadSize,
					WorldY = oldHeight,
					WorldZ = (clickZ - depth * 0.5f) * QuadSize,
					Sequence = NextSequence(context)
				};
				EmitPatch(context, heightEdit, heightPatch);
				UpdateCursor(context.Cursor, heightEdit);
			}
		}

		for (int eventIndex = startingEventCount; eventIndex < context.Replay.Events.Count; eventIndex++)
		{
			TerrainTutorialEvent tutorialEvent = context.Replay.Events[eventIndex];
			if (tutorialEvent.Kind == "patch" && (tutorialEvent.Tool == "PaintTexture" || tutorialEvent.Tool == "FloodFill" || tutorialEvent.Tool == "HeightFill"))
			{
				prepassWork++;
				if (tutorialEvent.Tool == "HeightFill")
				{
					heightFillClicks++;
				}
			}
		}
	}

	private static void CheckHeightFillBoundary(
		int neighborVertex,
		int candidateOrder,
		int[] selectedAtVertex,
		bool[] floodFillComponents,
		ref bool enclosed,
		ref bool adjacentToFloodFillComponent)
	{
		if (neighborVertex < 0)
		{
			return;
		}

		int neighborOrder = selectedAtVertex[neighborVertex];
		if (neighborOrder == candidateOrder)
		{
			return;
		}

		if (neighborOrder <= 0)
		{
			enclosed = false;
			return;
		}

		if (floodFillComponents[neighborOrder - 1])
		{
			adjacentToFloodFillComponent = true;
		}
	}

	private static void TryEnqueueHeightFillComponent(
		int vertex,
		int level,
		bool[] eligible,
		int[] levels,
		bool[] visited,
		int[] mark,
		int generation,
		Queue<int> queue)
	{
		if (visited[vertex] || !eligible[vertex] || levels[vertex] != level)
		{
			return;
		}

		visited[vertex] = true;
		mark[vertex] = generation;
		queue.Enqueue(vertex);
	}

	private static void CollectNeighborHeightFillColor(
		int vertex,
		int[] selectedAtVertex,
		List<HeightFillComponent> candidates,
		bool[] usedColors)
	{
		if (vertex < 0)
		{
			return;
		}

		int order = selectedAtVertex[vertex];
		if (order <= 0)
		{
			return;
		}

		int color = candidates[order - 1].Color;
		if (color > 0)
		{
			usedColors[color] = true;
		}
	}

	private static void BuildHeightFillPrefix(
		BuildContext context,
		bool[] visible,
		int[] mark,
		int generation,
		bool[] covered,
		int[] badPrefix,
		int[] uncoveredPrefix,
		int prefixStride)
	{
		int width = context.Width;
		int depth = context.Depth;
		int stride = context.Stride;
		Array.Clear(badPrefix);
		Array.Clear(uncoveredPrefix);
		for (int vertexZ = 0; vertexZ <= depth; vertexZ++)
		{
			int rowBad = 0;
			int rowUncovered = 0;
			int previousRow = vertexZ * prefixStride;
			int currentRow = (vertexZ + 1) * prefixStride;
			int vertexRow = vertexZ * stride;
			for (int vertexX = 0; vertexX <= width; vertexX++)
			{
				int vertex = vertexRow + vertexX;
				bool vertexVisible = visible[vertex];
				bool inComponent = vertexVisible && mark[vertex] == generation;
				int bad = vertexVisible && !inComponent ? 1 : 0;
				int uncovered = inComponent && !covered[vertex] ? 1 : 0;
				rowBad += bad;
				rowUncovered += uncovered;
				badPrefix[currentRow + vertexX + 1] = badPrefix[previousRow + vertexX + 1] + rowBad;
				uncoveredPrefix[currentRow + vertexX + 1] = uncoveredPrefix[previousRow + vertexX + 1] + rowUncovered;
			}
		}
	}

	private static int SumHeightFillPrefix(
		int[] prefix,
		int prefixStride,
		int width,
		int depth,
		int minimumX,
		int minimumZ,
		int maximumX,
		int maximumZ)
	{
		minimumX = Math.Clamp(minimumX, 0, width);
		maximumX = Math.Clamp(maximumX, 0, width);
		minimumZ = Math.Clamp(minimumZ, 0, depth);
		maximumZ = Math.Clamp(maximumZ, 0, depth);
		if (minimumX > maximumX || minimumZ > maximumZ)
		{
			return 0;
		}

		int topLeft = prefix[minimumZ * prefixStride + minimumX];
		int topRight = prefix[minimumZ * prefixStride + maximumX + 1];
		int bottomLeft = prefix[(maximumZ + 1) * prefixStride + minimumX];
		int bottomRight = prefix[(maximumZ + 1) * prefixStride + maximumX + 1];
		return bottomRight - topRight - bottomLeft + topLeft;
	}

	private static List<HeightFillPaintOperation> BuildHeightFillPaintOperations(
		BuildContext context,
		int[] mark,
		int generation,
		List<int> nodes,
		HeightFillPaintShape[] shapes,
		bool[] covered,
		int[] badPrefix,
		int[] uncoveredPrefix,
		int prefixStride)
	{
		int width = context.Width;
		int depth = context.Depth;
		int stride = context.Stride;
		var operations = new List<HeightFillPaintOperation>();
		nodes.Sort();
		for (int nodeIndex = 0; nodeIndex < nodes.Count; nodeIndex++)
		{
			int seed = nodes[nodeIndex];
			if (covered[seed])
			{
				continue;
			}

			int seedX = seed % stride;
			int seedZ = seed / stride;
			BuildHeightFillPrefix(context, context.GroundVisible, mark, generation, covered, badPrefix, uncoveredPrefix, prefixStride);
			int bestNewCount = 0;
			int bestHalfSpan = -1;
			int bestCenterX = 0;
			int bestCenterZ = 0;
			HeightFillPaintShape? bestShape = null;
			for (int shapeIndex = 0; shapeIndex < shapes.Length; shapeIndex++)
			{
				HeightFillPaintShape shape = shapes[shapeIndex];
				int halfSpan = shape.HalfSpan;
				int minimumCenterX = Math.Max(0, seedX - halfSpan);
				int maximumCenterX = Math.Min(width, seedX + halfSpan);
				int minimumCenterZ = Math.Max(0, seedZ - halfSpan);
				int maximumCenterZ = Math.Min(depth, seedZ + halfSpan);
				for (int centerZ = minimumCenterZ; centerZ <= maximumCenterZ; centerZ++)
				{
					for (int centerX = minimumCenterX; centerX <= maximumCenterX; centerX++)
					{
						int newCount;
						if (shape.Square)
						{
							if (SumHeightFillPrefix(
								    badPrefix,
								    prefixStride,
								    width,
								    depth,
								    centerX - halfSpan,
								    centerZ - halfSpan,
								    centerX + halfSpan,
								    centerZ + halfSpan) != 0)
							{
								continue;
							}

							newCount = SumHeightFillPrefix(
								uncoveredPrefix,
								prefixStride,
								width,
								depth,
								centerX - halfSpan,
								centerZ - halfSpan,
								centerX + halfSpan,
								centerZ + halfSpan);
							if (newCount <= 0)
							{
								continue;
							}
						}
						else
						{
							int seedDeltaX = seedX - centerX;
							int seedDeltaZ = seedZ - centerZ;
							if (seedDeltaX * seedDeltaX + seedDeltaZ * seedDeltaZ > halfSpan * halfSpan)
							{
								continue;
							}

							bool valid = true;
							bool containsSeed = false;
							newCount = 0;
							for (int offsetIndex = 0; offsetIndex < shape.Offsets.Length; offsetIndex++)
							{
								HeightFillOffset offset = shape.Offsets[offsetIndex];
								int vertexX = centerX + offset.Dx;
								int vertexZ = centerZ + offset.Dz;
								if (vertexX < 0 || vertexZ < 0 || vertexX > width || vertexZ > depth)
								{
									continue;
								}

								int vertex = vertexZ * stride + vertexX;
								if (!context.GroundVisible[vertex])
								{
									continue;
								}

								if (mark[vertex] != generation)
								{
									valid = false;
									break;
								}

								if (vertexX == seedX && vertexZ == seedZ)
								{
									containsSeed = true;
								}

								if (!covered[vertex])
								{
									newCount++;
								}
							}

							if (!valid || !containsSeed || newCount <= 0)
							{
								continue;
							}
						}

						if (newCount > bestNewCount || (newCount == bestNewCount && halfSpan > bestHalfSpan))
						{
							bestNewCount = newCount;
							bestHalfSpan = halfSpan;
							bestCenterX = centerX;
							bestCenterZ = centerZ;
							bestShape = shape;
						}
					}
				}
			}

			if (bestShape == null)
			{
				covered[seed] = true;
				continue;
			}

			operations.Add(new HeightFillPaintOperation
			{
				Shape = bestShape,
				CenterX = bestCenterX,
				CenterZ = bestCenterZ
			});
			for (int offsetIndex = 0; offsetIndex < bestShape.Offsets.Length; offsetIndex++)
			{
				HeightFillOffset offset = bestShape.Offsets[offsetIndex];
				int vertexX = bestCenterX + offset.Dx;
				int vertexZ = bestCenterZ + offset.Dz;
				if (vertexX < 0 || vertexZ < 0 || vertexX > width || vertexZ > depth)
				{
					continue;
				}

				int vertex = vertexZ * stride + vertexX;
				if (context.GroundVisible[vertex])
				{
					covered[vertex] = true;
				}
			}
		}

		return operations;
	}

	private static List<HeightFillPaintOperation>? BuildHeightFillOutlineOperations(
		BuildContext context,
		bool[] visible,
		int[] mark,
		int generation,
		List<int> nodes,
		HeightFillPaintShape[] shapes,
		bool[] covered,
		bool[] painted,
		int[] badPrefix,
		int[] uncoveredPrefix,
		int prefixStride,
		Queue<int> queue,
		out int floodClickVertex)
	{
		int width = context.Width;
		int depth = context.Depth;
		int stride = context.Stride;
		floodClickVertex = -1;
		nodes.Sort();
		for (int nodeIndex = 0; nodeIndex < nodes.Count; nodeIndex++)
		{
			int vertex = nodes[nodeIndex];
			painted[vertex] = false;
			int vertexX = vertex % stride;
			int vertexZ = vertex / stride;
			bool boundary = false;
			if (vertexX > 0 && visible[vertex - 1] && mark[vertex - 1] != generation)
			{
				boundary = true;
			}
			else if (vertexX < width && visible[vertex + 1] && mark[vertex + 1] != generation)
			{
				boundary = true;
			}
			else if (vertexZ > 0 && visible[vertex - stride] && mark[vertex - stride] != generation)
			{
				boundary = true;
			}
			else if (vertexZ < depth && visible[vertex + stride] && mark[vertex + stride] != generation)
			{
				boundary = true;
			}

			covered[vertex] = !boundary;
		}

		var operations = new List<HeightFillPaintOperation>();
		for (int nodeIndex = 0; nodeIndex < nodes.Count; nodeIndex++)
		{
			int seed = nodes[nodeIndex];
			if (covered[seed])
			{
				continue;
			}

			int seedX = seed % stride;
			int seedZ = seed / stride;
			BuildHeightFillPrefix(context, visible, mark, generation, covered, badPrefix, uncoveredPrefix, prefixStride);
			int bestNewCount = 0;
			int bestHalfSpan = -1;
			int bestCenterX = 0;
			int bestCenterZ = 0;
			HeightFillPaintShape? bestShape = null;
			for (int shapeIndex = 0; shapeIndex < shapes.Length; shapeIndex++)
			{
				HeightFillPaintShape shape = shapes[shapeIndex];
				int halfSpan = shape.HalfSpan;
				int minimumCenterX = Math.Max(0, seedX - halfSpan);
				int maximumCenterX = Math.Min(width, seedX + halfSpan);
				int minimumCenterZ = Math.Max(0, seedZ - halfSpan);
				int maximumCenterZ = Math.Min(depth, seedZ + halfSpan);
				for (int centerZ = minimumCenterZ; centerZ <= maximumCenterZ; centerZ++)
				{
					for (int centerX = minimumCenterX; centerX <= maximumCenterX; centerX++)
					{
						int newCount;
						if (shape.Square)
						{
							if (SumHeightFillPrefix(
								    badPrefix,
								    prefixStride,
								    width,
								    depth,
								    centerX - halfSpan,
								    centerZ - halfSpan,
								    centerX + halfSpan,
								    centerZ + halfSpan) != 0)
							{
								continue;
							}

							newCount = SumHeightFillPrefix(
								uncoveredPrefix,
								prefixStride,
								width,
								depth,
								centerX - halfSpan,
								centerZ - halfSpan,
								centerX + halfSpan,
								centerZ + halfSpan);
							if (newCount <= 0)
							{
								continue;
							}
						}
						else
						{
							int seedDeltaX = seedX - centerX;
							int seedDeltaZ = seedZ - centerZ;
							if (seedDeltaX * seedDeltaX + seedDeltaZ * seedDeltaZ > halfSpan * halfSpan)
							{
								continue;
							}

							bool valid = true;
							bool containsSeed = false;
							newCount = 0;
							for (int offsetIndex = 0; offsetIndex < shape.Offsets.Length; offsetIndex++)
							{
								HeightFillOffset offset = shape.Offsets[offsetIndex];
								int vertexX = centerX + offset.Dx;
								int vertexZ = centerZ + offset.Dz;
								if (vertexX < 0 || vertexZ < 0 || vertexX > width || vertexZ > depth)
								{
									continue;
								}

								int vertex = vertexZ * stride + vertexX;
								if (!visible[vertex])
								{
									continue;
								}

								if (mark[vertex] != generation)
								{
									valid = false;
									break;
								}

								if (vertexX == seedX && vertexZ == seedZ)
								{
									containsSeed = true;
								}

								if (!covered[vertex])
								{
									newCount++;
								}
							}

							if (!valid || !containsSeed || newCount <= 0)
							{
								continue;
							}
						}

						if (newCount > bestNewCount || (newCount == bestNewCount && halfSpan > bestHalfSpan))
						{
							bestNewCount = newCount;
							bestHalfSpan = halfSpan;
							bestCenterX = centerX;
							bestCenterZ = centerZ;
							bestShape = shape;
						}
					}
				}
			}

			if (bestShape == null)
			{
				covered[seed] = true;
				continue;
			}

			operations.Add(new HeightFillPaintOperation
			{
				Shape = bestShape,
				CenterX = bestCenterX,
				CenterZ = bestCenterZ
			});
			for (int offsetIndex = 0; offsetIndex < bestShape.Offsets.Length; offsetIndex++)
			{
				HeightFillOffset offset = bestShape.Offsets[offsetIndex];
				int vertexX = bestCenterX + offset.Dx;
				int vertexZ = bestCenterZ + offset.Dz;
				if (vertexX < 0 || vertexZ < 0 || vertexX > width || vertexZ > depth)
				{
					continue;
				}

				int vertex = vertexZ * stride + vertexX;
				if (visible[vertex] && mark[vertex] == generation)
				{
					covered[vertex] = true;
					painted[vertex] = true;
				}
			}
		}

		var unpainted = new List<int>();
		double centroidX = 0.0;
		double centroidZ = 0.0;
		for (int nodeIndex = 0; nodeIndex < nodes.Count; nodeIndex++)
		{
			int vertex = nodes[nodeIndex];
			if (!painted[vertex])
			{
				unpainted.Add(vertex);
				centroidX += vertex % stride;
				centroidZ += vertex / stride;
			}
		}

		if (unpainted.Count == 0)
		{
			return operations;
		}

		int start = unpainted[0];
		int visitedCount = 0;
		queue.Clear();
		painted[start] = true;
		queue.Enqueue(start);
		while (queue.Count > 0)
		{
			int vertex = queue.Dequeue();
			visitedCount++;
			int vertexX = vertex % stride;
			int vertexZ = vertex / stride;
			if (vertexX > 0)
			{
				TryEnqueueHeightFillOutline(vertex - 1, mark, generation, painted, queue);
			}
			if (vertexX < width)
			{
				TryEnqueueHeightFillOutline(vertex + 1, mark, generation, painted, queue);
			}
			if (vertexZ > 0)
			{
				TryEnqueueHeightFillOutline(vertex - stride, mark, generation, painted, queue);
			}
			if (vertexZ < depth)
			{
				TryEnqueueHeightFillOutline(vertex + stride, mark, generation, painted, queue);
			}
		}

		if (visitedCount != unpainted.Count)
		{
			return null;
		}

		centroidX /= unpainted.Count;
		centroidZ /= unpainted.Count;
		floodClickVertex = unpainted[0];
		double clickDistance = double.MaxValue;
		for (int nodeIndex = 0; nodeIndex < unpainted.Count; nodeIndex++)
		{
			int vertex = unpainted[nodeIndex];
			double deltaX = vertex % stride - centroidX;
			double deltaZ = vertex / stride - centroidZ;
			double distance = deltaX * deltaX + deltaZ * deltaZ;
			if (distance < clickDistance)
			{
				clickDistance = distance;
				floodClickVertex = vertex;
			}
		}

		return operations;
	}

	private static void TryEnqueueHeightFillOutline(
		int vertex,
		int[] mark,
		int generation,
		bool[] painted,
		Queue<int> queue)
	{
		if (painted[vertex] || mark[vertex] != generation)
		{
			return;
		}

		painted[vertex] = true;
		queue.Enqueue(vertex);
	}

	private static void TryEnqueueHeightFillRegion(
		int vertex,
		int currentVertex,
		int swatch,
		BuildContext context,
		bool[] regionVisited,
		Queue<int> queue)
	{
		if (regionVisited[vertex] || context.CurrentGround[vertex] != swatch)
		{
			return;
		}

		if (MathF.Abs(context.CurrentHeights[vertex] - context.CurrentHeights[currentVertex]) >= 1.0f)
		{
			return;
		}

		regionVisited[vertex] = true;
		queue.Enqueue(vertex);
	}

	private class HeightLevelPlanSet
	{
		public float Level;
		public List<BlockHeightPlan> Plans = new();
	}

	private class HeightPrepassSnapshot
	{
		public float[] CurrentHeights = Array.Empty<float>();
		public int[] CurrentGround = Array.Empty<int>();
		public int[] CurrentCliff = Array.Empty<int>();
		public int GroundMatchCount;
		public int CliffMatchCount;
		public int SequenceCounter;
		public double EstimatedVideoSeconds;
		public double EstimatedScheduleSeconds;
		public double EstimatedCursorGlideSeconds;
		public double EstimatedUxPointerSeconds;
		public double EstimatedCameraPanSeconds;
		public double EstimatedCameraZoomSeconds;
		public int PlannedUxAdjustmentCount;
		public int PlannedHotkeyAdjustmentCount;
		public List<TerrainTutorialEvent> Events = new();
		public TimelineSimulation Timeline;
		public CursorState Cursor = new();
	}

	private static HeightPrepassSnapshot CaptureHeightPrepassSnapshot(BuildContext context)
	{
		return new HeightPrepassSnapshot
		{
			CurrentHeights = (float[])context.CurrentHeights.Clone(),
			CurrentGround = (int[])context.CurrentGround.Clone(),
			CurrentCliff = (int[])context.CurrentCliff.Clone(),
			GroundMatchCount = context.GroundMatchCount,
			CliffMatchCount = context.CliffMatchCount,
			SequenceCounter = context.SequenceCounter,
			EstimatedVideoSeconds = context.EstimatedVideoSeconds,
			EstimatedScheduleSeconds = context.EstimatedScheduleSeconds,
			EstimatedCursorGlideSeconds = context.EstimatedCursorGlideSeconds,
			EstimatedUxPointerSeconds = context.EstimatedUxPointerSeconds,
			EstimatedCameraPanSeconds = context.EstimatedCameraPanSeconds,
			EstimatedCameraZoomSeconds = context.EstimatedCameraZoomSeconds,
			PlannedUxAdjustmentCount = context.PlannedUxAdjustmentCount,
			PlannedHotkeyAdjustmentCount = context.PlannedHotkeyAdjustmentCount,
			Events = new List<TerrainTutorialEvent>(context.Replay.Events),
			Timeline = context.Timeline,
			Cursor = CloneCursor(context.Cursor)
		};
	}

	private static void RestoreHeightPrepassSnapshot(BuildContext context, HeightPrepassSnapshot snapshot)
	{
		Array.Copy(snapshot.CurrentHeights, context.CurrentHeights, context.CurrentHeights.Length);
		Array.Copy(snapshot.CurrentGround, context.CurrentGround, context.CurrentGround.Length);
		Array.Copy(snapshot.CurrentCliff, context.CurrentCliff, context.CurrentCliff.Length);
		context.GroundMatchCount = snapshot.GroundMatchCount;
		context.CliffMatchCount = snapshot.CliffMatchCount;
		context.SequenceCounter = snapshot.SequenceCounter;
		context.EstimatedVideoSeconds = snapshot.EstimatedVideoSeconds;
		context.EstimatedScheduleSeconds = snapshot.EstimatedScheduleSeconds;
		context.EstimatedCursorGlideSeconds = snapshot.EstimatedCursorGlideSeconds;
		context.EstimatedUxPointerSeconds = snapshot.EstimatedUxPointerSeconds;
		context.EstimatedCameraPanSeconds = snapshot.EstimatedCameraPanSeconds;
		context.EstimatedCameraZoomSeconds = snapshot.EstimatedCameraZoomSeconds;
		context.PlannedUxAdjustmentCount = snapshot.PlannedUxAdjustmentCount;
		context.PlannedHotkeyAdjustmentCount = snapshot.PlannedHotkeyAdjustmentCount;
		context.Replay.Events.Clear();
		context.Replay.Events.AddRange(snapshot.Events);
		context.Timeline = snapshot.Timeline;
		context.Cursor = CloneCursor(snapshot.Cursor);
	}

	private static HeightCoverWorkspace CreateHeightCoverWorkspace(
		BuildContext context,
		float[] planningHeights,
		BlockBrushShape[] shapes,
		bool[] fixedVertices)
	{
		var workspace = new HeightCoverWorkspace
		{
			Heights = planningHeights,
			TargetHeights = context.TargetHeights,
			Need = new bool[context.VertexCount],
			Good = new bool[context.VertexCount],
			Fixed = fixedVertices,
			BadCell = new bool[context.Width * context.Depth],
			BadPrefix = new int[(context.Width + 1) * (context.Depth + 1)],
			GoodPrefix = new int[(context.Width + 2) * (context.Depth + 2)],
			CollateralPrefix = new int[(context.Width + 2) * (context.Depth + 2)],
			Shapes = shapes,
			Width = context.Width,
			Depth = context.Depth,
			Stride = context.Stride,
			VertexCount = context.VertexCount,
			Margin = HeightCoverMargin
		};
		for (int vertex = 0; vertex < context.VertexCount; vertex++)
		{
			workspace.Need[vertex] = !fixedVertices[vertex] && MathF.Abs(planningHeights[vertex]) > HeightCoverMargin;
		}

		return workspace;
	}

	private static List<HeightLevelPlanSet> PlanAllHeightLevels(
		BuildContext context,
		float[] planningHeights,
		BlockBrushShape[] shapes,
		bool[] fixedVertices,
		out int leftoverNeededCount)
	{
		HeightCoverWorkspace workspace = CreateHeightCoverWorkspace(context, planningHeights, shapes, fixedVertices);
		var levelKeys = new SortedSet<int>();
		for (int vertex = 0; vertex < context.VertexCount; vertex++)
		{
			levelKeys.Add((int)MathF.Round(planningHeights[vertex] * 2f));
		}

		var levels = new List<HeightLevelPlanSet>();
		foreach (int levelKey in levelKeys)
		{
			float level = levelKey * 0.5f;
			int goodVertexCount = 0;
			for (int vertex = 0; vertex < context.VertexCount; vertex++)
			{
				bool good = workspace.Need[vertex] && MathF.Abs(planningHeights[vertex] - level) <= HeightCoverMargin;
				workspace.Good[vertex] = good;
				if (good)
				{
					goodVertexCount++;
				}
			}

			if (goodVertexCount == 0)
			{
				continue;
			}

			workspace.PenalizeCollateral = goodVertexCount <= HeightBlockSparseLevelMaximumVertices;
			workspace.BuildBadPrefix(level);
			if (workspace.PenalizeCollateral)
			{
				workspace.BuildCollateralPrefix(level);
			}

			List<BlockHeightPlan> levelPlans = PlanHeightBlocksForLevel(workspace, level);
			if (levelPlans.Count > 0)
			{
				levels.Add(new HeightLevelPlanSet
				{
					Level = level,
					Plans = levelPlans
				});
			}
		}

		leftoverNeededCount = 0;
		for (int vertex = 0; vertex < context.VertexCount; vertex++)
		{
			if (workspace.Need[vertex])
			{
				leftoverNeededCount++;
			}
		}

		return levels;
	}

	private static int CountHeightLevelPlans(List<HeightLevelPlanSet> levels)
	{
		int count = 0;
		for (int levelIndex = 0; levelIndex < levels.Count; levelIndex++)
		{
			count += levels[levelIndex].Plans.Count;
		}

		return count;
	}

	private static void ExecuteHeightLevelPlans(BuildContext context, List<HeightLevelPlanSet> levels)
	{
		for (int levelIndex = 0; levelIndex < levels.Count; levelIndex++)
		{
			HeightLevelPlanSet levelSet = levels[levelIndex];
			ExecuteHeightBlockPlans(context, levelSet.Plans);
		}
	}

	private static void BuildHeightsWithRealTools(BuildContext context)
	{
		BlockBrushShape[] shapes = CreateBlockBrushShapes();
		float[] planningHeights = BuildWaterAwarePlanningHeights(context);
		bool[] noFixedVertices = new bool[context.VertexCount];
		List<HeightLevelPlanSet> baselineLevels = PlanAllHeightLevels(
			context,
			planningHeights,
			shapes,
			noFixedVertices,
			out int baselineLeftoverCount);
		int baselinePlanCount = CountHeightLevelPlans(baselineLevels);
		int baselineCost = baselinePlanCount + baselineLeftoverCount * HeightFillLeftoverVertexCost;
		if (context.Width >= MaxBlockBrushSpan && context.Depth >= MaxBlockBrushSpan)
		{
			HeightPrepassSnapshot coarseSnapshot = CaptureHeightPrepassSnapshot(context);
			int coarsePatchCount = EmitCoarseSmoothHeightPlan(context);
			if (coarsePatchCount > 0 && coarsePatchCount < baselineCost && ComputeMaximumHeightError(context) <= HeightCoverMargin)
			{
				EmitContinuousHeightFixes(context);
				return;
			}

			RestoreHeightPrepassSnapshot(context, coarseSnapshot);
		}

		if (baselinePlanCount > 0 && context.Target.Textures.Count > 1)
		{
			float minimumEfficiency = HeightFillMinimumNodesPerEvent;
			HeightPrepassSnapshot snapshot = CaptureHeightPrepassSnapshot(context);
			int startingEventCount = context.Replay.Events.Count;
			ApplyHeightFillPrepass(
				context,
				planningHeights,
				minimumEfficiency,
				startingEventCount,
				out int prepassWork,
				out int heightFillClicks);
			if (prepassWork > 0)
			{
				bool[] fixedVertices = new bool[context.VertexCount];
				for (int vertex = 0; vertex < context.VertexCount; vertex++)
				{
					fixedVertices[vertex] = MathF.Abs(planningHeights[vertex] - context.CurrentHeights[vertex]) <= HeightCoverMargin;
				}

				List<HeightLevelPlanSet> residualLevels = PlanAllHeightLevels(
					context,
					planningHeights,
					shapes,
					fixedVertices,
					out int residualLeftoverCount);
				int residualPlanCount = CountHeightLevelPlans(residualLevels);

				int residualCost = heightFillClicks
				                   + residualPlanCount
				                   + residualLeftoverCount * HeightFillLeftoverVertexCost;
				if (residualCost < baselineCost)
				{
					ExecuteHeightLevelPlans(context, residualLevels);
					EmitContinuousHeightFixes(context);
					return;
				}

				RestoreHeightPrepassSnapshot(context, snapshot);
			}
		}

		ExecuteHeightLevelPlans(context, baselineLevels);
		EmitContinuousHeightFixes(context);
	}

	private class CoarseSmoothPatchPlan
	{
		public int CenterX;
		public int CenterZ;
	}

	private static int EmitCoarseSmoothHeightPlan(BuildContext context)
	{
		int width = context.Width;
		int depth = context.Depth;
		int stride = context.Stride;
		int vertexCount = context.VertexCount;
		int patchCount = 0;
		int dominantRoundedHeight = FindDominantRoundedTargetHeight(context, out int dominantRoundedCount);
		int startLevel = (int)MathF.Round(context.CurrentHeights[0]);
		bool uniformStart = true;
		for (int vertex = 0; vertex < vertexCount; vertex++)
		{
			if (MathF.Abs(context.CurrentHeights[vertex] - startLevel) > 0.001f)
			{
				uniformStart = false;
				break;
			}
		}

		if (uniformStart
		    && dominantRoundedCount >= context.VertexCount * CoarseBaseMinimumShare
		    && dominantRoundedHeight != startLevel
		    && Math.Abs(dominantRoundedHeight - startLevel) <= HeightFillMaximumClicks)
		{
			int clickCount = Math.Abs(dominantRoundedHeight - startLevel);
			float delta = dominantRoundedHeight > startLevel ? 1f : -1f;
			int clickX = width / 2;
			int clickZ = depth / 2;
			int vertexWidth = width + 1;
			int vertexDepth = depth + 1;
			for (int click = 0; click < clickCount; click++)
			{
				float oldHeight = context.CurrentHeights[clickZ * stride + clickX];
				for (int vertex = 0; vertex < vertexCount; vertex++)
				{
					context.CurrentHeights[vertex] = Math.Clamp(
						context.CurrentHeights[vertex] + delta,
						TerrainMinimumHeight,
						TerrainMaximumHeight);
				}

				var vertexHeights = new float[vertexWidth * vertexDepth];
				for (int vertexZ = 0; vertexZ <= depth; vertexZ++)
				{
					int vertexRow = vertexZ * stride;
					for (int vertexX = 0; vertexX <= width; vertexX++)
					{
						vertexHeights[vertexZ * vertexWidth + vertexX] = context.CurrentHeights[vertexRow + vertexX];
					}
				}

				var heightPatch = new TerrainTutorialPatch
				{
					CellX = 0,
					CellZ = 0,
					CellWidth = width,
					CellDepth = depth,
					VertexHeights = vertexHeights
				};
				var heightEdit = new PlannedEdit
				{
					Kind = EditKind.HeightFill,
					Tool = "HeightFill",
					ToolFamily = "HeightFill",
					BlockMode = false,
					HeightFillRaises = delta > 0f,
					BlockLevelHeight = context.Timeline.Config.BlockLevelHeight,
					BrushRadius = LargeCursorBrushRadius,
					BrushStrength = context.Timeline.Config.BrushStrength,
					Square = context.Timeline.Config.Square,
					ExactHeight = context.Timeline.Config.ExactHeight,
					CellX = 0,
					CellZ = 0,
					CellWidth = width,
					CellDepth = depth,
					WorldX = (clickX - width * 0.5f) * QuadSize,
					WorldY = oldHeight,
					WorldZ = (clickZ - depth * 0.5f) * QuadSize,
					Sequence = NextSequence(context)
				};
				EmitPatch(context, heightEdit, heightPatch);
				UpdateCursor(context.Cursor, heightEdit);
				patchCount++;
			}
		}

		var peakPlans = BuildCoarsePeakPlans(context, dominantRoundedHeight);
		if (peakPlans.Count > 0)
		{
			patchCount += ExecuteHeightBlockPlans(context, peakPlans);
		}

		var diffMask = new bool[vertexCount];
		int diffCount = 0;
		for (int vertex = 0; vertex < vertexCount; vertex++)
		{
			diffMask[vertex] = MathF.Abs(context.CurrentHeights[vertex] - context.TargetHeights[vertex]) > CoarseSmoothHeightTolerance;
			if (diffMask[vertex])
			{
				diffCount++;
			}
		}

		if (diffCount == 0)
		{
			return patchCount;
		}

		int prefixStride = width + 2;
		int[] diffPrefix = new int[prefixStride * (depth + 2)];
		for (int vertexZ = 0; vertexZ <= depth; vertexZ++)
		{
			int rowSum = 0;
			int previousRow = vertexZ * prefixStride;
			int currentRow = (vertexZ + 1) * prefixStride;
			int vertexRow = vertexZ * stride;
			for (int vertexX = 0; vertexX <= width; vertexX++)
			{
				if (diffMask[vertexRow + vertexX])
				{
					rowSum++;
				}

				diffPrefix[currentRow + vertexX + 1] = diffPrefix[previousRow + vertexX + 1] + rowSum;
			}
		}

		int halfSpan = MaxBlockBrushSpan / 2;
		var smoothPlans = new List<CoarseSmoothPatchPlan>();
		var usedTileCenters = new HashSet<long>();
		bool[] diffVisited = new bool[vertexCount];
		var queue = new Queue<int>();
		for (int start = 0; start < vertexCount; start++)
		{
			if (!diffMask[start] || diffVisited[start])
			{
				continue;
			}

			diffVisited[start] = true;
			queue.Clear();
			queue.Enqueue(start);
			int minimumX = width;
			int maximumX = 0;
			int minimumZ = depth;
			int maximumZ = 0;
			while (queue.Count > 0)
			{
				int vertex = queue.Dequeue();
				int vertexX = vertex % stride;
				int vertexZ = vertex / stride;
				minimumX = Math.Min(minimumX, vertexX);
				maximumX = Math.Max(maximumX, vertexX);
				minimumZ = Math.Min(minimumZ, vertexZ);
				maximumZ = Math.Max(maximumZ, vertexZ);
				if (vertexX > 0)
				{
					TryEnqueueDiffVertex(vertex - 1, diffMask, diffVisited, queue);
				}

				if (vertexX < width)
				{
					TryEnqueueDiffVertex(vertex + 1, diffMask, diffVisited, queue);
				}

				if (vertexZ > 0)
				{
					TryEnqueueDiffVertex(vertex - stride, diffMask, diffVisited, queue);
				}

				if (vertexZ < depth)
				{
					TryEnqueueDiffVertex(vertex + stride, diffMask, diffVisited, queue);
				}
			}

			List<int> centersX = CreateCoarseCoverCenters(minimumX, maximumX, width, halfSpan);
			List<int> centersZ = CreateCoarseCoverCenters(minimumZ, maximumZ, depth, halfSpan);
			for (int centerZIndex = 0; centerZIndex < centersZ.Count; centerZIndex++)
			{
				int centerZ = centersZ[centerZIndex];
				for (int centerXIndex = 0; centerXIndex < centersX.Count; centerXIndex++)
				{
					int centerX = centersX[centerXIndex];
					int minimumVertexX = centerX - halfSpan;
					int maximumVertexX = centerX + halfSpan;
					int minimumVertexZ = centerZ - halfSpan;
					int maximumVertexZ = centerZ + halfSpan;
					if (CountPrefixRectangle(diffPrefix, prefixStride, minimumVertexX, minimumVertexZ, maximumVertexX, maximumVertexZ) == 0)
					{
						continue;
					}

					long tileKey = ((long)centerZ << 32) | (uint)centerX;
					if (!usedTileCenters.Add(tileKey))
					{
						continue;
					}

					smoothPlans.Add(new CoarseSmoothPatchPlan
					{
						CenterX = centerX,
						CenterZ = centerZ
					});
				}
			}
		}

		List<CoarseSmoothPatchPlan> orderedSmoothPlans = SortCoarseSmoothPatchPlans(context, smoothPlans);
		for (int planIndex = 0; planIndex < orderedSmoothPlans.Count; planIndex++)
		{
			CoarseSmoothPatchPlan plan = orderedSmoothPlans[planIndex];
			int cellX = plan.CenterX - halfSpan;
			int cellZ = plan.CenterZ - halfSpan;
			int patchWidth = halfSpan * 2;
			int patchDepth = halfSpan * 2;
			int vertexWidth = patchWidth + 1;
			int vertexDepth = patchDepth + 1;
			bool differs = false;
			for (int localZ = 0; localZ < vertexDepth && !differs; localZ++)
			{
				int vertexRow = (cellZ + localZ) * stride;
				for (int localX = 0; localX < vertexWidth; localX++)
				{
					int vertex = vertexRow + cellX + localX;
					if (MathF.Abs(context.CurrentHeights[vertex] - context.TargetHeights[vertex]) > 0.001f)
					{
						differs = true;
						break;
					}
				}
			}

			if (!differs)
			{
				continue;
			}

			int centerVertex = plan.CenterZ * stride + plan.CenterX;
			float oldHeight = context.CurrentHeights[centerVertex];
			var vertexHeights = new float[vertexWidth * vertexDepth];
			for (int localZ = 0; localZ < vertexDepth; localZ++)
			{
				int vertexRow = (cellZ + localZ) * stride;
				for (int localX = 0; localX < vertexWidth; localX++)
				{
					int vertex = vertexRow + cellX + localX;
					float targetHeight = context.TargetHeights[vertex];
					vertexHeights[localZ * vertexWidth + localX] = targetHeight;
					context.CurrentHeights[vertex] = targetHeight;
				}
			}

			var smoothPatch = new TerrainTutorialPatch
			{
				CellX = cellX,
				CellZ = cellZ,
				CellWidth = patchWidth,
				CellDepth = patchDepth,
				VertexHeights = vertexHeights
			};
			var smoothEdit = new PlannedEdit
			{
				Kind = EditKind.HeightSmoothExact,
				Tool = "Smooth",
				ToolFamily = "Smooth",
				BlockMode = false,
				BlockLevelHeight = context.Timeline.Config.BlockLevelHeight,
				BrushRadius = MaxBlockBrushSpan,
				BrushStrength = 1f,
				Square = true,
				ExactHeight = 0f,
				CellX = cellX,
				CellZ = cellZ,
				CellWidth = patchWidth,
				CellDepth = patchDepth,
				WorldX = (plan.CenterX - width * 0.5f) * QuadSize,
				WorldY = oldHeight,
				WorldZ = (plan.CenterZ - depth * 0.5f) * QuadSize,
				Sequence = NextSequence(context)
			};
			EmitPatch(context, smoothEdit, smoothPatch);
			UpdateCursor(context.Cursor, smoothEdit);
			patchCount++;
		}

		return patchCount;
	}

	private static int FindDominantRoundedTargetHeight(BuildContext context, out int count)
	{
		var counts = new Dictionary<int, int>();
		for (int vertex = 0; vertex < context.VertexCount; vertex++)
		{
			int rounded = (int)MathF.Round(context.TargetHeights[vertex]);
			counts.TryGetValue(rounded, out int existing);
			counts[rounded] = existing + 1;
		}

		int bestHeight = 0;
		int bestCount = -1;
		foreach (KeyValuePair<int, int> entry in counts)
		{
			if (entry.Value > bestCount)
			{
				bestCount = entry.Value;
				bestHeight = entry.Key;
			}
		}

		count = Math.Max(0, bestCount);
		return bestHeight;
	}

	private static List<BlockHeightPlan> BuildCoarsePeakPlans(BuildContext context, int dominantRoundedHeight)
	{
		int width = context.Width;
		int depth = context.Depth;
		int stride = context.Stride;
		int vertexCount = context.VertexCount;
		var eligible = new bool[vertexCount];
		var visited = new bool[vertexCount];
		for (int vertex = 0; vertex < vertexCount; vertex++)
		{
			float targetHeight = context.TargetHeights[vertex];
			int rounded = (int)MathF.Round(targetHeight);
			eligible[vertex] = rounded != dominantRoundedHeight
			                   && MathF.Abs(targetHeight - rounded) <= CoarseFlatTargetTolerance;
		}

		var plans = new List<BlockHeightPlan>();
		var queue = new Queue<int>();
		for (int start = 0; start < vertexCount; start++)
		{
			if (!eligible[start] || visited[start])
			{
				continue;
			}

			int componentLevel = (int)MathF.Round(context.TargetHeights[start]);
			visited[start] = true;
			queue.Clear();
			queue.Enqueue(start);
			int componentSize = 0;
			int minimumX = width;
			int maximumX = 0;
			int minimumZ = depth;
			int maximumZ = 0;
			double sumX = 0.0;
			double sumZ = 0.0;
			while (queue.Count > 0)
			{
				int vertex = queue.Dequeue();
				int vertexX = vertex % stride;
				int vertexZ = vertex / stride;
				componentSize++;
				sumX += vertexX;
				sumZ += vertexZ;
				minimumX = Math.Min(minimumX, vertexX);
				maximumX = Math.Max(maximumX, vertexX);
				minimumZ = Math.Min(minimumZ, vertexZ);
				maximumZ = Math.Max(maximumZ, vertexZ);
				if (vertexX > 0)
				{
					TryEnqueueCoarsePeakVertex(vertex - 1, componentLevel, context.TargetHeights, eligible, visited, queue);
				}

				if (vertexX < width)
				{
					TryEnqueueCoarsePeakVertex(vertex + 1, componentLevel, context.TargetHeights, eligible, visited, queue);
				}

				if (vertexZ > 0)
				{
					TryEnqueueCoarsePeakVertex(vertex - stride, componentLevel, context.TargetHeights, eligible, visited, queue);
				}

				if (vertexZ < depth)
				{
					TryEnqueueCoarsePeakVertex(vertex + stride, componentLevel, context.TargetHeights, eligible, visited, queue);
				}
			}

			if (componentSize < CoarsePeakMinimumComponentVertices)
			{
				continue;
			}

			int diameterX = maximumX - minimumX;
			int diameterZ = maximumZ - minimumZ;
			int span = Math.Clamp((int)MathF.Round(MathF.Min(diameterX, diameterZ)), 2, MaxBlockBrushSpan);
			int centerX = Math.Clamp((int)MathF.Round((float)(sumX / componentSize)), 0, width);
			int centerZ = Math.Clamp((int)MathF.Round((float)(sumZ / componentSize)), 0, depth);
			plans.Add(new BlockHeightPlan
			{
				Level = componentLevel,
				Span = span,
				Square = false,
				CursorVertexX = centerX,
				CursorVertexZ = centerZ
			});
		}

		return plans;
	}

	private static void TryEnqueueCoarsePeakVertex(
		int vertex,
		int componentLevel,
		float[] targetHeights,
		bool[] eligible,
		bool[] visited,
		Queue<int> queue)
	{
		if (visited[vertex] || !eligible[vertex] || (int)MathF.Round(targetHeights[vertex]) != componentLevel)
		{
			return;
		}

		visited[vertex] = true;
		queue.Enqueue(vertex);
	}

	private static void TryEnqueueDiffVertex(int vertex, bool[] diffMask, bool[] visited, Queue<int> queue)
	{
		if (visited[vertex] || !diffMask[vertex])
		{
			return;
		}

		visited[vertex] = true;
		queue.Enqueue(vertex);
	}

	private static List<int> CreateCoarseCoverCenters(int minimumCoord, int maximumCoord, int limit, int halfSpan)
	{
		int maximumCenter = limit - halfSpan;
		int firstCenter = Math.Clamp(minimumCoord + halfSpan, halfSpan, maximumCenter);
		int lastCenter = Math.Clamp(maximumCoord - halfSpan, halfSpan, maximumCenter);
		var centers = new List<int> { firstCenter };
		int currentCenter = firstCenter;
		while (currentCenter < lastCenter)
		{
			currentCenter = Math.Min(lastCenter, currentCenter + halfSpan * 2 + 1);
			centers.Add(currentCenter);
		}

		return centers;
	}

	private static int CountPrefixRectangle(int[] prefix, int prefixStride, int minimumX, int minimumZ, int maximumX, int maximumZ)
	{
		int topRight = prefix[minimumZ * prefixStride + maximumX + 1];
		int bottomRight = prefix[(maximumZ + 1) * prefixStride + maximumX + 1];
		int topLeft = prefix[minimumZ * prefixStride + minimumX];
		int bottomLeft = prefix[(maximumZ + 1) * prefixStride + minimumX];
		return bottomRight - topRight - bottomLeft + topLeft;
	}

	private static List<CoarseSmoothPatchPlan> SortCoarseSmoothPatchPlans(BuildContext context, List<CoarseSmoothPatchPlan> plans)
	{
		var ordered = new List<CoarseSmoothPatchPlan>(plans.Count);
		var used = new bool[plans.Count];
		float cursorWorldX = context.Cursor.HasState ? context.Cursor.WorldX : 0f;
		float cursorWorldZ = context.Cursor.HasState ? context.Cursor.WorldZ : 0f;
		for (int step = 0; step < plans.Count; step++)
		{
			int bestIndex = -1;
			double bestDistance = double.MaxValue;
			for (int index = 0; index < plans.Count; index++)
			{
				if (used[index])
				{
					continue;
				}

				CoarseSmoothPatchPlan candidate = plans[index];
				float candidateWorldX = (candidate.CenterX - context.Width * 0.5f) * QuadSize;
				float candidateWorldZ = (candidate.CenterZ - context.Depth * 0.5f) * QuadSize;
				double deltaX = candidateWorldX - cursorWorldX;
				double deltaZ = candidateWorldZ - cursorWorldZ;
				double distance = deltaX * deltaX + deltaZ * deltaZ;
				if (distance < bestDistance)
				{
					bestDistance = distance;
					bestIndex = index;
				}
			}

			used[bestIndex] = true;
			CoarseSmoothPatchPlan chosen = plans[bestIndex];
			ordered.Add(chosen);
			cursorWorldX = (chosen.CenterX - context.Width * 0.5f) * QuadSize;
			cursorWorldZ = (chosen.CenterZ - context.Depth * 0.5f) * QuadSize;
		}

		return ordered;
	}

	private static float ComputeMaximumHeightError(BuildContext context)
	{
		float maximumError = 0f;
		for (int vertex = 0; vertex < context.VertexCount; vertex++)
		{
			float error = MathF.Abs(context.CurrentHeights[vertex] - context.TargetHeights[vertex]);
			if (error > maximumError)
			{
				maximumError = error;
			}
		}

		return maximumError;
	}

	private static float[] BuildWaterAwarePlanningHeights(BuildContext context)
	{
		var planningHeights = (float[])context.TargetHeights.Clone();
		int width = context.Width;
		int depth = context.Depth;
		int cellCount = width * depth;
		if (context.Target.WaterModes.Length < cellCount || context.Target.WaterSurfaceHeights.Length < cellCount)
		{
			return planningHeights;
		}

		int stride = context.Stride;
		for (int cellZ = 0; cellZ < depth; cellZ++)
		{
			for (int cellX = 0; cellX < width; cellX++)
			{
				int cellIndex = cellZ * width + cellX;
				if (context.Target.WaterModes[cellIndex] == 0)
				{
					continue;
				}

				int northWestIndex = cellZ * stride + cellX;
				float northWest = context.TargetHeights[northWestIndex];
				float northEast = context.TargetHeights[northWestIndex + 1];
				float southWest = context.TargetHeights[northWestIndex + stride];
				float southEast = context.TargetHeights[northWestIndex + stride + 1];
				float minimumCorner = MathF.Min(MathF.Min(northWest, northEast), MathF.Min(southWest, southEast));
				float maximumCorner = MathF.Max(MathF.Max(northWest, northEast), MathF.Max(southWest, southEast));
				float targetCenter = (northWest + northEast + southEast + southWest) * 0.25f;
				int targetTier = Math.Clamp((int)MathF.Round(targetCenter / TerrainCellTierHeight), -16, 16);
				float targetSurface = targetTier * TerrainCellTierHeight + context.Target.WaterSurfaceHeights[cellIndex];
				if (targetCenter >= targetSurface - 0.001f || targetTier * TerrainCellTierHeight >= targetSurface - 0.001f)
				{
					continue;
				}

				float selectedLevel = float.NaN;
				float bestError = float.MaxValue;
				int minimumLevelKey = (int)MathF.Floor(minimumCorner * 2f) - 2;
				int maximumLevelKey = (int)MathF.Ceiling(maximumCorner * 2f) + 2;
				for (int levelKey = minimumLevelKey; levelKey <= maximumLevelKey; levelKey++)
				{
					float roundedLevel = levelKey * 0.5f;
					if (MathF.Round(roundedLevel / TerrainCellTierHeight) != targetTier)
					{
						continue;
					}

					if (roundedLevel >= targetSurface - 0.001f)
					{
						continue;
					}

					float error = MathF.Max(
						MathF.Max(MathF.Abs(roundedLevel - northWest), MathF.Abs(roundedLevel - northEast)),
						MathF.Max(MathF.Abs(roundedLevel - southWest), MathF.Abs(roundedLevel - southEast)));
					if (error > HeightCoverMargin - 0.02f || error >= bestError)
					{
						continue;
					}

					bestError = error;
					selectedLevel = roundedLevel;
				}

				if (float.IsNaN(selectedLevel))
				{
					continue;
				}

				planningHeights[northWestIndex] = selectedLevel;
				planningHeights[northWestIndex + 1] = selectedLevel;
				planningHeights[northWestIndex + stride] = selectedLevel;
				planningHeights[northWestIndex + stride + 1] = selectedLevel;
			}
		}

		return planningHeights;
	}

	private static BlockBrushShape[] CreateBlockBrushShapes()
	{
		var shapes = new BlockBrushShape[MaxBlockBrushSpan + 1];
		for (int span = 1; span <= MaxBlockBrushSpan; span++)
		{
			int minimumCellOffset = (span % 2) == 0 ? -(span / 2) : -((span - 1) / 2);
			var cellDx = new List<int>();
			var cellDz = new List<int>();
			var vertexDx = new List<int>();
			var vertexDz = new List<int>();
			var seenVertices = new HashSet<(int X, int Z)>();
			float radius = span * 0.5f;
			for (int offsetZ = 0; offsetZ < span; offsetZ++)
			{
				for (int offsetX = 0; offsetX < span; offsetX++)
				{
					int cellOffsetX = minimumCellOffset + offsetX;
					int cellOffsetZ = minimumCellOffset + offsetZ;
					float centerX = cellOffsetX + 0.5f;
					float centerZ = cellOffsetZ + 0.5f;
					if (centerX * centerX + centerZ * centerZ > radius * radius)
					{
						continue;
					}

					cellDx.Add(cellOffsetX);
					cellDz.Add(cellOffsetZ);
					AddUniqueVertexOffset(cellOffsetX, cellOffsetZ, seenVertices, vertexDx, vertexDz);
					AddUniqueVertexOffset(cellOffsetX + 1, cellOffsetZ, seenVertices, vertexDx, vertexDz);
					AddUniqueVertexOffset(cellOffsetX, cellOffsetZ + 1, seenVertices, vertexDx, vertexDz);
					AddUniqueVertexOffset(cellOffsetX + 1, cellOffsetZ + 1, seenVertices, vertexDx, vertexDz);
				}
			}

			shapes[span] = new BlockBrushShape
			{
				Span = span,
				MinCellOffset = minimumCellOffset,
				RoundCellDx = cellDx.ToArray(),
				RoundCellDz = cellDz.ToArray(),
				RoundVertexDx = vertexDx.ToArray(),
				RoundVertexDz = vertexDz.ToArray()
			};
		}

		return shapes;
	}

	private static void AddUniqueVertexOffset(
		int offsetX,
		int offsetZ,
		HashSet<(int X, int Z)> seen,
		List<int> vertexDx,
		List<int> vertexDz)
	{
		if (!seen.Add((offsetX, offsetZ)))
		{
			return;
		}

		vertexDx.Add(offsetX);
		vertexDz.Add(offsetZ);
	}

	private static List<BlockHeightPlan> PlanHeightBlocksForLevel(HeightCoverWorkspace workspace, float level)
	{
		var plans = new List<BlockHeightPlan>();
		var deferred = new bool[workspace.VertexCount];
		workspace.RebuildGoodPrefix();
		int blocksSinceRefresh = 0;
		while (true)
		{
			int scan = 0;
			bool placedInPass = false;
			while (true)
			{
				while (scan < workspace.VertexCount && !(workspace.Good[scan] && !deferred[scan]))
				{
					scan++;
				}

				if (scan >= workspace.VertexCount)
				{
					break;
				}

				int seedX = scan % workspace.Stride;
				int seedZ = scan / workspace.Stride;
				BlockHeightPlan? best = FindBestHeightBlock(workspace, level, seedX, seedZ);
				if (best == null)
				{
					deferred[scan] = true;
					scan++;
					continue;
				}

				int actualGain = CountTouchedGoodVertices(workspace, best);
				if (actualGain <= 0)
				{
					if (blocksSinceRefresh > 0)
					{
						workspace.RebuildGoodPrefix();
						blocksSinceRefresh = 0;
						continue;
					}

					deferred[scan] = true;
					scan++;
					continue;
				}

				plans.Add(best);
				MarkTouchedVertices(workspace, best, level);
				placedInPass = true;
				blocksSinceRefresh++;
				scan++;
				if (blocksSinceRefresh >= HeightCoverRefreshInterval)
				{
					workspace.RebuildGoodPrefix();
					blocksSinceRefresh = 0;
				}
			}

			if (!placedInPass)
			{
				break;
			}
		}

		return plans;
	}

	private static BlockHeightPlan? FindBestHeightBlock(HeightCoverWorkspace workspace, float level, int seedX, int seedZ)
	{
		int width = workspace.Width;
		int depth = workspace.Depth;
		int stride = workspace.Stride;
		float[] heights = workspace.Heights;
		int bestScore = 0;
		int bestGain = 0;
		int bestSpan = 0;
		int bestCursorX = 0;
		int bestCursorZ = 0;
		bool bestRound = false;
		for (int span = 1; span <= MaxBlockBrushSpan; span++)
		{
			if (span > width || span > depth)
			{
				continue;
			}

			int blockMinX = Math.Max(0, seedX - span);
			int blockMaxX = Math.Min(width - span, seedX);
			int blockMinZ = Math.Max(0, seedZ - span);
			int blockMaxZ = Math.Min(depth - span, seedZ);
			if (blockMinX > blockMaxX || blockMinZ > blockMaxZ)
			{
				continue;
			}

			int minimumCellOffset = workspace.Shapes[span].MinCellOffset;
			for (int blockZ = blockMinZ; blockZ <= blockMaxZ; blockZ++)
			{
				for (int blockX = blockMinX; blockX <= blockMaxX; blockX++)
				{
					if (workspace.CountBadCells(blockX, blockZ, blockX + span, blockZ + span) != 0)
					{
						continue;
					}

					int gain = workspace.CountGoodVertices(blockX, blockZ, blockX + span, blockZ + span);
					int collateral = workspace.PenalizeCollateral
						? workspace.CountCollateralVertices(blockX, blockZ, blockX + span, blockZ + span)
						: 0;
					int score = CalculateHeightBlockScore(gain, collateral);
					if (!IsBetterHeightBlockCandidate(score, gain, span, false, bestScore, bestGain, bestSpan, bestRound))
					{
						continue;
					}

					bestScore = score;
					bestGain = gain;
					bestSpan = span;
					bestCursorX = blockX - minimumCellOffset;
					bestCursorZ = blockZ - minimumCellOffset;
					bestRound = false;
				}
			}
		}

		int minimumX = Math.Max(0, seedX - 1);
		int maximumX = Math.Min(width, seedX + 1);
		int minimumZ = Math.Max(0, seedZ - 1);
		int maximumZ = Math.Min(depth, seedZ + 1);
		float gradientX = heights[seedZ * stride + maximumX] - heights[seedZ * stride + minimumX];
		float gradientZ = heights[maximumZ * stride + seedX] - heights[minimumZ * stride + seedX];
		float gradientLength = MathF.Sqrt(gradientX * gradientX + gradientZ * gradientZ);
		if (gradientLength > 1e-5f)
		{
			gradientX /= gradientLength;
			gradientZ /= gradientLength;
		}
		else
		{
			gradientX = 0f;
			gradientZ = 0f;
		}

		for (int span = 2; span <= MaxBlockBrushSpan; span++)
		{
			if (span > width || span > depth)
			{
				continue;
			}

			BlockBrushShape shape = workspace.Shapes[span];
			if (shape.RoundCellDx.Length == 0)
			{
				continue;
			}

			float radius = span * 0.5f;
			int baseCenterX = (int)MathF.Round(seedX + gradientX * radius);
			int baseCenterZ = (int)MathF.Round(seedZ + gradientZ * radius);
			for (int offsetZ = -RoundCandidateOffsetRadius; offsetZ <= RoundCandidateOffsetRadius; offsetZ++)
			{
				for (int offsetX = -RoundCandidateOffsetRadius; offsetX <= RoundCandidateOffsetRadius; offsetX++)
				{
					int centerX = baseCenterX + offsetX;
					int centerZ = baseCenterZ + offsetZ;
					if (centerX < 0 || centerZ < 0 || centerX > width || centerZ > depth)
					{
						continue;
					}

					bool valid = true;
					for (int index = 0; index < shape.RoundCellDx.Length; index++)
					{
						int cellX = centerX + shape.RoundCellDx[index];
						int cellZ = centerZ + shape.RoundCellDz[index];
						if (cellX < 0 || cellZ < 0 || cellX >= width || cellZ >= depth)
						{
							continue;
						}

						if (workspace.BadCell[cellZ * width + cellX])
						{
							valid = false;
							break;
						}
					}

					if (!valid)
					{
						continue;
					}

					int gain = 0;
					int collateral = 0;
					for (int index = 0; index < shape.RoundVertexDx.Length; index++)
					{
						int vertexX = centerX + shape.RoundVertexDx[index];
						int vertexZ = centerZ + shape.RoundVertexDz[index];
						if (vertexX < 0 || vertexZ < 0 || vertexX > width || vertexZ > depth)
						{
							continue;
						}

						int vertex = vertexZ * stride + vertexX;
						if (workspace.Good[vertex])
						{
							gain++;
						}
						else if (workspace.PenalizeCollateral && MathF.Abs(heights[vertex] - level) > workspace.Margin)
						{
							collateral++;
						}
					}

					int score = CalculateHeightBlockScore(gain, collateral);
					if (!IsBetterHeightBlockCandidate(score, gain, span, true, bestScore, bestGain, bestSpan, bestRound))
					{
						continue;
					}

					bestScore = score;
					bestGain = gain;
					bestSpan = span;
					bestCursorX = centerX;
					bestCursorZ = centerZ;
					bestRound = true;
				}
			}
		}

		if (bestGain <= 0)
		{
			return null;
		}

		return new BlockHeightPlan
		{
			Level = level,
			Span = bestSpan,
			Square = !bestRound,
			CursorVertexX = bestCursorX,
			CursorVertexZ = bestCursorZ
		};
	}

	private static int CalculateHeightBlockScore(int gain, int collateral)
	{
		int allowedCollateral = gain * HeightBlockCollateralAllowance;
		int excessCollateral = Math.Max(0, collateral - allowedCollateral);
		return gain * HeightBlockGainWeight - excessCollateral;
	}

	private static bool IsBetterHeightBlockCandidate(
		int score,
		int gain,
		int span,
		bool round,
		int bestScore,
		int bestGain,
		int bestSpan,
		bool bestRound)
	{
		if (gain <= 0 || score <= 0)
		{
			return false;
		}

		if (score != bestScore)
		{
			return score > bestScore;
		}

		if (gain != bestGain)
		{
			return gain > bestGain;
		}

		if (round != bestRound)
		{
			return !round;
		}

		return span > bestSpan;
	}

	private static int CountTouchedGoodVertices(HeightCoverWorkspace workspace, BlockHeightPlan plan)
	{
		BlockBrushShape shape = workspace.Shapes[plan.Span];
		int count = 0;
		if (plan.Square)
		{
			int minimumX = plan.CursorVertexX + shape.MinCellOffset;
			int minimumZ = plan.CursorVertexZ + shape.MinCellOffset;
			for (int z = minimumZ; z <= minimumZ + plan.Span; z++)
			{
				if (z < 0 || z > workspace.Depth)
				{
					continue;
				}

				int vertexRow = z * workspace.Stride;
				for (int x = minimumX; x <= minimumX + plan.Span; x++)
				{
					if (x < 0 || x > workspace.Width)
					{
						continue;
					}

					if (workspace.Good[vertexRow + x])
					{
						count++;
					}
				}
			}

			return count;
		}

		for (int index = 0; index < shape.RoundVertexDx.Length; index++)
		{
			int vertexX = plan.CursorVertexX + shape.RoundVertexDx[index];
			int vertexZ = plan.CursorVertexZ + shape.RoundVertexDz[index];
			if (vertexX < 0 || vertexZ < 0 || vertexX > workspace.Width || vertexZ > workspace.Depth)
			{
				continue;
			}

			if (workspace.Good[vertexZ * workspace.Stride + vertexX])
			{
				count++;
			}
		}

		return count;
	}

	private static void MarkTouchedVertices(HeightCoverWorkspace workspace, BlockHeightPlan plan, float level)
	{
		BlockBrushShape shape = workspace.Shapes[plan.Span];
		if (plan.Square)
		{
			int minimumX = plan.CursorVertexX + shape.MinCellOffset;
			int minimumZ = plan.CursorVertexZ + shape.MinCellOffset;
			for (int z = minimumZ; z <= minimumZ + plan.Span; z++)
			{
				if (z < 0 || z > workspace.Depth)
				{
					continue;
				}

				int vertexRow = z * workspace.Stride;
				for (int x = minimumX; x <= minimumX + plan.Span; x++)
				{
					if (x < 0 || x > workspace.Width)
					{
						continue;
					}

					MarkTouchedVertex(workspace, vertexRow + x, level);
				}
			}

			return;
		}

		for (int index = 0; index < shape.RoundVertexDx.Length; index++)
		{
			int vertexX = plan.CursorVertexX + shape.RoundVertexDx[index];
			int vertexZ = plan.CursorVertexZ + shape.RoundVertexDz[index];
			if (vertexX < 0 || vertexZ < 0 || vertexX > workspace.Width || vertexZ > workspace.Depth)
			{
				continue;
			}

			MarkTouchedVertex(workspace, vertexZ * workspace.Stride + vertexX, level);
		}
	}

	private static void MarkTouchedVertex(HeightCoverWorkspace workspace, int vertex, float level)
	{
		workspace.Need[vertex] = !workspace.Fixed[vertex] && MathF.Abs(workspace.Heights[vertex] - level) > workspace.Margin;
		workspace.Good[vertex] = false;
	}

	private static int ExecuteHeightBlockPlans(BuildContext context, List<BlockHeightPlan> plans)
	{
		int emittedCount = 0;
		List<BlockHeightPlan> orderedPlans = SortHeightBlockPlans(context, plans);
		foreach (BlockHeightPlan plan in orderedPlans)
		{
			int cursorX = plan.CursorVertexX;
			int cursorZ = plan.CursorVertexZ;
			float worldY = context.CurrentHeights[cursorZ * context.Stride + cursorX];
			TerrainTutorialPatch? patch = SimulateHeightBlock(context, plan, out int groundSwatchIndex, out int cliffSwatchIndex);
			if (patch == null)
			{
				continue;
			}

			var edit = new PlannedEdit
			{
				Kind = EditKind.HeightUniform,
				Tool = "Height",
				ToolFamily = "Height",
				BlockMode = false,
				BlockLevelHeight = 2f,
				BrushRadius = plan.Span,
				BrushStrength = 1f,
				Square = plan.Square,
				ExactHeight = plan.Level,
				GroundSwatchIndex = groundSwatchIndex,
				CliffSwatchIndex = cliffSwatchIndex,
				CellX = patch.CellX,
				CellZ = patch.CellZ,
				CellWidth = patch.CellWidth,
				CellDepth = patch.CellDepth,
				WorldX = (cursorX - context.Width * 0.5f) * QuadSize,
				WorldY = worldY,
				WorldZ = (cursorZ - context.Depth * 0.5f) * QuadSize,
				Sequence = NextSequence(context)
			};
			EmitPatch(context, edit, patch);
			UpdateCursor(context.Cursor, edit);
			emittedCount++;
		}

		return emittedCount;
	}

	private static List<BlockHeightPlan> SortHeightBlockPlans(BuildContext context, List<BlockHeightPlan> plans)
	{
		var groupedPlans = new List<BlockHeightPlan>(plans);
		groupedPlans.Sort((first, second) =>
		{
			int spanComparison = second.Span.CompareTo(first.Span);
			if (spanComparison != 0)
			{
				return spanComparison;
			}

			return second.Square.CompareTo(first.Square);
		});
		var ordered = new List<BlockHeightPlan>(plans.Count);
		int groupStart = 0;
		while (groupStart < groupedPlans.Count)
		{
			int groupEnd = groupStart + 1;
			while (groupEnd < groupedPlans.Count
			       && groupedPlans[groupEnd].Span == groupedPlans[groupStart].Span
			       && groupedPlans[groupEnd].Square == groupedPlans[groupStart].Square)
			{
				groupEnd++;
			}

			int groupCount = groupEnd - groupStart;
			var used = new bool[groupCount];
			float cursorWorldX = context.Cursor.HasState ? context.Cursor.WorldX : 0f;
			float cursorWorldZ = context.Cursor.HasState ? context.Cursor.WorldZ : 0f;
			for (int step = 0; step < groupCount; step++)
			{
				int bestIndex = -1;
				double bestDistance = double.MaxValue;
				for (int index = 0; index < groupCount; index++)
				{
					if (used[index])
					{
						continue;
					}

					BlockHeightPlan candidate = groupedPlans[groupStart + index];
					float candidateWorldX = (candidate.CursorVertexX - context.Width * 0.5f) * QuadSize;
					float candidateWorldZ = (candidate.CursorVertexZ - context.Depth * 0.5f) * QuadSize;
					double deltaX = candidateWorldX - cursorWorldX;
					double deltaZ = candidateWorldZ - cursorWorldZ;
					double distance = deltaX * deltaX + deltaZ * deltaZ;
					if (distance < bestDistance)
					{
						bestDistance = distance;
						bestIndex = index;
					}
				}

				used[bestIndex] = true;
				BlockHeightPlan chosen = groupedPlans[groupStart + bestIndex];
				ordered.Add(chosen);
				cursorWorldX = (chosen.CursorVertexX - context.Width * 0.5f) * QuadSize;
				cursorWorldZ = (chosen.CursorVertexZ - context.Depth * 0.5f) * QuadSize;
			}

			groupStart = groupEnd;
		}

		return ordered;
	}

	private static TerrainTutorialPatch? SimulateHeightBlock(
		BuildContext context,
		BlockHeightPlan plan,
		out int groundSwatchIndex,
		out int cliffSwatchIndex)
	{
		groundSwatchIndex = -1;
		cliffSwatchIndex = -1;
		float targetHeight = Math.Clamp(plan.Level, TerrainMinimumHeight, TerrainMaximumHeight);
		int cellSpan = Math.Max(1, (int)MathF.Round(plan.Span));
		float brushCellX = plan.CursorVertexX;
		float brushCellZ = plan.CursorVertexZ;
		int quadMinX = (int)MathF.Floor((brushCellX - cellSpan * 0.5f) + 0.5f);
		int quadMaxX = quadMinX + cellSpan - 1;
		int quadMinZ = (int)MathF.Floor((brushCellZ - cellSpan * 0.5f) + 0.5f);
		int quadMaxZ = quadMinZ + cellSpan - 1;
		float radius = cellSpan * 0.5f;
		float radiusSquared = radius * radius;
		int stride = context.Stride;
		int minimumCellX = int.MaxValue;
		int minimumCellZ = int.MaxValue;
		int maximumCellX = int.MinValue;
		int maximumCellZ = int.MinValue;
		var changedCells = new List<int>();
		bool changed = false;
		for (int cellZ = quadMinZ; cellZ <= quadMaxZ; cellZ++)
		{
			for (int cellX = quadMinX; cellX <= quadMaxX; cellX++)
			{
				if (cellX < 0 || cellX >= context.Width || cellZ < 0 || cellZ >= context.Depth)
				{
					continue;
				}

				if (!plan.Square)
				{
					float deltaX = (cellX + 0.5f) - brushCellX;
					float deltaZ = (cellZ + 0.5f) - brushCellZ;
					if (deltaX * deltaX + deltaZ * deltaZ > radiusSquared)
					{
						continue;
					}
				}

				int northWest = cellZ * stride + cellX;
				float heightNorthWest = context.CurrentHeights[northWest];
				float heightNorthEast = context.CurrentHeights[northWest + 1];
				float heightSouthEast = context.CurrentHeights[northWest + stride + 1];
				float heightSouthWest = context.CurrentHeights[northWest + stride];
				float centerHeight = (heightNorthWest + heightNorthEast + heightSouthEast + heightSouthWest) * 0.25f;
				if (MathF.Abs(centerHeight - targetHeight) <= 0.001f)
				{
					continue;
				}

				context.CurrentHeights[northWest] = targetHeight;
				context.CurrentHeights[northWest + 1] = targetHeight;
				context.CurrentHeights[northWest + stride + 1] = targetHeight;
				context.CurrentHeights[northWest + stride] = targetHeight;
				changed = true;
				changedCells.Add(cellZ * context.Width + cellX);
				minimumCellX = Math.Min(minimumCellX, cellX);
				minimumCellZ = Math.Min(minimumCellZ, cellZ);
				maximumCellX = Math.Max(maximumCellX, cellX);
				maximumCellZ = Math.Max(maximumCellZ, cellZ);
			}
		}

		if (!changed)
		{
			return null;
		}

		bool groundChanged = ApplyHeightBlockTextureWrites(context, changedCells, PaintChannel.Ground, out int chosenGroundSwatch);
		bool cliffChanged = ApplyHeightBlockTextureWrites(context, changedCells, PaintChannel.Cliff, out int chosenCliffSwatch);
		if (groundChanged)
		{
			groundSwatchIndex = chosenGroundSwatch;
		}

		if (cliffChanged)
		{
			cliffSwatchIndex = chosenCliffSwatch;
		}

		int minimumVertexX = minimumCellX;
		int minimumVertexZ = minimumCellZ;
		int maximumVertexX = maximumCellX + 1;
		int maximumVertexZ = maximumCellZ + 1;
		if (cliffChanged)
		{
			minimumVertexX = Math.Max(0, minimumVertexX - 1);
			minimumVertexZ = Math.Max(0, minimumVertexZ - 1);
			maximumVertexX = Math.Min(context.Width, maximumVertexX + 1);
			maximumVertexZ = Math.Min(context.Depth, maximumVertexZ + 1);
		}

		int patchCellX = minimumVertexX;
		int patchCellZ = minimumVertexZ;
		int patchWidth = maximumVertexX - minimumVertexX;
		int patchDepth = maximumVertexZ - minimumVertexZ;
		int vertexWidth = patchWidth + 1;
		int vertexDepth = patchDepth + 1;
		var vertexHeights = new float[vertexWidth * vertexDepth];
		int[]? groundMaterials = groundChanged ? new int[vertexWidth * vertexDepth] : null;
		int[]? cliffMaterials = cliffChanged ? new int[vertexWidth * vertexDepth] : null;
		for (int localZ = 0; localZ < vertexDepth; localZ++)
		{
			int globalZ = patchCellZ + localZ;
			int vertexRow = globalZ * stride;
			for (int localX = 0; localX < vertexWidth; localX++)
			{
				int vertex = vertexRow + patchCellX + localX;
				int patchIndex = localZ * vertexWidth + localX;
				vertexHeights[patchIndex] = context.CurrentHeights[vertex];
				if (groundMaterials != null)
				{
					groundMaterials[patchIndex] = context.CurrentGround[vertex];
				}

				if (cliffMaterials != null)
				{
					cliffMaterials[patchIndex] = context.CurrentCliff[vertex];
				}
			}
		}

		return new TerrainTutorialPatch
		{
			CellX = patchCellX,
			CellZ = patchCellZ,
			CellWidth = patchWidth,
			CellDepth = patchDepth,
			VertexHeights = vertexHeights,
			GroundMaterials = groundMaterials,
			CliffMaterials = cliffMaterials
		};
	}

	private static bool ApplyHeightBlockTextureWrites(
		BuildContext context,
		List<int> changedCells,
		PaintChannel channel,
		out int swatchIndex)
	{
		swatchIndex = -1;
		int[] currentMaterials = channel == PaintChannel.Ground ? context.CurrentGround : context.CurrentCliff;
		int[] targetMaterials = channel == PaintChannel.Ground ? context.TargetGround : context.TargetCliff;
		bool[] visible = channel == PaintChannel.Ground ? context.GroundVisible : context.CliffVisible;
		int width = context.Width;
		int depth = context.Depth;
		int stride = context.Stride;
		int minimumOffset = channel == PaintChannel.Ground ? 0 : -1;
		int maximumOffset = channel == PaintChannel.Ground ? 1 : 2;
		var affectedVertices = new HashSet<int>();
		for (int cellIndex = 0; cellIndex < changedCells.Count; cellIndex++)
		{
			int cellX = changedCells[cellIndex] % width;
			int cellZ = changedCells[cellIndex] / width;
			for (int offsetZ = minimumOffset; offsetZ <= maximumOffset; offsetZ++)
			{
				int vertexZ = cellZ + offsetZ;
				if (vertexZ < 0 || vertexZ > depth)
				{
					continue;
				}

				for (int offsetX = minimumOffset; offsetX <= maximumOffset; offsetX++)
				{
					int vertexX = cellX + offsetX;
					if (vertexX < 0 || vertexX > width)
					{
						continue;
					}

					int vertex = vertexZ * stride + vertexX;
					if (visible[vertex])
					{
						affectedVertices.Add(vertex);
					}
				}
			}
		}

		if (affectedVertices.Count == 0)
		{
			return false;
		}

		var targetCounts = new Dictionary<int, int>();
		foreach (int vertex in affectedVertices)
		{
			IncrementCount(targetCounts, targetMaterials[vertex]);
		}

		int chosenSwatch = GetMajorityKey(targetCounts);
		int gained = 0;
		int spill = 0;
		foreach (int vertex in affectedVertices)
		{
			int currentMaterial = currentMaterials[vertex];
			if (currentMaterial == chosenSwatch)
			{
				continue;
			}

			if (targetMaterials[vertex] == chosenSwatch)
			{
				gained++;
			}
			else
			{
				spill++;
			}
		}

		if (gained <= spill)
		{
			return false;
		}

		foreach (int vertex in affectedVertices)
		{
			if (currentMaterials[vertex] != chosenSwatch)
			{
				currentMaterials[vertex] = chosenSwatch;
			}
		}

		swatchIndex = chosenSwatch;
		return true;
	}

	private static void EmitContinuousHeightFixes(BuildContext context)
	{
		int width = context.Width;
		int depth = context.Depth;
		int stride = context.Stride;
		float falloff = MathF.Sin((1.0f - (0f / ContinuousBrushRadius)) * MathF.PI / 2.0f);
		float delta = ContinuousRaiseStrength * falloff * ContinuousTickSeconds;
		for (int vertexZ = 0; vertexZ <= depth; vertexZ++)
		{
			for (int vertexX = 0; vertexX <= width; vertexX++)
			{
				int vertexIndex = vertexZ * stride + vertexX;
				float difference = context.TargetHeights[vertexIndex] - context.CurrentHeights[vertexIndex];
				if (MathF.Abs(difference) <= HeightCoverMargin)
				{
					continue;
				}

				bool raise = difference > 0f;
				int tickCount = (int)MathF.Round(MathF.Abs(difference) / delta);
				if (tickCount < 1)
				{
					tickCount = 1;
				}

				for (int tick = 0; tick < tickCount; tick++)
				{
					float oldHeight = context.CurrentHeights[vertexIndex];
					float newHeight = raise
						? Math.Clamp(oldHeight + delta, ContinuousMinimumHeight, ContinuousMaximumHeight)
						: Math.Clamp(oldHeight - delta, ContinuousMinimumHeight, ContinuousMaximumHeight);
					context.CurrentHeights[vertexIndex] = newHeight;
					TerrainTutorialPatch patch = BuildSingleVertexHeightPatch(context, vertexX, vertexZ);
					string dragPhase = tick == 0 ? "start" : tick == tickCount - 1 ? "end" : "drag";
					var edit = new PlannedEdit
					{
						Kind = EditKind.HeightExact,
						Tool = raise ? "Raise" : "Lower",
						ToolFamily = raise ? "Raise" : "Lower",
						BlockMode = false,
						BlockLevelHeight = 2f,
						BrushRadius = ContinuousBrushRadius,
						BrushStrength = ContinuousRaiseStrength,
						Square = true,
						ExactHeight = 0f,
						CellX = patch.CellX,
						CellZ = patch.CellZ,
						CellWidth = patch.CellWidth,
						CellDepth = patch.CellDepth,
						WorldX = (vertexX - width * 0.5f) * QuadSize,
						WorldY = oldHeight,
						WorldZ = (vertexZ - depth * 0.5f) * QuadSize,
						DragPhase = dragPhase,
						Sequence = NextSequence(context)
					};
					EmitPatch(context, edit, patch);
					UpdateCursor(context.Cursor, edit);
				}
			}
		}
	}

	private struct WaterCellSample
	{
		public float CenterHeight;
		public float MinCorner;
		public float MaxCorner;
		public int MacroTier;
	}

	private class WaterClickPreview
	{
		public List<int> FilledCells = new();
		public float SurfaceLevel;
		public float ClickY;
		public float WaterHeight;
		public float WorldX;
		public float WorldZ;
		public byte Profile;
	}

	private const float WaterFieldMatchTolerance = 0.055f;
	private const float WaterCliffStepThreshold = TerrainCellTierHeight * 0.70f;
	private const float TerrainCellTierHeight = 3f;
	private const float WaterMinimumDelta = 0.9f;

	private static void BuildWaterWithRealTools(BuildContext context)
	{
		int width = context.Width;
		int depth = context.Depth;
		int cellCount = width * depth;
		if (context.Target.WaterModes.Length < cellCount)
		{
			return;
		}

		bool hasTargetWater = false;
		for (int index = 0; index < cellCount; index++)
		{
			if (context.Target.WaterModes[index] > 0)
			{
				hasTargetWater = true;
				break;
			}
		}

		if (!hasTargetWater)
		{
			return;
		}

		WaterCellSample[] samples = BuildWaterCellSamples(context.CurrentHeights, width, depth, context.Stride);
		var currentModes = new byte[cellCount];
		var currentProfiles = new byte[cellCount];
		var currentFields = new float[cellCount];
		var tried = new bool[cellCount];
		int acceptedClicks = 0;
		int maximumClicks = Math.Max(1, cellCount);
		while (acceptedClicks < maximumClicks)
		{
			int seedIndex = -1;
			for (int index = 0; index < cellCount; index++)
			{
				if (context.Target.WaterModes[index] > 0 && !tried[index] && !IsWaterVerifierMatch(context.Target, currentModes, currentFields, index))
				{
					seedIndex = index;
					break;
				}
			}

			if (seedIndex < 0)
			{
				break;
			}

			int seedX = seedIndex % width;
			int seedZ = seedIndex / width;
			byte profile = context.Target.WaterProfileIndices.Length > seedIndex ? context.Target.WaterProfileIndices[seedIndex] : (byte)0;
			int targetTier = GetHeightGridCellTier(context.TargetHeights, context.Stride, width, seedX, seedZ);
			float targetField = context.Target.WaterSurfaceHeights.Length > seedIndex ? context.Target.WaterSurfaceHeights[seedIndex] : 0f;
			WaterClickPreview? preview = SimulateWaterToolClick(context, samples, seedIndex, profile, targetTier * TerrainCellTierHeight + targetField);
			if (preview == null || preview.FilledCells.Count == 0)
			{
				tried[seedIndex] = true;
				continue;
			}

			int deltaMatches = 0;
			for (int filledIndex = 0; filledIndex < preview.FilledCells.Count; filledIndex++)
			{
				int cellIndex = preview.FilledCells[filledIndex];
				bool matchedBefore = IsWaterVerifierMatch(context.Target, currentModes, currentFields, cellIndex);
				bool targetWater = context.Target.WaterModes[cellIndex] > 0;
				float cellField = MathF.Max(WaterMinimumDelta, preview.SurfaceLevel - samples[cellIndex].MacroTier * TerrainCellTierHeight);
				bool matchedAfter = targetWater && context.Target.WaterSurfaceHeights.Length > cellIndex
					&& MathF.Abs(cellField - context.Target.WaterSurfaceHeights[cellIndex]) <= WaterFieldMatchTolerance;
				deltaMatches += (matchedAfter ? 1 : 0) - (matchedBefore ? 1 : 0);
			}

			if (deltaMatches <= 0)
			{
				int seedFieldKey = (int)MathF.Round(targetField * 100f);
				for (int filledIndex = 0; filledIndex < preview.FilledCells.Count; filledIndex++)
				{
					int cellIndex = preview.FilledCells[filledIndex];
					if (context.Target.WaterModes[cellIndex] == 0 || context.Target.WaterSurfaceHeights.Length <= cellIndex)
					{
						continue;
					}

					int cellFieldKey = (int)MathF.Round(context.Target.WaterSurfaceHeights[cellIndex] * 100f);
					if (Math.Abs(cellFieldKey - seedFieldKey) <= 1)
					{
						tried[cellIndex] = true;
					}
				}

				tried[seedIndex] = true;
				continue;
			}

			for (int filledIndex = 0; filledIndex < preview.FilledCells.Count; filledIndex++)
			{
				int cellIndex = preview.FilledCells[filledIndex];
				currentModes[cellIndex] = 1;
				currentProfiles[cellIndex] = profile;
				currentFields[cellIndex] = MathF.Max(WaterMinimumDelta, preview.SurfaceLevel - samples[cellIndex].MacroTier * TerrainCellTierHeight);
			}

			TerrainTutorialPatch patch = BuildWaterToolPatch(context, currentModes, currentProfiles, currentFields, preview.FilledCells);
			int patchSpan = Math.Max(patch.CellWidth, patch.CellDepth);
			var edit = new PlannedEdit
			{
				Kind = EditKind.Water,
				Tool = "Water",
				ToolFamily = "Water",
				SwatchIndex = profile,
				BrushRadius = patchSpan * QuadSize * 0.5f,
				BrushStrength = 1f,
				Square = false,
				WaterHeight = preview.WaterHeight,
				WorldX = preview.WorldX,
				WorldY = preview.ClickY,
				WorldZ = preview.WorldZ,
				Sequence = NextSequence(context)
			};
			EmitPatch(context, edit, patch);
			UpdateCursor(context.Cursor, edit);
			acceptedClicks++;
		}

		int residualMatchedCount = 0;
		for (int index = 0; index < cellCount; index++)
		{
			if (IsWaterVerifierMatch(context.Target, currentModes, currentFields, index))
			{
				residualMatchedCount++;
			}
		}

		if (residualMatchedCount >= (int)MathF.Ceiling(cellCount * 0.955f))
		{
			return;
		}

		var residualVisited = new bool[cellCount];
		var residualQueue = new Queue<int>();
		var residualCells = new List<int>();
		for (int start = 0; start < cellCount; start++)
		{
			if (residualVisited[start]
			    || context.Target.WaterModes[start] == 0
			    || IsWaterVerifierMatch(context.Target, currentModes, currentFields, start))
			{
				continue;
			}

			residualVisited[start] = true;
			residualQueue.Clear();
			residualQueue.Enqueue(start);
			residualCells.Clear();
			while (residualQueue.Count > 0)
			{
				int cellIndex = residualQueue.Dequeue();
				residualCells.Add(cellIndex);
				int cellX = cellIndex % width;
				int cellZ = cellIndex / width;
				if (cellX > 0)
				{
					TryEnqueueResidualWaterCell(cellIndex - 1, context.Target, currentModes, currentFields, residualVisited, residualQueue);
				}

				if (cellX < width - 1)
				{
					TryEnqueueResidualWaterCell(cellIndex + 1, context.Target, currentModes, currentFields, residualVisited, residualQueue);
				}

				if (cellZ > 0)
				{
					TryEnqueueResidualWaterCell(cellIndex - width, context.Target, currentModes, currentFields, residualVisited, residualQueue);
				}

				if (cellZ < depth - 1)
				{
					TryEnqueueResidualWaterCell(cellIndex + width, context.Target, currentModes, currentFields, residualVisited, residualQueue);
				}
			}

			byte residualProfile = 0;
			double sumX = 0.0;
			double sumZ = 0.0;
			for (int residualIndex = 0; residualIndex < residualCells.Count; residualIndex++)
			{
				int cellIndex = residualCells[residualIndex];
				byte targetMode = context.Target.WaterModes[cellIndex];
				byte targetProfile = context.Target.WaterProfileIndices.Length > cellIndex
					? context.Target.WaterProfileIndices[cellIndex]
					: (byte)0;
				float targetField = context.Target.WaterSurfaceHeights.Length > cellIndex
					? context.Target.WaterSurfaceHeights[cellIndex]
					: 0f;
				currentModes[cellIndex] = targetMode;
				currentProfiles[cellIndex] = targetProfile;
				currentFields[cellIndex] = targetField;
				residualProfile = targetProfile;
				sumX += cellIndex % width;
				sumZ += cellIndex / width;
			}

			TerrainTutorialPatch residualPatch = BuildWaterToolPatch(context, currentModes, currentProfiles, currentFields, residualCells);
			int residualCenterX = Math.Clamp((int)MathF.Round((float)(sumX / residualCells.Count)), 0, width - 1);
			int residualCenterZ = Math.Clamp((int)MathF.Round((float)(sumZ / residualCells.Count)), 0, depth - 1);
			int patchSpan = Math.Max(residualPatch.CellWidth, residualPatch.CellDepth);
			float residualWorldX = (residualCenterX + 0.5f - width * 0.5f) * QuadSize;
			float residualWorldZ = (residualCenterZ + 0.5f - depth * 0.5f) * QuadSize;
			var residualEdit = new PlannedEdit
			{
				Kind = EditKind.Water,
				Tool = "Water",
				ToolFamily = "Water",
				SwatchIndex = residualProfile,
				BrushRadius = patchSpan * QuadSize * 0.5f,
				BrushStrength = 1f,
				Square = false,
				WaterHeight = currentFields[residualCells[0]],
				WorldX = residualWorldX,
				WorldY = SampleCurrentHeight(context, residualWorldX, residualWorldZ),
				WorldZ = residualWorldZ,
				Sequence = NextSequence(context)
			};
			EmitPatch(context, residualEdit, residualPatch);
			UpdateCursor(context.Cursor, residualEdit);
		}
	}

	private static void TryEnqueueResidualWaterCell(
		int cellIndex,
		MapFolderTerrain target,
		byte[] currentModes,
		float[] currentFields,
		bool[] visited,
		Queue<int> queue)
	{
		if (visited[cellIndex]
		    || target.WaterModes[cellIndex] == 0
		    || IsWaterVerifierMatch(target, currentModes, currentFields, cellIndex))
		{
			return;
		}

		visited[cellIndex] = true;
		queue.Enqueue(cellIndex);
	}

	private static bool IsWaterVerifierMatch(MapFolderTerrain target, byte[] currentModes, float[] currentFields, int cellIndex)
	{
		bool targetWater = target.WaterModes.Length > cellIndex && target.WaterModes[cellIndex] > 0;
		bool currentWater = currentModes[cellIndex] > 0;
		if (targetWater != currentWater)
		{
			return false;
		}

		if (!targetWater)
		{
			return true;
		}

		return target.WaterSurfaceHeights.Length > cellIndex
			&& MathF.Abs(currentFields[cellIndex] - target.WaterSurfaceHeights[cellIndex]) <= WaterFieldMatchTolerance;
	}

	private static WaterCellSample[] BuildWaterCellSamples(float[] heights, int width, int depth, int stride)
	{
		var samples = new WaterCellSample[width * depth];
		for (int z = 0; z < depth; z++)
		{
			for (int x = 0; x < width; x++)
			{
				int vertex = z * stride + x;
				float northWest = heights[vertex];
				float northEast = heights[vertex + 1];
				float southWest = heights[vertex + stride];
				float southEast = heights[vertex + stride + 1];
				float centerHeight = Math.Clamp((northWest + northEast + southEast + southWest) * 0.25f, TerrainMinimumHeight, TerrainMaximumHeight);
				samples[z * width + x] = new WaterCellSample
				{
					CenterHeight = centerHeight,
					MinCorner = MathF.Min(MathF.Min(northWest, northEast), MathF.Min(southWest, southEast)),
					MaxCorner = MathF.Max(MathF.Max(northWest, northEast), MathF.Max(southWest, southEast)),
					MacroTier = Math.Clamp((int)MathF.Round(centerHeight / TerrainCellTierHeight), -16, 16)
				};
			}
		}

		return samples;
	}

	private static int GetHeightGridCellTier(float[] heights, int stride, int width, int cellX, int cellZ)
	{
		int vertex = cellZ * stride + cellX;
		float centerHeight = Math.Clamp((heights[vertex] + heights[vertex + 1] + heights[vertex + stride + 1] + heights[vertex + stride]) * 0.25f, TerrainMinimumHeight, TerrainMaximumHeight);
		return Math.Clamp((int)MathF.Round(centerHeight / TerrainCellTierHeight), -16, 16);
	}

	private static WaterClickPreview? SimulateWaterToolClick(
		BuildContext context,
		WaterCellSample[] samples,
		int seedIndex,
		byte profile,
		float desiredSurfaceLevel)
	{
		int width = context.Width;
		int depth = context.Depth;
		int seedX = seedIndex % width;
		int seedZ = seedIndex / width;
		float worldX = (seedX + 0.5f - width * 0.5f) * QuadSize;
		float worldZ = (seedZ + 0.5f - depth * 0.5f) * QuadSize;
		float clickY = SampleCurrentHeight(context, worldX, worldZ);
		float desiredWaterHeight = desiredSurfaceLevel - clickY;
		float waterHeight = Math.Clamp(MathF.Round(desiredWaterHeight * 10f) / 10f, 0.1f, 15f);
		float surfaceLevel = clickY + waterHeight;
		List<int> filledCells = CollectWaterFloodCells(samples, width, depth, seedIndex, surfaceLevel);
		if (filledCells.Count == 0)
		{
			return null;
		}

		float fittedSurfaceLevel = FitWaterLevelToBasin(surfaceLevel, filledCells, samples);
		if (fittedSurfaceLevel > surfaceLevel)
		{
			surfaceLevel = fittedSurfaceLevel;
			filledCells = CollectWaterFloodCells(samples, width, depth, seedIndex, surfaceLevel);
		}

		var submergedCells = new List<int>(filledCells.Count);
		for (int index = 0; index < filledCells.Count; index++)
		{
			int cellIndex = filledCells[index];
			WaterCellSample cell = samples[cellIndex];
			if (cell.CenterHeight >= surfaceLevel - 0.001f)
			{
				continue;
			}

			if (cell.MacroTier * TerrainCellTierHeight >= surfaceLevel - 0.001f)
			{
				continue;
			}

			submergedCells.Add(cellIndex);
		}

		if (submergedCells.Count == 0)
		{
			return null;
		}

		return new WaterClickPreview
		{
			FilledCells = submergedCells,
			SurfaceLevel = surfaceLevel,
			ClickY = clickY,
			WaterHeight = waterHeight,
			WorldX = worldX,
			WorldZ = worldZ,
			Profile = profile
		};
	}

	private static List<int> CollectWaterFloodCells(WaterCellSample[] samples, int width, int depth, int seedIndex, float baseWaterLevel)
	{
		var visited = new bool[samples.Length];
		var queue = new Queue<int>();
		var filledCells = new List<int>();
		visited[seedIndex] = true;
		queue.Enqueue(seedIndex);
		int[] offsetsX = { 0, 0, -1, 1 };
		int[] offsetsZ = { -1, 1, 0, 0 };
		while (queue.Count > 0)
		{
			int cellIndex = queue.Dequeue();
			filledCells.Add(cellIndex);
			int cellX = cellIndex % width;
			int cellZ = cellIndex / width;
			WaterCellSample currentCell = samples[cellIndex];
			for (int direction = 0; direction < 4; direction++)
			{
				int nextX = cellX + offsetsX[direction];
				int nextZ = cellZ + offsetsZ[direction];
				if (nextX < 0 || nextZ < 0 || nextX >= width || nextZ >= depth)
				{
					continue;
				}

				int nextIndex = nextZ * width + nextX;
				if (visited[nextIndex])
				{
					continue;
				}

				WaterCellSample nextCell = samples[nextIndex];
				float deltaHeight = nextCell.CenterHeight - currentCell.CenterHeight;
				bool allowSpread;
				if (deltaHeight <= 0.05f)
				{
					allowSpread = true;
				}
				else
				{
					float internalSpan = nextCell.MaxCorner - nextCell.MinCorner;
					bool isCliffStep = nextCell.MacroTier - currentCell.MacroTier >= 1
						|| deltaHeight >= WaterCliffStepThreshold
						|| internalSpan >= WaterCliffStepThreshold;
					if (!isCliffStep)
					{
						allowSpread = true;
					}
					else
					{
						float obstacleHeight = MathF.Max(nextCell.MaxCorner, nextCell.MacroTier * TerrainCellTierHeight);
						allowSpread = baseWaterLevel >= obstacleHeight;
					}
				}

				if (allowSpread)
				{
					visited[nextIndex] = true;
					queue.Enqueue(nextIndex);
				}
			}
		}

		return filledCells;
	}

	private static float FitWaterLevelToBasin(float waterSurfaceLevel, List<int> filledCells, WaterCellSample[] samples)
	{
		float highestTierFloor = float.MinValue;
		for (int index = 0; index < filledCells.Count; index++)
		{
			WaterCellSample cell = samples[filledCells[index]];
			if (cell.CenterHeight >= waterSurfaceLevel - 0.001f)
			{
				continue;
			}

			float tierFloor = cell.MacroTier * TerrainCellTierHeight;
			if (tierFloor > highestTierFloor)
			{
				highestTierFloor = tierFloor;
			}
		}

		if (highestTierFloor == float.MinValue)
		{
			return waterSurfaceLevel;
		}

		return MathF.Max(waterSurfaceLevel, highestTierFloor + WaterMinimumDelta);
	}

	private static TerrainTutorialPatch BuildWaterToolPatch(
		BuildContext context,
		byte[] currentModes,
		byte[] currentProfiles,
		float[] currentFields,
		List<int> filledCells)
	{
		int width = context.Width;
		int minimumX = int.MaxValue;
		int minimumZ = int.MaxValue;
		int maximumX = int.MinValue;
		int maximumZ = int.MinValue;
		for (int index = 0; index < filledCells.Count; index++)
		{
			int cellIndex = filledCells[index];
			int cellX = cellIndex % width;
			int cellZ = cellIndex / width;
			minimumX = Math.Min(minimumX, cellX);
			minimumZ = Math.Min(minimumZ, cellZ);
			maximumX = Math.Max(maximumX, cellX);
			maximumZ = Math.Max(maximumZ, cellZ);
		}

		int patchWidth = maximumX - minimumX + 1;
		int patchDepth = maximumZ - minimumZ + 1;
		int cellCount = patchWidth * patchDepth;
		var modes = new byte[cellCount];
		var profiles = new byte[cellCount];
		var fields = new float[cellCount];
		for (int localZ = 0; localZ < patchDepth; localZ++)
		{
			int globalZ = minimumZ + localZ;
			for (int localX = 0; localX < patchWidth; localX++)
			{
				int globalX = minimumX + localX;
				int globalIndex = globalZ * width + globalX;
				int localIndex = localZ * patchWidth + localX;
				modes[localIndex] = currentModes[globalIndex];
				profiles[localIndex] = currentProfiles[globalIndex];
				fields[localIndex] = currentFields[globalIndex];
			}
		}

		return new TerrainTutorialPatch
		{
			CellX = minimumX,
			CellZ = minimumZ,
			CellWidth = patchWidth,
			CellDepth = patchDepth,
			WaterModes = modes,
			WaterProfiles = profiles,
			WaterSurfaceHeights = fields
		};
	}

	private static TerrainTutorialPatch? ApplyBlockPaintTool(BuildContext context, PlannedEdit edit, bool[] covered, bool requireTargetGain = true, bool allowRecoverySpill = false)
	{
		int[] currentMaterials = edit.Channel == PaintChannel.Ground ? context.CurrentGround : context.CurrentCliff;
		int[] targetMaterials = edit.Channel == PaintChannel.Ground ? context.TargetGround : context.TargetCliff;
		int brushRadius = Math.Max(1, (int)MathF.Round(edit.BrushRadius));
		edit.BlockMode = true;
		edit.BrushStrength = 10f;
		float rawWorldX = edit.WorldX;
		float rawWorldZ = edit.WorldZ;
		float snappedWorldX = rawWorldX;
		float snappedWorldZ = rawWorldZ;
		edit.WorldY = SampleCurrentHeight(context, rawWorldX, rawWorldZ);
		PaintFootprintMetrics metrics = MeasureBlockPaintFootprint(context, edit.Channel, rawWorldX, rawWorldZ, edit.BrushRadius, edit.Square, edit.MaterialSwatch);
		if (metrics.Modified <= 0)
		{
			return null;
		}

		if (requireTargetGain)
		{
			if (allowRecoverySpill)
			{
				if (metrics.Gain <= metrics.Spill)
				{
					return null;
				}
			}
			else if (!IsPaintSpillAcceptable(metrics, edit.BrushRadius))
			{
				return null;
			}
		}

		float reach = brushRadius + 0.001f;
		int minimumPaintX = Math.Clamp((int)MathF.Floor((rawWorldX - brushRadius) / QuadSize + context.Width * 0.5f), 0, context.Width);
		int maximumPaintX = Math.Clamp((int)MathF.Ceiling((rawWorldX + brushRadius) / QuadSize + context.Width * 0.5f), 0, context.Width);
		int minimumPaintZ = Math.Clamp((int)MathF.Floor((rawWorldZ - brushRadius) / QuadSize + context.Depth * 0.5f), 0, context.Depth);
		int maximumPaintZ = Math.Clamp((int)MathF.Ceiling((rawWorldZ + brushRadius) / QuadSize + context.Depth * 0.5f), 0, context.Depth);
		int nodeMinimumX = int.MaxValue;
		int nodeMinimumZ = int.MaxValue;
		int nodeMaximumX = int.MinValue;
		int nodeMaximumZ = int.MinValue;
		for (int paintZ = minimumPaintZ; paintZ <= maximumPaintZ; paintZ++)
		{
			float nodeWorldZ = (paintZ - context.Depth * 0.5f) * QuadSize;
			for (int paintX = minimumPaintX; paintX <= maximumPaintX; paintX++)
			{
				float nodeWorldX = (paintX - context.Width * 0.5f) * QuadSize;
				bool inside = edit.Square
					? MathF.Abs(nodeWorldX - snappedWorldX) <= reach && MathF.Abs(nodeWorldZ - snappedWorldZ) <= reach
					: Distance(nodeWorldX - snappedWorldX, nodeWorldZ - snappedWorldZ) <= reach;
				if (!inside)
				{
					continue;
				}

				int vertex = paintZ * context.Stride + paintX;
				if (!IsVertexVisible(context, edit.Channel, vertex))
				{
					continue;
				}

				nodeMinimumX = Math.Min(nodeMinimumX, paintX);
				nodeMinimumZ = Math.Min(nodeMinimumZ, paintZ);
				nodeMaximumX = Math.Max(nodeMaximumX, paintX);
				nodeMaximumZ = Math.Max(nodeMaximumZ, paintZ);
				bool matchedBefore = currentMaterials[vertex] == targetMaterials[vertex];
				currentMaterials[vertex] = edit.MaterialSwatch;
				bool matchedAfter = edit.MaterialSwatch == targetMaterials[vertex];
				if (matchedBefore != matchedAfter)
				{
					if (edit.Channel == PaintChannel.Ground)
					{
						context.GroundMatchCount += matchedAfter ? 1 : -1;
					}
					else
					{
						context.CliffMatchCount += matchedAfter ? 1 : -1;
					}
				}

				covered[vertex] = matchedAfter;
			}
		}

		int patchCellX = Math.Min(nodeMinimumX, context.Width - 1);
		int patchCellZ = Math.Min(nodeMinimumZ, context.Depth - 1);
		int patchWidth = Math.Max(1, nodeMaximumX - patchCellX);
		int patchDepth = Math.Max(1, nodeMaximumZ - patchCellZ);
		int vertexWidth = patchWidth + 1;
		int vertexDepth = patchDepth + 1;
		var values = new int[vertexWidth * vertexDepth];
		for (int localZ = 0; localZ < vertexDepth; localZ++)
		{
			int globalZ = patchCellZ + localZ;
			int vertexRow = globalZ * context.Stride;
			for (int localX = 0; localX < vertexWidth; localX++)
			{
				values[localZ * vertexWidth + localX] = currentMaterials[vertexRow + patchCellX + localX];
			}
		}

		edit.CellX = patchCellX;
		edit.CellZ = patchCellZ;
		edit.CellWidth = patchWidth;
		edit.CellDepth = patchDepth;
		var patch = new TerrainTutorialPatch
		{
			CellX = patchCellX,
			CellZ = patchCellZ,
			CellWidth = patchWidth,
			CellDepth = patchDepth
		};
		if (edit.Channel == PaintChannel.Ground)
		{
			patch.GroundMaterials = values;
		}
		else
		{
			patch.CliffMaterials = values;
		}

		return patch;
	}

	private static float RoundAwayFromZero(float value)
	{
		return value >= 0f ? MathF.Floor(value + 0.5f) : MathF.Ceiling(value - 0.5f);
	}

	private static float Distance(float deltaX, float deltaZ)
	{
		return MathF.Sqrt(deltaX * deltaX + deltaZ * deltaZ);
	}

	private static float SampleCurrentHeight(BuildContext context, float worldX, float worldZ)
	{
		float gridX = Math.Clamp(worldX / QuadSize + context.Width * 0.5f, 0f, context.Width);
		float gridZ = Math.Clamp(worldZ / QuadSize + context.Depth * 0.5f, 0f, context.Depth);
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
		return north + (south - north) * fractionZ;
	}

	private static TerrainTutorialPatch BuildSingleVertexHeightPatch(BuildContext context, int vertexX, int vertexZ)
	{
		int cellX = vertexX < context.Width ? vertexX : context.Width - 1;
		int cellZ = vertexZ < context.Depth ? vertexZ : context.Depth - 1;
		int stride = context.Stride;
		int northWest = cellZ * stride + cellX;
		var vertexHeights = new float[4];
		vertexHeights[0] = context.CurrentHeights[northWest];
		vertexHeights[1] = context.CurrentHeights[northWest + 1];
		vertexHeights[2] = context.CurrentHeights[northWest + stride];
		vertexHeights[3] = context.CurrentHeights[northWest + stride + 1];
		return new TerrainTutorialPatch
		{
			CellX = cellX,
			CellZ = cellZ,
			CellWidth = 1,
			CellDepth = 1,
			VertexHeights = vertexHeights
		};
	}
}
