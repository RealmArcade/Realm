using System;
using System.Collections.Generic;
using Realm.Shared.Terrain;

namespace Realm.MapGeneration;

public static partial class TerrainTutorialRegionPlanner
{
	private const float WaterFieldMatchTolerance = 0.055f;
	private const float BlankPathingFloat = 44f;

	private class PathingFloodCandidate
	{
		public int SeedCell;
		public int Mask;
		public bool Add;
		public int FixedCount;
	}

	private static void BuildWater(PlannerContext context)
	{
		int width = context.Width;
		int depth = context.Depth;
		int cellCount = context.CellCount;
		bool hasTargetWater = false;
		for (int index = 0; index < cellCount; index++)
		{
			if (context.TargetWaterModes[index] > 0)
			{
				hasTargetWater = true;
				break;
			}
		}

		if (!hasTargetWater)
		{
			return;
		}

		TerrainWaterSample[] samples = TerrainToolSimulator.BuildWaterSamples(context.State);
		var tried = new bool[cellCount];
		var waterSeeds = new List<int>();
		for (int index = 0; index < cellCount; index++)
		{
			if (context.TargetWaterModes[index] > 0)
			{
				waterSeeds.Add(index);
			}
		}

		waterSeeds = OrderCellsNearest(waterSeeds, width, depth, width * 0.5, depth * 0.5);
		int accepted = 0;
		for (int seedOrder = 0; seedOrder < waterSeeds.Count && accepted < cellCount; seedOrder++)
		{
			int seedIndex = waterSeeds[seedOrder];
			if (tried[seedIndex] || IsWaterCellMatched(context, seedIndex))
			{
				continue;
			}

			int seedX = seedIndex % width;
			int seedZ = seedIndex / width;
			byte profile = context.TargetWaterProfiles.Length > seedIndex ? context.TargetWaterProfiles[seedIndex] : (byte)0;
			int targetTier = GetWaterTargetTier(context, seedX, seedZ);
			float targetEffectiveField = GetEffectiveTargetWaterField(context, seedIndex);
			float targetSurface = targetTier * TerrainToolMath.TierHeight + targetEffectiveField;
			TerrainWaterSample seedSample = samples[seedIndex];
			if (seedSample.CenterHeight >= targetSurface + 0.049f || seedSample.MacroTier * TerrainToolMath.TierHeight >= targetSurface + 0.049f)
			{
				tried[seedIndex] = true;
				continue;
			}

			float clickY = context.State.HeightAtCell(seedX, seedZ);
			TerrainWaterPreview? preview = TerrainToolSimulator.PreviewWaterClick(context.State, samples, seedX, seedZ, profile, targetSurface, clickY);
			if (preview == null || preview.FilledCells.Count == 0)
			{
				tried[seedIndex] = true;
				continue;
			}

			int deltaMatches = 0;
			for (int index = 0; index < preview.FilledCells.Count; index++)
			{
				int cellIndex = preview.FilledCells[index];
				bool matchedBefore = IsWaterCellMatched(context, cellIndex);
				bool targetWater = context.TargetWaterModes[cellIndex] > 0;
				float cellField = MathF.Max(TerrainToolMath.MinimumWaterDelta, preview.SurfaceLevel - samples[cellIndex].MacroTier * TerrainToolMath.TierHeight);
				bool matchedAfter = targetWater && MathF.Abs(cellField - GetEffectiveTargetWaterField(context, cellIndex)) <= WaterFieldMatchTolerance;
				deltaMatches += (matchedAfter ? 1 : 0) - (matchedBefore ? 1 : 0);
			}

			if (deltaMatches <= 0)
			{
				int seedFieldKey = (int)MathF.Round(targetEffectiveField * 100f);
				for (int index = 0; index < preview.FilledCells.Count; index++)
				{
					int cellIndex = preview.FilledCells[index];
					if (context.TargetWaterModes[cellIndex] == 0)
					{
						continue;
					}

					int cellFieldKey = (int)MathF.Round(GetEffectiveTargetWaterField(context, cellIndex) * 100f);
					if (Math.Abs(cellFieldKey - seedFieldKey) <= 1)
					{
						tried[cellIndex] = true;
					}
				}

				tried[seedIndex] = true;
				continue;
			}

			TerrainToolCall call = new TerrainToolCall
			{
				Tool = "Water",
				BrushRadius = 2f,
				BrushStrength = 10f,
				Square = true,
				WaterProfileIndex = profile,
				WaterHeight = preview.WaterHeight,
				PaintChannel = string.Empty,
				WorldX = preview.WorldX,
				WorldY = preview.ClickY,
				WorldZ = preview.WorldZ
			};
			TerrainEditDelta delta = TerrainToolSimulator.Apply(context.State, call);
			if (!delta.Changed)
			{
				tried[seedIndex] = true;
				continue;
			}

			EmitPatch(context, call, delta);
			accepted++;
		}
	}

	private static int GetWaterTargetTier(PlannerContext context, int cellX, int cellZ)
	{
		int stride = context.Stride;
		int vertex = cellZ * stride + cellX;
		float center = Math.Clamp((context.TargetHeights[vertex] + context.TargetHeights[vertex + 1] + context.TargetHeights[vertex + stride + 1] + context.TargetHeights[vertex + stride]) * 0.25f, TerrainToolMath.MinimumHeight, TerrainToolMath.MaximumHeight);
		return Math.Clamp((int)MathF.Round(center / TerrainToolMath.TierHeight), -16, 16);
	}

	private static float GetEffectiveTargetWaterField(PlannerContext context, int cellIndex)
	{
		float field = context.TargetWaterFields.Length > cellIndex ? context.TargetWaterFields[cellIndex] : 0f;
		return field > 0.001f ? field : TerrainToolMath.MinimumWaterDelta;
	}

	private static bool IsWaterCellMatched(PlannerContext context, int cellIndex)
	{
		bool targetWater = context.TargetWaterModes.Length > cellIndex && context.TargetWaterModes[cellIndex] > 0;
		bool currentWater = context.State.WaterModes[cellIndex] > 0;
		if (targetWater != currentWater)
		{
			return false;
		}

		if (!targetWater)
		{
			return true;
		}

		return MathF.Abs(context.State.WaterFields[cellIndex] - GetEffectiveTargetWaterField(context, cellIndex)) <= WaterFieldMatchTolerance;
	}

	private static void BuildProps(PlannerContext context)
	{
		if (context.Target.Props.Count == 0)
		{
			return;
		}

		var remaining = new List<MapPlacedProp>(context.Target.Props);
		double cursorX = 0.0;
		double cursorZ = 0.0;
		while (remaining.Count > 0)
		{
			int bestIndex = 0;
			double bestDistance = double.MaxValue;
			for (int index = 0; index < remaining.Count; index++)
			{
				MapPlacedProp prop = remaining[index];
				double deltaX = prop.X - cursorX;
				double deltaZ = prop.Z - cursorZ;
				double distance = deltaX * deltaX + deltaZ * deltaZ;
				if (distance < bestDistance)
				{
					bestDistance = distance;
					bestIndex = index;
				}
			}

			MapPlacedProp chosen = remaining[bestIndex];
			remaining.RemoveAt(bestIndex);
			var placement = new TerrainTutorialPropPlacement
			{
				TemplateId = chosen.TemplateId,
				X = chosen.X,
				Y = chosen.Y,
				Z = chosen.Z,
				RotationY = chosen.RotationY,
				Scale = chosen.Scale
			};
			context.Timeline.EmitProp(placement);
			cursorX = chosen.X;
			cursorZ = chosen.Z;
		}
	}

	private static void BuildPathing(PlannerContext context)
	{
		int width = context.Width;
		int depth = context.Depth;
		int stride = context.Stride;
		int cellCount = context.CellCount;
		bool anyMismatch = false;
		for (int cell = 0; cell < cellCount; cell++)
		{
			if (context.State.PathingCodes[cell] != context.TargetPathing[cell])
			{
				anyMismatch = true;
				break;
			}
		}

		if (!anyMismatch)
		{
			return;
		}

		for (int iteration = 0; iteration < 64; iteration++)
		{
			PathingFloodCandidate? best = FindBestPathingFlood(context, width, depth, stride, cellCount);
			if (best == null)
			{
				break;
			}

			int seedX = best.SeedCell % width;
			int seedZ = best.SeedCell / width;
			TerrainToolCall call = new TerrainToolCall
			{
				Tool = "FloodFillPathing",
				BrushRadius = 2f,
				BrushStrength = 10f,
				Square = true,
				PathingMask = best.Mask,
				PathingAdd = best.Add,
				WorldX = (seedX + 0.5f - width * 0.5f) * TerrainToolMath.QuadSize,
				WorldY = context.State.HeightAtCell(seedX, seedZ),
				WorldZ = (seedZ + 0.5f - depth * 0.5f) * TerrainToolMath.QuadSize
			};
			TerrainEditDelta delta = TerrainToolSimulator.Apply(context.State, call);
			if (!delta.Changed)
			{
				break;
			}

			EmitPatch(context, call, delta, string.Empty, MapPseudoToolCatalog.PathingFloodStamp);
		}
	}

	private static PathingFloodCandidate? FindBestPathingFlood(PlannerContext context, int width, int depth, int stride, int cellCount)
	{
		PathingFloodCandidate? best = null;
		var visitedSeeds = new bool[cellCount];
		var geometryQueue = new Queue<int>();
		var floodQueue = new Queue<int>();
		var component = new List<int>();
		var reachable = new List<int>();
		var reachableVisited = new bool[cellCount];
		for (int seed = 0; seed < cellCount; seed++)
		{
			if (visitedSeeds[seed] || context.State.PathingCodes[seed] == context.TargetPathing[seed])
			{
				continue;
			}

			int seedX = seed % width;
			int seedZ = seed / width;
			int seedVertex = seedZ * stride + seedX;
			int dominantGround = context.State.GroundMaterials[seedVertex];
			byte seedWater = context.State.WaterModes[seed];
			float seedHeight = context.State.HeightAtCell(seedX, seedZ);
			component.Clear();
			geometryQueue.Clear();
			visitedSeeds[seed] = true;
			geometryQueue.Enqueue(seed);
			while (geometryQueue.Count > 0)
			{
				int cell = geometryQueue.Dequeue();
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
					if (visitedSeeds[next] || context.State.GroundMaterials[nextZ * stride + nextX] != dominantGround || context.State.WaterModes[next] != seedWater)
					{
						continue;
					}

					if (MathF.Abs(context.State.HeightAtCell(nextX, nextZ) - seedHeight) >= TerrainToolMath.TierHeight)
					{
						continue;
					}

					visitedSeeds[next] = true;
					geometryQueue.Enqueue(next);
				}
			}

			int currentAtSeed = context.State.PathingCodes[seed];
			int targetAtSeed = context.TargetPathing[seed];
			int addMask = targetAtSeed & ~currentAtSeed;
			int removeMask = currentAtSeed & ~targetAtSeed;
			if (addMask != 0)
			{
				int corrected = EvaluatePathingFloodReachable(context, width, depth, seed, seedX, seedZ, dominantGround, seedWater, seedHeight, addMask, add: true, reachable, reachableVisited, floodQueue);
				if (corrected >= 8 && (best == null || corrected > best.FixedCount))
				{
					best = new PathingFloodCandidate { SeedCell = seed, Mask = addMask, Add = true, FixedCount = corrected };
				}
			}

			if (removeMask != 0)
			{
				int corrected = EvaluatePathingFloodReachable(context, width, depth, seed, seedX, seedZ, dominantGround, seedWater, seedHeight, removeMask, add: false, reachable, reachableVisited, floodQueue);
				if (corrected >= 8 && (best == null || corrected > best.FixedCount))
				{
					best = new PathingFloodCandidate { SeedCell = seed, Mask = removeMask, Add = false, FixedCount = corrected };
				}
			}
		}

		return best;
	}

	private static int EvaluatePathingFloodReachable(
		PlannerContext context,
		int width,
		int depth,
		int seed,
		int seedX,
		int seedZ,
		int dominantGround,
		byte seedWater,
		float seedHeight,
		int mask,
		bool add,
		List<int> reachable,
		bool[] reachableVisited,
		Queue<int> floodQueue)
	{
		reachable.Clear();
		floodQueue.Clear();
		int before = context.State.PathingCodes[seed];
		bool startQualifies = add ? (before & mask) != mask : (before & mask) != 0;
		if (!startQualifies)
		{
			return 0;
		}

		floodQueue.Enqueue(seed);
		reachableVisited[seed] = true;
		while (floodQueue.Count > 0)
		{
			int cell = floodQueue.Dequeue();
			reachable.Add(cell);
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
				if (reachableVisited[next])
				{
					continue;
				}

				if (context.State.GroundMaterials[nextZ * context.Stride + nextX] != dominantGround || context.State.WaterModes[next] != seedWater)
				{
					continue;
				}

				if (MathF.Abs(context.State.HeightAtCell(nextX, nextZ) - seedHeight) >= TerrainToolMath.TierHeight)
				{
					continue;
				}

				reachableVisited[next] = true;
				floodQueue.Enqueue(next);
			}
		}

		int fixedCount = 0;
		bool valid = true;
		for (int index = 0; index < reachable.Count; index++)
		{
			int cell = reachable[index];
			int code = context.State.PathingCodes[cell];
			int after = add ? code | mask : code & ~mask;
			if (after != context.TargetPathing[cell])
			{
				valid = false;
				break;
			}

			if (after != code)
			{
				fixedCount++;
			}
		}

		for (int index = 0; index < reachable.Count; index++)
		{
			reachableVisited[reachable[index]] = false;
		}

		return valid ? fixedCount : 0;
	}

	private static List<int> OrderCellsNearest(List<int> cells, int width, int depth, double startX, double startZ)
	{
		var remaining = new List<int>(cells);
		var ordered = new List<int>(cells.Count);
		double cursorX = startX;
		double cursorZ = startZ;
		while (remaining.Count > 0)
		{
			int bestIndex = 0;
			double bestDistance = double.MaxValue;
			for (int index = 0; index < remaining.Count; index++)
			{
				int cell = remaining[index];
				double cellX = cell % width + 0.5;
				double cellZ = cell / width + 0.5;
				double deltaX = cellX - cursorX;
				double deltaZ = cellZ - cursorZ;
				double distance = deltaX * deltaX + deltaZ * deltaZ;
				if (distance < bestDistance)
				{
					bestDistance = distance;
					bestIndex = index;
				}
			}

			int chosen = remaining[bestIndex];
			remaining.RemoveAt(bestIndex);
			ordered.Add(chosen);
			cursorX = chosen % width + 0.5;
			cursorZ = chosen / width + 0.5;
		}

		return ordered;
	}
}
