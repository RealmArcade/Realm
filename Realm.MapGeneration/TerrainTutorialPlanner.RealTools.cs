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
	private const double PaintPlanSimilarWallTimeSeconds = 0.25;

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
		public bool ForceCellStamp;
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
					float maximumCorner = MathF.Max(MathF.Max(northWest, northEast), MathF.Max(southWest, southEast));
					bool fixedMismatch = (Fixed[northWestVertex] && MathF.Abs(TargetHeights[northWestVertex] - level) > Margin)
					                     || (Fixed[northEastVertex] && MathF.Abs(TargetHeights[northEastVertex] - level) > Margin)
					                     || (Fixed[southWestVertex] && MathF.Abs(TargetHeights[southWestVertex] - level) > Margin)
					                     || (Fixed[southEastVertex] && MathF.Abs(TargetHeights[southEastVertex] - level) > Margin);
					if (minimumCorner < threshold || maximumCorner > level + Margin || fixedMismatch)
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

	private class HeightLevelPlanSet
	{
		public float Level;
		public List<BlockHeightPlan> Plans = new();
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
			workspace.Need[vertex] = !fixedVertices[vertex] && MathF.Abs(context.CurrentHeights[vertex] - planningHeights[vertex]) > HeightCoverMargin;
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

	private static void ExecuteHeightLevelPlans(BuildContext context, List<HeightLevelPlanSet> levels)
	{
		for (int levelIndex = 0; levelIndex < levels.Count; levelIndex++)
		{
			HeightLevelPlanSet levelSet = levels[levelIndex];
			ExecuteHeightBlockPlans(context, levelSet.Plans);
		}
	}

	private static long EstimateContinuousHeightTicks(BuildContext context)
	{
		float continuousDelta = ContinuousRaiseStrength * MathF.Sin(MathF.PI / 2f) * ContinuousTickSeconds;
		long totalTicks = 0;
		for (int vertex = 0; vertex < context.VertexCount; vertex++)
		{
			float residual = MathF.Abs(context.TargetHeights[vertex] - context.CurrentHeights[vertex]);
			if (residual > HeightCoverMargin)
			{
				totalTicks += Math.Max(1, (long)MathF.Round(residual / continuousDelta));
			}
		}

		return totalTicks;
	}

	private static void EmitHeightBlockGridFill(BuildContext context, float[] planningHeights)
	{
		int width = context.Width;
		int depth = context.Depth;
		int stride = context.Stride;
		var simulatedHeights = (float[])context.CurrentHeights.Clone();
		var plans = new List<BlockHeightPlan>(width * depth);
		for (int cellZ = 0; cellZ < depth; cellZ++)
		{
			for (int cellX = 0; cellX < width; cellX++)
			{
				int northWest = cellZ * stride + cellX;
				float level = MathF.Round(planningHeights[northWest] / MapQuantizer.HeightRoundingStep, MidpointRounding.AwayFromZero) * MapQuantizer.HeightRoundingStep;
				if (MathF.Abs(simulatedHeights[northWest] - level) <= HeightCoverMargin)
				{
					continue;
				}

				simulatedHeights[northWest] = level;
				simulatedHeights[northWest + 1] = level;
				simulatedHeights[northWest + stride] = level;
				simulatedHeights[northWest + stride + 1] = level;
				plans.Add(new BlockHeightPlan
				{
					Level = level,
					Span = 1,
					Square = true,
					CursorVertexX = cellX,
					CursorVertexZ = cellZ,
					ForceCellStamp = true
				});
			}
		}

		ExecuteHeightBlockPlans(context, plans, preservePlanOrder: true, allowTextureWrites: false);
	}

	private static void BuildHeightsWithRealTools(BuildContext context)
	{
		if (context.AllowPaintTexture && context.AllowFloodFillTexture && context.AllowHeightFill)
		{
			SearchAndApplyFloodFillHeightRegions(context);
		}

		if (context.AllowRamp)
		{
			SearchAndApplyHeightRampStrokes(context);
		}

		if (context.AllowSmooth)
		{
			SearchAndApplySmoothBlendPasses(context);
		}

		if (context.AllowPlateau && context.AllowHeight)
		{
			SearchAndApplyPlateauFlattenPasses(context);
		}

		if (context.AllowHeight)
		{
			BlockBrushShape[] shapes = CreateBlockBrushShapes();
			float[] planningHeights = BuildWaterAwarePlanningHeights(context);
			bool[] noFixedVertices = new bool[context.VertexCount];
			List<HeightLevelPlanSet> baselineLevels = PlanAllHeightLevels(
				context,
				planningHeights,
				shapes,
				noFixedVertices,
				out _);
			ExecuteHeightLevelPlans(context, baselineLevels);
			long totalTicks = EstimateContinuousHeightTicks(context);
			if (totalTicks > context.VertexCount * 4L)
			{
				EmitHeightBlockGridFill(context, planningHeights);
			}
		}

		if (context.AllowRaise || context.AllowLower)
		{
			EmitContinuousHeightFixes(context);
		}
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

	private static int ExecuteHeightBlockPlans(BuildContext context, List<BlockHeightPlan> plans, bool preservePlanOrder = false, bool allowTextureWrites = true)
	{
		int emittedCount = 0;
		List<BlockHeightPlan> orderedPlans = preservePlanOrder ? plans : SortHeightBlockPlans(context, plans);
		foreach (BlockHeightPlan plan in orderedPlans)
		{
			int cursorX = plan.CursorVertexX;
			int cursorZ = plan.CursorVertexZ;
			float worldY = context.CurrentHeights[cursorZ * context.Stride + cursorX];
			TerrainTutorialPatch? patch = SimulateHeightBlock(context, plan, out PaintChannel paintChannel, out int groundSwatchIndex, out int cliffSwatchIndex, allowTextureWrites);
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
				Channel = paintChannel,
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
		var result = new List<BlockHeightPlan>(plans.Count);
		if (plans.Count == 0)
		{
			return result;
		}

		result.AddRange(plans);
		for (int pass = 0; pass < 3; pass++)
		{
			var selections = new Dictionary<BlockHeightPlan, HeightTextureSelection>();
			SimulateHeightPlanSelectionSequence(context, result, selections);
			var routeEdits = new List<PlannedEdit>(plans.Count);
			foreach (BlockHeightPlan plan in plans)
			{
				HeightTextureSelection selection = selections.TryGetValue(plan, out HeightTextureSelection found)
					? found
					: new HeightTextureSelection
					{
						Channel = PaintChannel.None,
						GroundSwatchIndex = context.Timeline.Config.GroundSwatchIndex,
						CliffSwatchIndex = context.Timeline.Config.CliffSwatchIndex
					};
				routeEdits.Add(new PlannedEdit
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
					Channel = selection.Channel,
					GroundSwatchIndex = selection.GroundSwatchIndex,
					CliffSwatchIndex = selection.CliffSwatchIndex,
					WorldX = (plan.CursorVertexX - context.Width * 0.5f) * QuadSize,
					WorldZ = (plan.CursorVertexZ - context.Depth * 0.5f) * QuadSize
				});
			}

			List<BlockHeightPlan> sorted = SortHeightBlockPlansByRoute(context, plans, routeEdits);
			bool unchanged = sorted.Count == result.Count;
			if (unchanged)
			{
				for (int index = 0; index < sorted.Count; index++)
				{
					if (!ReferenceEquals(sorted[index], result[index]))
					{
						unchanged = false;
						break;
					}
				}
			}

			result = sorted;
			if (unchanged)
			{
				break;
			}
		}

		return result;
	}

	private static List<BlockHeightPlan> SortHeightBlockPlansByRoute(
		BuildContext context,
		List<BlockHeightPlan> plans,
		List<PlannedEdit> routeEdits)
	{
		var result = new List<BlockHeightPlan>(plans.Count);
		var used = new bool[routeEdits.Count];
		CursorState workingCursor = CloneCursor(context.Cursor);
		TimelineSimulation workingTimeline = context.Timeline;
		float workingCursorX = workingCursor.HasState ? workingCursor.WorldX : 0f;
		float workingCursorZ = workingCursor.HasState ? workingCursor.WorldZ : 0f;
		for (int step = 0; step < routeEdits.Count; step++)
		{
			int bestIndex = -1;
			double bestDistance = double.MaxValue;
			double bestCost = double.MaxValue;
			TimelineSimulation bestTimeline = workingTimeline;
			for (int index = 0; index < routeEdits.Count; index++)
			{
				if (used[index])
				{
					continue;
				}

				double cost = EstimateActionCostSeconds(context, workingCursor, workingTimeline, routeEdits[index], out TimelineSimulation candidateTimeline, out _);
				float deltaX = routeEdits[index].WorldX - workingCursorX;
				float deltaZ = routeEdits[index].WorldZ - workingCursorZ;
				double distance = deltaX * deltaX + deltaZ * deltaZ * 0.67f;
				if (bestIndex < 0
				    || cost < bestCost - 0.0001
				    || (Math.Abs(cost - bestCost) <= 0.0001 && distance < bestDistance - 0.0001))
				{
					bestDistance = distance;
					bestCost = cost;
					bestIndex = index;
					bestTimeline = candidateTimeline;
				}
			}

			used[bestIndex] = true;
			result.Add(plans[bestIndex]);
			UpdateCursor(workingCursor, routeEdits[bestIndex]);
			workingCursorX = workingCursor.HasState ? workingCursor.WorldX : 0f;
			workingCursorZ = workingCursor.HasState ? workingCursor.WorldZ : 0f;
			workingTimeline = bestTimeline;
		}

		return result;
	}

	private struct HeightTextureSelection
	{
		public PaintChannel Channel;
		public int GroundSwatchIndex;
		public int CliffSwatchIndex;
	}

	private static void SimulateHeightPlanSelectionSequence(
		BuildContext context,
		List<BlockHeightPlan> plans,
		Dictionary<BlockHeightPlan, HeightTextureSelection> selections)
	{
		var simulatedHeights = (float[])context.CurrentHeights.Clone();
		var simulatedGround = (int[])context.CurrentGround.Clone();
		var simulatedCliff = (int[])context.CurrentCliff.Clone();
		var groundStamps = new int[context.VertexCount];
		var cliffStamps = new int[context.VertexCount];
		var impactedGround = new List<int>();
		var impactedCliff = new List<int>();
		var changedCells = new List<int>();
		ToolConfigState localConfig = context.Timeline.Config;
		int stampValue = 0;
		foreach (BlockHeightPlan plan in plans)
		{
			stampValue++;
			impactedGround.Clear();
			impactedCliff.Clear();
			changedCells.Clear();
			HeightTextureSelection selection = SimulateHeightPlanSelection(
				context,
				plan,
				simulatedHeights,
				simulatedGround,
				simulatedCliff,
				groundStamps,
				cliffStamps,
				stampValue,
				impactedGround,
				impactedCliff,
				changedCells,
				ref localConfig);
			selections[plan] = selection;
		}
	}

	private static HeightTextureSelection SimulateHeightPlanSelection(
		BuildContext context,
		BlockHeightPlan plan,
		float[] simulatedHeights,
		int[] simulatedGround,
		int[] simulatedCliff,
		int[] groundStamps,
		int[] cliffStamps,
		int stampValue,
		List<int> impactedGround,
		List<int> impactedCliff,
		List<int> changedCells,
		ref ToolConfigState localConfig)
	{
		var selection = new HeightTextureSelection
		{
			Channel = PaintChannel.None,
			GroundSwatchIndex = localConfig.GroundSwatchIndex,
			CliffSwatchIndex = localConfig.CliffSwatchIndex
		};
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
				float centerHeight = (simulatedHeights[northWest] + simulatedHeights[northWest + 1] + simulatedHeights[northWest + stride + 1] + simulatedHeights[northWest + stride]) * 0.25f;
				if (!plan.ForceCellStamp && MathF.Abs(centerHeight - targetHeight) <= 0.001f)
				{
					continue;
				}

				simulatedHeights[northWest] = targetHeight;
				simulatedHeights[northWest + 1] = targetHeight;
				simulatedHeights[northWest + stride + 1] = targetHeight;
				simulatedHeights[northWest + stride] = targetHeight;
				changedCells.Add(cellZ * context.Width + cellX);
			}
		}

		if (changedCells.Count == 0)
		{
			return selection;
		}

		for (int cellIndex = 0; cellIndex < changedCells.Count; cellIndex++)
		{
			int changedCell = changedCells[cellIndex];
			int cellX = changedCell % context.Width;
			int cellZ = changedCell / context.Width;
			for (int vertexZ = cellZ; vertexZ <= cellZ + 1; vertexZ++)
			{
				int row = vertexZ * stride;
				for (int vertexX = cellX; vertexX <= cellX + 1; vertexX++)
				{
					int vertex = row + vertexX;
					if (groundStamps[vertex] != stampValue)
					{
						groundStamps[vertex] = stampValue;
						impactedGround.Add(vertex);
					}
				}
			}

			for (int vertexZ = Math.Max(0, cellZ - 1); vertexZ <= Math.Min(context.Depth, cellZ + 2); vertexZ++)
			{
				int row = vertexZ * stride;
				for (int vertexX = Math.Max(0, cellX - 1); vertexX <= Math.Min(context.Width, cellX + 2); vertexX++)
				{
					int vertex = row + vertexX;
					if (cliffStamps[vertex] != stampValue)
					{
						cliffStamps[vertex] = stampValue;
						impactedCliff.Add(vertex);
					}
				}
			}
		}

		int chosenGroundSwatch = SelectHeightBlockTexture(context, PaintChannel.Ground, impactedGround, simulatedGround, context.TargetGround, localConfig.GroundSwatchIndex, out bool applyGroundTexture);
		int chosenCliffSwatch = SelectHeightBlockTexture(context, PaintChannel.Cliff, impactedCliff, simulatedCliff, context.TargetCliff, localConfig.CliffSwatchIndex, out bool applyCliffTexture);
		applyGroundTexture = applyGroundTexture && context.ShouldUseHeightTextureWrites(PaintChannel.Ground);
		applyCliffTexture = applyCliffTexture && context.ShouldUseHeightTextureWrites(PaintChannel.Cliff);
		if (applyGroundTexture || applyCliffTexture)
		{
			for (int cellIndex = 0; cellIndex < changedCells.Count; cellIndex++)
			{
				int changedCell = changedCells[cellIndex];
				int cellX = changedCell % context.Width;
				int cellZ = changedCell / context.Width;
				if (applyGroundTexture)
				{
					for (int vertexZ = cellZ; vertexZ <= cellZ + 1; vertexZ++)
					{
						int row = vertexZ * stride;
						for (int vertexX = cellX; vertexX <= cellX + 1; vertexX++)
						{
							int vertex = row + vertexX;
							if (context.IsTextureVertexVisible(PaintChannel.Ground, vertex))
							{
								simulatedGround[vertex] = chosenGroundSwatch;
							}
						}
					}
				}

				if (applyCliffTexture)
				{
					for (int vertexZ = Math.Max(0, cellZ - 1); vertexZ <= Math.Min(context.Depth, cellZ + 2); vertexZ++)
					{
						int row = vertexZ * stride;
						for (int vertexX = Math.Max(0, cellX - 1); vertexX <= Math.Min(context.Width, cellX + 2); vertexX++)
						{
							int vertex = row + vertexX;
							if (context.IsTextureVertexVisible(PaintChannel.Cliff, vertex))
							{
								simulatedCliff[vertex] = chosenCliffSwatch;
							}
						}
					}
				}
			}
		}

		selection.Channel = applyGroundTexture && applyCliffTexture
			? PaintChannel.Both
			: applyGroundTexture
				? PaintChannel.Ground
				: applyCliffTexture
					? PaintChannel.Cliff
					: PaintChannel.None;
		selection.GroundSwatchIndex = applyGroundTexture ? chosenGroundSwatch : localConfig.GroundSwatchIndex;
		selection.CliffSwatchIndex = applyCliffTexture ? chosenCliffSwatch : localConfig.CliffSwatchIndex;
		localConfig.PaintChannel = PaintChannelName(selection.Channel);
		localConfig.GroundSwatchIndex = selection.GroundSwatchIndex;
		localConfig.CliffSwatchIndex = selection.CliffSwatchIndex;
		return selection;
	}

	private static TerrainTutorialPatch? SimulateHeightBlock(
		BuildContext context,
		BlockHeightPlan plan,
		out PaintChannel paintChannel,
		out int groundSwatchIndex,
		out int cliffSwatchIndex,
		bool allowTextureWrites = true)
	{
		paintChannel = PaintChannel.None;
		groundSwatchIndex = context.Timeline.Config.GroundSwatchIndex;
		cliffSwatchIndex = context.Timeline.Config.CliffSwatchIndex;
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
				if (!plan.ForceCellStamp && MathF.Abs(centerHeight - targetHeight) <= 0.001f)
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

		int groundMinimumX = minimumCellX;
		int groundMinimumZ = minimumCellZ;
		int groundMaximumX = maximumCellX + 1;
		int groundMaximumZ = maximumCellZ + 1;
		int cliffMinimumX = Math.Max(0, minimumCellX - 1);
		int cliffMinimumZ = Math.Max(0, minimumCellZ - 1);
		int cliffMaximumX = Math.Min(context.Width, maximumCellX + 2);
		int cliffMaximumZ = Math.Min(context.Depth, maximumCellZ + 2);
		int chosenGroundSwatch = context.Timeline.Config.GroundSwatchIndex;
		int chosenCliffSwatch = context.Timeline.Config.CliffSwatchIndex;
		bool applyGroundTexture = false;
		bool applyCliffTexture = false;
		if (allowTextureWrites)
		{
			var groundImpactedVertices = new HashSet<int>();
			var cliffImpactedVertices = new HashSet<int>();
			for (int cellIndex = 0; cellIndex < changedCells.Count; cellIndex++)
			{
				int changedCell = changedCells[cellIndex];
				int cellX = changedCell % context.Width;
				int cellZ = changedCell / context.Width;
				for (int vertexZ = cellZ; vertexZ <= cellZ + 1; vertexZ++)
				{
					int row = vertexZ * stride;
					for (int vertexX = cellX; vertexX <= cellX + 1; vertexX++)
					{
						groundImpactedVertices.Add(row + vertexX);
					}
				}

				for (int vertexZ = Math.Max(0, cellZ - 1); vertexZ <= Math.Min(context.Depth, cellZ + 2); vertexZ++)
				{
					int row = vertexZ * stride;
					for (int vertexX = Math.Max(0, cellX - 1); vertexX <= Math.Min(context.Width, cellX + 2); vertexX++)
					{
						cliffImpactedVertices.Add(row + vertexX);
					}
				}
			}

			chosenGroundSwatch = SelectHeightBlockTexture(
				context,
				PaintChannel.Ground,
				groundImpactedVertices,
				context.CurrentGround,
				context.TargetGround,
				context.Timeline.Config.GroundSwatchIndex,
				out applyGroundTexture);
			chosenCliffSwatch = SelectHeightBlockTexture(
				context,
				PaintChannel.Cliff,
				cliffImpactedVertices,
				context.CurrentCliff,
				context.TargetCliff,
				context.Timeline.Config.CliffSwatchIndex,
				out applyCliffTexture);
			applyGroundTexture = applyGroundTexture && context.ShouldUseHeightTextureWrites(PaintChannel.Ground);
			applyCliffTexture = applyCliffTexture && context.ShouldUseHeightTextureWrites(PaintChannel.Cliff);
		}

		if (applyGroundTexture)
		{
			groundSwatchIndex = chosenGroundSwatch;
			ApplyHeightBlockTextureWrites(context, changedCells, PaintChannel.Ground, groundSwatchIndex);
		}

		if (applyCliffTexture)
		{
			cliffSwatchIndex = chosenCliffSwatch;
			ApplyHeightBlockTextureWrites(context, changedCells, PaintChannel.Cliff, cliffSwatchIndex);
		}

		if (applyGroundTexture && applyCliffTexture)
		{
			paintChannel = PaintChannel.Both;
		}
		else if (applyGroundTexture)
		{
			paintChannel = PaintChannel.Ground;
		}
		else if (applyCliffTexture)
		{
			paintChannel = PaintChannel.Cliff;
		}

		int minimumVertexX = Math.Min(groundMinimumX, cliffMinimumX);
		int minimumVertexZ = Math.Min(groundMinimumZ, cliffMinimumZ);
		int maximumVertexX = Math.Max(groundMaximumX, cliffMaximumX);
		int maximumVertexZ = Math.Max(groundMaximumZ, cliffMaximumZ);
		TerrainTutorialPatch patch = BuildNodePatch(context, minimumVertexX, minimumVertexZ, maximumVertexX, maximumVertexZ, includeHeights: true, includeGround: applyGroundTexture, includeCliff: applyCliffTexture);
		return patch;
	}

	private static int SelectHeightBlockTexture(
		BuildContext context,
		PaintChannel channel,
		IReadOnlyCollection<int> impactedVertices,
		int[] currentMaterials,
		int[] targetMaterials,
		int fallbackSwatch,
		out bool applyTexture)
	{
		applyTexture = false;
		if (impactedVertices.Count == 0)
		{
			return fallbackSwatch;
		}

		var targetCounts = new Dictionary<int, int>();
		int currentMatchCount = 0;
		foreach (int vertex in impactedVertices)
		{
			if (!context.IsTextureVertexVisible(channel, vertex))
			{
				continue;
			}

			int targetSwatch = targetMaterials[vertex];
			IncrementCount(targetCounts, targetSwatch);
			if (currentMaterials[vertex] == targetSwatch)
			{
				currentMatchCount++;
			}
		}

		if (targetCounts.Count != 1)
		{
			return fallbackSwatch;
		}

		int bestSwatch = 0;
		int bestCount = 0;
		foreach (KeyValuePair<int, int> entry in targetCounts)
		{
			bestSwatch = entry.Key;
			bestCount = entry.Value;
		}

		if (bestCount > currentMatchCount)
		{
			applyTexture = true;
			return bestSwatch;
		}

		return fallbackSwatch;
	}

	private static void ApplyHeightBlockTextureWrites(
		BuildContext context,
		List<int> changedCells,
		PaintChannel channel,
		int swatchIndex)
	{
		int[] currentMaterials = channel == PaintChannel.Ground ? context.CurrentGround : context.CurrentCliff;
		int stride = context.Stride;
		int minimumOffset = channel == PaintChannel.Ground ? 0 : -1;
		int maximumOffset = channel == PaintChannel.Ground ? 1 : 2;
		for (int cellIndex = 0; cellIndex < changedCells.Count; cellIndex++)
		{
			int cellX = changedCells[cellIndex] % context.Width;
			int cellZ = changedCells[cellIndex] / context.Width;
			for (int offsetZ = minimumOffset; offsetZ <= maximumOffset; offsetZ++)
			{
				int vertexZ = cellZ + offsetZ;
				if (vertexZ < 0 || vertexZ > context.Depth)
				{
					continue;
				}

				for (int offsetX = minimumOffset; offsetX <= maximumOffset; offsetX++)
				{
					int vertexX = cellX + offsetX;
					if (vertexX < 0 || vertexX > context.Width)
					{
						continue;
					}

					int vertex = vertexZ * stride + vertexX;
					if (context.IsTextureVertexVisible(channel, vertex))
					{
						currentMaterials[vertex] = swatchIndex;
					}
				}
			}
		}
	}

	private static TerrainTutorialPatch BuildNodePatch(
		BuildContext context,
		int minimumNodeX,
		int minimumNodeZ,
		int maximumNodeX,
		int maximumNodeZ,
		bool includeHeights,
		bool includeGround,
		bool includeCliff,
		bool includePathing = false)
	{
		int patchCellX = Math.Clamp(minimumNodeX, 0, context.Width);
		int patchCellZ = Math.Clamp(minimumNodeZ, 0, context.Depth);
		int clampedMaximumNodeX = Math.Clamp(maximumNodeX, patchCellX, context.Width);
		int clampedMaximumNodeZ = Math.Clamp(maximumNodeZ, patchCellZ, context.Depth);
		int patchWidth = clampedMaximumNodeX - patchCellX;
		int patchDepth = clampedMaximumNodeZ - patchCellZ;
		int vertexWidth = patchWidth + 1;
		int vertexDepth = patchDepth + 1;
		int vertexCount = vertexWidth * vertexDepth;
		float[]? vertexHeights = includeHeights ? new float[vertexCount] : null;
		int[]? groundMaterials = includeGround ? new int[vertexCount] : null;
		int[]? cliffMaterials = includeCliff ? new int[vertexCount] : null;
		for (int localZ = 0; localZ < vertexDepth; localZ++)
		{
			int globalZ = patchCellZ + localZ;
			int vertexRow = globalZ * context.Stride;
			for (int localX = 0; localX < vertexWidth; localX++)
			{
				int vertex = vertexRow + patchCellX + localX;
				int patchIndex = localZ * vertexWidth + localX;
				if (vertexHeights != null)
				{
					vertexHeights[patchIndex] = context.CurrentHeights[vertex];
				}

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

		int[]? pathingCodes = null;
		if (includePathing)
		{
			pathingCodes = new int[patchWidth * patchDepth];
			for (int localZ = 0; localZ < patchDepth; localZ++)
			{
				int globalZ = patchCellZ + localZ;
				for (int localX = 0; localX < patchWidth; localX++)
				{
					int globalX = patchCellX + localX;
					if (globalX < 0 || globalZ < 0 || globalX >= context.Width || globalZ >= context.Depth)
					{
						continue;
					}

					pathingCodes[localZ * patchWidth + localX] = context.CurrentPathing[globalZ * context.Width + globalX];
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
			CliffMaterials = cliffMaterials,
			PathingCodes = pathingCodes
		};
	}

	private static void EmitContinuousHeightFixes(BuildContext context)
	{
		int width = context.Width;
		int depth = context.Depth;
		int stride = context.Stride;
		float falloff = MathF.Sin((1.0f - (0f / ContinuousBrushRadius)) * MathF.PI / 2.0f);
		float delta = ContinuousRaiseStrength * falloff * ContinuousTickSeconds;
		for (int pass = 0; pass < 2; pass++)
		{
			bool raisePass = pass == 1;
			if ((raisePass && !context.AllowRaise) || (!raisePass && !context.AllowLower))
			{
				continue;
			}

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

					if ((difference > 0f) != raisePass)
					{
						continue;
					}

					int tickCount = (int)MathF.Round(MathF.Abs(difference) / delta);
					if (tickCount < 1)
					{
						tickCount = 1;
					}

					int cliffMinimumX = Math.Max(0, vertexX - 2);
					int cliffMaximumX = Math.Min(context.Width - 1, vertexX + 1);
					int cliffMinimumZ = Math.Max(0, vertexZ - 2);
					int cliffMaximumZ = Math.Min(context.Depth - 1, vertexZ + 1);
					bool hasCliffBounds = cliffMinimumX <= cliffMaximumX && cliffMinimumZ <= cliffMaximumZ;
					bool writeCliff = hasCliffBounds && context.ShouldUseHeightTextureWrites(PaintChannel.Cliff);
					int activeCliffSwatch = context.Timeline.Config.CliffSwatchIndex;
					if (writeCliff)
					{
						var impactedCliff = new List<int>();
						for (int cliffZ = cliffMinimumZ; cliffZ <= cliffMaximumZ; cliffZ++)
						{
							int row = cliffZ * stride;
							for (int cliffX = cliffMinimumX; cliffX <= cliffMaximumX; cliffX++)
							{
								impactedCliff.Add(row + cliffX);
							}
						}

						activeCliffSwatch = SelectHeightBlockTexture(
							context,
							PaintChannel.Cliff,
							impactedCliff,
							context.CurrentCliff,
							context.TargetCliff,
							activeCliffSwatch,
							out writeCliff);
					}

					int appliedTickCount = 0;
					for (int tick = 0; tick < tickCount; tick++)
					{
						float oldHeight = context.CurrentHeights[vertexIndex];
						float newHeight = raisePass
							? Math.Clamp(oldHeight + delta, ContinuousMinimumHeight, ContinuousMaximumHeight)
							: Math.Clamp(oldHeight - delta, ContinuousMinimumHeight, ContinuousMaximumHeight);
						if (MathF.Abs(newHeight - oldHeight) <= 0.001f)
						{
							break;
						}

						context.CurrentHeights[vertexIndex] = newHeight;
						if (writeCliff)
						{
							for (int cliffZ = cliffMinimumZ; cliffZ <= cliffMaximumZ; cliffZ++)
							{
								int row = cliffZ * stride;
								for (int cliffX = cliffMinimumX; cliffX <= cliffMaximumX; cliffX++)
								{
									int cliffVertex = row + cliffX;
									if (context.IsTextureVertexVisible(PaintChannel.Cliff, cliffVertex))
									{
										context.CurrentCliff[cliffVertex] = activeCliffSwatch;
									}
								}
							}
						}

						int minimumNodeX = Math.Min(hasCliffBounds ? cliffMinimumX : vertexX, vertexX);
						int maximumNodeX = Math.Max(hasCliffBounds ? cliffMaximumX : vertexX, vertexX);
						int minimumNodeZ = Math.Min(hasCliffBounds ? cliffMinimumZ : vertexZ, vertexZ);
						int maximumNodeZ = Math.Max(hasCliffBounds ? cliffMaximumZ : vertexZ, vertexZ);
						TerrainTutorialPatch patch = BuildNodePatch(
							context,
							minimumNodeX,
							minimumNodeZ,
							maximumNodeX,
							maximumNodeZ,
							includeHeights: true,
							includeGround: false,
							includeCliff: writeCliff);
						string dragPhase = tickCount == 1
							? "start"
							: appliedTickCount == 0
								? "start"
								: tick == tickCount - 1
									? "end"
									: "drag";
						var edit = new PlannedEdit
						{
							Kind = EditKind.HeightExact,
							Tool = raisePass ? "Raise" : "Lower",
							ToolFamily = raisePass ? "Raise" : "Lower",
							BlockMode = false,
							BlockLevelHeight = 2f,
							BrushRadius = ContinuousBrushRadius,
							BrushStrength = ContinuousRaiseStrength,
							Square = true,
							ExactHeight = context.Timeline.Config.ExactHeight,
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
						appliedTickCount++;
					}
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
		if (!context.AllowWater)
		{
			return;
		}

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
		Array.Copy(context.CurrentWaterModes, currentModes, Math.Min(context.CurrentWaterModes.Length, cellCount));
		Array.Copy(context.CurrentWaterProfiles, currentProfiles, Math.Min(context.CurrentWaterProfiles.Length, cellCount));
		Array.Copy(context.CurrentWaterFields, currentFields, Math.Min(context.CurrentWaterFields.Length, cellCount));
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
			float targetEffectiveField = GetEffectiveTargetWaterField(context.Target, seedIndex);
			float targetSurface = targetTier * TerrainCellTierHeight + targetEffectiveField;
			WaterCellSample seedSample = samples[seedIndex];
			if (seedSample.CenterHeight >= targetSurface + 0.049f || seedSample.MacroTier * TerrainCellTierHeight >= targetSurface + 0.049f)
			{
				tried[seedIndex] = true;
				continue;
			}

			WaterClickPreview? preview = SimulateWaterToolClick(context, samples, seedIndex, profile, targetSurface);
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
				bool matchedAfter = targetWater
					&& MathF.Abs(cellField - GetEffectiveTargetWaterField(context.Target, cellIndex)) <= WaterFieldMatchTolerance;
				deltaMatches += (matchedAfter ? 1 : 0) - (matchedBefore ? 1 : 0);
			}

			if (deltaMatches <= 0)
			{
				int seedFieldKey = (int)MathF.Round(targetEffectiveField * 100f);
				for (int filledIndex = 0; filledIndex < preview.FilledCells.Count; filledIndex++)
				{
					int cellIndex = preview.FilledCells[filledIndex];
					if (context.Target.WaterModes[cellIndex] == 0)
					{
						continue;
					}

					int cellFieldKey = (int)MathF.Round(GetEffectiveTargetWaterField(context.Target, cellIndex) * 100f);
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
			ToolConfigState currentConfig = context.Timeline.Config;
			var edit = new PlannedEdit
			{
				Kind = EditKind.Water,
				Tool = "Water",
				ToolFamily = "Water",
				BlockMode = currentConfig.BlockMode,
				BlockLevelHeight = currentConfig.BlockLevelHeight,
				BrushRadius = currentConfig.BrushRadius,
				BrushStrength = currentConfig.BrushStrength,
				Square = currentConfig.Square,
				ExactHeight = currentConfig.ExactHeight,
				HeightFillRaises = currentConfig.HeightFillRaises,
				SwatchIndex = profile,
				WaterHeight = preview.WaterHeight,
				WorldX = preview.WorldX,
				WorldY = preview.ClickY,
				WorldZ = preview.WorldZ,
				Sequence = NextSequence(context),
				AffectedCells = preview.FilledCells.ToArray()
			};
			EmitPatch(context, edit, patch);
			UpdateCursor(context.Cursor, edit);
			acceptedClicks++;
		}

		Array.Copy(currentModes, context.CurrentWaterModes, cellCount);
		Array.Copy(currentProfiles, context.CurrentWaterProfiles, cellCount);
		Array.Copy(currentFields, context.CurrentWaterFields, cellCount);
	}

	private static float GetEffectiveTargetWaterField(MapFolderTerrain target, int cellIndex)
	{
		float field = target.WaterSurfaceHeights.Length > cellIndex ? target.WaterSurfaceHeights[cellIndex] : 0f;
		return field > 0.001f ? field : WaterMinimumDelta;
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

		return MathF.Abs(currentFields[cellIndex] - GetEffectiveTargetWaterField(target, cellIndex)) <= WaterFieldMatchTolerance;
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

	private class FloodFillPlan
	{
		public int Swatch;
		public int MinimumX;
		public int MinimumZ;
		public int MaximumX;
		public int MaximumZ;
		public float ClickGridX;
		public float ClickGridZ;
		public int[] Vertices = Array.Empty<int>();
	}

	private static bool TryApplyMajorityFloodFill(
		BuildContext context,
		PaintChannel channel,
		int[] currentMaterials,
		out FloodFillPlan plan)
	{
		plan = null!;
		int[] targetMaterials = channel == PaintChannel.Ground ? context.TargetGround : context.TargetCliff;
		int width = context.Width;
		int depth = context.Depth;
		int stride = context.Stride;
		int vertexCount = context.VertexCount;
		var visited = new bool[vertexCount];
		var component = new List<int>();
		var queue = new Queue<int>();
		for (int start = 0; start < vertexCount; start++)
		{
			if (visited[start])
			{
				continue;
			}

			int startColor = currentMaterials[start];
			visited[start] = true;
			queue.Clear();
			component.Clear();
			queue.Enqueue(start);
			int currentMatchCount = 0;
			int visibleVertexCount = 0;
			var targetCounts = new Dictionary<int, int>();
			int clickNodeX = -1;
			int clickNodeZ = -1;
			float clickGridX = 0f;
			float clickGridZ = 0f;
			while (queue.Count > 0)
			{
				int vertex = queue.Dequeue();
				component.Add(vertex);
				int vertexX = vertex % stride;
				int vertexZ = vertex / stride;
				if (context.IsTextureVertexVisible(channel, vertex))
				{
					visibleVertexCount++;
					if (currentMaterials[vertex] == targetMaterials[vertex])
					{
						currentMatchCount++;
					}

					IncrementCount(targetCounts, targetMaterials[vertex]);
				}

				if (clickNodeX < 0 && TryFindFloodFillClickNode(context, channel, vertexX, vertexZ, out float gridX, out float gridZ))
				{
					clickNodeX = vertexX;
					clickNodeZ = vertexZ;
					clickGridX = gridX;
					clickGridZ = gridZ;
				}

				for (int neighborIndex = 0; neighborIndex < 4; neighborIndex++)
				{
					int neighborX = vertexX + (neighborIndex == 0 ? -1 : neighborIndex == 1 ? 1 : 0);
					int neighborZ = vertexZ + (neighborIndex == 2 ? -1 : neighborIndex == 3 ? 1 : 0);
					if (neighborX < 0 || neighborX > width || neighborZ < 0 || neighborZ > depth)
					{
						continue;
					}

					int neighbor = neighborZ * stride + neighborX;
					if (visited[neighbor] || currentMaterials[neighbor] != startColor)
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

			if (visibleVertexCount < 16 || clickNodeX < 0)
			{
				continue;
			}

			int chosenSwatch = startColor;
			int chosenCount = currentMatchCount;
			foreach (KeyValuePair<int, int> entry in targetCounts)
			{
				if (entry.Value > chosenCount || (entry.Value == chosenCount && entry.Key != startColor && chosenSwatch == startColor && entry.Value > currentMatchCount))
				{
					chosenSwatch = entry.Key;
					chosenCount = entry.Value;
				}
			}

			int gain = chosenCount - currentMatchCount;
			if (chosenSwatch == startColor || gain < 8)
			{
				continue;
			}

			int minimumX = int.MaxValue;
			int minimumZ = int.MaxValue;
			int maximumX = int.MinValue;
			int maximumZ = int.MinValue;
			for (int componentIndex = 0; componentIndex < component.Count; componentIndex++)
			{
				int vertex = component[componentIndex];
				int vertexX = vertex % stride;
				int vertexZ = vertex / stride;
				currentMaterials[vertex] = chosenSwatch;
				minimumX = Math.Min(minimumX, vertexX);
				minimumZ = Math.Min(minimumZ, vertexZ);
				maximumX = Math.Max(maximumX, vertexX);
				maximumZ = Math.Max(maximumZ, vertexZ);
			}

			plan = new FloodFillPlan
			{
				Swatch = chosenSwatch,
				MinimumX = minimumX,
				MinimumZ = minimumZ,
				MaximumX = maximumX,
				MaximumZ = maximumZ,
				ClickGridX = clickGridX,
				ClickGridZ = clickGridZ,
				Vertices = component.ToArray()
			};
			return true;
		}

		return false;
	}

	private static void EmitFloodFillPatch(BuildContext context, PaintChannel channel, FloodFillPlan plan)
	{
		float worldX = (plan.ClickGridX - context.Width * 0.5f) * QuadSize;
		float worldZ = (plan.ClickGridZ - context.Depth * 0.5f) * QuadSize;
		float worldY = SampleCurrentHeight(context, worldX, worldZ);
		TerrainTutorialPatch patch = BuildNodePatch(
			context,
			plan.MinimumX,
			plan.MinimumZ,
			plan.MaximumX,
			plan.MaximumZ,
			includeHeights: false,
			includeGround: channel == PaintChannel.Ground,
			includeCliff: channel == PaintChannel.Cliff);
		PlannedEdit edit = BuildFloodFillCostEdit(context, channel, plan, context.Timeline.Config);
		edit.CellX = patch.CellX;
		edit.CellZ = patch.CellZ;
		edit.CellWidth = patch.CellWidth;
		edit.CellDepth = patch.CellDepth;
		edit.WorldY = worldY;
		edit.Sequence = NextSequence(context);
		EmitPatch(context, edit, patch);
		UpdateCursor(context.Cursor, edit);
	}

	private static bool TryFindFloodFillClickNode(
		BuildContext context,
		PaintChannel channel,
		int nodeX,
		int nodeZ,
		out float gridX,
		out float gridZ)
	{
		gridX = 0f;
		gridZ = 0f;
		for (int cellOffsetZ = -1; cellOffsetZ <= 0; cellOffsetZ++)
		{
			int cellZ = nodeZ + cellOffsetZ;
			if (cellZ < 0 || cellZ >= context.Depth)
			{
				continue;
			}

			for (int cellOffsetX = -1; cellOffsetX <= 0; cellOffsetX++)
			{
				int cellX = nodeX + cellOffsetX;
				if (cellX < 0 || cellX >= context.Width)
				{
					continue;
				}

				float northWest = context.CurrentHeights[cellZ * context.Stride + cellX];
				float northEast = context.CurrentHeights[cellZ * context.Stride + cellX + 1];
				float southWest = context.CurrentHeights[(cellZ + 1) * context.Stride + cellX];
				float southEast = context.CurrentHeights[(cellZ + 1) * context.Stride + cellX + 1];
				float maximumHeight = MathF.Max(MathF.Max(northWest, northEast), MathF.Max(southWest, southEast));
				float minimumHeight = MathF.Min(MathF.Min(northWest, northEast), MathF.Min(southWest, southEast));
				bool steep = maximumHeight - minimumHeight > 1.5f;
				if (steep != (channel == PaintChannel.Cliff))
				{
					continue;
				}

				gridX = nodeX == cellX ? cellX + 0.25f : cellX + 0.75f;
				gridZ = nodeZ == cellZ ? cellZ + 0.25f : cellZ + 0.75f;
				return true;
			}
		}

		return false;
	}

	private class TextureComponent
	{
		public int Swatch;
		public List<int> Vertices = new();
		public bool HasMismatch;
	}

	private class PaintChannelPlan
	{
		public PaintChannel Channel;
		public List<FloodFillPlan> FloodFills = new();
		public int[] MaterialsAfterFloodFills = Array.Empty<int>();
		public List<PaintBlockCandidate> BlockCandidates = new();
	}

	private struct PaintPlanMetrics
	{
		public double WallTimeSeconds;
		public int StepCount;
		public double Complexity;
	}

	private static void BuildExactBlockPaintPass(BuildContext context)
	{
		int generationOrder = 0;
		Dictionary<int, List<PaintBlockCandidate>> groundTemplates = context.AllowPaintTexture
			? CollectUniformBaseBlockPaintTemplates(context, PaintChannel.Ground, ref generationOrder)
			: new Dictionary<int, List<PaintBlockCandidate>>();
		Dictionary<int, List<PaintBlockCandidate>> cliffTemplates = context.AllowPaintTexture
			? CollectUniformBaseBlockPaintTemplates(context, PaintChannel.Cliff, ref generationOrder)
			: new Dictionary<int, List<PaintBlockCandidate>>();
		List<PaintChannelPlan> groundOptions = BuildPaintChannelPlanOptions(context, PaintChannel.Ground, groundTemplates, ref generationOrder);
		List<PaintChannelPlan> cliffOptions = BuildPaintChannelPlanOptions(context, PaintChannel.Cliff, cliffTemplates, ref generationOrder);
		PaintChannelPlan bestGround = groundOptions[0];
		PaintChannelPlan bestCliff = cliffOptions[0];
		PaintPlanMetrics bestMetrics = EvaluatePaintPlanRoute(context, bestGround, bestCliff);
		for (int groundIndex = 0; groundIndex < groundOptions.Count; groundIndex++)
		{
			for (int cliffIndex = 0; cliffIndex < cliffOptions.Count; cliffIndex++)
			{
				if (groundIndex == 0 && cliffIndex == 0)
				{
					continue;
				}

				PaintPlanMetrics metrics = EvaluatePaintPlanRoute(context, groundOptions[groundIndex], cliffOptions[cliffIndex]);
				if (ComparePaintPlanMetrics(metrics, bestMetrics) < 0)
				{
					bestMetrics = metrics;
					bestGround = groundOptions[groundIndex];
					bestCliff = cliffOptions[cliffIndex];
				}
			}
		}

		EmitSelectedFloodFillPlans(context, PaintChannel.Ground, bestGround.FloodFills);
		EmitSelectedFloodFillPlans(context, PaintChannel.Cliff, bestCliff.FloodFills);
		var candidates = new List<PaintBlockCandidate>(bestGround.BlockCandidates.Count + bestCliff.BlockCandidates.Count);
		int selectedOrder = 0;
		for (int index = 0; index < bestGround.BlockCandidates.Count; index++)
		{
			PaintBlockCandidate candidate = bestGround.BlockCandidates[index];
			candidate.CostEdit.Sequence = selectedOrder++;
			candidates.Add(candidate);
		}

		for (int index = 0; index < bestCliff.BlockCandidates.Count; index++)
		{
			PaintBlockCandidate candidate = bestCliff.BlockCandidates[index];
			candidate.CostEdit.Sequence = selectedOrder++;
			candidates.Add(candidate);
		}

		ExecutePaintBlockCandidates(context, candidates);
	}

	private static Dictionary<int, List<PaintBlockCandidate>> CollectUniformBaseBlockPaintTemplates(
		BuildContext context,
		PaintChannel channel,
		ref int generationOrder)
	{
		var templates = new Dictionary<int, List<PaintBlockCandidate>>();
		var sentinelMaterials = new int[context.VertexCount];
		Array.Fill(sentinelMaterials, -1);
		var allCandidates = new List<PaintBlockCandidate>();
		CollectContainedBlockPaintCandidates(context, channel, sentinelMaterials, allCandidates, ref generationOrder, templates);
		return templates;
	}

	private static List<PaintChannelPlan> BuildPaintChannelPlanOptions(
		BuildContext context,
		PaintChannel channel,
		Dictionary<int, List<PaintBlockCandidate>> uniformTemplates,
		ref int generationOrder)
	{
		var options = new List<PaintChannelPlan>();
		int[] currentMaterials = channel == PaintChannel.Ground ? context.CurrentGround : context.CurrentCliff;
		int[] targetMaterials = channel == PaintChannel.Ground ? context.TargetGround : context.TargetCliff;
		var candidateSwatches = new SortedSet<int>();
		for (int vertex = 0; vertex < context.VertexCount; vertex++)
		{
			if (context.IsTextureVertexVisible(channel, vertex))
			{
				candidateSwatches.Add(targetMaterials[vertex]);
			}
		}

		if (context.AllowPaintTexture)
		{
			var blocksOnly = new PaintChannelPlan
			{
				Channel = channel,
				MaterialsAfterFloodFills = (int[])currentMaterials.Clone()
			};
			CollectContainedBlockPaintCandidates(context, channel, blocksOnly.MaterialsAfterFloodFills, blocksOnly.BlockCandidates, ref generationOrder);
			options.Add(blocksOnly);
		}

		if (context.AllowFloodFillTexture)
		{
			var majority = new PaintChannelPlan
			{
				Channel = channel,
				MaterialsAfterFloodFills = (int[])currentMaterials.Clone()
			};
			for (int floodIteration = 0; floodIteration < 512
			     && TryApplyMajorityFloodFill(context, channel, majority.MaterialsAfterFloodFills, out FloodFillPlan majorityPlan); floodIteration++)
			{
				majority.FloodFills.Add(majorityPlan);
			}

			if (majority.FloodFills.Count > 0)
			{
				if (context.AllowPaintTexture)
				{
					CollectContainedBlockPaintCandidates(context, channel, majority.MaterialsAfterFloodFills, majority.BlockCandidates, ref generationOrder);
				}

				options.Add(majority);
			}

			foreach (int candidateSwatch in candidateSwatches)
			{
				if (!TryBuildUniformFloodFillPlans(context, channel, currentMaterials, candidateSwatch, out List<FloodFillPlan> uniformFloodFills, out int[] uniformMaterials))
				{
					continue;
				}

				var uniformPlan = new PaintChannelPlan
				{
					Channel = channel,
					FloodFills = uniformFloodFills,
					MaterialsAfterFloodFills = uniformMaterials
				};
				if (context.AllowPaintTexture)
				{
					foreach (int targetSwatch in candidateSwatches)
					{
						if (targetSwatch == candidateSwatch)
						{
							continue;
						}

						if (uniformTemplates.TryGetValue(targetSwatch, out List<PaintBlockCandidate>? swatchCandidates))
						{
							uniformPlan.BlockCandidates.AddRange(swatchCandidates);
						}
					}
				}

				options.Add(uniformPlan);
			}
		}

		if (options.Count == 0)
		{
			options.Add(new PaintChannelPlan
			{
				Channel = channel,
				MaterialsAfterFloodFills = (int[])currentMaterials.Clone()
			});
		}

		return options;
	}

	private static bool TryBuildUniformFloodFillPlans(
		BuildContext context,
		PaintChannel channel,
		int[] currentMaterials,
		int targetSwatch,
		out List<FloodFillPlan> plans,
		out int[] finalMaterials)
	{
		plans = new List<FloodFillPlan>();
		finalMaterials = (int[])currentMaterials.Clone();
		int width = context.Width;
		int depth = context.Depth;
		int stride = context.Stride;
		int vertexCount = context.VertexCount;
		var visited = new bool[vertexCount];
		var component = new List<int>();
		var queue = new Queue<int>();
		for (int start = 0; start < vertexCount; start++)
		{
			if (visited[start])
			{
				continue;
			}

			int startColor = finalMaterials[start];
			visited[start] = true;
			if (startColor == targetSwatch)
			{
				continue;
			}

			queue.Clear();
			component.Clear();
			queue.Enqueue(start);
			float clickGridX = 0f;
			float clickGridZ = 0f;
			bool hasClickNode = false;
			bool hasVisibleVertex = false;
			int minimumX = int.MaxValue;
			int minimumZ = int.MaxValue;
			int maximumX = int.MinValue;
			int maximumZ = int.MinValue;
			while (queue.Count > 0)
			{
				int vertex = queue.Dequeue();
				component.Add(vertex);
				int vertexX = vertex % stride;
				int vertexZ = vertex / stride;
				if (context.IsTextureVertexVisible(channel, vertex))
				{
					hasVisibleVertex = true;
				}

				minimumX = Math.Min(minimumX, vertexX);
				minimumZ = Math.Min(minimumZ, vertexZ);
				maximumX = Math.Max(maximumX, vertexX);
				maximumZ = Math.Max(maximumZ, vertexZ);
				if (!hasClickNode && TryFindFloodFillClickNode(context, channel, vertexX, vertexZ, out float gridX, out float gridZ))
				{
					hasClickNode = true;
					clickGridX = gridX;
					clickGridZ = gridZ;
				}

				for (int neighborIndex = 0; neighborIndex < 4; neighborIndex++)
				{
					int neighborX = vertexX + (neighborIndex == 0 ? -1 : neighborIndex == 1 ? 1 : 0);
					int neighborZ = vertexZ + (neighborIndex == 0 || neighborIndex == 1 ? 0 : (neighborIndex == 2 ? -1 : 1));
					if (neighborX < 0 || neighborX > width || neighborZ < 0 || neighborZ > depth)
					{
						continue;
					}

					int neighbor = neighborZ * stride + neighborX;
					if (visited[neighbor] || finalMaterials[neighbor] != startColor)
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

			if (!hasVisibleVertex)
			{
				continue;
			}

			if (!hasClickNode)
			{
				plans.Clear();
				finalMaterials = Array.Empty<int>();
				return false;
			}

			for (int componentIndex = 0; componentIndex < component.Count; componentIndex++)
			{
				finalMaterials[component[componentIndex]] = targetSwatch;
			}

			plans.Add(new FloodFillPlan
			{
				Swatch = targetSwatch,
				MinimumX = minimumX,
				MinimumZ = minimumZ,
				MaximumX = maximumX,
				MaximumZ = maximumZ,
				ClickGridX = clickGridX,
				ClickGridZ = clickGridZ,
				Vertices = component.ToArray()
			});
		}

		return true;
	}

	private static void EmitSelectedFloodFillPlans(BuildContext context, PaintChannel channel, List<FloodFillPlan> plans)
	{
		if (plans.Count == 0)
		{
			return;
		}

		int[] currentMaterials = channel == PaintChannel.Ground ? context.CurrentGround : context.CurrentCliff;
		for (int planIndex = 0; planIndex < plans.Count; planIndex++)
		{
			FloodFillPlan plan = plans[planIndex];
			for (int vertexIndex = 0; vertexIndex < plan.Vertices.Length; vertexIndex++)
			{
				currentMaterials[plan.Vertices[vertexIndex]] = plan.Swatch;
			}

			EmitFloodFillPatch(context, channel, plan);
		}
	}

	private struct PaintBlockSelection
	{
		public int CandidateIndex;
		public int BucketIndex;
		public int PositionInBucket;
		public double Cost;
		public double DistanceSquared;
		public TimelineSimulation TimelineAfter;
		public ActionCostBreakdown Breakdown;
	}

	private static List<List<int>> BuildPaintBlockBuckets(List<PaintBlockCandidate> candidates)
	{
		var buckets = new List<List<int>>();
		var bucketByKey = new Dictionary<long, int>();
		for (int index = 0; index < candidates.Count; index++)
		{
			PaintBlockCandidate candidate = candidates[index];
			long key = ((long)(int)candidate.Channel << 60)
			           | ((long)candidate.Swatch << 16)
			           | (long)(candidate.Radius & 0xFFFF);
			if (!bucketByKey.TryGetValue(key, out int bucketIndex))
			{
				bucketIndex = buckets.Count;
				buckets.Add(new List<int>());
				bucketByKey[key] = bucketIndex;
			}

			buckets[bucketIndex].Add(index);
		}

		return buckets;
	}

	private static PaintBlockSelection SelectNextPaintBlock(
		BuildContext context,
		List<PaintBlockCandidate> candidates,
		List<List<int>> buckets,
		CursorState cursor,
		TimelineSimulation timeline)
	{
		float cursorX = cursor.HasState ? cursor.WorldX : 0f;
		float cursorZ = cursor.HasState ? cursor.WorldZ : 0f;
		var best = new PaintBlockSelection
		{
			CandidateIndex = -1,
			Cost = double.MaxValue,
			TimelineAfter = timeline
		};
		double bestDistance = double.MaxValue;
		int bestSequence = int.MaxValue;
		for (int bucketIndex = 0; bucketIndex < buckets.Count; bucketIndex++)
		{
			List<int> bucket = buckets[bucketIndex];
			if (bucket.Count == 0)
			{
				continue;
			}

			int nearestPosition = 0;
			int nearestCandidateIndex = bucket[0];
			float nearestDistance = float.MaxValue;
			for (int position = 0; position < bucket.Count; position++)
			{
				int candidateIndex = bucket[position];
				PaintBlockCandidate candidate = candidates[candidateIndex];
				float deltaX = candidate.CostEdit.WorldX - cursorX;
				float deltaZ = candidate.CostEdit.WorldZ - cursorZ;
				float distance = deltaX * deltaX + deltaZ * deltaZ * 0.67f;
				if (distance < nearestDistance)
				{
					nearestDistance = distance;
					nearestPosition = position;
					nearestCandidateIndex = candidateIndex;
				}
			}

			PaintBlockCandidate nearest = candidates[nearestCandidateIndex];
			double cost = EstimateActionCostSeconds(
				context,
				cursor,
				timeline,
				nearest.CostEdit,
				out TimelineSimulation timelineAfter,
				out ActionCostBreakdown breakdown);
			double distanceSquared = nearestDistance;
			int sequence = nearest.CostEdit.Sequence;
			if (best.CandidateIndex < 0
			    || cost < best.Cost - 0.0001
			    || (Math.Abs(cost - best.Cost) <= 0.0001
			        && (distanceSquared < bestDistance - 0.0001
			            || (Math.Abs(distanceSquared - bestDistance) <= 0.0001 && sequence < bestSequence))))
			{
				best.CandidateIndex = nearestCandidateIndex;
				best.BucketIndex = bucketIndex;
				best.PositionInBucket = nearestPosition;
				best.Cost = cost;
				best.DistanceSquared = distanceSquared;
				best.TimelineAfter = timelineAfter;
				best.Breakdown = breakdown;
				bestDistance = distanceSquared;
				bestSequence = sequence;
			}
		}

		return best;
	}

	private static void RemovePaintBlockSelection(PaintBlockSelection selection, List<List<int>> buckets)
	{
		List<int> bucket = buckets[selection.BucketIndex];
		int lastIndex = bucket.Count - 1;
		bucket[selection.PositionInBucket] = bucket[lastIndex];
		bucket.RemoveAt(lastIndex);
	}

	private static PaintPlanMetrics EvaluatePaintPlanRoute(BuildContext context, PaintChannelPlan groundPlan, PaintChannelPlan cliffPlan)
	{
		var metrics = new PaintPlanMetrics();
		CursorState workingCursor = CloneCursor(context.Cursor);
		TimelineSimulation workingTimeline = context.Timeline;
		for (int fillIndex = 0; fillIndex < groundPlan.FloodFills.Count; fillIndex++)
		{
			PlannedEdit edit = BuildFloodFillCostEdit(context, PaintChannel.Ground, groundPlan.FloodFills[fillIndex], workingTimeline.Config);
			AccumulatePaintPlanAction(context, ref workingCursor, ref workingTimeline, edit, ref metrics);
		}

		for (int fillIndex = 0; fillIndex < cliffPlan.FloodFills.Count; fillIndex++)
		{
			PlannedEdit edit = BuildFloodFillCostEdit(context, PaintChannel.Cliff, cliffPlan.FloodFills[fillIndex], workingTimeline.Config);
			AccumulatePaintPlanAction(context, ref workingCursor, ref workingTimeline, edit, ref metrics);
		}

		var candidates = new List<PaintBlockCandidate>(groundPlan.BlockCandidates.Count + cliffPlan.BlockCandidates.Count);
		candidates.AddRange(groundPlan.BlockCandidates);
		candidates.AddRange(cliffPlan.BlockCandidates);
		List<List<int>> buckets = BuildPaintBlockBuckets(candidates);
		int[] simulatedGround = (int[])groundPlan.MaterialsAfterFloodFills.Clone();
		int[] simulatedCliff = (int[])cliffPlan.MaterialsAfterFloodFills.Clone();
		for (int step = 0; step < candidates.Count; step++)
		{
			PaintBlockSelection selection = SelectNextPaintBlock(context, candidates, buckets, workingCursor, workingTimeline);
			if (selection.CandidateIndex < 0)
			{
				break;
			}

			RemovePaintBlockSelection(selection, buckets);
			PaintBlockCandidate candidate = candidates[selection.CandidateIndex];
			int[] simulatedMaterials = candidate.Channel == PaintChannel.Ground ? simulatedGround : simulatedCliff;
			int changedCount = ApplyExactBlockPaintNodes(
				context,
				simulatedMaterials,
				candidate.MinimumNodeX,
				candidate.MinimumNodeZ,
				candidate.Radius,
				candidate.Swatch,
				out _,
				out _,
				out _,
				out _,
				out _,
				out _);
			if (changedCount == 0)
			{
				continue;
			}

			metrics.WallTimeSeconds += selection.Breakdown.TotalSeconds;
			metrics.StepCount++;
			metrics.Complexity += EstimateActionComplexity(candidate.CostEdit);
			UpdateCursor(workingCursor, candidate.CostEdit);
			workingTimeline = selection.TimelineAfter;
		}

		return metrics;
	}

	private static void AccumulatePaintPlanAction(
		BuildContext context,
		ref CursorState cursor,
		ref TimelineSimulation timeline,
		PlannedEdit edit,
		ref PaintPlanMetrics metrics)
	{
		EstimateActionCostSeconds(context, cursor, timeline, edit, out TimelineSimulation timelineAfter, out ActionCostBreakdown breakdown);
		metrics.WallTimeSeconds += breakdown.TotalSeconds;
		metrics.StepCount++;
		metrics.Complexity += EstimateActionComplexity(edit);
		UpdateCursor(cursor, edit);
		timeline = timelineAfter;
	}

	private static int ComparePaintPlanMetrics(PaintPlanMetrics first, PaintPlanMetrics second)
	{
		double wallDifference = first.WallTimeSeconds - second.WallTimeSeconds;
		if (Math.Abs(wallDifference) > PaintPlanSimilarWallTimeSeconds)
		{
			return wallDifference < 0 ? -1 : 1;
		}

		int stepComparison = first.StepCount.CompareTo(second.StepCount);
		if (stepComparison != 0)
		{
			return stepComparison;
		}

		int complexityComparison = first.Complexity.CompareTo(second.Complexity);
		if (complexityComparison != 0)
		{
			return complexityComparison;
		}

		return wallDifference < 0 ? -1 : wallDifference > 0 ? 1 : 0;
	}

	private static PlannedEdit BuildFloodFillCostEdit(
		BuildContext context,
		PaintChannel channel,
		FloodFillPlan plan,
		ToolConfigState currentConfig)
	{
		float worldX = (plan.ClickGridX - context.Width * 0.5f) * QuadSize;
		float worldZ = (plan.ClickGridZ - context.Depth * 0.5f) * QuadSize;
		return new PlannedEdit
		{
			Kind = EditKind.PaintFloodFill,
			Tool = "FloodFill",
			ToolFamily = "FloodFill",
			BlockMode = currentConfig.BlockMode,
			BlockLevelHeight = currentConfig.BlockLevelHeight,
			BrushRadius = currentConfig.BrushRadius,
			BrushStrength = currentConfig.BrushStrength,
			Square = currentConfig.Square,
			ExactHeight = currentConfig.ExactHeight,
			HeightFillRaises = currentConfig.HeightFillRaises,
			Channel = channel,
			MaterialSwatch = plan.Swatch,
			SwatchIndex = plan.Swatch,
			GroundSwatchIndex = channel == PaintChannel.Ground ? plan.Swatch : -1,
			CliffSwatchIndex = channel == PaintChannel.Cliff ? plan.Swatch : -1,
			WorldX = worldX,
			WorldZ = worldZ,
			AffectedVertices = plan.Vertices
		};
	}

	private static int CountContainedBlockPaintActions(int[] currentMaterials, int[] targetMaterials, int width, int depth)
	{
		int stride = width + 1;
		int nodeWidth = width + 1;
		int nodeDepth = depth + 1;
		int vertexCount = stride * (depth + 1);
		var visited = new bool[vertexCount];
		var queue = new Queue<int>();
		var components = new List<TextureComponent>();
		var swatches = new SortedSet<int>();
		for (int start = 0; start < vertexCount; start++)
		{
			if (visited[start])
			{
				continue;
			}

			int swatch = targetMaterials[start];
			var component = new TextureComponent { Swatch = swatch };
			visited[start] = true;
			queue.Clear();
			queue.Enqueue(start);
			while (queue.Count > 0)
			{
				int vertex = queue.Dequeue();
				component.Vertices.Add(vertex);
				if (currentMaterials[vertex] != swatch)
				{
					component.HasMismatch = true;
				}

				int vertexX = vertex % stride;
				int vertexZ = vertex / stride;
				if (vertexX > 0)
				{
					int neighbor = vertex - 1;
					if (!visited[neighbor] && targetMaterials[neighbor] == swatch)
					{
						visited[neighbor] = true;
						queue.Enqueue(neighbor);
					}
				}

				if (vertexX < width)
				{
					int neighbor = vertex + 1;
					if (!visited[neighbor] && targetMaterials[neighbor] == swatch)
					{
						visited[neighbor] = true;
						queue.Enqueue(neighbor);
					}
				}

				if (vertexZ > 0)
				{
					int neighbor = vertex - stride;
					if (!visited[neighbor] && targetMaterials[neighbor] == swatch)
					{
						visited[neighbor] = true;
						queue.Enqueue(neighbor);
					}
				}

				if (vertexZ < depth)
				{
					int neighbor = vertex + stride;
					if (!visited[neighbor] && targetMaterials[neighbor] == swatch)
					{
						visited[neighbor] = true;
						queue.Enqueue(neighbor);
					}
				}
			}

			if (component.HasMismatch)
			{
				component.Vertices.Sort((first, second) =>
				{
					int firstZ = first / stride;
					int secondZ = second / stride;
					if (firstZ != secondZ)
					{
						return firstZ.CompareTo(secondZ);
					}

					return (first % stride).CompareTo(second % stride);
				});
				components.Add(component);
				swatches.Add(swatch);
			}
		}

		if (components.Count == 0)
		{
			return 0;
		}

		int dpStride = nodeWidth + 1;
		var maximumSquare = new int[dpStride * (nodeDepth + 1)];
		int actionCount = 0;
		foreach (int swatch in swatches)
		{
			Array.Clear(maximumSquare);
			for (int vertexZ = nodeDepth - 1; vertexZ >= 0; vertexZ--)
			{
				int row = vertexZ * stride;
				int dpRow = vertexZ * dpStride;
				int dpBelow = (vertexZ + 1) * dpStride;
				for (int vertexX = nodeWidth - 1; vertexX >= 0; vertexX--)
				{
					if (targetMaterials[row + vertexX] != swatch)
					{
						continue;
					}

					int east = maximumSquare[dpRow + vertexX + 1];
					int south = maximumSquare[dpBelow + vertexX];
					int southEast = maximumSquare[dpBelow + vertexX + 1];
					int smallest = Math.Min(east, Math.Min(south, southEast));
					maximumSquare[dpRow + vertexX] = smallest + 1;
				}
			}

			foreach (TextureComponent component in components)
			{
				if (component.Swatch != swatch)
				{
					continue;
				}

				int componentMaximumRadius = 1;
				foreach (int vertex in component.Vertices)
				{
					int vertexX = vertex % stride;
					int vertexZ = vertex / stride;
					componentMaximumRadius = Math.Max(componentMaximumRadius, Math.Min(20, maximumSquare[vertexZ * dpStride + vertexX]));
				}

				for (int radius = componentMaximumRadius; radius >= 1; radius--)
				{
					foreach (int vertex in component.Vertices)
					{
						if (currentMaterials[vertex] == swatch)
						{
							continue;
						}

						int vertexX = vertex % stride;
						int vertexZ = vertex / stride;
						if (maximumSquare[vertexZ * dpStride + vertexX] < radius)
						{
							continue;
						}

						bool changed = false;
						for (int offsetZ = 0; offsetZ < radius; offsetZ++)
						{
							int paintZ = vertexZ + offsetZ;
							int row = paintZ * stride;
							for (int offsetX = 0; offsetX < radius; offsetX++)
							{
								int paintX = vertexX + offsetX;
								int paintVertex = row + paintX;
								if (currentMaterials[paintVertex] == swatch)
								{
									continue;
								}

								currentMaterials[paintVertex] = swatch;
								changed = true;
							}
						}

						if (changed)
						{
							actionCount++;
						}
					}
				}
			}
		}

		return actionCount;
	}

	private class PaintBlockCandidate
	{
		public PaintChannel Channel;
		public int Swatch;
		public int MinimumNodeX;
		public int MinimumNodeZ;
		public int Radius;
		public PlannedEdit CostEdit = new();
	}

	private static void CollectContainedBlockPaintCandidates(
		BuildContext context,
		PaintChannel channel,
		int[] currentMaterials,
		List<PaintBlockCandidate> candidates,
		ref int generationOrder,
		Dictionary<int, List<PaintBlockCandidate>>? candidatesBySwatch = null)
	{
		int stride = context.Stride;
		int nodeWidth = context.Width + 1;
		int nodeDepth = context.Depth + 1;
		int vertexCount = context.VertexCount;
		int[] targetMaterials = channel == PaintChannel.Ground ? context.TargetGround : context.TargetCliff;
		var simulatedMaterials = (int[])currentMaterials.Clone();
		var components = new List<TextureComponent>();
		var visited = new bool[vertexCount];
		var queue = new Queue<int>();
		var swatches = new SortedSet<int>();
		for (int start = 0; start < vertexCount; start++)
		{
			if (visited[start])
			{
				continue;
			}

			int swatch = targetMaterials[start];
			var component = new TextureComponent { Swatch = swatch };
			bool hasVisibleVertex = false;
			visited[start] = true;
			queue.Clear();
			queue.Enqueue(start);
			while (queue.Count > 0)
			{
				int vertex = queue.Dequeue();
				component.Vertices.Add(vertex);
				if (context.IsTextureVertexVisible(channel, vertex))
				{
					hasVisibleVertex = true;
					if (currentMaterials[vertex] != swatch)
					{
						component.HasMismatch = true;
					}
				}

				int vertexX = vertex % stride;
				int vertexZ = vertex / stride;
				if (vertexX > 0)
				{
					int neighbor = vertex - 1;
					if (!visited[neighbor] && targetMaterials[neighbor] == swatch)
					{
						visited[neighbor] = true;
						queue.Enqueue(neighbor);
					}
				}

				if (vertexX < context.Width)
				{
					int neighbor = vertex + 1;
					if (!visited[neighbor] && targetMaterials[neighbor] == swatch)
					{
						visited[neighbor] = true;
						queue.Enqueue(neighbor);
					}
				}

				if (vertexZ > 0)
				{
					int neighbor = vertex - stride;
					if (!visited[neighbor] && targetMaterials[neighbor] == swatch)
					{
						visited[neighbor] = true;
						queue.Enqueue(neighbor);
					}
				}

				if (vertexZ < context.Depth)
				{
					int neighbor = vertex + stride;
					if (!visited[neighbor] && targetMaterials[neighbor] == swatch)
					{
						visited[neighbor] = true;
						queue.Enqueue(neighbor);
					}
				}
			}

			if (hasVisibleVertex && component.HasMismatch)
			{
				component.Vertices.Sort((first, second) =>
				{
					int firstZ = first / stride;
					int secondZ = second / stride;
					if (firstZ != secondZ)
					{
						return firstZ.CompareTo(secondZ);
					}

					return (first % stride).CompareTo(second % stride);
				});
				components.Add(component);
				swatches.Add(swatch);
			}
		}

		if (components.Count == 0)
		{
			return;
		}

		int dpStride = nodeWidth + 1;
		var maximumSquare = new int[dpStride * (nodeDepth + 1)];
		foreach (int swatch in swatches)
		{
			Array.Clear(maximumSquare);
			for (int vertexZ = nodeDepth - 1; vertexZ >= 0; vertexZ--)
			{
				int row = vertexZ * stride;
				int dpRow = vertexZ * dpStride;
				int dpBelow = (vertexZ + 1) * dpStride;
				for (int vertexX = nodeWidth - 1; vertexX >= 0; vertexX--)
				{
					if (targetMaterials[row + vertexX] != swatch)
					{
						continue;
					}

					int east = maximumSquare[dpRow + vertexX + 1];
					int south = maximumSquare[dpBelow + vertexX];
					int southEast = maximumSquare[dpBelow + vertexX + 1];
					int smallest = Math.Min(east, Math.Min(south, southEast));
					maximumSquare[dpRow + vertexX] = smallest + 1;
				}
			}

			foreach (TextureComponent component in components)
			{
				if (component.Swatch != swatch)
				{
					continue;
				}

				int componentMaximumRadius = 1;
				foreach (int vertex in component.Vertices)
				{
					int vertexX = vertex % stride;
					int vertexZ = vertex / stride;
					componentMaximumRadius = Math.Max(componentMaximumRadius, Math.Min(20, maximumSquare[vertexZ * dpStride + vertexX]));
				}

				for (int radius = componentMaximumRadius; radius >= 1; radius--)
				{
					foreach (int vertex in component.Vertices)
					{
						if (simulatedMaterials[vertex] == swatch)
						{
							continue;
						}

						int vertexX = vertex % stride;
						int vertexZ = vertex / stride;
						if (maximumSquare[vertexZ * dpStride + vertexX] < radius)
						{
							continue;
						}

						int changedCount = ApplyExactBlockPaintNodes(
							context,
							simulatedMaterials,
							vertexX,
							vertexZ,
							radius,
							swatch,
							out float worldX,
							out float worldZ,
							out _,
							out _,
							out _,
							out _);
						if (changedCount == 0)
						{
							continue;
						}

						var candidate = new PaintBlockCandidate
						{
							Channel = channel,
							Swatch = swatch,
							MinimumNodeX = vertexX,
							MinimumNodeZ = vertexZ,
							Radius = radius,
							CostEdit = new PlannedEdit
							{
								Kind = EditKind.PaintUniform,
								Tool = "PaintTexture",
								ToolFamily = "PaintTexture",
								BlockMode = true,
								BlockLevelHeight = 2f,
								BrushRadius = radius,
								BrushStrength = 10f,
								Square = true,
								Channel = channel,
								MaterialSwatch = swatch,
								SwatchIndex = swatch,
								CliffSwatchIndex = channel == PaintChannel.Cliff ? swatch : -1,
								GroundSwatchIndex = channel == PaintChannel.Ground ? swatch : -1,
								WorldX = worldX,
								WorldZ = worldZ,
								Sequence = generationOrder
							}
						};
						generationOrder++;
						candidates.Add(candidate);
						if (candidatesBySwatch != null)
						{
							if (!candidatesBySwatch.TryGetValue(swatch, out List<PaintBlockCandidate>? swatchCandidates))
							{
								swatchCandidates = new List<PaintBlockCandidate>();
								candidatesBySwatch[swatch] = swatchCandidates;
							}

							swatchCandidates.Add(candidate);
						}
					}
				}
			}
		}
	}

	private static void ExecutePaintBlockCandidates(BuildContext context, List<PaintBlockCandidate> candidates)
	{
		if (candidates.Count == 0)
		{
			return;
		}

		List<List<int>> buckets = BuildPaintBlockBuckets(candidates);
		for (int step = 0; step < candidates.Count; step++)
		{
			PaintBlockSelection selection = SelectNextPaintBlock(context, candidates, buckets, context.Cursor, context.Timeline);
			if (selection.CandidateIndex < 0)
			{
				break;
			}

			RemovePaintBlockSelection(selection, buckets);
			PaintBlockCandidate chosen = candidates[selection.CandidateIndex];
			ApplyExactBlockPaintTool(
				context,
				chosen.Channel,
				chosen.MinimumNodeX,
				chosen.MinimumNodeZ,
				chosen.Radius,
				chosen.Swatch,
				out _);
		}
	}

	private static TerrainTutorialPatch? ApplyExactBlockPaintTool(
		BuildContext context,
		PaintChannel channel,
		int minimumNodeX,
		int minimumNodeZ,
		int radius,
		int swatch,
		out int changedCount)
	{
		int[] currentMaterials = channel == PaintChannel.Ground ? context.CurrentGround : context.CurrentCliff;
		changedCount = ApplyExactBlockPaintNodes(
			context,
			currentMaterials,
			minimumNodeX,
			minimumNodeZ,
			radius,
			swatch,
			out float worldX,
			out float worldZ,
			out int nodeMinimumX,
			out int nodeMinimumZ,
			out int nodeMaximumX,
			out int nodeMaximumZ);
		if (changedCount == 0 || nodeMaximumX < nodeMinimumX || nodeMaximumZ < nodeMinimumZ)
		{
			return null;
		}

		float worldY = SampleCurrentHeight(context, worldX, worldZ);
		TerrainTutorialPatch patch = BuildNodePatch(
			context,
			nodeMinimumX,
			nodeMinimumZ,
			nodeMaximumX,
			nodeMaximumZ,
			includeHeights: false,
			includeGround: channel == PaintChannel.Ground,
			includeCliff: channel == PaintChannel.Cliff);
		var edit = new PlannedEdit
		{
			Kind = EditKind.PaintUniform,
			Tool = "PaintTexture",
			ToolFamily = "PaintTexture",
			BlockMode = true,
			BlockLevelHeight = 2f,
			BrushRadius = radius,
			BrushStrength = 10f,
			Square = true,
			Channel = channel,
			MaterialSwatch = swatch,
			SwatchIndex = swatch,
			CliffSwatchIndex = channel == PaintChannel.Cliff ? swatch : -1,
			GroundSwatchIndex = channel == PaintChannel.Ground ? swatch : -1,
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
		return patch;
	}

	private static int ApplyExactBlockPaintNodes(
		BuildContext context,
		int[] currentMaterials,
		int minimumNodeX,
		int minimumNodeZ,
		int radius,
		int swatch,
		out float worldX,
		out float worldZ,
		out int nodeMinimumX,
		out int nodeMinimumZ,
		out int nodeMaximumX,
		out int nodeMaximumZ)
	{
		int changedCount = 0;
		int stride = context.Stride;
		int splatWidth = context.Width + 1;
		int splatDepth = context.Depth + 1;
		bool square = true;
		float centerOffsetX = (context.Width - 1) * 0.5f;
		float centerOffsetZ = (context.Depth - 1) * 0.5f;
		if ((radius & 1) == 1)
		{
			int vertexX = minimumNodeX + (radius - 1) / 2;
			int vertexZ = minimumNodeZ + (radius - 1) / 2;
			worldX = (vertexX - context.Width * 0.5f) * QuadSize;
			worldZ = (vertexZ - context.Depth * 0.5f) * QuadSize;
		}
		else
		{
			int cellX = minimumNodeX + radius / 2 - 1;
			int cellZ = minimumNodeZ + radius / 2 - 1;
			worldX = (cellX - centerOffsetX) * QuadSize;
			worldZ = (cellZ - centerOffsetZ) * QuadSize;
		}

		float brushRadius = radius;
		float reach = brushRadius + 0.001f;
		int minimumPaintX = Math.Clamp((int)MathF.Floor((worldX - brushRadius) / QuadSize + context.Width * 0.5f), 0, splatWidth - 1);
		int maximumPaintX = Math.Clamp((int)MathF.Ceiling((worldX + brushRadius) / QuadSize + context.Width * 0.5f), 0, splatWidth - 1);
		int minimumPaintZ = Math.Clamp((int)MathF.Floor((worldZ - brushRadius) / QuadSize + context.Depth * 0.5f), 0, splatDepth - 1);
		int maximumPaintZ = Math.Clamp((int)MathF.Ceiling((worldZ + brushRadius) / QuadSize + context.Depth * 0.5f), 0, splatDepth - 1);
		nodeMinimumX = int.MaxValue;
		nodeMinimumZ = int.MaxValue;
		nodeMaximumX = int.MinValue;
		nodeMaximumZ = int.MinValue;
		for (int paintZ = minimumPaintZ; paintZ <= maximumPaintZ; paintZ++)
		{
			float nodeWorldZ = (paintZ - context.Depth * 0.5f) * QuadSize;
			for (int paintX = minimumPaintX; paintX <= maximumPaintX; paintX++)
			{
				float nodeWorldX = (paintX - context.Width * 0.5f) * QuadSize;
				bool inside = square
					? MathF.Abs(nodeWorldX - worldX) <= reach && MathF.Abs(nodeWorldZ - worldZ) <= reach
					: Distance(nodeWorldX - worldX, nodeWorldZ - worldZ) <= reach;
				if (!inside)
				{
					continue;
				}

				int vertex = paintZ * stride + paintX;
				if (currentMaterials[vertex] != swatch)
				{
					currentMaterials[vertex] = swatch;
					changedCount++;
				}

				nodeMinimumX = Math.Min(nodeMinimumX, paintX);
				nodeMinimumZ = Math.Min(nodeMinimumZ, paintZ);
				nodeMaximumX = Math.Max(nodeMaximumX, paintX);
				nodeMaximumZ = Math.Max(nodeMaximumZ, paintZ);
			}
		}

		return changedCount;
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
}
