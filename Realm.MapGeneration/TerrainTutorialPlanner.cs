using System;
using System.Collections.Generic;
using Realm.Shared.Maps;

namespace Realm.MapGeneration;

public static class TerrainTutorialPlanner
{
	private const int BlankPathingCode = 44;
	private const float QuadSize = 2f;
	private const float HeightTolerance = 0.005f;
	private const float CoarseBlockStep = 3f;
	private const float MediumBlockStep = 1.5f;

	private enum EditKind
	{
		HeightUniform,
		HeightExact,
		PaintUniform,
		Water,
		Prop,
		Pathing
	}

	private enum PaintChannel
	{
		Ground,
		Cliff
	}

	private class PlannedEdit
	{
		public EditKind Kind;
		public string Tool = "Height";
		public string ToolFamily = "Height";
		public bool BlockMode;
		public float BlockLevelHeight = 3f;
		public float BrushRadius = 4f;
		public float BrushStrength = 1f;
		public bool Square = true;
		public int SwatchIndex;
		public int CliffSwatchIndex;
		public int CellX;
		public int CellZ;
		public int CellWidth;
		public int CellDepth;
		public float UniformHeight;
		public PaintChannel Channel;
		public int MaterialSwatch;
		public TerrainTutorialPatch? RawPatch;
		public TerrainTutorialPropPlacement? Prop;
		public string PropTemplate = string.Empty;
		public float PropRotation;
		public float PropScale = 1f;
		public float WorldX;
		public float WorldY;
		public float WorldZ;
		public int Sequence;
	}

	private class CursorState
	{
		public bool HasState;
		public string ToolFamily = string.Empty;
		public string Tool = string.Empty;
		public bool Square;
		public bool BlockMode;
		public float BlockLevelHeight = 3f;
		public float BrushRadius;
		public float BrushStrength;
		public int SwatchIndex;
		public int CliffSwatchIndex;
		public PaintChannel Channel;
		public string PropTemplate = string.Empty;
		public float PropRotation;
		public float PropScale = 1f;
		public float WorldX;
		public float WorldZ;
	}

	private class BuildContext
	{
		public MapFolderTerrain Target;
		public int Width;
		public int Depth;
		public int Stride;
		public int VertexCount;
		public int DefaultCliff;
		public float[] TargetHeights;
		public int[] TargetGround;
		public int[] TargetCliff;
		public float[] CurrentHeights;
		public int[] CurrentGround;
		public int[] CurrentCliff;
		public float MapSpan;
		public double ActionDuration;
		public TerrainTutorialReplay Replay;
		public CursorState Cursor = new();
		public int SequenceCounter;

		public BuildContext(MapFolderTerrain target, string mapName, int apm, double actionDuration)
		{
			Target = target;
			Width = target.Width;
			Depth = target.Depth;
			Stride = Width + 1;
			VertexCount = Stride * (Depth + 1);
			DefaultCliff = target.Textures.Count > 1 ? 1 : 0;
			ActionDuration = actionDuration;
			TargetHeights = FitFloatArray(target.VertexHeights, VertexCount, 0f);
			TargetGround = FitIntArray(target.SplatIndices, VertexCount, 0);
			TargetCliff = FitIntArray(target.CliffSplatIndices, VertexCount, DefaultCliff);
			CurrentHeights = new float[VertexCount];
			CurrentGround = new int[VertexCount];
			CurrentCliff = new int[VertexCount];
			Array.Fill(CurrentCliff, DefaultCliff);
			MapSpan = Math.Max(1f, Math.Max(Width, Depth) * QuadSize);
			Replay = new TerrainTutorialReplay
			{
				MapName = mapName,
				Width = Width,
				Depth = Depth,
				QuadSize = QuadSize,
				Apm = apm
			};
		}
	}

	public static TerrainTutorialReplay Build(MapFolderTerrain target, string mapName, int apm)
	{
		int clampedApm = Math.Clamp(apm, 30, 400);
		double actionDuration = Math.Max(0.05, 60.0 / clampedApm);
		var context = new BuildContext(target, mapName, clampedApm, actionDuration);
		BuildHeightCoarse(context);
		BuildHeightMedium(context);
		BuildHeightFine(context);
		BuildPaint(context);
		BuildWater(context);
		BuildProps(context);
		BuildPathing(context);
		AssignTimes(context);
		return context.Replay;
	}

	private static float[] FitFloatArray(float[] source, int length, float defaultValue)
	{
		var result = new float[length];
		if (defaultValue != 0f)
		{
			Array.Fill(result, defaultValue);
		}

		Array.Copy(source, result, Math.Min(source.Length, length));
		return result;
	}

	private static int[] FitIntArray(int[] source, int length, int defaultValue)
	{
		var result = new int[length];
		if (defaultValue != 0)
		{
			Array.Fill(result, defaultValue);
		}

		Array.Copy(source, result, Math.Min(source.Length, length));
		return result;
	}

	private static int NextSequence(BuildContext context)
	{
		return context.SequenceCounter++;
	}

	private static float RoundToStep(float value, float step)
	{
		if (step <= 0f)
		{
			return value;
		}

		return MathF.Round(value / step, MidpointRounding.AwayFromZero) * step;
	}

	private static int ChooseCoarseSpan(BuildContext context)
	{
		return Math.Clamp(Math.Min(context.Width, context.Depth) / 8, 4, 16);
	}

	private static void BuildHeightCoarse(BuildContext context)
	{
		int coarseSpan = ChooseCoarseSpan(context);
		var edits = new List<PlannedEdit>();
		for (int blockZ = 0; blockZ < context.Depth; blockZ += coarseSpan)
		{
			int blockDepth = Math.Min(coarseSpan, context.Depth - blockZ);
			for (int blockX = 0; blockX < context.Width; blockX += coarseSpan)
			{
				int blockWidth = Math.Min(coarseSpan, context.Width - blockX);
				float targetSum = 0f;
				int targetCount = 0;
				for (int localZ = 0; localZ <= blockDepth; localZ++)
				{
					int globalZ = blockZ + localZ;
					for (int localX = 0; localX <= blockWidth; localX++)
					{
						int globalX = blockX + localX;
						targetSum += context.TargetHeights[globalZ * context.Stride + globalX];
						targetCount++;
					}
				}

				float averageTarget = targetSum / Math.Max(1, targetCount);
				float desiredLevel = RoundToStep(averageTarget, CoarseBlockStep);
				if (MathF.Abs(desiredLevel) < 0.01f)
				{
					continue;
				}

				float direction = MathF.Sign(desiredLevel);
				float currentLevel = 0f;
				float remaining = MathF.Abs(desiredLevel);
				while (remaining > 0.01f)
				{
					float step = MathF.Min(CoarseBlockStep, remaining);
					currentLevel += direction * step;
					remaining -= step;
					PlannedEdit edit = CreateHeightUniformEdit(
						context,
						blockX,
						blockZ,
						blockWidth,
						blockDepth,
						currentLevel,
						direction > 0f ? "Raise" : "Lower",
						true,
						step,
						coarseSpan,
						true,
						averageTarget);
					edits.Add(edit);
				}
			}
		}

		SortAndExecuteHeight(context, edits);
	}

	private static void BuildHeightMedium(BuildContext context)
	{
		int coarseSpan = ChooseCoarseSpan(context);
		int mediumSpan = Math.Max(4, coarseSpan / 2);
		var edits = new List<PlannedEdit>();
		for (int blockZ = 0; blockZ < context.Depth; blockZ += mediumSpan)
		{
			int blockDepth = Math.Min(mediumSpan, context.Depth - blockZ);
			for (int blockX = 0; blockX < context.Width; blockX += mediumSpan)
			{
				int blockWidth = Math.Min(mediumSpan, context.Width - blockX);
				float targetSum = 0f;
				int targetCount = 0;
				for (int localZ = 0; localZ <= blockDepth; localZ++)
				{
					int globalZ = blockZ + localZ;
					for (int localX = 0; localX <= blockWidth; localX++)
					{
						int globalX = blockX + localX;
						targetSum += context.TargetHeights[globalZ * context.Stride + globalX];
						targetCount++;
					}
				}

				float averageTarget = targetSum / Math.Max(1, targetCount);
				float desiredLevel = RoundToStep(averageTarget, MediumBlockStep);
				int centerX = Math.Clamp(blockX + blockWidth / 2, 0, context.Width);
				int centerZ = Math.Clamp(blockZ + blockDepth / 2, 0, context.Depth);
				float currentCenter = context.CurrentHeights[centerZ * context.Stride + centerX];
				float delta = desiredLevel - currentCenter;
				if (MathF.Abs(delta) < 0.5f)
				{
					continue;
				}

				float direction = MathF.Sign(delta);
				float currentLevel = currentCenter;
				float remaining = MathF.Abs(delta);
				while (remaining > 0.01f)
				{
					float step = MathF.Min(10f, remaining);
					currentLevel += direction * step;
					remaining -= step;
					PlannedEdit edit = CreateHeightUniformEdit(
						context,
						blockX,
						blockZ,
						blockWidth,
						blockDepth,
						currentLevel,
						direction > 0f ? "Raise" : "Lower",
						true,
						step,
						mediumSpan,
						false,
						averageTarget);
					edits.Add(edit);
				}
			}
		}

		SortAndExecuteHeight(context, edits);
	}

	private static PlannedEdit CreateHeightUniformEdit(
		BuildContext context,
		int cellX,
		int cellZ,
		int cellWidth,
		int cellDepth,
		float uniformHeight,
		string tool,
		bool blockMode,
		float blockLevelHeight,
		float brushRadius,
		bool square,
		float worldY)
	{
		GetFootprintWorldCenter(context, cellX, cellZ, cellWidth, cellDepth, out float worldX, out float worldZ);
		return new PlannedEdit
		{
			Kind = EditKind.HeightUniform,
			Tool = tool,
			ToolFamily = "Height",
			BlockMode = blockMode,
			BlockLevelHeight = blockLevelHeight,
			BrushRadius = brushRadius,
			BrushStrength = 5f,
			Square = square,
			CellX = cellX,
			CellZ = cellZ,
			CellWidth = cellWidth,
			CellDepth = cellDepth,
			UniformHeight = uniformHeight,
			WorldX = worldX,
			WorldY = worldY,
			WorldZ = worldZ,
			Sequence = NextSequence(context)
		};
	}

	private static void BuildHeightFine(BuildContext context)
	{
		int coarseSpan = ChooseCoarseSpan(context);
		int mediumSpan = Math.Max(4, coarseSpan / 2);
		int[] fineSizes = { Math.Max(3, (mediumSpan * 3) / 4), Math.Max(2, mediumSpan / 2), 2 };
		var covered = new bool[context.VertexCount];
		var edits = new List<PlannedEdit>();
		for (int sizeIndex = 0; sizeIndex < fineSizes.Length; sizeIndex++)
		{
			int size = fineSizes[sizeIndex];
			bool square = size <= 2;
			int spanX = Math.Min(size, context.Width);
			int spanZ = Math.Min(size, context.Depth);
			int step = Math.Max(1, size / 2);
			for (int rawZ = 0; rawZ < context.Depth; rawZ += step)
			{
				int cellZ = Math.Min(rawZ, context.Depth - spanZ);
				for (int rawX = 0; rawX < context.Width; rawX += step)
				{
					int cellX = Math.Min(rawX, context.Width - spanX);
					var candidate = new PlannedEdit
					{
						CellX = cellX,
						CellZ = cellZ,
						CellWidth = spanX,
						CellDepth = spanZ,
						Square = square
					};
					bool[] mask = BuildNodeMask(candidate);
					int nodeWidth = spanX + 1;
					int nodeHeight = spanZ + 1;
					bool hasUncoveredMismatch = false;
					float deltaSum = 0f;
					float targetHeightSum = 0f;
					int targetHeightCount = 0;
					for (int localZ = 0; localZ < nodeHeight; localZ++)
					{
						int globalZ = cellZ + localZ;
						for (int localX = 0; localX < nodeWidth; localX++)
						{
							if (!mask[localZ * nodeWidth + localX])
							{
								continue;
							}

							int globalX = cellX + localX;
							int globalVertex = globalZ * context.Stride + globalX;
							float delta = context.TargetHeights[globalVertex] - context.CurrentHeights[globalVertex];
							if (MathF.Abs(delta) > HeightTolerance && !covered[globalVertex])
							{
								hasUncoveredMismatch = true;
							}

							if (MathF.Abs(delta) > HeightTolerance)
							{
								deltaSum += delta;
							}

							targetHeightSum += context.TargetHeights[globalVertex];
							targetHeightCount++;
						}
					}

					if (!hasUncoveredMismatch)
					{
						continue;
					}

					GetFootprintWorldCenter(context, cellX, cellZ, spanX, spanZ, out float worldX, out float worldZ);
					var edit = new PlannedEdit
					{
						Kind = EditKind.HeightExact,
						Tool = deltaSum >= 0f ? "Raise" : "Lower",
						ToolFamily = "Height",
						BlockMode = false,
						BlockLevelHeight = CoarseBlockStep,
						BrushRadius = size,
						BrushStrength = 5f,
						Square = square,
						CellX = cellX,
						CellZ = cellZ,
						CellWidth = spanX,
						CellDepth = spanZ,
						WorldX = worldX,
						WorldY = targetHeightCount > 0 ? targetHeightSum / targetHeightCount : 0f,
						WorldZ = worldZ,
						Sequence = NextSequence(context)
					};
					edits.Add(edit);
					for (int localZ = 0; localZ < nodeHeight; localZ++)
					{
						int globalZ = cellZ + localZ;
						for (int localX = 0; localX < nodeWidth; localX++)
						{
							if (mask[localZ * nodeWidth + localX])
							{
								covered[globalZ * context.Stride + cellX + localX] = true;
							}
						}
					}
				}
			}
		}

		for (int globalZ = 0; globalZ <= context.Depth; globalZ++)
		{
			for (int globalX = 0; globalX <= context.Width; globalX++)
			{
				int globalVertex = globalZ * context.Stride + globalX;
				if (covered[globalVertex] || MathF.Abs(context.TargetHeights[globalVertex] - context.CurrentHeights[globalVertex]) <= HeightTolerance)
				{
					continue;
				}

				int cellX = globalX >= context.Width ? context.Width - 1 : globalX;
				int cellZ = globalZ >= context.Depth ? context.Depth - 1 : globalZ;
				edits.Add(CreateHeightExactCellEdit(context, cellX, cellZ));
				var candidate = new PlannedEdit
				{
					CellX = cellX,
					CellZ = cellZ,
					CellWidth = 1,
					CellDepth = 1,
					Square = true
				};
				bool[] mask = BuildNodeMask(candidate);
				for (int localZ = 0; localZ <= 1; localZ++)
				{
					for (int localX = 0; localX <= 1; localX++)
					{
						if (mask[localZ * 2 + localX])
						{
							covered[(cellZ + localZ) * context.Stride + cellX + localX] = true;
						}
					}
				}
			}
		}

		SortAndExecuteHeight(context, edits);
		EnsureHeightExact(context);
	}

	private static PlannedEdit CreateHeightExactCellEdit(BuildContext context, int cellX, int cellZ)
	{
		GetFootprintWorldCenter(context, cellX, cellZ, 1, 1, out float worldX, out float worldZ);
		int vertexIndex = cellZ * context.Stride + cellX;
		float delta = context.TargetHeights[vertexIndex] - context.CurrentHeights[vertexIndex];
		float targetHeightSum = context.TargetHeights[vertexIndex]
			+ context.TargetHeights[vertexIndex + 1]
			+ context.TargetHeights[vertexIndex + context.Stride]
			+ context.TargetHeights[vertexIndex + context.Stride + 1];
		return new PlannedEdit
		{
			Kind = EditKind.HeightExact,
			Tool = delta >= 0f ? "Raise" : "Lower",
			ToolFamily = "Height",
			BlockMode = false,
			BlockLevelHeight = CoarseBlockStep,
			BrushRadius = 1.5f,
			BrushStrength = 5f,
			Square = true,
			CellX = cellX,
			CellZ = cellZ,
			CellWidth = 1,
			CellDepth = 1,
			WorldX = worldX,
			WorldY = targetHeightSum * 0.25f,
			WorldZ = worldZ,
			Sequence = NextSequence(context)
		};
	}

	private static void EnsureHeightExact(BuildContext context)
	{
		int safety = context.VertexCount + 1;
		while (safety-- > 0)
		{
			bool foundMismatch = false;
			for (int globalZ = 0; globalZ <= context.Depth && !foundMismatch; globalZ++)
			{
				for (int globalX = 0; globalX <= context.Width; globalX++)
				{
					int globalVertex = globalZ * context.Stride + globalX;
					if (MathF.Abs(context.TargetHeights[globalVertex] - context.CurrentHeights[globalVertex]) <= HeightTolerance)
					{
						continue;
					}

					int cellX = globalX >= context.Width ? context.Width - 1 : globalX;
					int cellZ = globalZ >= context.Depth ? context.Depth - 1 : globalZ;
					PlannedEdit edit = CreateHeightExactCellEdit(context, cellX, cellZ);
					TerrainTutorialPatch? patch = ApplyHeightExact(context, edit);
					if (patch != null)
					{
						EmitPatch(context, edit, patch);
						UpdateCursor(context.Cursor, edit);
					}

					foundMismatch = true;
					break;
				}
			}

			if (!foundMismatch)
			{
				return;
			}
		}
	}

	private static void SortAndExecuteHeight(BuildContext context, List<PlannedEdit> edits)
	{
		if (edits.Count == 0)
		{
			return;
		}

		List<PlannedEdit> sorted = SortEdits(edits, context.Cursor, context.MapSpan);
		foreach (PlannedEdit edit in sorted)
		{
			TerrainTutorialPatch? patch = edit.Kind == EditKind.HeightUniform
				? ApplyHeightUniform(context, edit)
				: ApplyHeightExact(context, edit);
			if (patch == null)
			{
				continue;
			}

			EmitPatch(context, edit, patch);
			UpdateCursor(context.Cursor, edit);
		}
	}

	private static TerrainTutorialPatch? ApplyHeightUniform(BuildContext context, PlannedEdit edit)
	{
		int nodeWidth = edit.CellWidth + 1;
		int nodeHeight = edit.CellDepth + 1;
		bool[] mask = BuildNodeMask(edit);
		var values = new float[nodeWidth * nodeHeight];
		bool changed = false;
		for (int localZ = 0; localZ < nodeHeight; localZ++)
		{
			int globalZ = edit.CellZ + localZ;
			for (int localX = 0; localX < nodeWidth; localX++)
			{
				int globalX = edit.CellX + localX;
				int globalVertex = globalZ * context.Stride + globalX;
				int localVertex = localZ * nodeWidth + localX;
				values[localVertex] = context.CurrentHeights[globalVertex];
				if (!mask[localVertex])
				{
					continue;
				}

				if (MathF.Abs(context.CurrentHeights[globalVertex] - edit.UniformHeight) > 0.0001f)
				{
					changed = true;
				}

				context.CurrentHeights[globalVertex] = edit.UniformHeight;
				values[localVertex] = edit.UniformHeight;
			}
		}

		if (!changed)
		{
			return null;
		}

		return new TerrainTutorialPatch
		{
			CellX = edit.CellX,
			CellZ = edit.CellZ,
			CellWidth = edit.CellWidth,
			CellDepth = edit.CellDepth,
			VertexHeights = values
		};
	}

	private static TerrainTutorialPatch? ApplyHeightExact(BuildContext context, PlannedEdit edit)
	{
		int nodeWidth = edit.CellWidth + 1;
		int nodeHeight = edit.CellDepth + 1;
		bool[] mask = BuildNodeMask(edit);
		var values = new float[nodeWidth * nodeHeight];
		bool changed = false;
		for (int localZ = 0; localZ < nodeHeight; localZ++)
		{
			int globalZ = edit.CellZ + localZ;
			for (int localX = 0; localX < nodeWidth; localX++)
			{
				int globalX = edit.CellX + localX;
				int globalVertex = globalZ * context.Stride + globalX;
				int localVertex = localZ * nodeWidth + localX;
				values[localVertex] = context.CurrentHeights[globalVertex];
				if (!mask[localVertex])
				{
					continue;
				}

				float targetHeight = context.TargetHeights[globalVertex];
				if (MathF.Abs(context.CurrentHeights[globalVertex] - targetHeight) > 0.0001f)
				{
					changed = true;
				}

				context.CurrentHeights[globalVertex] = targetHeight;
				values[localVertex] = targetHeight;
			}
		}

		if (!changed)
		{
			return null;
		}

		return new TerrainTutorialPatch
		{
			CellX = edit.CellX,
			CellZ = edit.CellZ,
			CellWidth = edit.CellWidth,
			CellDepth = edit.CellDepth,
			VertexHeights = values
		};
	}

	private static void BuildPaint(BuildContext context)
	{
		int coarseSpan = ChooseCoarseSpan(context);
		int mediumSpan = Math.Max(4, coarseSpan / 2);
		int fineSpan = Math.Max(2, mediumSpan / 2);
		int[] sizes = { coarseSpan, mediumSpan, fineSpan, 2, 1 };
		bool[] squareShapes = { true, false, false, true, true };
		float[] thresholds = { 0.85f, 0.82f, 0.75f, 0.6f, 0.55f };
		var groundCovered = new bool[context.VertexCount];
		var cliffCovered = new bool[context.VertexCount];
		for (int vertex = 0; vertex < context.VertexCount; vertex++)
		{
			groundCovered[vertex] = context.TargetGround[vertex] == 0;
			cliffCovered[vertex] = context.TargetCliff[vertex] == context.DefaultCliff;
		}

		for (int scaleIndex = 0; scaleIndex < sizes.Length; scaleIndex++)
		{
			var edits = new List<PlannedEdit>();
			CollectPaintScaleOps(
				context,
				PaintChannel.Ground,
				sizes[scaleIndex],
				squareShapes[scaleIndex],
				thresholds[scaleIndex],
				groundCovered,
				edits);
			CollectPaintScaleOps(
				context,
				PaintChannel.Cliff,
				sizes[scaleIndex],
				squareShapes[scaleIndex],
				thresholds[scaleIndex],
				cliffCovered,
				edits);
			SortAndExecutePaintUniform(context, edits);
		}

		BuildPaintRepair(context, fineSpan);
	}

	private static void BuildPaintRepair(BuildContext context, int fineSpan)
	{
		int[] repairSizes = { Math.Max(2, fineSpan), 2, 1 };
		for (int sizeIndex = 0; sizeIndex < repairSizes.Length; sizeIndex++)
		{
			int size = repairSizes[sizeIndex];
			var edits = new List<PlannedEdit>();
			CollectPaintRepairOps(context, PaintChannel.Ground, size, 0, edits);
			CollectPaintRepairOps(context, PaintChannel.Cliff, size, context.DefaultCliff, edits);
			SortAndExecutePaintUniform(context, edits);
			edits.Clear();
			CollectPaintRepairOps(context, PaintChannel.Ground, size, -1, edits);
			CollectPaintRepairOps(context, PaintChannel.Cliff, size, -1, edits);
			SortAndExecutePaintUniform(context, edits);
		}
	}

	private static void CollectPaintRepairOps(
		BuildContext context,
		PaintChannel channel,
		int size,
		int requiredSwatch,
		List<PlannedEdit> edits)
	{
		int[] currentMaterials = channel == PaintChannel.Ground ? context.CurrentGround : context.CurrentCliff;
		int[] targetMaterials = channel == PaintChannel.Ground ? context.TargetGround : context.TargetCliff;
		int spanX = Math.Min(size, context.Width);
		int spanZ = Math.Min(size, context.Depth);
		int step = Math.Max(1, size / 2);
		var covered = new bool[context.VertexCount];
		for (int rawZ = 0; rawZ < context.Depth; rawZ += step)
		{
			int cellZ = Math.Min(rawZ, context.Depth - spanZ);
			for (int rawX = 0; rawX < context.Width; rawX += step)
			{
				int cellX = Math.Min(rawX, context.Width - spanX);
				var candidate = new PlannedEdit
				{
					CellX = cellX,
					CellZ = cellZ,
					CellWidth = spanX,
					CellDepth = spanZ,
					Square = true
				};
				bool[] mask = BuildNodeMask(candidate);
				int nodeWidth = spanX + 1;
				int nodeHeight = spanZ + 1;
				var counts = new Dictionary<int, int>();
				int totalNodes = 0;
				int mismatchBefore = 0;
				float targetHeightSum = 0f;
				bool hasUncoveredMismatch = false;
				for (int localZ = 0; localZ < nodeHeight; localZ++)
				{
					int globalZ = cellZ + localZ;
					for (int localX = 0; localX < nodeWidth; localX++)
					{
						if (!mask[localZ * nodeWidth + localX])
						{
							continue;
						}

						int globalVertex = globalZ * context.Stride + cellX + localX;
						int targetMaterial = targetMaterials[globalVertex];
						totalNodes++;
						targetHeightSum += context.TargetHeights[globalVertex];
						if (counts.TryGetValue(targetMaterial, out int count))
						{
							counts[targetMaterial] = count + 1;
						}
						else
						{
							counts[targetMaterial] = 1;
						}

						if (currentMaterials[globalVertex] != targetMaterial)
						{
							mismatchBefore++;
							if (!covered[globalVertex])
							{
								hasUncoveredMismatch = true;
							}
						}
					}
				}

				if (!hasUncoveredMismatch || totalNodes == 0 || counts.Count == 0)
				{
					continue;
				}

				int dominantMaterial = 0;
				int dominantCount = -1;
				foreach (KeyValuePair<int, int> pair in counts)
				{
					if (pair.Value > dominantCount || (pair.Value == dominantCount && pair.Key < dominantMaterial))
					{
						dominantMaterial = pair.Key;
						dominantCount = pair.Value;
					}
				}

				if (requiredSwatch >= 0 && dominantMaterial != requiredSwatch)
				{
					continue;
				}

				int mismatchAfter = totalNodes - dominantCount;
				if (mismatchAfter >= mismatchBefore)
				{
					continue;
				}

				GetFootprintWorldCenter(context, cellX, cellZ, spanX, spanZ, out float worldX, out float worldZ);
				edits.Add(new PlannedEdit
				{
					Kind = EditKind.PaintUniform,
					Tool = "PaintTexture",
					ToolFamily = "PaintTexture",
					BlockMode = false,
					BrushRadius = size,
					BrushStrength = 7f,
					Square = true,
					Channel = channel,
					MaterialSwatch = dominantMaterial,
					SwatchIndex = dominantMaterial,
					CliffSwatchIndex = channel == PaintChannel.Cliff ? dominantMaterial : 0,
					CellX = cellX,
					CellZ = cellZ,
					CellWidth = spanX,
					CellDepth = spanZ,
					WorldX = worldX,
					WorldY = targetHeightSum / totalNodes,
					WorldZ = worldZ,
					Sequence = NextSequence(context)
				});
				for (int localZ = 0; localZ < nodeHeight; localZ++)
				{
					int globalZ = cellZ + localZ;
					for (int localX = 0; localX < nodeWidth; localX++)
					{
						if (mask[localZ * nodeWidth + localX])
						{
							covered[globalZ * context.Stride + cellX + localX] = true;
						}
					}
				}
			}
		}
	}

	private static void CollectPaintScaleOps(
		BuildContext context,
		PaintChannel channel,
		int size,
		bool square,
		float threshold,
		bool[] covered,
		List<PlannedEdit> edits)
	{
		int[] targetMaterials = channel == PaintChannel.Ground ? context.TargetGround : context.TargetCliff;
		int spanX = Math.Min(size, context.Width);
		int spanZ = Math.Min(size, context.Depth);
		int step = Math.Max(1, size / 2);
		for (int rawZ = 0; rawZ < context.Depth; rawZ += step)
		{
			int cellZ = Math.Min(rawZ, context.Depth - spanZ);
			for (int rawX = 0; rawX < context.Width; rawX += step)
			{
				int cellX = Math.Min(rawX, context.Width - spanX);
				var candidate = new PlannedEdit
				{
					CellX = cellX,
					CellZ = cellZ,
					CellWidth = spanX,
					CellDepth = spanZ,
					Square = square
				};
				bool[] mask = BuildNodeMask(candidate);
				int nodeWidth = spanX + 1;
				int nodeHeight = spanZ + 1;
				var counts = new Dictionary<int, int>();
				int totalNodes = 0;
				float targetHeightSum = 0f;
				for (int localZ = 0; localZ < nodeHeight; localZ++)
				{
					int globalZ = cellZ + localZ;
					for (int localX = 0; localX < nodeWidth; localX++)
					{
						if (!mask[localZ * nodeWidth + localX])
						{
							continue;
						}

						int globalVertex = globalZ * context.Stride + cellX + localX;
						int targetMaterial = targetMaterials[globalVertex];
						totalNodes++;
						targetHeightSum += context.TargetHeights[globalVertex];
						if (counts.TryGetValue(targetMaterial, out int count))
						{
							counts[targetMaterial] = count + 1;
						}
						else
						{
							counts[targetMaterial] = 1;
						}
					}
				}

				if (totalNodes == 0 || counts.Count == 0)
				{
					continue;
				}

				int dominantMaterial = 0;
				int dominantCount = -1;
				foreach (KeyValuePair<int, int> pair in counts)
				{
					if (pair.Value > dominantCount || (pair.Value == dominantCount && pair.Key < dominantMaterial))
					{
						dominantMaterial = pair.Key;
						dominantCount = pair.Value;
					}
				}

				if (dominantCount < (int)MathF.Ceiling(totalNodes * threshold))
				{
					continue;
				}

				bool hasUncovered = false;
				for (int localZ = 0; localZ < nodeHeight && !hasUncovered; localZ++)
				{
					int globalZ = cellZ + localZ;
					for (int localX = 0; localX < nodeWidth; localX++)
					{
						if (!mask[localZ * nodeWidth + localX])
						{
							continue;
						}

						int globalVertex = globalZ * context.Stride + cellX + localX;
						if (targetMaterials[globalVertex] == dominantMaterial && !covered[globalVertex])
						{
							hasUncovered = true;
							break;
						}
					}
				}

				if (!hasUncovered)
				{
					continue;
				}

				GetFootprintWorldCenter(context, cellX, cellZ, spanX, spanZ, out float worldX, out float worldZ);
				var edit = new PlannedEdit
				{
					Kind = EditKind.PaintUniform,
					Tool = "PaintTexture",
					ToolFamily = "PaintTexture",
					BlockMode = false,
					BrushRadius = size,
					BrushStrength = 7f,
					Square = square,
					Channel = channel,
					MaterialSwatch = dominantMaterial,
					SwatchIndex = dominantMaterial,
					CliffSwatchIndex = channel == PaintChannel.Cliff ? dominantMaterial : 0,
					CellX = cellX,
					CellZ = cellZ,
					CellWidth = spanX,
					CellDepth = spanZ,
					WorldX = worldX,
					WorldY = targetHeightSum / totalNodes,
					WorldZ = worldZ,
					Sequence = NextSequence(context)
				};
				edits.Add(edit);
				for (int localZ = 0; localZ < nodeHeight; localZ++)
				{
					int globalZ = cellZ + localZ;
					for (int localX = 0; localX < nodeWidth; localX++)
					{
						if (!mask[localZ * nodeWidth + localX])
						{
							continue;
						}

						int globalVertex = globalZ * context.Stride + cellX + localX;
						if (targetMaterials[globalVertex] == dominantMaterial)
						{
							covered[globalVertex] = true;
						}
					}
				}
			}
		}
	}


	private static int GetMajorityKey(Dictionary<int, int> counts)
	{
		int dominantKey = 0;
		int dominantCount = -1;
		foreach (KeyValuePair<int, int> pair in counts)
		{
			if (pair.Value > dominantCount || (pair.Value == dominantCount && pair.Key < dominantKey))
			{
				dominantKey = pair.Key;
				dominantCount = pair.Value;
			}
		}

		return dominantKey;
	}

	private static void SortAndExecutePaintUniform(BuildContext context, List<PlannedEdit> edits)
	{
		if (edits.Count == 0)
		{
			return;
		}

		List<PlannedEdit> sorted = SortEdits(edits, context.Cursor, context.MapSpan);
		foreach (PlannedEdit edit in sorted)
		{
			TerrainTutorialPatch? patch = ApplyPaintUniform(context, edit);
			if (patch == null)
			{
				continue;
			}

			EmitPatch(context, edit, patch);
			UpdateCursor(context.Cursor, edit);
		}
	}


	private static TerrainTutorialPatch? ApplyPaintUniform(BuildContext context, PlannedEdit edit)
	{
		int[] currentMaterials = edit.Channel == PaintChannel.Ground ? context.CurrentGround : context.CurrentCliff;
		int nodeWidth = edit.CellWidth + 1;
		int nodeHeight = edit.CellDepth + 1;
		bool[] mask = BuildNodeMask(edit);
		var values = new int[nodeWidth * nodeHeight];
		bool changed = false;
		for (int localZ = 0; localZ < nodeHeight; localZ++)
		{
			int globalZ = edit.CellZ + localZ;
			for (int localX = 0; localX < nodeWidth; localX++)
			{
				int globalX = edit.CellX + localX;
				int globalVertex = globalZ * context.Stride + globalX;
				int localVertex = localZ * nodeWidth + localX;
				values[localVertex] = currentMaterials[globalVertex];
				if (!mask[localVertex])
				{
					continue;
				}

				int newMaterial = edit.MaterialSwatch;
				if (currentMaterials[globalVertex] != newMaterial)
				{
					changed = true;
				}

				currentMaterials[globalVertex] = newMaterial;
				values[localVertex] = newMaterial;
			}
		}

		if (!changed)
		{
			return null;
		}

		var patch = new TerrainTutorialPatch
		{
			CellX = edit.CellX,
			CellZ = edit.CellZ,
			CellWidth = edit.CellWidth,
			CellDepth = edit.CellDepth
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



	private static void BuildWater(BuildContext context)
	{
		var visited = new bool[context.Width * context.Depth];
		var queue = new Queue<(int X, int Z)>();
		var edits = new List<PlannedEdit>();
		for (int startZ = 0; startZ < context.Depth; startZ++)
		{
			for (int startX = 0; startX < context.Width; startX++)
			{
				int startIndex = startZ * context.Width + startX;
				if (visited[startIndex] || context.Target.WaterModes.Length <= startIndex || context.Target.WaterModes[startIndex] == 0)
				{
					continue;
				}

				int minX = startX;
				int maxX = startX;
				int minZ = startZ;
				int maxZ = startZ;
				visited[startIndex] = true;
				queue.Enqueue((startX, startZ));
				while (queue.Count > 0)
				{
					(int x, int z) = queue.Dequeue();
					minX = Math.Min(minX, x);
					maxX = Math.Max(maxX, x);
					minZ = Math.Min(minZ, z);
					maxZ = Math.Max(maxZ, z);
					TryEnqueueWaterNeighbor(context, visited, queue, x - 1, z);
					TryEnqueueWaterNeighbor(context, visited, queue, x + 1, z);
					TryEnqueueWaterNeighbor(context, visited, queue, x, z - 1);
					TryEnqueueWaterNeighbor(context, visited, queue, x, z + 1);
				}

				int patchWidth = maxX - minX + 1;
				int patchDepth = maxZ - minZ + 1;
				int cellCount = patchWidth * patchDepth;
				var patch = new TerrainTutorialPatch
				{
					CellX = minX,
					CellZ = minZ,
					CellWidth = patchWidth,
					CellDepth = patchDepth,
					WaterModes = new byte[cellCount],
					WaterProfiles = new byte[cellCount],
					WaterSurfaceHeights = new float[cellCount]
				};
				float heightSum = 0f;
				for (int localZ = 0; localZ < patchDepth; localZ++)
				{
					int globalZ = minZ + localZ;
					for (int localX = 0; localX < patchWidth; localX++)
					{
						int globalX = minX + localX;
						int globalIndex = globalZ * context.Width + globalX;
						int localIndex = localZ * patchWidth + localX;
						byte mode = context.Target.WaterModes[globalIndex];
						byte profile = mode > 0 ? GetProfileIndex(context.Target, globalIndex) : (byte)0;
						float surface = mode > 0 ? context.Target.WaterSurfaceHeights[globalIndex] : 0f;
						patch.WaterModes[localIndex] = mode;
						patch.WaterProfiles[localIndex] = profile;
						patch.WaterSurfaceHeights[localIndex] = surface;
						heightSum += context.TargetHeights[globalZ * context.Stride + globalX];
					}
				}

				GetFootprintWorldCenter(context, minX, minZ, patchWidth, patchDepth, out float worldX, out float worldZ);
				edits.Add(new PlannedEdit
				{
					Kind = EditKind.Water,
					Tool = "Water",
					ToolFamily = "Water",
					SwatchIndex = GetProfileIndex(context.Target, startIndex),
					BrushRadius = Math.Max(patchWidth, patchDepth) * QuadSize * 0.5f,
					BrushStrength = 1f,
					Square = false,
					WorldX = worldX,
					WorldY = heightSum / Math.Max(1, cellCount),
					WorldZ = worldZ,
					RawPatch = patch,
					Sequence = NextSequence(context)
				});
			}
		}

		if (edits.Count == 0)
		{
			return;
		}

		List<PlannedEdit> sorted = SortEdits(edits, context.Cursor, context.MapSpan);
		foreach (PlannedEdit edit in sorted)
		{
			EmitPatch(context, edit, edit.RawPatch);
			UpdateCursor(context.Cursor, edit);
		}
	}

	private static void TryEnqueueWaterNeighbor(
		BuildContext context,
		bool[] visited,
		Queue<(int X, int Z)> queue,
		int x,
		int z)
	{
		if (x < 0 || z < 0 || x >= context.Width || z >= context.Depth)
		{
			return;
		}

		int index = z * context.Width + x;
		if (visited[index] || context.Target.WaterModes.Length <= index || context.Target.WaterModes[index] == 0)
		{
			return;
		}

		visited[index] = true;
		queue.Enqueue((x, z));
	}

	private static byte GetProfileIndex(MapFolderTerrain target, int cellIndex)
	{
		return target.WaterProfileIndices.Length == target.Width * target.Depth
			? target.WaterProfileIndices[cellIndex]
			: (byte)0;
	}

	private static void BuildProps(BuildContext context)
	{
		var edits = new List<PlannedEdit>();
		foreach (MapPlacedProp prop in context.Target.Props)
		{
			edits.Add(new PlannedEdit
			{
				Kind = EditKind.Prop,
				Tool = "PlaceProp",
				ToolFamily = "PlaceProp",
				SwatchIndex = 0,
				BrushRadius = 1f,
				BrushStrength = 1f,
				Square = true,
				Prop = new TerrainTutorialPropPlacement
				{
					TemplateId = prop.TemplateId,
					X = prop.X,
					Y = prop.Y,
					Z = prop.Z,
					RotationY = prop.RotationY,
					Scale = prop.Scale
				},
				PropTemplate = prop.TemplateId,
				PropRotation = prop.RotationY,
				PropScale = prop.Scale,
				WorldX = prop.X,
				WorldY = prop.Y,
				WorldZ = prop.Z,
				Sequence = NextSequence(context)
			});
		}

		if (edits.Count == 0)
		{
			return;
		}

		List<PlannedEdit> sorted = SortEdits(edits, context.Cursor, context.MapSpan);
		foreach (PlannedEdit edit in sorted)
		{
			context.Replay.Events.Add(new TerrainTutorialEvent
			{
				Kind = "prop",
				Tool = edit.Tool,
				BrushRadius = edit.BrushRadius,
				BrushStrength = edit.BrushStrength,
				Square = edit.Square,
				WorldX = edit.WorldX,
				WorldY = edit.WorldY,
				WorldZ = edit.WorldZ,
				Prop = edit.Prop
			});
			UpdateCursor(context.Cursor, edit);
		}
	}

	private static void BuildPathing(BuildContext context)
	{
		int cellCount = context.Width * context.Depth;
		var pathing = new int[cellCount];
		bool differs = false;
		for (int index = 0; index < cellCount; index++)
		{
			pathing[index] = context.Target.PathingCodes.Length == cellCount ? context.Target.PathingCodes[index] : (byte)BlankPathingCode;
			if (pathing[index] != BlankPathingCode)
			{
				differs = true;
			}
		}

		if (!differs)
		{
			return;
		}

		var edit = new PlannedEdit
		{
			Kind = EditKind.Pathing,
			Tool = "PaintPathing",
			ToolFamily = "PaintPathing",
			BrushRadius = Math.Max(context.Width, context.Depth) * QuadSize * 0.5f,
			BrushStrength = 1f,
			Square = true,
			WorldX = 0f,
			WorldY = 0f,
			WorldZ = 0f,
			Sequence = NextSequence(context),
			RawPatch = new TerrainTutorialPatch
			{
				CellX = 0,
				CellZ = 0,
				CellWidth = context.Width,
				CellDepth = context.Depth,
				PathingCodes = pathing
			}
		};
		EmitPatch(context, edit, edit.RawPatch);
		UpdateCursor(context.Cursor, edit);
	}

	private static void EmitPatch(BuildContext context, PlannedEdit edit, TerrainTutorialPatch? patch)
	{
		if (patch == null)
		{
			return;
		}

		context.Replay.Events.Add(new TerrainTutorialEvent
		{
			Kind = "patch",
			Tool = edit.Tool,
			SwatchIndex = edit.SwatchIndex,
			CliffSwatchIndex = edit.CliffSwatchIndex,
			BrushRadius = edit.BrushRadius,
			BrushStrength = edit.BrushStrength,
			Square = edit.Square,
			BlockMode = edit.BlockMode,
			BlockLevelHeight = edit.BlockLevelHeight,
			WorldX = edit.WorldX,
			WorldY = edit.WorldY,
			WorldZ = edit.WorldZ,
			Patch = patch
		});
	}

	private static void AssignTimes(BuildContext context)
	{
		double time = context.ActionDuration;
		foreach (TerrainTutorialEvent tutorialEvent in context.Replay.Events)
		{
			tutorialEvent.Time = time;
			time += context.ActionDuration;
		}
	}

	private static List<PlannedEdit> SortEdits(List<PlannedEdit> edits, CursorState cursor, float mapSpan)
	{
		var result = new List<PlannedEdit>(edits.Count);
		if (edits.Count == 0)
		{
			return result;
		}

		CursorState working = CloneCursor(cursor);
		var used = new bool[edits.Count];
		for (int step = 0; step < edits.Count; step++)
		{
			int bestIndex = -1;
			float bestCost = float.MaxValue;
			int bestSequence = int.MaxValue;
			for (int index = 0; index < edits.Count; index++)
			{
				if (used[index])
				{
					continue;
				}

				float cost = CalculateCognitiveCost(edits[index], working, mapSpan);
				if (cost < bestCost - 0.0001f || (MathF.Abs(cost - bestCost) <= 0.0001f && edits[index].Sequence < bestSequence))
				{
					bestIndex = index;
					bestCost = cost;
					bestSequence = edits[index].Sequence;
				}
			}

			used[bestIndex] = true;
			result.Add(edits[bestIndex]);
			UpdateCursor(working, edits[bestIndex]);
		}

		return result;
	}

	private static CursorState CloneCursor(CursorState source)
	{
		return new CursorState
		{
			HasState = source.HasState,
			ToolFamily = source.ToolFamily,
			Tool = source.Tool,
			Square = source.Square,
			BlockMode = source.BlockMode,
			BlockLevelHeight = source.BlockLevelHeight,
			BrushRadius = source.BrushRadius,
			BrushStrength = source.BrushStrength,
			SwatchIndex = source.SwatchIndex,
			CliffSwatchIndex = source.CliffSwatchIndex,
			Channel = source.Channel,
			PropTemplate = source.PropTemplate,
			PropRotation = source.PropRotation,
			PropScale = source.PropScale,
			WorldX = source.WorldX,
			WorldZ = source.WorldZ
		};
	}

	private static void UpdateCursor(CursorState cursor, PlannedEdit edit)
	{
		cursor.HasState = true;
		cursor.ToolFamily = edit.ToolFamily;
		cursor.Tool = edit.Tool;
		cursor.Square = edit.Square;
		cursor.BlockMode = edit.BlockMode;
		cursor.BlockLevelHeight = edit.BlockLevelHeight;
		cursor.BrushRadius = edit.BrushRadius;
		cursor.BrushStrength = edit.BrushStrength;
		if (edit.ToolFamily == "PaintTexture")
		{
			cursor.SwatchIndex = edit.SwatchIndex;
			cursor.CliffSwatchIndex = edit.CliffSwatchIndex;
			cursor.Channel = edit.Channel;
		}
		else if (edit.ToolFamily == "Water")
		{
			cursor.SwatchIndex = edit.SwatchIndex;
		}
		else if (edit.ToolFamily == "PlaceProp")
		{
			cursor.PropTemplate = edit.PropTemplate;
			cursor.PropRotation = edit.PropRotation;
			cursor.PropScale = edit.PropScale;
		}

		cursor.WorldX = edit.WorldX;
		cursor.WorldZ = edit.WorldZ;
	}

	private static float CalculateCognitiveCost(PlannedEdit edit, CursorState cursor, float mapSpan)
	{
		float dx = edit.WorldX - cursor.WorldX;
		float dz = edit.WorldZ - cursor.WorldZ;
		float normalizedDistance = MathF.Sqrt(dx * dx + dz * dz) / MathF.Max(1f, mapSpan);
		normalizedDistance = MathF.Min(normalizedDistance, 1.5f);
		float cost = MathF.Pow(normalizedDistance, 0.75f) * 9f;
		if (!cursor.HasState)
		{
			return cost;
		}

		if (!string.Equals(cursor.ToolFamily, edit.ToolFamily, StringComparison.Ordinal))
		{
			cost += 16f;
		}
		else if (!string.Equals(cursor.Tool, edit.Tool, StringComparison.Ordinal))
		{
			cost += 1.2f;
		}

		bool isBrushTool = edit.ToolFamily == "Height" || edit.ToolFamily == "PaintTexture";
		if (isBrushTool)
		{
			if (cursor.Square != edit.Square)
			{
				cost += 0.35f;
			}

			if (cursor.BlockMode != edit.BlockMode)
			{
				cost += 1.0f;
			}

			cost += MathF.Min(1.5f, MathF.Abs(cursor.BrushRadius - edit.BrushRadius) * 0.08f);
			cost += MathF.Min(0.4f, MathF.Abs(cursor.BrushStrength - edit.BrushStrength) * 0.08f);
			if (cursor.BlockMode && edit.BlockMode)
			{
				cost += MathF.Min(0.8f, MathF.Abs(cursor.BlockLevelHeight - edit.BlockLevelHeight) * 0.12f);
			}

		}

		if (edit.ToolFamily == "PaintTexture" && cursor.ToolFamily == "PaintTexture")
		{
			if (cursor.SwatchIndex != edit.SwatchIndex)
			{
				cost += 1.1f;
			}

			if (cursor.Channel != edit.Channel)
			{
				cost += 0.45f;
			}
		}

		if (edit.ToolFamily == "Water" && cursor.ToolFamily == "Water" && cursor.SwatchIndex != edit.SwatchIndex)
		{
			cost += 1.0f;
		}

		if (edit.ToolFamily == "PlaceProp" && cursor.ToolFamily == "PlaceProp")
		{
			if (!string.Equals(cursor.PropTemplate, edit.PropTemplate, StringComparison.Ordinal))
			{
				cost += 1.2f;
			}
			else
			{
				float rotationDelta = MathF.Abs(MathF.IEEERemainder(cursor.PropRotation - edit.PropRotation, MathF.Tau));
				cost += MathF.Min(0.35f, rotationDelta / MathF.PI * 0.35f);
				cost += MathF.Min(0.2f, MathF.Abs(cursor.PropScale - edit.PropScale));
			}
		}

		return cost;
	}

	private static bool[] BuildNodeMask(PlannedEdit edit)
	{
		int nodeWidth = edit.CellWidth + 1;
		int nodeHeight = edit.CellDepth + 1;
		var mask = new bool[nodeWidth * nodeHeight];
		float centerCellX = edit.CellX + edit.CellWidth * 0.5f;
		float centerCellZ = edit.CellZ + edit.CellDepth * 0.5f;
		float radiusX = MathF.Max(0.5f, edit.CellWidth * 0.5f);
		float radiusZ = MathF.Max(0.5f, edit.CellDepth * 0.5f);
		for (int cellZ = 0; cellZ < edit.CellDepth; cellZ++)
		{
			int globalZ = edit.CellZ + cellZ;
			for (int cellX = 0; cellX < edit.CellWidth; cellX++)
			{
				int globalX = edit.CellX + cellX;
				bool inside = true;
				if (!edit.Square)
				{
					float dx = (globalX + 0.5f - centerCellX) / radiusX;
					float dz = (globalZ + 0.5f - centerCellZ) / radiusZ;
					inside = dx * dx + dz * dz <= 1.05f;
				}

				if (!inside)
				{
					continue;
				}

				mask[cellZ * nodeWidth + cellX] = true;
				mask[cellZ * nodeWidth + cellX + 1] = true;
				mask[(cellZ + 1) * nodeWidth + cellX] = true;
				mask[(cellZ + 1) * nodeWidth + cellX + 1] = true;
			}
		}

		return mask;
	}

	private static void GetFootprintWorldCenter(
		BuildContext context,
		int cellX,
		int cellZ,
		int cellWidth,
		int cellDepth,
		out float worldX,
		out float worldZ)
	{
		worldX = (cellX + cellWidth * 0.5f - context.Width * 0.5f) * QuadSize;
		worldZ = (cellZ + cellDepth * 0.5f - context.Depth * 0.5f) * QuadSize;
	}
}
