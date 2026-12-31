using System;
using System.Collections.Generic;
using System.Linq;
using Realm.Shared.Terrain;

namespace Realm.MapGeneration;

public static partial class TerrainTutorialRegionPlanner
{
	private const int ResidualTileCells = 16;

	private static void BuildHeights(PlannerContext context)
	{
		bool hasTargetWater = false;
		for (int cell = 0; cell < context.CellCount; cell++)
		{
			if (context.TargetWaterModes[cell] > 0)
			{
				hasTargetWater = true;
				break;
			}
		}

		List<HeightBlockPlan> validBlocks = PlanValidHeightBlocks(context, out bool[] phaseACovered);
		List<HeightBlockPlan> pureMonotoneBlocks = PlanMonotoneBlocks(context, null, hasTargetWater);
		List<HeightBlockPlan> hybridMonotoneBlocks = PlanMonotoneBlocks(context, phaseACovered, hasTargetWater);
		bool usePureMonotone = pureMonotoneBlocks.Count <= validBlocks.Count + hybridMonotoneBlocks.Count;
		int plannedBlockCount = usePureMonotone ? pureMonotoneBlocks.Count : validBlocks.Count + hybridMonotoneBlocks.Count;
		bool paintHeightGround = plannedBlockCount <= 500;
		if (usePureMonotone)
		{
			EmitMonotoneHeightBlocks(context, pureMonotoneBlocks, paintHeightGround);
		}
		else
		{
			EmitMonotoneHeightBlocks(context, hybridMonotoneBlocks, paintHeightGround);
			EmitHeightBlocks(context, validBlocks);
		}

		BuildHeightResidual(context);
	}

	private static List<HeightBlockPlan> PlanValidHeightBlocks(PlannerContext context, out bool[] phaseACovered)
	{
		int width = context.Width;
		int depth = context.Depth;
		int stride = context.Stride;
		int vertexCount = context.VertexCount;
		float minimumTarget = float.MaxValue;
		float maximumTarget = float.MinValue;
		for (int index = 0; index < vertexCount; index++)
		{
			float value = context.TargetHeights[index];
			if (value < minimumTarget)
			{
				minimumTarget = value;
			}

			if (value > maximumTarget)
			{
				maximumTarget = value;
			}
		}

		int minimumKey = (int)MathF.Floor((minimumTarget - HeightTolerance) / HeightStep);
		int maximumKey = (int)MathF.Ceiling((maximumTarget + HeightTolerance) / HeightStep);
		int keyCount = maximumKey - minimumKey + 1;
		int prefixStride = width + 1;
		int[][] invalidPrefix = new int[keyCount][];
		for (int key = minimumKey; key <= maximumKey; key++)
		{
			int[] prefix = new int[(depth + 1) * prefixStride];
			float level = key * HeightStep;
			for (int cellZ = 0; cellZ < depth; cellZ++)
			{
				int rowSum = 0;
				int rowBase = cellZ * stride;
				int prefixPreviousRow = cellZ * prefixStride;
				int prefixRow = (cellZ + 1) * prefixStride;
				for (int cellX = 0; cellX < width; cellX++)
				{
					if (!CellSupportsLevel(context, cellX, cellZ, level))
					{
						rowSum++;
					}

					prefix[prefixRow + cellX + 1] = prefix[prefixPreviousRow + cellX + 1] + rowSum;
				}
			}

			invalidPrefix[key - minimumKey] = prefix;
		}

		bool[] satisfied = new bool[vertexCount];
		var seeds = new List<int>();
		for (int index = 0; index < vertexCount; index++)
		{
			if (MathF.Abs(context.TargetHeights[index]) <= HeightTolerance)
			{
				satisfied[index] = true;
			}
			else
			{
				seeds.Add(index);
			}
		}

		int vertexPrefixStride = width + 2;
		int[] unsatisfiedPrefix = BuildVertexPrefix(satisfied, width, depth);
		var blocks = new List<HeightBlockPlan>();
		var candidateKeys = new List<int>(8);
		for (int seedIndex = 0; seedIndex < seeds.Count; seedIndex++)
		{
			int vertex = seeds[seedIndex];
			if (satisfied[vertex])
			{
				continue;
			}

			int seedX = vertex % stride;
			int seedZ = vertex / stride;
			CollectCandidateKeys(context, seedX, seedZ, minimumKey, maximumKey, candidateKeys);
			if (candidateKeys.Count == 0)
			{
				continue;
			}

			int bestGain = 0;
			int bestSpan = 0;
			int bestCellX = 0;
			int bestCellZ = 0;
			float bestLevel = 0f;
			for (int keyIndex = 0; keyIndex < candidateKeys.Count; keyIndex++)
			{
				int key = candidateKeys[keyIndex];
				int[] prefix = invalidPrefix[key - minimumKey];
				float level = key * HeightStep;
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

							if (!IsCellRectValid(prefix, prefixStride, cellX, cellZ, span))
							{
								continue;
							}

							int gain = QueryVertexRect(unsatisfiedPrefix, vertexPrefixStride, cellX, cellZ, cellX + span, cellZ + span);
							if (gain <= 0)
							{
								continue;
							}

							bool better = gain > bestGain
								|| (gain == bestGain && span > bestSpan)
								|| (gain == bestGain && span == bestSpan && level < bestLevel);
							if (!better)
							{
								continue;
							}

							bestGain = gain;
							bestSpan = span;
							bestCellX = cellX;
							bestCellZ = cellZ;
							bestLevel = level;
						}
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
				Level = bestLevel
			});
			for (int nodeZ = bestCellZ; nodeZ <= bestCellZ + bestSpan; nodeZ++)
			{
				int rowBase = nodeZ * stride;
				for (int nodeX = bestCellX; nodeX <= bestCellX + bestSpan; nodeX++)
				{
					satisfied[rowBase + nodeX] = true;
				}
			}

			unsatisfiedPrefix = BuildVertexPrefix(satisfied, width, depth);
		}

		phaseACovered = new bool[vertexCount];
		for (int blockIndex = 0; blockIndex < blocks.Count; blockIndex++)
		{
			HeightBlockPlan block = blocks[blockIndex];
			for (int nodeZ = block.CellZ; nodeZ <= block.CellZ + block.Span; nodeZ++)
			{
				int rowBase = nodeZ * stride;
				for (int nodeX = block.CellX; nodeX <= block.CellX + block.Span; nodeX++)
				{
					phaseACovered[rowBase + nodeX] = true;
				}
			}
		}

		return blocks;
	}

	private static bool CellSupportsLevel(PlannerContext context, int cellX, int cellZ, float level)
	{
		int stride = context.Stride;
		int corner = cellZ * stride + cellX;
		float[] heights = context.TargetHeights;
		float first = heights[corner];
		float second = heights[corner + 1];
		float third = heights[corner + stride];
		float fourth = heights[corner + stride + 1];
		float minimum = MathF.Min(MathF.Min(first, second), MathF.Min(third, fourth));
		float maximum = MathF.Max(MathF.Max(first, second), MathF.Max(third, fourth));
		return level >= maximum - HeightTolerance - 0.0001f && level <= minimum + HeightTolerance + 0.0001f;
	}

	private static void CollectCandidateKeys(PlannerContext context, int vertexX, int vertexZ, int minimumKey, int maximumKey, List<int> keys)
	{
		keys.Clear();
		int width = context.Width;
		int depth = context.Depth;
		int stride = context.Stride;
		float[] heights = context.TargetHeights;
		for (int offsetZ = -1; offsetZ <= 0; offsetZ++)
		{
			int cellZ = vertexZ + offsetZ;
			if (cellZ < 0 || cellZ >= depth)
			{
				continue;
			}

			for (int offsetX = -1; offsetX <= 0; offsetX++)
			{
				int cellX = vertexX + offsetX;
				if (cellX < 0 || cellX >= width)
				{
					continue;
				}

				int corner = cellZ * stride + cellX;
				float first = heights[corner];
				float second = heights[corner + 1];
				float third = heights[corner + stride];
				float fourth = heights[corner + stride + 1];
				float minimum = MathF.Min(MathF.Min(first, second), MathF.Min(third, fourth));
				float maximum = MathF.Max(MathF.Max(first, second), MathF.Max(third, fourth));
				int lowKey = (int)MathF.Ceiling((maximum - HeightTolerance) / HeightStep);
				int highKey = (int)MathF.Floor((minimum + HeightTolerance) / HeightStep);
				lowKey = Math.Max(lowKey, minimumKey);
				highKey = Math.Min(highKey, maximumKey);
				for (int key = lowKey; key <= highKey; key++)
				{
					if (!keys.Contains(key))
					{
						keys.Add(key);
					}
				}
			}
		}
	}

	private static int[] BuildVertexPrefix(bool[] satisfied, int width, int depth)
	{
		int prefixStride = width + 2;
		int stride = width + 1;
		int[] prefix = new int[(depth + 2) * prefixStride];
		for (int nodeZ = 0; nodeZ <= depth; nodeZ++)
		{
			int rowSum = 0;
			int previousRow = nodeZ * prefixStride;
			int row = (nodeZ + 1) * prefixStride;
			int vertexRow = nodeZ * stride;
			for (int nodeX = 0; nodeX <= width; nodeX++)
			{
				if (!satisfied[vertexRow + nodeX])
				{
					rowSum++;
				}

				prefix[row + nodeX + 1] = prefix[previousRow + nodeX + 1] + rowSum;
			}
		}

		return prefix;
	}

	private static bool IsCellRectValid(int[] prefix, int prefixStride, int cellX, int cellZ, int span)
	{
		int x0 = cellX;
		int z0 = cellZ;
		int x1 = cellX + span;
		int z1 = cellZ + span;
		int invalid = prefix[z1 * prefixStride + x1] - prefix[z0 * prefixStride + x1] - prefix[z1 * prefixStride + x0] + prefix[z0 * prefixStride + x0];
		return invalid == 0;
	}

	private static int QueryVertexRect(int[] prefix, int prefixStride, int nodeX0, int nodeZ0, int nodeX1, int nodeZ1)
	{
		int x0 = nodeX0;
		int z0 = nodeZ0;
		int x1 = nodeX1 + 1;
		int z1 = nodeZ1 + 1;
		return prefix[z1 * prefixStride + x1] - prefix[z0 * prefixStride + x1] - prefix[z1 * prefixStride + x0] + prefix[z0 * prefixStride + x0];
	}

	private static void EmitHeightBlocks(PlannerContext context, List<HeightBlockPlan> blocks)
	{
		if (blocks.Count == 0)
		{
			return;
		}

		int width = context.Width;
		int depth = context.Depth;
		int prefixStride = width + 1;
		var tileGroups = new Dictionary<long, List<HeightBlockPlan>>();
		for (int index = 0; index < blocks.Count; index++)
		{
			HeightBlockPlan plan = blocks[index];
			int centerX = plan.CellX + plan.Span / 2;
			int centerZ = plan.CellZ + plan.Span / 2;
			long tileKey = ((long)(centerX / HeightTileCells) << 32) | (uint)(centerZ / HeightTileCells);
			if (!tileGroups.TryGetValue(tileKey, out List<HeightBlockPlan>? list))
			{
				list = new List<HeightBlockPlan>();
				tileGroups.Add(tileKey, list);
			}

			list.Add(plan);
		}

		List<long> tileOrder = OrderTileKeysNearest(tileGroups.Keys, width, depth, TileCenter);
		double cursorX = width * 0.5;
		double cursorZ = depth * 0.5;
		for (int tileIndex = 0; tileIndex < tileOrder.Count; tileIndex++)
		{
			List<HeightBlockPlan> tileBlocks = tileGroups[tileOrder[tileIndex]];
			var configGroups = new Dictionary<long, List<HeightBlockPlan>>();
			for (int index = 0; index < tileBlocks.Count; index++)
			{
				HeightBlockPlan plan = tileBlocks[index];
				bool uniform = IsGroundUniform(context, plan.CellX, plan.CellZ, plan.Span, out int foundSwatch);
				int groundSwatch = uniform ? foundSwatch : context.DefaultGround;
				long configKey = ((long)MathF.Round(plan.Level * 2f) << 40) | ((long)plan.Span << 32) | ((long)(uniform ? 1 : 0) << 31) | (uint)groundSwatch;
				if (!configGroups.TryGetValue(configKey, out List<HeightBlockPlan>? group))
				{
					group = new List<HeightBlockPlan>();
					configGroups.Add(configKey, group);
				}

				group.Add(plan);
			}

			if (configGroups.Count > 1)
			{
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
						for (int index = 0; index < group.Count; index++)
						{
							centerX += group[index].CellX + group[index].Span * 0.5;
							centerZ += group[index].CellZ + group[index].Span * 0.5;
						}

						centerX /= group.Count;
						centerZ /= group.Count;
						double distance = (centerX - cursorX) * (centerX - cursorX) + (centerZ - cursorZ) * (centerZ - cursorZ);
						if (distance < bestGroupDistance)
						{
							bestGroupDistance = distance;
							bestGroupIndex = groupIndex;
						}
					}

					List<HeightBlockPlan> orderedGroup = OrderBlockPlansNearest(remainingGroups[bestGroupIndex], cursorX, cursorZ);
					remainingGroups.RemoveAt(bestGroupIndex);
					if (orderedGroup.Count > 0)
					{
						HeightBlockPlan last = orderedGroup[orderedGroup.Count - 1];
						cursorX = last.CellX + last.Span * 0.5;
						cursorZ = last.CellZ + last.Span * 0.5;
					}

					for (int index = 0; index < orderedGroup.Count; index++)
					{
						HeightBlockPlan plan = orderedGroup[index];
						EmitHeightBlock(context, plan);
					}
				}
			}
			else
			{
				List<HeightBlockPlan> tileList = tileBlocks;
				List<HeightBlockPlan> ordered = OrderBlockPlansNearest(tileList, cursorX, cursorZ);
				if (ordered.Count > 0)
				{
					HeightBlockPlan last = ordered[ordered.Count - 1];
					cursorX = last.CellX + last.Span * 0.5;
					cursorZ = last.CellZ + last.Span * 0.5;
				}

				for (int index = 0; index < ordered.Count; index++)
				{
					EmitHeightBlock(context, ordered[index]);
				}
			}
		}
	}

	private static bool IsGroundUniform(PlannerContext context, int cellX, int cellZ, int span, out int swatch)
	{
		int stride = context.Stride;
		int first = context.TargetGround[cellZ * stride + cellX];
		for (int nodeZ = cellZ; nodeZ <= cellZ + span; nodeZ++)
		{
			int rowBase = nodeZ * stride;
			for (int nodeX = cellX; nodeX <= cellX + span; nodeX++)
			{
				if (context.TargetGround[rowBase + nodeX] != first)
				{
					swatch = context.DefaultGround;
					return false;
				}
			}
		}

		swatch = first;
		return true;
	}

	private static void EmitHeightBlock(PlannerContext context, HeightBlockPlan plan, bool paintGround = true, int groundSwatch = -1)
	{
		bool uniform = paintGround;
		if (paintGround && groundSwatch < 0)
		{
			uniform = IsGroundUniform(context, plan.CellX, plan.CellZ, plan.Span, out groundSwatch);
		}

		if (!uniform)
		{
			groundSwatch = context.DefaultGround;
		}
		TerrainToolCall call = CreateHeightBlockCall(context, plan, uniform, uniform ? groundSwatch : context.DefaultGround);
		call.WorldY = TerrainToolSimulator.SampleHeightAtWorld(context.State, call.WorldX, call.WorldZ);
		TerrainEditDelta delta = TerrainToolSimulator.Apply(context.State, call);
		if (!delta.Changed)
		{
			return;
		}

		EmitPatch(context, call, delta);
	}

	private static (double X, double Z) TileCenter(long tileKey, int tileSize)
	{
		int tileX = (int)(tileKey >> 32);
		int tileZ = (int)(uint)tileKey;
		return ((tileX + 0.5) * tileSize, (tileZ + 0.5) * tileSize);
	}

	private static List<long> OrderTileKeysNearest(IEnumerable<long> tileKeys, int width, int depth, Func<long, int, (double X, double Z)> centerSelector)
	{
		var remaining = new List<long>(tileKeys);
		var ordered = new List<long>(remaining.Count);
		double cursorX = width * 0.5;
		double cursorZ = depth * 0.5;
		while (remaining.Count > 0)
		{
			int bestIndex = 0;
			double bestDistance = double.MaxValue;
			for (int index = 0; index < remaining.Count; index++)
			{
				(double x, double z) = centerSelector(remaining[index], HeightTileCells);
				double distance = (x - cursorX) * (x - cursorX) + (z - cursorZ) * (z - cursorZ);
				if (distance < bestDistance)
				{
					bestDistance = distance;
					bestIndex = index;
				}
			}

			long key = remaining[bestIndex];
			remaining.RemoveAt(bestIndex);
			ordered.Add(key);
			(double centerX, double centerZ) = centerSelector(key, HeightTileCells);
			cursorX = centerX;
			cursorZ = centerZ;
		}

		return ordered;
	}

	private static List<HeightBlockPlan> OrderBlockPlansNearest(List<HeightBlockPlan> blocks, double startX, double startZ)
	{
		var remaining = new List<HeightBlockPlan>(blocks);
		var ordered = new List<HeightBlockPlan>(blocks.Count);
		double cursorX = startX;
		double cursorZ = startZ;
		while (remaining.Count > 0)
		{
			int bestIndex = 0;
			double bestDistance = double.MaxValue;
			for (int index = 0; index < remaining.Count; index++)
			{
				HeightBlockPlan plan = remaining[index];
				double centerX = plan.CellX + plan.Span * 0.5;
				double centerZ = plan.CellZ + plan.Span * 0.5;
				double distance = (centerX - cursorX) * (centerX - cursorX) + (centerZ - cursorZ) * (centerZ - cursorZ);
				if (distance < bestDistance)
				{
					bestDistance = distance;
					bestIndex = index;
				}
			}

			HeightBlockPlan chosen = remaining[bestIndex];
			remaining.RemoveAt(bestIndex);
			ordered.Add(chosen);
			cursorX = chosen.CellX + chosen.Span * 0.5;
			cursorZ = chosen.CellZ + chosen.Span * 0.5;
		}

		return ordered;
	}

	private static void BuildHeightResidual(PlannerContext context)
	{
		int width = context.Width;
		int depth = context.Depth;
		int stride = context.Stride;
		var pending = new List<int>();
		var inQueue = new bool[context.VertexCount];
		var tileBuckets = new Dictionary<long, List<int>>();
		double cursorX = width * 0.5;
		double cursorZ = depth * 0.5;
		for (int vertex = 0; vertex < context.VertexCount; vertex++)
		{
			if (!NeedsHeightFix(context, vertex))
			{
				continue;
			}

			int nodeX = vertex % stride;
			int nodeZ = vertex / stride;
			long tileKey = ((long)(nodeX / ResidualTileCells) << 32) | (uint)(nodeZ / ResidualTileCells);
			if (!tileBuckets.TryGetValue(tileKey, out List<int>? bucket))
			{
				bucket = new List<int>();
				tileBuckets.Add(tileKey, bucket);
			}

			bucket.Add(vertex);
		}

		List<long> tileOrder = OrderTileKeysNearest(tileBuckets.Keys, width, depth, (key, tileSize) =>
		{
			double tileX = (key >> 32) + 0.5;
			double tileZ = (uint)key + 0.5;
			return (tileX * tileSize, tileZ * tileSize);
		});
		for (int tileIndex = 0; tileIndex < tileOrder.Count; tileIndex++)
		{
			List<int> bucket = tileBuckets[tileOrder[tileIndex]];
			var remaining = new List<int>(bucket);
			while (remaining.Count > 0)
			{
				int bestIndex = 0;
				double bestDistance = double.MaxValue;
				for (int index = 0; index < remaining.Count; index++)
				{
					int vertex = remaining[index];
					int nodeX = vertex % stride;
					int nodeZ = vertex / stride;
					double distance = (nodeX - cursorX) * (nodeX - cursorX) + (nodeZ - cursorZ) * (nodeZ - cursorZ);
					if (distance < bestDistance)
					{
						bestDistance = distance;
						bestIndex = index;
					}
				}

				int chosen = remaining[bestIndex];
				remaining.RemoveAt(bestIndex);
				pending.Add(chosen);
				inQueue[chosen] = true;
				cursorX = chosen % stride;
				cursorZ = chosen / stride;
			}
		}

		int cursorIndex = 0;
		int guard = context.VertexCount * 64 + 100000;
		while (cursorIndex < pending.Count && guard-- > 0)
		{
			if (NeedsHeightFix(context, pending[cursorIndex]))
			{
				int candidateSeed = pending[cursorIndex];
				int candidateX = candidateSeed % stride;
				int candidateZ = candidateSeed / stride;
				string candidateTool = context.TargetHeights[candidateSeed] - context.State.Heights[candidateSeed] > 0f ? "Raise" : "Lower";
				if (context.PatchGuard.WouldContinue(candidateTool, candidateX, candidateZ))
				{
					for (int alternativeIndex = cursorIndex + 1; alternativeIndex < pending.Count; alternativeIndex++)
					{
						int alternativeSeed = pending[alternativeIndex];
						if (!NeedsHeightFix(context, alternativeSeed))
						{
							continue;
						}

						int alternativeX = alternativeSeed % stride;
						int alternativeZ = alternativeSeed / stride;
						string alternativeTool = context.TargetHeights[alternativeSeed] - context.State.Heights[alternativeSeed] > 0f ? "Raise" : "Lower";
						if (!context.PatchGuard.WouldContinue(alternativeTool, alternativeX, alternativeZ))
						{
							pending[cursorIndex] = alternativeSeed;
							pending[alternativeIndex] = candidateSeed;
							break;
						}
					}
				}
			}

			int seed = pending[cursorIndex++];
			inQueue[seed] = false;
			if (!NeedsHeightFix(context, seed))
			{
				continue;
			}

			int seedX = seed % stride;
			int seedZ = seed / stride;
			HeightStrokeDecision decision = ChooseHeightStroke(context, seedX, seedZ);
			TerrainToolCall call = new TerrainToolCall
			{
				Tool = decision.Raise ? "Raise" : "Lower",
				BrushRadius = decision.Radius,
				BrushStrength = ContinuousStrength,
				Square = true,
				Ticks = decision.Ticks,
				CliffSwatchIndex = ChooseCliffSwatch(context, seedX, seedZ, decision.Radius),
				PaintChannel = string.Empty,
				WorldX = (seedX - width * 0.5f) * TerrainToolMath.QuadSize,
				WorldY = context.State.Heights[seed],
				WorldZ = (seedZ - depth * 0.5f) * TerrainToolMath.QuadSize
			};
			TerrainEditDelta delta = TerrainToolSimulator.Apply(context.State, call);
			if (!delta.Changed)
			{
				continue;
			}

			EmitPatch(context, call, delta, "start");
			int minimumNodeX = Math.Clamp((int)MathF.Floor((call.WorldX - decision.Radius) / TerrainToolMath.QuadSize + width * 0.5f), 0, width);
			int maximumNodeX = Math.Clamp((int)MathF.Ceiling((call.WorldX + decision.Radius) / TerrainToolMath.QuadSize + width * 0.5f), 0, width);
			int minimumNodeZ = Math.Clamp((int)MathF.Floor((call.WorldZ - decision.Radius) / TerrainToolMath.QuadSize + depth * 0.5f), 0, depth);
			int maximumNodeZ = Math.Clamp((int)MathF.Ceiling((call.WorldZ + decision.Radius) / TerrainToolMath.QuadSize + depth * 0.5f), 0, depth);
			for (int nodeZ = minimumNodeZ; nodeZ <= maximumNodeZ; nodeZ++)
			{
				int rowBase = nodeZ * stride;
				for (int nodeX = minimumNodeX; nodeX <= maximumNodeX; nodeX++)
				{
					int vertex = rowBase + nodeX;
					if (!NeedsHeightFix(context, vertex) || inQueue[vertex])
					{
						continue;
					}

					inQueue[vertex] = true;
					pending.Add(vertex);
				}
			}
		}

		for (int vertex = 0; vertex < context.VertexCount; vertex++)
		{
			int repairGuard = 512;
			while (NeedsHeightFix(context, vertex) && repairGuard-- > 0)
			{
				int nodeX = vertex % stride;
				int nodeZ = vertex / stride;
				float error = context.TargetHeights[vertex] - context.State.Heights[vertex];
				bool raise = error > 0f;
				float perTick = ContinuousStrength / 60f;
				int ticks = Math.Clamp((int)MathF.Ceiling((MathF.Abs(error) - HeightTolerance) / perTick), 1, context.MaximumTicksPerEvent);
				TerrainToolCall call = new TerrainToolCall
				{
					Tool = raise ? "Raise" : "Lower",
					BrushRadius = 2f,
					BrushStrength = ContinuousStrength,
					Square = true,
					Ticks = ticks,
					CliffSwatchIndex = ChooseCliffSwatch(context, nodeX, nodeZ, 2f),
					PaintChannel = string.Empty,
					WorldX = (nodeX - width * 0.5f) * TerrainToolMath.QuadSize,
					WorldY = context.State.Heights[vertex],
					WorldZ = (nodeZ - depth * 0.5f) * TerrainToolMath.QuadSize
				};
				TerrainEditDelta delta = TerrainToolSimulator.Apply(context.State, call);
				if (!delta.Changed)
				{
					break;
				}

				EmitPatch(context, call, delta, "start");
			}
		}

	}

	private static bool NeedsHeightFix(PlannerContext context, int vertex)
	{
		return MathF.Abs(context.TargetHeights[vertex] - context.State.Heights[vertex]) > HeightTolerance;
	}

	private struct HeightStrokeDecision
	{
		public bool Raise;
		public float Radius;
		public int Ticks;
	}

	private static HeightStrokeDecision ChooseHeightStroke(PlannerContext context, int seedX, int seedZ)
	{
		int width = context.Width;
		int depth = context.Depth;
		int stride = context.Stride;
		int vertex = seedZ * stride + seedX;
		float error = context.TargetHeights[vertex] - context.State.Heights[vertex];
		bool raise = error > 0f;
		float[] radii = { 2f, 4f, 6f, 10f, 16f, 20f };
		float centerWorldX = (seedX - width * 0.5f) * TerrainToolMath.QuadSize;
		float centerWorldZ = (seedZ - depth * 0.5f) * TerrainToolMath.QuadSize;
		float bestCost = float.MaxValue;
		float bestRadius = 2f;
		int bestTicks = 1;
		bool found = false;
		for (int radiusIndex = 0; radiusIndex < radii.Length; radiusIndex++)
		{
			float radius = radii[radiusIndex];
			int minimumNodeX = Math.Clamp((int)MathF.Floor((centerWorldX - radius) / TerrainToolMath.QuadSize + width * 0.5f), 0, width);
			int maximumNodeX = Math.Clamp((int)MathF.Ceiling((centerWorldX + radius) / TerrainToolMath.QuadSize + width * 0.5f), 0, width);
			int minimumNodeZ = Math.Clamp((int)MathF.Floor((centerWorldZ - radius) / TerrainToolMath.QuadSize + depth * 0.5f), 0, depth);
			int maximumNodeZ = Math.Clamp((int)MathF.Ceiling((centerWorldZ + radius) / TerrainToolMath.QuadSize + depth * 0.5f), 0, depth);
			float costBefore = 0f;
			int affectedCount = 0;
			for (int nodeZ = minimumNodeZ; nodeZ <= maximumNodeZ; nodeZ++)
			{
				for (int nodeX = minimumNodeX; nodeX <= maximumNodeX; nodeX++)
				{
					float distance = TerrainToolMath.BrushDistance(nodeX, nodeZ, centerWorldX, centerWorldZ, width, depth, TerrainToolMath.QuadSize, true);
					if (distance > radius)
					{
						continue;
					}

					float falloff = TerrainToolMath.ContinuousFalloff(distance, radius);
					if (falloff <= 0.0001f)
					{
						continue;
					}

					affectedCount++;
					int nodeVertex = nodeZ * stride + nodeX;
					float nodeError = context.TargetHeights[nodeVertex] - context.State.Heights[nodeVertex];
					costBefore += StrokeErrorEnergy(nodeError);
				}
			}

			if (affectedCount == 0)
			{
				continue;
			}

			for (int ticks = 1; ticks <= context.MaximumTicksPerEvent; ticks++)
			{
				float costAfter = 0f;
				for (int nodeZ = minimumNodeZ; nodeZ <= maximumNodeZ; nodeZ++)
				{
					for (int nodeX = minimumNodeX; nodeX <= maximumNodeX; nodeX++)
					{
						float distance = TerrainToolMath.BrushDistance(nodeX, nodeZ, centerWorldX, centerWorldZ, width, depth, TerrainToolMath.QuadSize, true);
						if (distance > radius)
						{
							continue;
						}

						float falloff = TerrainToolMath.ContinuousFalloff(distance, radius);
						if (falloff <= 0.0001f)
						{
							continue;
						}

						int nodeVertex = nodeZ * stride + nodeX;
						float oldHeight = context.State.Heights[nodeVertex];
						float delta = continuousStrengthPerTick(ticks, falloff, raise);
						float newHeight = Math.Clamp(oldHeight + delta, TerrainToolMath.MinimumHeight, TerrainToolMath.MaximumHeight);
						costAfter += StrokeErrorEnergy(context.TargetHeights[nodeVertex] - newHeight);
					}
				}

				if (costAfter >= costBefore - 0.000001f)
				{
					continue;
				}

				bool better = !found || costAfter < bestCost - 0.000001f || (MathF.Abs(costAfter - bestCost) <= 0.000001f && (radius < bestRadius || (radius == bestRadius && ticks < bestTicks)));
				if (better)
				{
					found = true;
					bestCost = costAfter;
					bestRadius = radius;
					bestTicks = ticks;
				}
			}
		}

		if (!found)
		{
			float perTick = ContinuousStrength / 60f;
			int fallbackTicks = Math.Clamp((int)MathF.Ceiling((MathF.Abs(error) - HeightTolerance * 0.5f) / perTick), 1, context.MaximumTicksPerEvent);
			return new HeightStrokeDecision
			{
				Raise = raise,
				Radius = 2f,
				Ticks = fallbackTicks
			};
		}

		return new HeightStrokeDecision
		{
			Raise = raise,
			Radius = bestRadius,
			Ticks = bestTicks
		};
	}

	private static float continuousStrengthPerTick(int ticks, float falloff, bool raise)
	{
		float value = ContinuousStrength * falloff * (ticks / 60f);
		return raise ? value : -value;
	}

	private static float StrokeErrorEnergy(float error)
	{
		float absolute = MathF.Abs(error);
		if (absolute > HeightTolerance)
		{
			float excess = absolute - HeightTolerance;
			return excess * excess * 4f + excess;
		}

		return absolute * absolute * 0.0001f;
	}

	private static int ChooseCliffSwatch(PlannerContext context, int nodeX, int nodeZ, float radius)
	{
		int width = context.Width;
		int depth = context.Depth;
		int stride = context.Stride;
		int extraCells = (int)MathF.Ceiling(radius / TerrainToolMath.QuadSize) + 2;
		int minimumX = Math.Max(0, nodeX - extraCells);
		int maximumX = Math.Min(width, nodeX + extraCells);
		int minimumZ = Math.Max(0, nodeZ - extraCells);
		int maximumZ = Math.Min(depth, nodeZ + extraCells);
		var counts = new Dictionary<int, int>();
		int bestSwatch = context.DefaultCliff;
		int bestCount = 0;
		for (int currentZ = minimumZ; currentZ <= maximumZ; currentZ++)
		{
			int rowBase = currentZ * stride;
			for (int currentX = minimumX; currentX <= maximumX; currentX++)
			{
				int vertex = rowBase + currentX;
				if (!context.CliffVisible[vertex])
				{
					continue;
				}

				int swatch = context.TargetCliff[vertex];
				counts.TryGetValue(swatch, out int count);
				count++;
				counts[swatch] = count;
				if (count > bestCount || (count == bestCount && swatch < bestSwatch))
				{
					bestCount = count;
					bestSwatch = swatch;
				}
			}
		}

		return bestSwatch;
	}
}
