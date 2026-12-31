using System;
using System.Collections.Generic;
using Realm.Shared.Terrain;

namespace Realm.MapGeneration;

public static partial class TerrainTutorialRegionPlanner
{
	private const int TextureTileCells = 64;
	private const int GroundFloodThreshold = 16;
	private const int CliffFloodThreshold = 8;
	private const float GroundPaintMatchTarget = 0.98f;
	private const float CliffPaintMatchTarget = 0.99f;

	private class PaintBlockPlan
	{
		public int CenterX;
		public int CenterZ;
		public int RadiusCells;
		public int Swatch;
	}

	private class FloodComponentPlan
	{
		public int SeedX;
		public int SeedZ;
		public int Swatch;
		public double CenterX;
		public double CenterZ;
	}

	private static void BuildTextures(PlannerContext context)
	{
		RunTextureFloodFills(context, cliff: false);
		RunTextureFloodFills(context, cliff: true);
		BuildTextureBlocks(context, cliff: false);
		BuildTextureBlocks(context, cliff: true);
	}

	private static void RunTextureFloodFills(PlannerContext context, bool cliff)
	{
		int width = context.Width;
		int depth = context.Depth;
		int stride = context.Stride;
		int vertexCount = context.VertexCount;
		int[] target = cliff ? context.TargetCliff : context.TargetGround;
		int[] materials = cliff ? context.State.CliffMaterials : context.State.GroundMaterials;
		bool[] visible = cliff ? context.CliffVisible : Array.Empty<bool>();
		bool[] groundVisibility = context.GroundVisible;
		int threshold = cliff ? CliffFloodThreshold : GroundFloodThreshold;
		for (int pass = 0; pass < 16; pass++)
		{
			int[] componentIds = new int[vertexCount];
			Array.Fill(componentIds, -1);
			int[] queue = new int[vertexCount];
			var plans = new List<FloodComponentPlan>();
			int componentId = 0;
			for (int start = 0; start < vertexCount; start++)
			{
				if (componentIds[start] >= 0)
				{
					continue;
				}

				int material = materials[start];
				int firstTarget = int.MinValue;
				bool uniform = true;
				int mismatched = 0;
				bool visibleMismatched = false;
				int seed = -1;
				double sumX = 0.0;
				double sumZ = 0.0;
				int visitedCount = 0;
				int head = 0;
				int tail = 0;
				queue[tail++] = start;
				componentIds[start] = componentId;
				while (head < tail)
				{
					int vertex = queue[head++];
					int nodeX = vertex % stride;
					int nodeZ = vertex / stride;
					bool required = !cliff || visible[vertex];
					if (required)
					{
						int targetSwatch = target[vertex];
						if (firstTarget == int.MinValue)
						{
							firstTarget = targetSwatch;
						}
						else if (targetSwatch != firstTarget)
						{
							uniform = false;
						}

						if (materials[vertex] != targetSwatch)
						{
							mismatched++;
							if (!cliff && groundVisibility[vertex])
							{
								visibleMismatched = true;
							}

							if (seed < 0)
							{
								seed = vertex;
							}
						}

						sumX += nodeX;
						sumZ += nodeZ;
						visitedCount++;
					}

					for (int direction = 0; direction < 4; direction++)
					{
						int nextX = nodeX + (direction == 0 ? -1 : direction == 1 ? 1 : 0);
						int nextZ = nodeZ + (direction == 0 || direction == 1 ? 0 : direction == 2 ? -1 : 1);
						if (nextX < 0 || nextX > width || nextZ < 0 || nextZ > depth)
						{
							continue;
						}

						int next = nextZ * stride + nextX;
						if (componentIds[next] >= 0 || materials[next] != material)
						{
							continue;
						}

						if (!cliff && MathF.Abs(context.State.Heights[next] - context.State.Heights[vertex]) >= 1f)
						{
							continue;
						}

						componentIds[next] = componentId;
						queue[tail++] = next;
					}
				}

				if (uniform && firstTarget != int.MinValue && mismatched >= threshold && seed >= 0 && (cliff || visibleMismatched))
				{
					plans.Add(new FloodComponentPlan
					{
						SeedX = seed % stride,
						SeedZ = seed / stride,
						Swatch = firstTarget,
						CenterX = visitedCount > 0 ? sumX / visitedCount : start % stride,
						CenterZ = visitedCount > 0 ? sumZ / visitedCount : start / stride
					});
				}

				componentId++;
			}

			if (plans.Count == 0)
			{
				break;
			}

			var remaining = new List<FloodComponentPlan>(plans);
			double cursorX = width * 0.5;
			double cursorZ = depth * 0.5;
			int emitted = 0;
			while (remaining.Count > 0)
			{
				int bestIndex = 0;
				double bestDistance = double.MaxValue;
				for (int index = 0; index < remaining.Count; index++)
				{
					double deltaX = remaining[index].CenterX - cursorX;
					double deltaZ = remaining[index].CenterZ - cursorZ;
					double distance = deltaX * deltaX + deltaZ * deltaZ;
					if (distance < bestDistance)
					{
						bestDistance = distance;
						bestIndex = index;
					}
				}

				FloodComponentPlan plan = remaining[bestIndex];
				remaining.RemoveAt(bestIndex);
				cursorX = plan.CenterX;
				cursorZ = plan.CenterZ;
				TerrainToolCall call = new TerrainToolCall
				{
					Tool = "FloodFill",
					BrushRadius = 1f,
					BrushStrength = 10f,
					Square = true,
					PaintChannel = cliff ? "Cliff" : "Ground",
					GroundSwatchIndex = cliff ? context.DefaultGround : plan.Swatch,
					CliffSwatchIndex = cliff ? plan.Swatch : context.DefaultCliff,
					WorldX = (plan.SeedX - width * 0.5f) * TerrainToolMath.QuadSize,
					WorldY = 0f,
					WorldZ = (plan.SeedZ - depth * 0.5f) * TerrainToolMath.QuadSize
				};
				call.WorldY = TerrainToolSimulator.SampleHeightAtWorld(context.State, call.WorldX, call.WorldZ);
				TerrainEditDelta delta = TerrainToolSimulator.Apply(context.State, call);
				if (!delta.Changed)
				{
					continue;
				}

				EmitPatch(context, call, delta);
				emitted++;
			}

			if (emitted == 0)
			{
				break;
			}
		}
	}

	private static void BuildTextureBlocks(PlannerContext context, bool cliff)
	{
		int width = context.Width;
		int depth = context.Depth;
		int stride = context.Stride;
		int vertexCount = context.VertexCount;
		int[] target = cliff ? context.TargetCliff : context.TargetGround;
		int[] materials = cliff ? context.State.CliffMaterials : context.State.GroundMaterials;
		bool[] visible = cliff ? context.CliffVisible : Array.Empty<bool>();
		bool[] groundVisibility = context.GroundVisible;
		int prefixStride = width + 2;
		var swatches = new List<int>();
		var badPrefixes = new Dictionary<int, int[]>();
		for (int vertex = 0; vertex < vertexCount; vertex++)
		{
			bool required = !cliff || visible[vertex];
			if (!required)
			{
				continue;
			}

			if (!swatches.Contains(target[vertex]))
			{
				swatches.Add(target[vertex]);
			}
		}

		swatches.Sort();
		for (int swatchIndex = 0; swatchIndex < swatches.Count; swatchIndex++)
		{
			int swatch = swatches[swatchIndex];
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
					bool required = !cliff || visible[vertex];
					if (required && target[vertex] != swatch)
					{
						rowSum++;
					}

					prefix[row + nodeX + 1] = prefix[previousRow + nodeX + 1] + rowSum;
				}
			}

			badPrefixes[swatch] = prefix;
		}

		var satisfied = new bool[vertexCount];
		var seeds = new List<int>();
		int requiredCount = 0;
		int matchedCount = 0;
		for (int vertex = 0; vertex < vertexCount; vertex++)
		{
			bool required = !cliff || visible[vertex];
			if (!required)
			{
				satisfied[vertex] = true;
				continue;
			}

			requiredCount++;
			if (materials[vertex] == target[vertex])
			{
				satisfied[vertex] = true;
				matchedCount++;
			}
			else
			{
				seeds.Add(vertex);
			}
		}

		float matchTarget = cliff ? CliffPaintMatchTarget : GroundPaintMatchTarget;
		int[] unsatisfiedPrefix = BuildVertexPrefix(satisfied, width, depth);
		int[] visibleUnsatisfiedPrefix = cliff ? Array.Empty<int>() : BuildVisibleVertexPrefix(satisfied, groundVisibility, width, depth, stride);
		var blocks = new List<PaintBlockPlan>();
		for (int seedIndex = 0; seedIndex < seeds.Count; seedIndex++)
		{
			if (matchedCount >= (int)MathF.Ceiling(requiredCount * matchTarget))
			{
				break;
			}

			int vertex = seeds[seedIndex];
			if (satisfied[vertex])
			{
				continue;
			}

			int seedX = vertex % stride;
			int seedZ = vertex / stride;
			int swatch = target[vertex];
			int[] badPrefix = badPrefixes[swatch];
			int bestGain = 0;
			int bestRadiusCells = 0;
			int bestCenterX = seedX;
			int bestCenterZ = seedZ;
			for (int radiusCells = 10; radiusCells >= 0; radiusCells--)
			{
				int side = radiusCells * 2 + 1;
				if (side * side < bestGain)
				{
					break;
				}

				for (int placementX = 0; placementX < 3; placementX++)
				{
					int rawCenterX = placementX == 0 ? seedX - radiusCells : placementX == 1 ? seedX : seedX + radiusCells;
					int centerX = Math.Clamp(rawCenterX, 0, width);
					int minimumX = Math.Max(0, centerX - radiusCells);
					int maximumX = Math.Min(width, centerX + radiusCells);
					if (seedX < minimumX || seedX > maximumX)
					{
						continue;
					}

					for (int placementZ = 0; placementZ < 3; placementZ++)
					{
						int rawCenterZ = placementZ == 0 ? seedZ - radiusCells : placementZ == 1 ? seedZ : seedZ + radiusCells;
						int centerZ = Math.Clamp(rawCenterZ, 0, depth);
						int minimumZ = Math.Max(0, centerZ - radiusCells);
						int maximumZ = Math.Min(depth, centerZ + radiusCells);
						if (seedZ < minimumZ || seedZ > maximumZ)
						{
							continue;
						}

						if (QueryVertexRect(badPrefix, prefixStride, minimumX, minimumZ, maximumX, maximumZ) != 0)
						{
							continue;
						}

						int gain = QueryVertexRect(unsatisfiedPrefix, prefixStride, minimumX, minimumZ, maximumX, maximumZ);
						if (gain <= 0)
						{
							continue;
						}

						bool better = gain > bestGain
							|| (gain == bestGain && radiusCells > bestRadiusCells)
							|| (gain == bestGain && radiusCells == bestRadiusCells && (centerZ < bestCenterZ || (centerZ == bestCenterZ && centerX < bestCenterX)));
						if (!better)
						{
							continue;
						}

						bestGain = gain;
						bestRadiusCells = radiusCells;
						bestCenterX = centerX;
						bestCenterZ = centerZ;
					}
				}
			}

			if (bestGain <= 0)
			{
				continue;
			}

			int nodeMinimumX = Math.Max(0, bestCenterX - bestRadiusCells);
			int nodeMaximumX = Math.Min(width, bestCenterX + bestRadiusCells);
			int nodeMinimumZ = Math.Max(0, bestCenterZ - bestRadiusCells);
			int nodeMaximumZ = Math.Min(depth, bestCenterZ + bestRadiusCells);
			bool changesVisible = cliff || QueryVertexRect(visibleUnsatisfiedPrefix, prefixStride, nodeMinimumX, nodeMinimumZ, nodeMaximumX, nodeMaximumZ) != 0;
			if (changesVisible)
			{
				blocks.Add(new PaintBlockPlan
				{
					CenterX = bestCenterX,
					CenterZ = bestCenterZ,
					RadiusCells = bestRadiusCells,
					Swatch = swatch
				});
			}

			for (int nodeZ = nodeMinimumZ; nodeZ <= nodeMaximumZ; nodeZ++)
			{
				int rowBase = nodeZ * stride;
				for (int nodeX = nodeMinimumX; nodeX <= nodeMaximumX; nodeX++)
				{
					int nodeVertex = rowBase + nodeX;
					if ((!cliff || visible[nodeVertex]) && !satisfied[nodeVertex])
					{
						satisfied[nodeVertex] = true;
						if (changesVisible)
						{
							matchedCount++;
						}
					}
				}
			}

			unsatisfiedPrefix = BuildVertexPrefix(satisfied, width, depth);
			if (!cliff)
			{
				visibleUnsatisfiedPrefix = BuildVisibleVertexPrefix(satisfied, groundVisibility, width, depth, stride);
			}
		}

		EmitPaintBlocks(context, blocks, cliff);
	}

	private static int[] BuildVisibleVertexPrefix(bool[] satisfied, bool[] visibility, int width, int depth, int stride)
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
				if (visibility[vertex] && !satisfied[vertex])
				{
					rowSum++;
				}

				prefix[row + nodeX + 1] = prefix[previousRow + nodeX + 1] + rowSum;
			}
		}

		return prefix;
	}

	private static void EmitPaintBlocks(PlannerContext context, List<PaintBlockPlan> blocks, bool cliff)
	{
		if (blocks.Count == 0)
		{
			return;
		}

		int width = context.Width;
		int depth = context.Depth;
		var tileGroups = new Dictionary<long, List<PaintBlockPlan>>();
		for (int index = 0; index < blocks.Count; index++)
		{
			PaintBlockPlan plan = blocks[index];
			long tileKey = ((long)(plan.CenterX / TextureTileCells) << 32) | (uint)(plan.CenterZ / TextureTileCells);
			if (!tileGroups.TryGetValue(tileKey, out List<PaintBlockPlan>? list))
			{
				list = new List<PaintBlockPlan>();
				tileGroups.Add(tileKey, list);
			}

			list.Add(plan);
		}

		var remainingTiles = new List<long>(tileGroups.Keys);
		double cursorX = width * 0.5;
		double cursorZ = depth * 0.5;
		while (remainingTiles.Count > 0)
		{
			int bestTileIndex = 0;
			double bestTileDistance = double.MaxValue;
			for (int tileIndex = 0; tileIndex < remainingTiles.Count; tileIndex++)
			{
				long key = remainingTiles[tileIndex];
				double centerX = ((key >> 32) + 0.5) * TextureTileCells;
				double centerZ = ((uint)key + 0.5) * TextureTileCells;
				double deltaX = centerX - cursorX;
				double deltaZ = centerZ - cursorZ;
				double distance = deltaX * deltaX + deltaZ * deltaZ;
				if (distance < bestTileDistance)
				{
					bestTileDistance = distance;
					bestTileIndex = tileIndex;
				}
			}

			long selectedTile = remainingTiles[bestTileIndex];
			remainingTiles.RemoveAt(bestTileIndex);
			List<PaintBlockPlan> tileBlocks = tileGroups[selectedTile];
			var configGroups = new Dictionary<int, List<PaintBlockPlan>>();
			for (int index = 0; index < tileBlocks.Count; index++)
			{
				PaintBlockPlan plan = tileBlocks[index];
				int configKey = (plan.Swatch << 8) | plan.RadiusCells;
				if (!configGroups.TryGetValue(configKey, out List<PaintBlockPlan>? group))
				{
					group = new List<PaintBlockPlan>();
					configGroups.Add(configKey, group);
				}

				group.Add(plan);
			}

			var remainingGroups = new List<List<PaintBlockPlan>>(configGroups.Values);
			while (remainingGroups.Count > 0)
			{
				int bestGroupIndex = 0;
				double bestGroupDistance = double.MaxValue;
				for (int groupIndex = 0; groupIndex < remainingGroups.Count; groupIndex++)
				{
					List<PaintBlockPlan> group = remainingGroups[groupIndex];
					double centerX = 0.0;
					double centerZ = 0.0;
					for (int index = 0; index < group.Count; index++)
					{
						centerX += group[index].CenterX;
						centerZ += group[index].CenterZ;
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

				List<PaintBlockPlan> groupPlans = remainingGroups[bestGroupIndex];
				remainingGroups.RemoveAt(bestGroupIndex);
				var remainingPlans = new List<PaintBlockPlan>(groupPlans);
				while (remainingPlans.Count > 0)
				{
					int bestPlanIndex = 0;
					double bestPlanDistance = double.MaxValue;
					for (int planIndex = 0; planIndex < remainingPlans.Count; planIndex++)
					{
						double deltaX = remainingPlans[planIndex].CenterX - cursorX;
						double deltaZ = remainingPlans[planIndex].CenterZ - cursorZ;
						double distance = deltaX * deltaX + deltaZ * deltaZ;
						if (distance < bestPlanDistance)
						{
							bestPlanDistance = distance;
							bestPlanIndex = planIndex;
						}
					}

					int chosenPlanIndex = bestPlanIndex;
					if (context.PatchGuard.WouldContinue("PaintTexture", remainingPlans[chosenPlanIndex].CenterX, remainingPlans[chosenPlanIndex].CenterZ))
					{
						for (int candidateIndex = 0; candidateIndex < remainingPlans.Count; candidateIndex++)
						{
							if (candidateIndex != chosenPlanIndex && !context.PatchGuard.WouldContinue("PaintTexture", remainingPlans[candidateIndex].CenterX, remainingPlans[candidateIndex].CenterZ))
							{
								chosenPlanIndex = candidateIndex;
								break;
							}
						}
					}

					PaintBlockPlan plan = remainingPlans[chosenPlanIndex];
					remainingPlans.RemoveAt(chosenPlanIndex);
					EmitPaintBlock(context, plan, cliff);
					cursorX = plan.CenterX;
					cursorZ = plan.CenterZ;
				}
			}
		}
	}

	private static void EmitPaintBlock(PlannerContext context, PaintBlockPlan plan, bool cliff)
	{
		float radius = plan.RadiusCells == 0 ? 0.5f : plan.RadiusCells * TerrainToolMath.QuadSize;
		float worldX = (plan.CenterX - context.Width * 0.5f) * TerrainToolMath.QuadSize;
		float worldZ = (plan.CenterZ - context.Depth * 0.5f) * TerrainToolMath.QuadSize;
		int[] materials = cliff ? context.State.CliffMaterials : context.State.GroundMaterials;
		bool[] visibility = cliff ? context.CliffVisible : context.GroundVisible;
		bool changesVisible = false;
		TerrainToolMath.GetPaintBlockRange(worldX, worldZ, radius, context.Width, context.Depth, TerrainToolMath.QuadSize, out int minimumX, out int minimumZ, out int maximumX, out int maximumZ);
		for (int nodeZ = minimumZ; nodeZ <= maximumZ && !changesVisible; nodeZ++)
		{
			int rowBase = nodeZ * context.Stride;
			for (int nodeX = minimumX; nodeX <= maximumX; nodeX++)
			{
				if (!TerrainToolMath.IsPaintPointInBrush(nodeX, nodeZ, worldX, worldZ, context.Width, context.Depth, TerrainToolMath.QuadSize, radius, true))
				{
					continue;
				}

				int vertex = rowBase + nodeX;
				if (visibility[vertex] && materials[vertex] != plan.Swatch)
				{
					changesVisible = true;
					break;
				}
			}
		}

		if (!changesVisible)
		{
			return;
		}

		TerrainToolCall call = new TerrainToolCall
		{
			Tool = "PaintTexture",
			BrushRadius = radius,
			BrushStrength = 10f,
			Square = true,
			PaintChannel = cliff ? "Cliff" : "Ground",
			GroundSwatchIndex = cliff ? context.DefaultGround : plan.Swatch,
			CliffSwatchIndex = cliff ? plan.Swatch : context.DefaultCliff,
			WorldX = worldX,
			WorldY = 0f,
			WorldZ = worldZ
		};
		call.WorldY = TerrainToolSimulator.SampleHeightAtWorld(context.State, call.WorldX, call.WorldZ);
		TerrainEditDelta delta = TerrainToolSimulator.Apply(context.State, call);
		if (!delta.Changed)
		{
			return;
		}

		EmitPatch(context, call, delta);
	}
}
