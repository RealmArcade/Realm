using System;
using System.Collections.Generic;
using Realm.Shared.Terrain;

namespace Realm.MapGeneration;

public static partial class TerrainTutorialRegionPlanner
{
	private static List<HeightBlockPlan> PlanMonotoneBlocks(PlannerContext context, bool[]? phaseACovered, bool preserveMacroTierBoundaries)
	{
		int width = context.Width;
		int depth = context.Depth;
		int stride = context.Stride;
		int vertexCount = context.VertexCount;
		int prefixStride = width + 2;
		float tolerance = HeightTolerance;
		float minimumTarget = float.MaxValue;
		float maximumTarget = float.MinValue;
		for (int vertex = 0; vertex < vertexCount; vertex++)
		{
			float value = context.TargetHeights[vertex];
			if (value < minimumTarget)
			{
				minimumTarget = value;
			}

			if (value > maximumTarget)
			{
				maximumTarget = value;
			}
		}

		int minimumKey = (int)MathF.Floor(minimumTarget / HeightStep);
		int maximumKey = (int)MathF.Ceiling(maximumTarget / HeightStep);
		var levels = new List<(float Level, float ClaimLow, float ClaimHigh, float BadThreshold)>();
		for (int key = minimumKey; key <= maximumKey; key++)
		{
			float level = key * HeightStep;
			if (preserveMacroTierBoundaries && Math.Abs(key % 6) == 3)
			{
				float boundary = level;
				float lower = boundary - 0.125f;
				float upper = boundary + 0.125f;
				levels.Add((lower, lower - tolerance, boundary, lower - tolerance));
				levels.Add((upper, boundary + 0.0001f, upper + tolerance, boundary + 0.0001f));
			}
			else
			{
				levels.Add((level, level - tolerance, level + tolerance, level - tolerance));
			}
		}

		var satisfied = new bool[vertexCount];
		var seeds = new List<int>();
		var blocks = new List<HeightBlockPlan>();
		for (int levelIndex = 0; levelIndex < levels.Count; levelIndex++)
		{
			float level = levels[levelIndex].Level;
			float claimLow = levels[levelIndex].ClaimLow;
			float claimHigh = levels[levelIndex].ClaimHigh;
			float badThreshold = levels[levelIndex].BadThreshold;
			seeds.Clear();
			int[] badPrefix = new int[(depth + 2) * prefixStride];
			int[] unsatisfiedPrefix = new int[(depth + 2) * prefixStride];
			for (int nodeZ = 0; nodeZ <= depth; nodeZ++)
			{
				int badRowSum = 0;
				int unsatisfiedRowSum = 0;
				int previousRow = nodeZ * prefixStride;
				int row = (nodeZ + 1) * prefixStride;
				int vertexRow = nodeZ * stride;
				for (int nodeX = 0; nodeX <= width; nodeX++)
				{
					int vertex = vertexRow + nodeX;
					float target = context.TargetHeights[vertex];
					bool protectedByPhaseA = phaseACovered != null && phaseACovered[vertex];
					bool residualVertex = !protectedByPhaseA;
					if (residualVertex && target < badThreshold - 0.0001f)
					{
						badRowSum++;
					}

					if (residualVertex && MathF.Abs(target) > tolerance && !satisfied[vertex] && target >= claimLow - 0.0001f && target <= claimHigh + 0.0001f)
					{
						unsatisfiedRowSum++;
						seeds.Add(vertex);
					}

					badPrefix[row + nodeX + 1] = badPrefix[previousRow + nodeX + 1] + badRowSum;
					unsatisfiedPrefix[row + nodeX + 1] = unsatisfiedPrefix[previousRow + nodeX + 1] + unsatisfiedRowSum;
				}
			}

			if (seeds.Count == 0)
			{
				continue;
			}

			for (int seedIndex = 0; seedIndex < seeds.Count; seedIndex++)
			{
				int vertex = seeds[seedIndex];
				if (satisfied[vertex])
				{
					continue;
				}

				int seedX = vertex % stride;
				int seedZ = vertex / stride;
				int bestGain = 0;
				int bestSpan = 0;
				int bestCellX = 0;
				int bestCellZ = 0;
				for (int span = MaximumHeightBlockSpan; span >= 1; span--)
				{
					int maximumGain = (span + 1) * (span + 1);
					if (maximumGain < bestGain)
					{
						break;
					}

					for (int placementX = 0; placementX < 3; placementX++)
					{
						int rawX = placementX == 0 ? seedX - span : placementX == 1 ? seedX - span / 2 : seedX;
						int cellX = Math.Clamp(rawX, 0, width - span);
						if (seedX < cellX || seedX > cellX + span)
						{
							continue;
						}

						for (int placementZ = 0; placementZ < 3; placementZ++)
						{
							int rawZ = placementZ == 0 ? seedZ - span : placementZ == 1 ? seedZ - span / 2 : seedZ;
							int cellZ = Math.Clamp(rawZ, 0, depth - span);
							if (seedZ < cellZ || seedZ > cellZ + span)
							{
								continue;
							}

							if (QueryVertexRect(badPrefix, prefixStride, cellX, cellZ, cellX + span, cellZ + span) != 0)
							{
								continue;
							}

							int gain = QueryVertexRect(unsatisfiedPrefix, prefixStride, cellX, cellZ, cellX + span, cellZ + span);
							if (gain <= 0)
							{
								continue;
							}

							bool better = gain > bestGain || (gain == bestGain && span > bestSpan);
							if (!better)
							{
								continue;
							}

							bestGain = gain;
							bestSpan = span;
							bestCellX = cellX;
							bestCellZ = cellZ;
						}
					}
				}

				if (bestGain <= 0)
				{
					continue;
				}

				blocks.Add(new HeightBlockPlan
				{
					CellX = bestCellX,
					CellZ = bestCellZ,
					Span = bestSpan,
					Level = level
				});
				for (int nodeZ = bestCellZ; nodeZ <= bestCellZ + bestSpan; nodeZ++)
				{
					int rowBase = nodeZ * stride;
					for (int nodeX = bestCellX; nodeX <= bestCellX + bestSpan; nodeX++)
					{
						int nodeVertex = rowBase + nodeX;
						bool protectedVertex = phaseACovered != null && phaseACovered[nodeVertex];
						float targetHeight = context.TargetHeights[nodeVertex];
						if (!protectedVertex && targetHeight >= claimLow - 0.0001f && targetHeight <= claimHigh + 0.0001f)
						{
							satisfied[nodeVertex] = true;
						}
					}
				}

				unsatisfiedPrefix = BuildNeededPrefix(context, phaseACovered, satisfied, claimLow, claimHigh, width, depth, stride);
			}
		}

		return blocks;
	}

	private static int[] BuildNeededPrefix(PlannerContext context, bool[]? phaseACovered, bool[] satisfied, float claimLow, float claimHigh, int width, int depth, int stride)
	{
		int prefixStride = width + 2;
		int[] prefix = new int[(depth + 2) * prefixStride];
		for (int nodeZ = 0; nodeZ <= depth; nodeZ++)
		{
			int rowSum = 0;
			int previousRow = nodeZ * prefixStride;
			int row = (nodeZ + 1) * prefixStride;
			int vertexRow = nodeZ * stride;
			for (int nodeX = 0; nodeX <= width; nodeX++)
			{
				int vertex = vertexRow + nodeX;
				float target = context.TargetHeights[vertex];
				bool protectedByPhaseA = phaseACovered != null && phaseACovered[vertex];
				if (!protectedByPhaseA && MathF.Abs(target) > HeightTolerance && !satisfied[vertex] && target >= claimLow - 0.0001f && target <= claimHigh + 0.0001f)
				{
					rowSum++;
				}

				prefix[row + nodeX + 1] = prefix[previousRow + nodeX + 1] + rowSum;
			}
		}

		return prefix;
	}

	private static void EmitMonotoneHeightBlocks(PlannerContext context, List<HeightBlockPlan> blocks, bool paintHeightGround)
	{
		if (blocks.Count == 0)
		{
			return;
		}

		int width = context.Width;
		int depth = context.Depth;
		double cursorX = width * 0.5;
		double cursorZ = depth * 0.5;
		int index = 0;
		while (index < blocks.Count)
		{
			float level = blocks[index].Level;
			int levelEnd = index + 1;
			while (levelEnd < blocks.Count && MathF.Abs(blocks[levelEnd].Level - level) < 0.0001f)
			{
				levelEnd++;
			}

			var configGroups = new Dictionary<long, List<HeightBlockPlan>>();
			for (int blockIndex = index; blockIndex < levelEnd; blockIndex++)
			{
				HeightBlockPlan plan = blocks[blockIndex];
				int groundSwatch = -1;
				if (paintHeightGround && IsGroundUniform(context, plan.CellX, plan.CellZ, plan.Span, out int uniformSwatch))
				{
					groundSwatch = uniformSwatch;
				}

				plan.GroundSwatch = groundSwatch;
				long configKey = ((long)plan.Span << 32) | (uint)(groundSwatch + 1);
				if (!configGroups.TryGetValue(configKey, out List<HeightBlockPlan>? group))
				{
					group = new List<HeightBlockPlan>();
					configGroups.Add(configKey, group);
				}

				group.Add(plan);
			}

			var remainingGroups = new List<List<HeightBlockPlan>>(configGroups.Values);
			while (remainingGroups.Count > 0)
			{
				int bestGroupIndex = 0;
				double bestGroupDistance = double.MaxValue;
				for (int groupIndex = 0; groupIndex < remainingGroups.Count; groupIndex++)
				{
					List<HeightBlockPlan> group = remainingGroups[groupIndex];
					double centerX = 0.0;
					double centerZ = 0.0;
					for (int planIndex = 0; planIndex < group.Count; planIndex++)
					{
						centerX += group[planIndex].CellX + group[planIndex].Span * 0.5;
						centerZ += group[planIndex].CellZ + group[planIndex].Span * 0.5;
					}

					centerX /= group.Count;
					centerZ /= group.Count;
					double deltaX = centerX - cursorX;
					double deltaZ = centerZ - cursorZ;
					double distance = deltaX * deltaX + deltaZ * deltaZ;
					if (distance < bestGroupDistance)
					{
						bestGroupDistance = distance;
						bestGroupIndex = groupIndex;
					}
				}

				List<HeightBlockPlan> ordered = OrderBlockPlansNearest(remainingGroups[bestGroupIndex], cursorX, cursorZ);
				remainingGroups.RemoveAt(bestGroupIndex);
				for (int planIndex = 0; planIndex < ordered.Count; planIndex++)
				{
					HeightBlockPlan plan = ordered[planIndex];
					double centerX = plan.CellX + plan.Span * 0.5;
					double centerZ = plan.CellZ + plan.Span * 0.5;
					if (context.PatchGuard.WouldContinue("Height", centerX, centerZ))
					{
						for (int candidateIndex = planIndex + 1; candidateIndex < ordered.Count; candidateIndex++)
						{
							HeightBlockPlan candidate = ordered[candidateIndex];
							double candidateX = candidate.CellX + candidate.Span * 0.5;
							double candidateZ = candidate.CellZ + candidate.Span * 0.5;
							if (!context.PatchGuard.WouldContinue("Height", candidateX, candidateZ))
							{
								ordered[candidateIndex] = plan;
								ordered[planIndex] = candidate;
								plan = candidate;
								centerX = candidateX;
								centerZ = candidateZ;
								break;
							}
						}
					}

					int selectedGroundSwatch = plan.GroundSwatch;
					EmitHeightBlock(context, plan, paintGround: selectedGroundSwatch >= 0, groundSwatch: selectedGroundSwatch);
					cursorX = centerX;
					cursorZ = centerZ;
				}
			}

			index = levelEnd;
		}
	}
}
