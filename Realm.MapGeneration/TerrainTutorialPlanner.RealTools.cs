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
		public bool[] Need = Array.Empty<bool>();
		public bool[] Good = Array.Empty<bool>();
		public bool[] BadCell = Array.Empty<bool>();
		public int[] BadPrefix = Array.Empty<int>();
		public int[] GoodPrefix = Array.Empty<int>();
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
					float northWest = Heights[vertex];
					float northEast = Heights[vertex + 1];
					float southWest = Heights[vertex + Stride];
					float southEast = Heights[vertex + Stride + 1];
					float minimumCorner = MathF.Min(MathF.Min(northWest, northEast), MathF.Min(southWest, southEast));
					if (minimumCorner < threshold)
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
	}

	private static void BuildHeightsWithRealTools(BuildContext context)
	{
		BlockBrushShape[] shapes = CreateBlockBrushShapes();
		float[] planningHeights = BuildWaterAwarePlanningHeights(context);
		var workspace = new HeightCoverWorkspace
		{
			Heights = planningHeights,
			Need = new bool[context.VertexCount],
			Good = new bool[context.VertexCount],
			BadCell = new bool[context.Width * context.Depth],
			BadPrefix = new int[(context.Width + 1) * (context.Depth + 1)],
			GoodPrefix = new int[(context.Width + 2) * (context.Depth + 2)],
			Shapes = shapes,
			Width = context.Width,
			Depth = context.Depth,
			Stride = context.Stride,
			VertexCount = context.VertexCount,
			Margin = HeightCoverMargin
		};
		for (int vertex = 0; vertex < context.VertexCount; vertex++)
		{
			workspace.Need[vertex] = MathF.Abs(planningHeights[vertex]) > HeightCoverMargin;
		}

		var levelKeys = new SortedSet<int>();
		for (int vertex = 0; vertex < context.VertexCount; vertex++)
		{
			levelKeys.Add((int)MathF.Round(planningHeights[vertex] * 2f));
		}

		foreach (int levelKey in levelKeys)
		{
			float level = levelKey * 0.5f;
			bool hasGoodVertex = false;
			for (int vertex = 0; vertex < context.VertexCount; vertex++)
			{
				bool good = workspace.Need[vertex] && MathF.Abs(planningHeights[vertex] - level) <= HeightCoverMargin;
				workspace.Good[vertex] = good;
				if (good)
				{
					hasGoodVertex = true;
				}
			}

			if (!hasGoodVertex)
			{
				continue;
			}

			workspace.BuildBadPrefix(level);
			List<BlockHeightPlan> levelPlans = PlanHeightBlocksForLevel(workspace, level);
			if (levelPlans.Count > 0)
			{
				ExecuteHeightBlockPlans(context, levelPlans);
			}
		}

		EmitContinuousHeightFixes(context);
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
					if (!IsBetterHeightBlockCandidate(gain, span, false, bestGain, bestSpan, bestRound))
					{
						continue;
					}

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
					for (int index = 0; index < shape.RoundVertexDx.Length; index++)
					{
						int vertexX = centerX + shape.RoundVertexDx[index];
						int vertexZ = centerZ + shape.RoundVertexDz[index];
						if (vertexX < 0 || vertexZ < 0 || vertexX > width || vertexZ > depth)
						{
							continue;
						}

						if (workspace.Good[vertexZ * stride + vertexX])
						{
							gain++;
						}
					}

					if (!IsBetterHeightBlockCandidate(gain, span, true, bestGain, bestSpan, bestRound))
					{
						continue;
					}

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

	private static bool IsBetterHeightBlockCandidate(
		int gain,
		int span,
		bool round,
		int bestGain,
		int bestSpan,
		bool bestRound)
	{
		if (gain <= 0)
		{
			return false;
		}

		if (gain > bestGain)
		{
			return true;
		}

		if (gain < bestGain)
		{
			return false;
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
		workspace.Need[vertex] = MathF.Abs(workspace.Heights[vertex] - level) > workspace.Margin;
		workspace.Good[vertex] = false;
	}

	private static void ExecuteHeightBlockPlans(BuildContext context, List<BlockHeightPlan> plans)
	{
		List<BlockHeightPlan> orderedPlans = SortHeightBlockPlans(context, plans);
		foreach (BlockHeightPlan plan in orderedPlans)
		{
			int cursorX = plan.CursorVertexX;
			int cursorZ = plan.CursorVertexZ;
			float worldY = context.CurrentHeights[cursorZ * context.Stride + cursorX];
			TerrainTutorialPatch? patch = SimulateHeightBlock(context, plan);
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
		}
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

	private static TerrainTutorialPatch? SimulateHeightBlock(BuildContext context, BlockHeightPlan plan)
	{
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

		int patchCellX = minimumCellX;
		int patchCellZ = minimumCellZ;
		int patchWidth = maximumCellX - minimumCellX + 1;
		int patchDepth = maximumCellZ - minimumCellZ + 1;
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

		return new TerrainTutorialPatch
		{
			CellX = patchCellX,
			CellZ = patchCellZ,
			CellWidth = patchWidth,
			CellDepth = patchDepth,
			VertexHeights = vertexHeights
		};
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

	private static TerrainTutorialPatch? ApplyBlockPaintTool(BuildContext context, PlannedEdit edit, bool[] covered)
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
		float reach = brushRadius + 0.001f;
		int minimumPaintX = Math.Clamp((int)MathF.Floor((rawWorldX - brushRadius) / QuadSize + context.Width * 0.5f), 0, context.Width);
		int maximumPaintX = Math.Clamp((int)MathF.Ceiling((rawWorldX + brushRadius) / QuadSize + context.Width * 0.5f), 0, context.Width);
		int minimumPaintZ = Math.Clamp((int)MathF.Floor((rawWorldZ - brushRadius) / QuadSize + context.Depth * 0.5f), 0, context.Depth);
		int maximumPaintZ = Math.Clamp((int)MathF.Ceiling((rawWorldZ + brushRadius) / QuadSize + context.Depth * 0.5f), 0, context.Depth);
		int gained = 0;
		int lost = 0;
		int nodeMinimumX = int.MaxValue;
		int nodeMinimumZ = int.MaxValue;
		int nodeMaximumX = int.MinValue;
		int nodeMaximumZ = int.MinValue;
		bool changed = false;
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

				int targetMaterial = targetMaterials[vertex];
				if (targetMaterial == edit.MaterialSwatch)
				{
					if (currentMaterials[vertex] != edit.MaterialSwatch)
					{
						gained++;
						changed = true;
					}
				}
				else if (currentMaterials[vertex] == targetMaterial)
				{
					lost++;
				}

				if (currentMaterials[vertex] != edit.MaterialSwatch)
				{
					changed = true;
				}

				nodeMinimumX = Math.Min(nodeMinimumX, paintX);
				nodeMinimumZ = Math.Min(nodeMinimumZ, paintZ);
				nodeMaximumX = Math.Max(nodeMaximumX, paintX);
				nodeMaximumZ = Math.Max(nodeMaximumZ, paintZ);
			}
		}

		if (!changed || gained <= lost)
		{
			return null;
		}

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
