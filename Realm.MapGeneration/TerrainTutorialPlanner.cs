using System;
using System.Collections.Generic;
using System.Globalization;
using Realm.Shared.Maps;

namespace Realm.MapGeneration;

public static class TerrainTutorialPlanner
{
	private const int BlankPathingCode = 44;
	private const float QuadSize = 2f;
	private const float HeightTolerance = 0.005f;
	private const float MacroHeightStep = 0.5f;
	private const float MaxMicroHeightDelta = 0.5f;
	private const double UxAdjustmentDuration = 1.0;
	private const double ToolConfigUxDebounceSeconds = 10.0;
	private const double HotkeyLabelThrottleSeconds = 1.0;
	private const double HotkeyLabelVisibleSeconds = 5.0;
	private const double WaterBasinDelaySeconds = 1.0;
	private const int FloodFillMinimumVertices = 64;
	private const float FloodFillMaxCorruptionToCorrectRatio = 0.25f;
	private const float FloodFillMaxCursorFitIoU = 0.75f;

	private enum EditKind
	{
		HeightUniform,
		HeightMacroExact,
		HeightExact,
		PaintUniform,
		PaintFloodFill,
		Water,
		Prop,
		Pathing
	}

	private enum PaintChannel
	{
		Ground,
		Cliff,
		Both
	}

	private class PlannedEdit
	{
		public EditKind Kind;
		public string Tool = "Height";
		public string ToolFamily = "Height";
		public bool BlockMode;
		public float BlockLevelHeight = 2f;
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
		public float ExactHeight;
		public bool Macro;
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
		public float BlockLevelHeight = 2f;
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

	private class TimelineState
	{
		public BuildContext Context = null!;
		public TerrainTutorialToolConfig CurrentConfig = new();
		public List<TerrainTutorialEvent> Events = new();
		public Dictionary<string, double> LastConfigUseTimeByHash = new();
		public string CurrentModule = "Terrain";
		public double Time;
		public double LastHotkeyTime = double.NegativeInfinity;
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
		public bool[] GroundVisible;
		public bool[] CliffVisible;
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
			GroundVisible = FitBoolArray(target.GroundVertexVisible, VertexCount, true);
			CliffVisible = FitBoolArray(target.CliffVertexVisible, VertexCount, true);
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
		BuildHeightMacro(context);
		BuildHeightMicro(context);
		BuildPaint(context);
		BuildWater(context);
		BuildProps(context);
		BuildPathing(context);
		FinalizeTimeline(context);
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

	private static bool[] FitBoolArray(bool[] source, int length, bool defaultValue)
	{
		var result = new bool[length];
		if (defaultValue)
		{
			Array.Fill(result, defaultValue);
		}

		Array.Copy(source, result, Math.Min(source.Length, length));
		return result;
	}

	private static bool IsVertexVisible(BuildContext context, PaintChannel channel, int vertex)
	{
		return channel == PaintChannel.Ground ? context.GroundVisible[vertex] : context.CliffVisible[vertex];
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

		float rounded = MathF.Round(value / step, MidpointRounding.AwayFromZero) * step;
		return MathF.Abs(rounded) < 0.0001f ? 0f : rounded;
	}

	private static string FormatDisplayNumber(float value)
	{
		float normalized = MathF.Abs(value) < 0.0001f ? 0f : value;
		return normalized.ToString("0.##", CultureInfo.InvariantCulture);
	}

	private static int ChooseCoarseSpan(BuildContext context)
	{
		return Math.Clamp(Math.Min(context.Width, context.Depth) / 8, 4, 16);
	}

	private static void BuildHeightMacro(BuildContext context)
	{
		int coarseSpan = ChooseCoarseSpan(context);
		int mediumSpan = Math.Max(4, coarseSpan / 2);
		BuildHeightMacroBlocks(context, coarseSpan);
		BuildHeightMacroBlocks(context, mediumSpan);
		BuildHeightMacroFine(context, mediumSpan);
	}

	private static void BuildHeightMacroBlocks(BuildContext context, int span)
	{
		var edits = new List<PlannedEdit>();
		for (int blockZ = 0; blockZ < context.Depth; blockZ += span)
		{
			int blockDepth = Math.Min(span, context.Depth - blockZ);
			for (int blockX = 0; blockX < context.Width; blockX += span)
			{
				int blockWidth = Math.Min(span, context.Width - blockX);
				float targetSum = 0f;
				float currentSum = 0f;
				int count = 0;
				for (int localZ = 0; localZ <= blockDepth; localZ++)
				{
					int globalZ = blockZ + localZ;
					for (int localX = 0; localX <= blockWidth; localX++)
					{
						int globalX = blockX + localX;
						int vertex = globalZ * context.Stride + globalX;
						targetSum += context.TargetHeights[vertex];
						currentSum += context.CurrentHeights[vertex];
						count++;
					}
				}

				float averageTarget = targetSum / Math.Max(1, count);
				float averageCurrent = currentSum / Math.Max(1, count);
				float desiredLevel = RoundToStep(averageTarget, MacroHeightStep);
				if (MathF.Abs(desiredLevel - averageCurrent) < MacroHeightStep - 0.001f)
				{
					continue;
				}

				PlannedEdit edit = CreateHeightUniformEdit(
					context,
					blockX,
					blockZ,
					blockWidth,
					blockDepth,
					desiredLevel,
					span,
					true);
				edits.Add(edit);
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
		float brushRadius,
		bool square)
	{
		GetFootprintWorldCenter(context, cellX, cellZ, cellWidth, cellDepth, out float worldX, out float worldZ);
		var edit = new PlannedEdit
		{
			Kind = EditKind.HeightUniform,
			Tool = "Height",
			ToolFamily = "Height",
			BlockMode = false,
			BlockLevelHeight = 2f,
			BrushRadius = brushRadius,
			BrushStrength = 0.5f,
			Square = square,
			CellX = cellX,
			CellZ = cellZ,
			CellWidth = cellWidth,
			CellDepth = cellDepth,
			UniformHeight = uniformHeight,
			ExactHeight = uniformHeight,
			Macro = true,
			WorldX = worldX,
			WorldY = uniformHeight,
			WorldZ = worldZ,
			Sequence = NextSequence(context)
		};
		AssignDominantMaterials(context, edit);
		return edit;
	}

	private static void BuildHeightMacroFine(BuildContext context, int mediumSpan)
	{
		int[] fineSizes =
		{
			Math.Max(3, (mediumSpan * 3) / 4),
			Math.Max(2, mediumSpan / 2),
			2,
			1
		};
		var covered = new bool[context.VertexCount];
		for (int sizeIndex = 0; sizeIndex < fineSizes.Length; sizeIndex++)
		{
			int size = fineSizes[sizeIndex];
			int spanX = Math.Min(size, context.Width);
			int spanZ = Math.Min(size, context.Depth);
			int step = Math.Max(1, size / 2);
			var edits = new List<PlannedEdit>();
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
					bool hasMacroMismatch = false;
					float targetHeightSum = 0f;
					int targetHeightCount = 0;
					for (int localZ = 0; localZ < nodeHeight && !hasMacroMismatch; localZ++)
					{
						int globalZ = cellZ + localZ;
						for (int localX = 0; localX < nodeWidth; localX++)
						{
							if (!mask[localZ * nodeWidth + localX])
							{
								continue;
							}

							int globalVertex = globalZ * context.Stride + cellX + localX;
							targetHeightSum += context.TargetHeights[globalVertex];
							targetHeightCount++;
							if (!covered[globalVertex] && MathF.Abs(context.TargetHeights[globalVertex] - context.CurrentHeights[globalVertex]) > MaxMicroHeightDelta + HeightTolerance)
							{
								hasMacroMismatch = true;
								break;
							}
						}
					}

					if (!hasMacroMismatch)
					{
						continue;
					}

					float averageTarget = targetHeightSum / Math.Max(1, targetHeightCount);
					float exactHeight = RoundToStep(averageTarget, MacroHeightStep);
					GetFootprintWorldCenter(context, cellX, cellZ, spanX, spanZ, out float worldX, out float worldZ);
					var edit = new PlannedEdit
					{
						Kind = EditKind.HeightMacroExact,
						Tool = "Height",
						ToolFamily = "Height",
						BlockMode = false,
						BlockLevelHeight = 2f,
						BrushRadius = size,
						BrushStrength = 0.5f,
						Square = true,
						CellX = cellX,
						CellZ = cellZ,
						CellWidth = spanX,
						CellDepth = spanZ,
						UniformHeight = exactHeight,
						ExactHeight = exactHeight,
						Macro = true,
						WorldX = worldX,
						WorldY = exactHeight,
						WorldZ = worldZ,
						Sequence = NextSequence(context)
					};
					AssignDominantMaterials(context, edit);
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

			SortAndExecuteHeight(context, edits);
		}

		EnsureMacroHeightLimit(context);
	}

	private static void EnsureMacroHeightLimit(BuildContext context)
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
					if (MathF.Abs(context.TargetHeights[globalVertex] - context.CurrentHeights[globalVertex]) <= MaxMicroHeightDelta + HeightTolerance)
					{
						continue;
					}

					int cellX = globalX >= context.Width ? context.Width - 1 : globalX;
					int cellZ = globalZ >= context.Depth ? context.Depth - 1 : globalZ;
					PlannedEdit edit = CreateHeightMacroExactCellEdit(context, cellX, cellZ);
					TerrainTutorialPatch? patch = ApplyHeightMacroExact(context, edit);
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

	private static PlannedEdit CreateHeightMacroExactCellEdit(BuildContext context, int cellX, int cellZ)
	{
		float targetSum = context.TargetHeights[cellZ * context.Stride + cellX]
			+ context.TargetHeights[cellZ * context.Stride + cellX + 1]
			+ context.TargetHeights[(cellZ + 1) * context.Stride + cellX]
			+ context.TargetHeights[(cellZ + 1) * context.Stride + cellX + 1];
		float exactHeight = RoundToStep(targetSum * 0.25f, MacroHeightStep);
		GetFootprintWorldCenter(context, cellX, cellZ, 1, 1, out float worldX, out float worldZ);
		var edit = new PlannedEdit
		{
			Kind = EditKind.HeightMacroExact,
			Tool = "Height",
			ToolFamily = "Height",
			BlockMode = false,
			BlockLevelHeight = 2f,
			BrushRadius = 1f,
			BrushStrength = 0.5f,
			Square = true,
			CellX = cellX,
			CellZ = cellZ,
			CellWidth = 1,
			CellDepth = 1,
			UniformHeight = exactHeight,
			ExactHeight = exactHeight,
			Macro = true,
			WorldX = worldX,
			WorldY = exactHeight,
			WorldZ = worldZ,
			Sequence = NextSequence(context)
		};
		AssignDominantMaterials(context, edit);
		return edit;
	}

	private static void AssignDominantMaterials(BuildContext context, PlannedEdit edit)
	{
		bool[] mask = BuildNodeMask(edit);
		int nodeWidth = edit.CellWidth + 1;
		int nodeHeight = edit.CellDepth + 1;
		var groundCounts = new Dictionary<int, int>();
		var cliffCounts = new Dictionary<int, int>();
		for (int localZ = 0; localZ < nodeHeight; localZ++)
		{
			int globalZ = edit.CellZ + localZ;
			for (int localX = 0; localX < nodeWidth; localX++)
			{
				if (!mask[localZ * nodeWidth + localX])
				{
					continue;
				}

				int vertex = globalZ * context.Stride + edit.CellX + localX;
				if (context.GroundVisible[vertex])
				{
					IncrementCount(groundCounts, context.TargetGround[vertex]);
				}

				if (context.CliffVisible[vertex])
				{
					IncrementCount(cliffCounts, context.TargetCliff[vertex]);
				}
			}
		}

		edit.SwatchIndex = groundCounts.Count > 0 ? GetMajorityKey(groundCounts) : context.CurrentGround[edit.CellZ * context.Stride + edit.CellX];
		edit.CliffSwatchIndex = cliffCounts.Count > 0 ? GetMajorityKey(cliffCounts) : context.CurrentCliff[edit.CellZ * context.Stride + edit.CellX];
	}

	private static void IncrementCount(Dictionary<int, int> counts, int key)
	{
		if (counts.TryGetValue(key, out int count))
		{
			counts[key] = count + 1;
		}
		else
		{
			counts[key] = 1;
		}
	}

	private static void BuildHeightMicro(BuildContext context)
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
						BlockLevelHeight = 2f,
						BrushRadius = size,
						BrushStrength = 5f,
						Square = square,
						SwatchIndex = -1,
						CliffSwatchIndex = -1,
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
			BlockLevelHeight = 2f,
			BrushRadius = 1.5f,
			BrushStrength = 5f,
			Square = true,
			SwatchIndex = -1,
			CliffSwatchIndex = -1,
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
			TerrainTutorialPatch? patch = edit.Kind switch
			{
				EditKind.HeightUniform => ApplyHeightUniform(context, edit),
				EditKind.HeightMacroExact => ApplyHeightMacroExact(context, edit),
				EditKind.HeightExact => ApplyHeightExact(context, edit),
				_ => null
			};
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
		var heightValues = new float[nodeWidth * nodeHeight];
		var groundValues = new int[nodeWidth * nodeHeight];
		var cliffValues = new int[nodeWidth * nodeHeight];
		bool changed = false;
		for (int localZ = 0; localZ < nodeHeight; localZ++)
		{
			int globalZ = edit.CellZ + localZ;
			for (int localX = 0; localX < nodeWidth; localX++)
			{
				int globalX = edit.CellX + localX;
				int globalVertex = globalZ * context.Stride + globalX;
				int localVertex = localZ * nodeWidth + localX;
				heightValues[localVertex] = context.CurrentHeights[globalVertex];
				groundValues[localVertex] = context.CurrentGround[globalVertex];
				cliffValues[localVertex] = context.CurrentCliff[globalVertex];
				if (!mask[localVertex])
				{
					continue;
				}

				int nextGround = context.GroundVisible[globalVertex] ? edit.SwatchIndex : context.CurrentGround[globalVertex];
				int nextCliff = context.CliffVisible[globalVertex] ? edit.CliffSwatchIndex : context.CurrentCliff[globalVertex];
				if (MathF.Abs(context.CurrentHeights[globalVertex] - edit.UniformHeight) > 0.0001f
				    || context.CurrentGround[globalVertex] != nextGround
				    || context.CurrentCliff[globalVertex] != nextCliff)
				{
					changed = true;
				}

				context.CurrentHeights[globalVertex] = edit.UniformHeight;
				context.CurrentGround[globalVertex] = nextGround;
				context.CurrentCliff[globalVertex] = nextCliff;
				heightValues[localVertex] = edit.UniformHeight;
				groundValues[localVertex] = nextGround;
				cliffValues[localVertex] = nextCliff;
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
			VertexHeights = heightValues,
			GroundMaterials = groundValues,
			CliffMaterials = cliffValues
		};
	}

	private static TerrainTutorialPatch? ApplyHeightMacroExact(BuildContext context, PlannedEdit edit)
	{
		int nodeWidth = edit.CellWidth + 1;
		int nodeHeight = edit.CellDepth + 1;
		bool[] mask = BuildNodeMask(edit);
		var heightValues = new float[nodeWidth * nodeHeight];
		var groundValues = new int[nodeWidth * nodeHeight];
		var cliffValues = new int[nodeWidth * nodeHeight];
		bool changed = false;
		for (int localZ = 0; localZ < nodeHeight; localZ++)
		{
			int globalZ = edit.CellZ + localZ;
			for (int localX = 0; localX < nodeWidth; localX++)
			{
				int globalX = edit.CellX + localX;
				int globalVertex = globalZ * context.Stride + globalX;
				int localVertex = localZ * nodeWidth + localX;
				heightValues[localVertex] = context.CurrentHeights[globalVertex];
				groundValues[localVertex] = context.CurrentGround[globalVertex];
				cliffValues[localVertex] = context.CurrentCliff[globalVertex];
				if (!mask[localVertex])
				{
					continue;
				}

				float targetHeight = RoundToStep(context.TargetHeights[globalVertex], MacroHeightStep);
				int nextGround = context.GroundVisible[globalVertex] ? edit.SwatchIndex : context.CurrentGround[globalVertex];
				int nextCliff = context.CliffVisible[globalVertex] ? edit.CliffSwatchIndex : context.CurrentCliff[globalVertex];
				if (MathF.Abs(context.CurrentHeights[globalVertex] - targetHeight) > 0.0001f
				    || context.CurrentGround[globalVertex] != nextGround
				    || context.CurrentCliff[globalVertex] != nextCliff)
				{
					changed = true;
				}

				context.CurrentHeights[globalVertex] = targetHeight;
				context.CurrentGround[globalVertex] = nextGround;
				context.CurrentCliff[globalVertex] = nextCliff;
				heightValues[localVertex] = targetHeight;
				groundValues[localVertex] = nextGround;
				cliffValues[localVertex] = nextCliff;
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
			VertexHeights = heightValues,
			GroundMaterials = groundValues,
			CliffMaterials = cliffValues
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

				float currentHeight = context.CurrentHeights[globalVertex];
				float targetHeight = context.TargetHeights[globalVertex];
				float delta = Math.Clamp(targetHeight - currentHeight, -MaxMicroHeightDelta, MaxMicroHeightDelta);
				float adjustedHeight = currentHeight + delta;
				if (MathF.Abs(currentHeight - adjustedHeight) > 0.0001f)
				{
					changed = true;
				}

				context.CurrentHeights[globalVertex] = adjustedHeight;
				values[localVertex] = adjustedHeight;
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
			groundCovered[vertex] = !context.GroundVisible[vertex] || context.CurrentGround[vertex] == context.TargetGround[vertex];
			cliffCovered[vertex] = !context.CliffVisible[vertex] || context.CurrentCliff[vertex] == context.TargetCliff[vertex];
		}

		int minimumFloodVertices = Math.Max(FloodFillMinimumVertices, coarseSpan * coarseSpan);
		int[] cursorSizes = { coarseSpan, mediumSpan, fineSpan, 2, 1 };
		for (int scaleIndex = 0; scaleIndex < sizes.Length; scaleIndex++)
		{
			TryApplyFloodFillCandidates(context, PaintChannel.Ground, groundCovered, cursorSizes, minimumFloodVertices);
			TryApplyFloodFillCandidates(context, PaintChannel.Cliff, cliffCovered, cursorSizes, minimumFloodVertices);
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
			SortAndExecutePaintUniform(context, edits, groundCovered, cliffCovered);
		}

		TryApplyFloodFillCandidates(context, PaintChannel.Ground, groundCovered, cursorSizes, minimumFloodVertices);
		TryApplyFloodFillCandidates(context, PaintChannel.Cliff, cliffCovered, cursorSizes, minimumFloodVertices);
		BuildPaintRepair(context, fineSpan, groundCovered, cliffCovered);
	}

	private static void TryApplyFloodFillCandidates(
		BuildContext context,
		PaintChannel channel,
		bool[] covered,
		int[] cursorSizes,
		int minimumVertexCount)
	{
		int[] currentMaterials = channel == PaintChannel.Ground ? context.CurrentGround : context.CurrentCliff;
		int[] targetMaterials = channel == PaintChannel.Ground ? context.TargetGround : context.TargetCliff;
		bool isCliff = channel == PaintChannel.Cliff;
		var queue = new Queue<int>();
		int safety = context.VertexCount + 1;
		while (safety-- > 0)
		{
			PlannedEdit? bestEdit = null;
			List<int>? bestComponent = null;
			float bestCost = float.MaxValue;
			int bestSequence = int.MaxValue;
			var visited = new bool[context.VertexCount];
			for (int startVertex = 0; startVertex < context.VertexCount; startVertex++)
			{
				if (visited[startVertex] || !IsVertexVisible(context, channel, startVertex))
				{
					continue;
				}

				int sourceMaterial = currentMaterials[startVertex];
				var component = new List<int>();
				var targetCounts = new Dictionary<int, int>();
				queue.Clear();
				queue.Enqueue(startVertex);
				visited[startVertex] = true;
				int clickVertex = -1;
				int clickBoundaryDistance = -1;
				int startX = startVertex % context.Stride;
				int startZ = startVertex / context.Stride;
				int minX = startX;
				int maxX = startX;
				int minZ = startZ;
				int maxZ = startZ;
				while (queue.Count > 0)
				{
					int vertex = queue.Dequeue();
					component.Add(vertex);
					int x = vertex % context.Stride;
					int z = vertex / context.Stride;
					minX = Math.Min(minX, x);
					maxX = Math.Max(maxX, x);
					minZ = Math.Min(minZ, z);
					maxZ = Math.Max(maxZ, z);
					int targetMaterial = targetMaterials[vertex];
					IncrementCount(targetCounts, targetMaterial);
					int boundaryDistance = GetFloodClickBoundaryDistance(context, vertex, isCliff);
					if (boundaryDistance > clickBoundaryDistance)
					{
						clickBoundaryDistance = boundaryDistance;
						clickVertex = vertex;
					}

					TryEnqueueFloodNeighbor(context, currentMaterials, isCliff, visited, queue, vertex, x - 1, z);
					TryEnqueueFloodNeighbor(context, currentMaterials, isCliff, visited, queue, vertex, x + 1, z);
					TryEnqueueFloodNeighbor(context, currentMaterials, isCliff, visited, queue, vertex, x, z - 1);
					TryEnqueueFloodNeighbor(context, currentMaterials, isCliff, visited, queue, vertex, x, z + 1);
				}

				if (clickVertex < 0 || component.Count < minimumVertexCount || targetCounts.Count == 0)
				{
					continue;
				}

				int dominantMaterial = GetMajorityKey(targetCounts);
				if (dominantMaterial == sourceMaterial)
				{
					continue;
				}

				int dominantCount = targetCounts[dominantMaterial];
				int corruptCount = component.Count - dominantCount;
				if (dominantCount == 0 || corruptCount > dominantCount * FloodFillMaxCorruptionToCorrectRatio)
				{
					continue;
				}

				if (FloodFillAreaCloselyFitsCursor(context, component, minX, minZ, maxX, maxZ, cursorSizes))
				{
					continue;
				}

				int clickX = clickVertex % context.Stride;
				int clickZ = clickVertex / context.Stride;
				float worldX = (clickX - context.Width * 0.5f) * QuadSize;
				float worldZ = (clickZ - context.Depth * 0.5f) * QuadSize;
				var edit = new PlannedEdit
				{
					Kind = EditKind.PaintFloodFill,
					Tool = "FloodFill",
					ToolFamily = "FloodFill",
					BlockMode = false,
					BlockLevelHeight = 2f,
					BrushRadius = context.Cursor.BrushRadius,
					BrushStrength = context.Cursor.BrushStrength,
					Square = context.Cursor.Square,
					Channel = channel,
					MaterialSwatch = dominantMaterial,
					SwatchIndex = dominantMaterial,
					CliffSwatchIndex = channel == PaintChannel.Cliff ? dominantMaterial : 0,
					CellX = minX,
					CellZ = minZ,
					CellWidth = maxX - minX,
					CellDepth = maxZ - minZ,
					WorldX = worldX,
					WorldY = context.CurrentHeights[clickVertex],
					WorldZ = worldZ,
					Sequence = NextSequence(context)
				};
				float cost = CalculateCognitiveCost(edit, context.Cursor, context.MapSpan);
				if (cost < bestCost - 0.0001f || (MathF.Abs(cost - bestCost) <= 0.0001f && edit.Sequence < bestSequence))
				{
					bestCost = cost;
					bestSequence = edit.Sequence;
					bestEdit = edit;
					bestComponent = component;
				}
			}

			if (bestEdit == null || bestComponent == null)
			{
				return;
			}

			TerrainTutorialPatch? patch = ApplyPaintFloodFill(context, bestEdit, bestComponent, covered);
			if (patch == null)
			{
				continue;
			}

			EmitPatch(context, bestEdit, patch);
			UpdateCursor(context.Cursor, bestEdit);
		}
	}

	private static void TryEnqueueFloodNeighbor(
		BuildContext context,
		int[] currentMaterials,
		bool isCliff,
		bool[] visited,
		Queue<int> queue,
		int currentVertex,
		int nextX,
		int nextZ)
	{
		if (nextX < 0 || nextZ < 0 || nextX > context.Width || nextZ > context.Depth)
		{
			return;
		}

		int nextVertex = nextZ * context.Stride + nextX;
		bool nextVisible = isCliff ? context.CliffVisible[nextVertex] : context.GroundVisible[nextVertex];
		if (!nextVisible || visited[nextVertex] || currentMaterials[nextVertex] != currentMaterials[currentVertex])
		{
			return;
		}

		if (!isCliff && MathF.Abs(context.CurrentHeights[nextVertex] - context.CurrentHeights[currentVertex]) >= 1.0f)
		{
			return;
		}

		visited[nextVertex] = true;
		queue.Enqueue(nextVertex);
	}

	private static int GetFloodClickBoundaryDistance(BuildContext context, int vertex, bool isCliff)
	{
		int vertexX = vertex % context.Stride;
		int vertexZ = vertex / context.Stride;
		int cellX = Math.Min(vertexX, context.Width - 1);
		int cellZ = Math.Min(vertexZ, context.Depth - 1);
		int nw = cellZ * context.Stride + cellX;
		float hNw = context.CurrentHeights[nw];
		float hNe = context.CurrentHeights[nw + 1];
		float hSw = context.CurrentHeights[nw + context.Stride];
		float hSe = context.CurrentHeights[nw + context.Stride + 1];
		float maxH = MathF.Max(MathF.Max(hNw, hNe), MathF.Max(hSw, hSe));
		float minH = MathF.Min(MathF.Min(hNw, hNe), MathF.Min(hSw, hSe));
		bool cellIsCliff = maxH - minH > 1.5f;
		if (cellIsCliff != isCliff)
		{
			return -1;
		}

		return Math.Min(Math.Min(cellX, context.Width - 1 - cellX), Math.Min(cellZ, context.Depth - 1 - cellZ));
	}

	private static bool FloodFillAreaCloselyFitsCursor(
		BuildContext context,
		List<int> component,
		int minX,
		int minZ,
		int maxX,
		int maxZ,
		int[] cursorSizes)
	{
		int boundingWidth = maxX - minX + 1;
		int boundingDepth = maxZ - minZ + 1;
		for (int sizeIndex = 0; sizeIndex < cursorSizes.Length; sizeIndex++)
		{
			int size = cursorSizes[sizeIndex];
			int maskSpan = size + 1;
			if (boundingWidth > maskSpan || boundingDepth > maskSpan)
			{
				continue;
			}

			for (int shapeIndex = 0; shapeIndex < 2; shapeIndex++)
			{
				var candidate = new PlannedEdit
				{
					CellX = 0,
					CellZ = 0,
					CellWidth = size,
					CellDepth = size,
					Square = shapeIndex == 0
				};
				bool[] mask = BuildNodeMask(candidate);
				int maskCount = 0;
				for (int index = 0; index < mask.Length; index++)
				{
					if (mask[index])
					{
						maskCount++;
					}
				}

				int maxOffsetX = maskSpan - boundingWidth;
				int maxOffsetZ = maskSpan - boundingDepth;
				for (int offsetZ = 0; offsetZ <= maxOffsetZ; offsetZ++)
				{
					for (int offsetX = 0; offsetX <= maxOffsetX; offsetX++)
					{
						int intersection = 0;
						for (int index = 0; index < component.Count; index++)
						{
							int vertex = component[index];
							int localX = vertex % context.Stride - minX + offsetX;
							int localZ = vertex / context.Stride - minZ + offsetZ;
							if (mask[localZ * maskSpan + localX])
							{
								intersection++;
							}
						}

						float union = component.Count + maskCount - intersection;
						float overlap = union > 0f ? intersection / union : 0f;
						if (overlap >= FloodFillMaxCursorFitIoU)
						{
							return true;
						}
					}
				}
			}
		}

		return false;
	}

	private static TerrainTutorialPatch? ApplyPaintFloodFill(
		BuildContext context,
		PlannedEdit edit,
		List<int> component,
		bool[] covered)
	{
		int[] currentMaterials = edit.Channel == PaintChannel.Ground ? context.CurrentGround : context.CurrentCliff;
		int[] targetMaterials = edit.Channel == PaintChannel.Ground ? context.TargetGround : context.TargetCliff;
		bool changed = false;
		for (int index = 0; index < component.Count; index++)
		{
			int vertex = component[index];
			if (currentMaterials[vertex] == edit.MaterialSwatch)
			{
				continue;
			}

			currentMaterials[vertex] = edit.MaterialSwatch;
			covered[vertex] = targetMaterials[vertex] == edit.MaterialSwatch;
			changed = true;
		}

		if (!changed)
		{
			return null;
		}

		int vertexWidth = edit.CellWidth + 1;
		int vertexDepth = edit.CellDepth + 1;
		var values = new int[vertexWidth * vertexDepth];
		for (int localZ = 0; localZ < vertexDepth; localZ++)
		{
			int globalZ = edit.CellZ + localZ;
			for (int localX = 0; localX < vertexWidth; localX++)
			{
				int globalVertex = globalZ * context.Stride + edit.CellX + localX;
				values[localZ * vertexWidth + localX] = currentMaterials[globalVertex];
			}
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

	private static void BuildPaintRepair(BuildContext context, int fineSpan, bool[] groundCovered, bool[] cliffCovered)
	{
		int[] repairSizes = { Math.Max(2, fineSpan), 2, 1 };
		for (int sizeIndex = 0; sizeIndex < repairSizes.Length; sizeIndex++)
		{
			int size = repairSizes[sizeIndex];
			var edits = new List<PlannedEdit>();
			CollectPaintRepairOps(context, PaintChannel.Ground, size, 0, edits);
			CollectPaintRepairOps(context, PaintChannel.Cliff, size, context.DefaultCliff, edits);
			SortAndExecutePaintUniform(context, edits, groundCovered, cliffCovered);
			edits.Clear();
			CollectPaintRepairOps(context, PaintChannel.Ground, size, -1, edits);
			CollectPaintRepairOps(context, PaintChannel.Cliff, size, -1, edits);
			SortAndExecutePaintUniform(context, edits, groundCovered, cliffCovered);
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
				bool hasMismatch = false;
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
						if (!IsVertexVisible(context, channel, globalVertex))
						{
							continue;
						}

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
							hasMismatch = true;
						}
					}
				}

				if (!hasMismatch || totalNodes == 0 || counts.Count == 0)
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
		int[] currentMaterials = channel == PaintChannel.Ground ? context.CurrentGround : context.CurrentCliff;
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
						if (!IsVertexVisible(context, channel, globalVertex))
						{
							continue;
						}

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
						if (IsVertexVisible(context, channel, globalVertex)
						    && targetMaterials[globalVertex] == dominantMaterial
						    && currentMaterials[globalVertex] != dominantMaterial)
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

	private static void SortAndExecutePaintUniform(BuildContext context, List<PlannedEdit> edits, bool[] groundCovered, bool[] cliffCovered)
	{
		if (edits.Count == 0)
		{
			return;
		}

		List<PlannedEdit> sorted = SortEdits(edits, context.Cursor, context.MapSpan);
		foreach (PlannedEdit edit in sorted)
		{
			bool[] covered = edit.Channel == PaintChannel.Ground ? groundCovered : cliffCovered;
			TerrainTutorialPatch? patch = ApplyPaintUniform(context, edit, covered);
			if (patch == null)
			{
				continue;
			}

			EmitPatch(context, edit, patch);
			UpdateCursor(context.Cursor, edit);
		}
	}


	private static TerrainTutorialPatch? ApplyPaintUniform(BuildContext context, PlannedEdit edit, bool[] covered)
	{
		int[] currentMaterials = edit.Channel == PaintChannel.Ground ? context.CurrentGround : context.CurrentCliff;
		int[] targetMaterials = edit.Channel == PaintChannel.Ground ? context.TargetGround : context.TargetCliff;
		int nodeWidth = edit.CellWidth + 1;
		int nodeHeight = edit.CellDepth + 1;
		bool[] mask = BuildNodeMask(edit);
		bool canApply = false;
		for (int localZ = 0; localZ < nodeHeight && !canApply; localZ++)
		{
			int globalZ = edit.CellZ + localZ;
			for (int localX = 0; localX < nodeWidth; localX++)
			{
				if (!mask[localZ * nodeWidth + localX])
				{
					continue;
				}

				int globalVertex = globalZ * context.Stride + edit.CellX + localX;
				if (IsVertexVisible(context, edit.Channel, globalVertex)
				    && targetMaterials[globalVertex] == edit.MaterialSwatch
				    && currentMaterials[globalVertex] != edit.MaterialSwatch)
				{
					canApply = true;
					break;
				}
			}
		}

		if (!canApply)
		{
			return null;
		}

		var values = new int[nodeWidth * nodeHeight];
		for (int localZ = 0; localZ < nodeHeight; localZ++)
		{
			int globalZ = edit.CellZ + localZ;
			for (int localX = 0; localX < nodeWidth; localX++)
			{
				int globalX = edit.CellX + localX;
				int globalVertex = globalZ * context.Stride + globalX;
				int localVertex = localZ * nodeWidth + localX;
				values[localVertex] = currentMaterials[globalVertex];
				if (!mask[localVertex] || !IsVertexVisible(context, edit.Channel, globalVertex))
				{
					continue;
				}

				int newMaterial = edit.MaterialSwatch;
				if (targetMaterials[globalVertex] == newMaterial)
				{
					covered[globalVertex] = true;
				}

				currentMaterials[globalVertex] = newMaterial;
				values[localVertex] = newMaterial;
			}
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
				GroundSwatchIndex = -1,
				CliffSwatchIndex = -1,
				WaterProfileIndex = -1,
				PaintChannel = string.Empty,
				BlockMode = false,
				BlockLevelHeight = 2f,
				BrushRadius = edit.BrushRadius,
				BrushStrength = edit.BrushStrength,
				Square = edit.Square,
				PropTemplate = edit.PropTemplate,
				PropRotation = edit.PropRotation,
				PropScale = edit.PropScale,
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

		if (differs)
		{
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

		context.Replay.Events.Add(new TerrainTutorialEvent
		{
			Kind = "mode",
			Tool = "Raise"
		});
	}

	private static void EmitPatch(BuildContext context, PlannedEdit edit, TerrainTutorialPatch? patch)
	{
		if (patch == null)
		{
			return;
		}

		int groundSwatchIndex = -1;
		int cliffSwatchIndex = -1;
		int waterProfileIndex = -1;
		string paintChannel = string.Empty;
		if (edit.Kind == EditKind.HeightUniform || edit.Kind == EditKind.HeightMacroExact)
		{
			groundSwatchIndex = edit.SwatchIndex;
			cliffSwatchIndex = edit.CliffSwatchIndex;
			paintChannel = "Both";
		}
		else if (edit.Tool == "PaintTexture" || edit.Tool == "FloodFill")
		{
			if (edit.Channel == PaintChannel.Ground)
			{
				groundSwatchIndex = edit.MaterialSwatch;
				paintChannel = "Ground";
			}
			else
			{
				cliffSwatchIndex = edit.MaterialSwatch;
				paintChannel = "Cliff";
			}
		}
		else if (edit.Tool == "Water")
		{
			waterProfileIndex = edit.SwatchIndex;
		}

		context.Replay.Events.Add(new TerrainTutorialEvent
		{
			Kind = "patch",
			Tool = edit.Tool,
			SwatchIndex = edit.SwatchIndex,
			GroundSwatchIndex = groundSwatchIndex,
			CliffSwatchIndex = cliffSwatchIndex,
			WaterProfileIndex = waterProfileIndex,
			WaterHeight = 0.9f,
			PaintChannel = paintChannel,
			BrushRadius = edit.BrushRadius,
			BrushStrength = edit.BrushStrength,
			Square = edit.Square,
			BlockMode = edit.BlockMode,
			BlockLevelHeight = edit.BlockLevelHeight,
			ExactHeight = edit.ExactHeight,
			PropTemplate = edit.PropTemplate,
			PropRotation = edit.PropRotation,
			PropScale = edit.PropScale,
			WorldX = edit.WorldX,
			WorldY = edit.WorldY,
			WorldZ = edit.WorldZ,
			Patch = patch
		});
	}

	private static void FinalizeTimeline(BuildContext context)
	{
		var state = new TimelineState
		{
			Context = context,
			Time = context.ActionDuration,
			CurrentConfig = new TerrainTutorialToolConfig
			{
				Tool = "Raise",
				BlockMode = false,
				BlockLevelHeight = 2f,
				ExactHeight = 0f,
				BrushRadius = 2f,
				BrushStrength = 0.5f,
				Square = true,
				GroundSwatchIndex = 0,
				CliffSwatchIndex = context.DefaultCliff,
				WaterProfileIndex = 0,
				WaterHeight = 0.9f,
				PaintChannel = "Both",
				PropTemplate = string.Empty,
				PropRotation = 0f,
				PropScale = 1f
			}
		};

		var rawEvents = new List<TerrainTutorialEvent>(context.Replay.Events);
		foreach (TerrainTutorialEvent rawEvent in rawEvents)
		{
			TerrainTutorialToolConfig targetConfig;
			if (rawEvent.Kind == "mode")
			{
				targetConfig = state.CurrentConfig.Clone();
				targetConfig.Tool = rawEvent.Tool;
				TransitionConfig(state, targetConfig);
				continue;
			}

			targetConfig = BuildTargetConfig(state.CurrentConfig, rawEvent);
			TransitionConfig(state, targetConfig);
			rawEvent.Time = state.Time;
			rawEvent.ToolConfigHash = state.CurrentConfig.ComputeHash();
			state.Events.Add(rawEvent);
			double eventTime = state.Time;
			if (rawEvent.Tool == "Water")
			{
				state.Time = eventTime + Math.Max(state.Context.ActionDuration, WaterBasinDelaySeconds);
			}
			else
			{
				state.Time = eventTime + state.Context.ActionDuration;
			}
		}

		context.Replay.Events = state.Events;
		MarkHeightDrags(context.Replay.Events);
	}

	private static void MarkHeightDrags(List<TerrainTutorialEvent> events)
	{
		int chainLastIndex = -1;
		for (int index = 0; index < events.Count; index++)
		{
			TerrainTutorialEvent tutorialEvent = events[index];
			bool isHeightPatch = tutorialEvent.Kind == "patch"
				&& tutorialEvent.Tool == "Height"
				&& tutorialEvent.Patch != null;
			if (!isHeightPatch)
			{
				FinishHeightDragChain(events, ref chainLastIndex);
				continue;
			}

			if (chainLastIndex >= 0)
			{
				TerrainTutorialEvent previous = events[chainLastIndex];
				bool sameConfig = string.Equals(previous.ToolConfigHash, tutorialEvent.ToolConfigHash, StringComparison.Ordinal);
				bool sameHeight = MathF.Abs(previous.ExactHeight - tutorialEvent.ExactHeight) <= 0.0001f;
				bool touching = previous.Patch != null && tutorialEvent.Patch != null && FootprintsTouch(previous.Patch, tutorialEvent.Patch);
				if (sameConfig && sameHeight && touching)
				{
					if (string.IsNullOrEmpty(previous.DragPhase))
					{
						previous.DragPhase = "start";
					}

					tutorialEvent.DragPhase = "drag";
					chainLastIndex = index;
					continue;
				}

				FinishHeightDragChain(events, ref chainLastIndex);
			}

			chainLastIndex = index;
		}

		FinishHeightDragChain(events, ref chainLastIndex);
	}

	private static void FinishHeightDragChain(List<TerrainTutorialEvent> events, ref int chainLastIndex)
	{
		if (chainLastIndex >= 0
		    && chainLastIndex < events.Count
		    && string.Equals(events[chainLastIndex].DragPhase, "drag", StringComparison.Ordinal))
		{
			events[chainLastIndex].DragPhase = "end";
		}

		chainLastIndex = -1;
	}

	private static bool FootprintsTouch(TerrainTutorialPatch first, TerrainTutorialPatch second)
	{
		bool touchesX = first.CellX <= second.CellX + second.CellWidth && second.CellX <= first.CellX + first.CellWidth;
		bool touchesZ = first.CellZ <= second.CellZ + second.CellDepth && second.CellZ <= first.CellZ + first.CellDepth;
		return touchesX && touchesZ;
	}

	private static TerrainTutorialToolConfig BuildTargetConfig(TerrainTutorialToolConfig currentConfig, TerrainTutorialEvent rawEvent)
	{
		TerrainTutorialToolConfig target = currentConfig.Clone();
		if (rawEvent.Kind == "prop" || rawEvent.Tool == "PlaceProp")
		{
			target.Tool = "PlaceProp";
			if (rawEvent.Prop != null)
			{
				target.PropTemplate = rawEvent.Prop.TemplateId;
				target.PropRotation = rawEvent.Prop.RotationY;
				target.PropScale = rawEvent.Prop.Scale;
			}
			else
			{
				target.PropTemplate = rawEvent.PropTemplate;
				target.PropRotation = rawEvent.PropRotation;
				target.PropScale = rawEvent.PropScale;
			}

			target.BlockMode = false;
			target.BlockLevelHeight = 2f;
			target.BrushRadius = rawEvent.BrushRadius;
			target.BrushStrength = rawEvent.BrushStrength;
			target.Square = rawEvent.Square;
			return target;
		}

		if (string.IsNullOrEmpty(rawEvent.Tool))
		{
			return target;
		}

		target.Tool = rawEvent.Tool;
		if (rawEvent.Tool == "Height")
		{
			target.BlockMode = false;
			target.BlockLevelHeight = 2f;
			target.BrushRadius = rawEvent.BrushRadius;
			target.BrushStrength = rawEvent.BrushStrength;
			target.Square = rawEvent.Square;
			target.ExactHeight = rawEvent.ExactHeight;
			target.PaintChannel = "Both";
			if (rawEvent.GroundSwatchIndex >= 0)
			{
				target.GroundSwatchIndex = rawEvent.GroundSwatchIndex;
			}

			if (rawEvent.CliffSwatchIndex >= 0)
			{
				target.CliffSwatchIndex = rawEvent.CliffSwatchIndex;
			}
		}
		else if (rawEvent.Tool == "Raise" || rawEvent.Tool == "Lower")
		{
			target.BlockMode = false;
			target.BlockLevelHeight = 2f;
			target.BrushRadius = rawEvent.BrushRadius;
			target.BrushStrength = rawEvent.BrushStrength;
			target.Square = rawEvent.Square;
		}
		else if (rawEvent.Tool == "PaintTexture")
		{
			target.BlockMode = false;
			target.BlockLevelHeight = 2f;
			target.BrushRadius = rawEvent.BrushRadius;
			target.BrushStrength = rawEvent.BrushStrength;
			target.Square = rawEvent.Square;
			if (rawEvent.GroundSwatchIndex >= 0)
			{
				target.GroundSwatchIndex = rawEvent.GroundSwatchIndex;
			}

			if (rawEvent.CliffSwatchIndex >= 0)
			{
				target.CliffSwatchIndex = rawEvent.CliffSwatchIndex;
			}

			if (!string.IsNullOrEmpty(rawEvent.PaintChannel))
			{
				target.PaintChannel = rawEvent.PaintChannel;
			}
		}
		else if (rawEvent.Tool == "FloodFill")
		{
			if (rawEvent.GroundSwatchIndex >= 0)
			{
				target.GroundSwatchIndex = rawEvent.GroundSwatchIndex;
			}

			if (rawEvent.CliffSwatchIndex >= 0)
			{
				target.CliffSwatchIndex = rawEvent.CliffSwatchIndex;
			}
		}
		else if (rawEvent.Tool == "Water")
		{
			target.BlockMode = false;
			target.BlockLevelHeight = 2f;
			target.BrushRadius = rawEvent.BrushRadius;
			target.BrushStrength = rawEvent.BrushStrength;
			target.Square = rawEvent.Square;
			if (rawEvent.WaterProfileIndex >= 0)
			{
				target.WaterProfileIndex = rawEvent.WaterProfileIndex;
			}
		}
		else if (rawEvent.Tool == "PaintPathing")
		{
			target.BlockMode = false;
			target.BlockLevelHeight = 2f;
			target.BrushRadius = rawEvent.BrushRadius;
			target.BrushStrength = rawEvent.BrushStrength;
			target.Square = rawEvent.Square;
		}
		else
		{
			target.BlockMode = rawEvent.BlockMode;
			target.BlockLevelHeight = rawEvent.BlockLevelHeight;
			target.BrushRadius = rawEvent.BrushRadius;
			target.BrushStrength = rawEvent.BrushStrength;
			target.Square = rawEvent.Square;
		}

		return target;
	}

	private static void TransitionConfig(TimelineState state, TerrainTutorialToolConfig target)
	{
		if (state.CurrentConfig.Tool != target.Tool)
		{
			TerrainTutorialToolConfig next = state.CurrentConfig.Clone();
			next.Tool = target.Tool;
			string targetModule = GetToolModule(target.Tool);
			if (!string.Equals(state.CurrentModule, targetModule, StringComparison.Ordinal)
			    && ShouldUseUxRoute(state, next, "tool"))
			{
				EmitModuleSwitch(state, targetModule);
			}

			CommitConfigAdjustment(
				state,
				next,
				"tool",
				DescribeToolShortcut(target.Tool),
				GetToolButtonName(target.Tool),
				"tool",
				0,
				0f);
			state.CurrentModule = targetModule;
		}

		if (state.CurrentConfig.PaintChannel != target.PaintChannel)
		{
			TerrainTutorialToolConfig next = state.CurrentConfig.Clone();
			next.PaintChannel = target.PaintChannel;
			CommitConfigAdjustment(
				state,
				next,
				"paintChannel",
				$"Q  Paint surface: {target.PaintChannel}",
				target.PaintChannel == "Cliff" ? "ChkApplyCliffTexture" : "ChkApplyGroundTexture",
				"paint_channel",
				target.PaintChannel == "Cliff" ? 2 : target.PaintChannel == "Both" ? 1 : 0,
				0f);
		}

		if (state.CurrentConfig.GroundSwatchIndex != target.GroundSwatchIndex)
		{
			TerrainTutorialToolConfig next = state.CurrentConfig.Clone();
			next.GroundSwatchIndex = target.GroundSwatchIndex;
			CommitConfigAdjustment(
				state,
				next,
				"groundSwatch",
				string.Empty,
				$"Swatch{target.GroundSwatchIndex + 1}",
				"swatch",
				target.GroundSwatchIndex,
				0f);
		}

		if (state.CurrentConfig.CliffSwatchIndex != target.CliffSwatchIndex)
		{
			TerrainTutorialToolConfig next = state.CurrentConfig.Clone();
			next.CliffSwatchIndex = target.CliffSwatchIndex;
			CommitConfigAdjustment(
				state,
				next,
				"cliffSwatch",
				string.Empty,
				$"Swatch{target.CliffSwatchIndex + 1}",
				"swatch",
				target.CliffSwatchIndex,
				0f);
		}

		if (MathF.Abs(state.CurrentConfig.BrushRadius - target.BrushRadius) > 0.0001f)
		{
			TerrainTutorialToolConfig next = state.CurrentConfig.Clone();
			next.BrushRadius = target.BrushRadius;
			CommitConfigAdjustment(
				state,
				next,
				"brushRadius",
				$"Shift + MouseWheel / [ ]  Brush size: {FormatDisplayNumber(target.BrushRadius)}",
				"SldBrushSize",
				"slider",
				-1,
				target.BrushRadius);
		}

		if (MathF.Abs(state.CurrentConfig.BrushStrength - target.BrushStrength) > 0.0001f)
		{
			TerrainTutorialToolConfig next = state.CurrentConfig.Clone();
			next.BrushStrength = target.BrushStrength;
			CommitConfigAdjustment(
				state,
				next,
				"brushStrength",
				$"Ctrl + MouseWheel / - =  Brush strength: {FormatDisplayNumber(target.BrushStrength)}",
				"SldBrushStrength",
				"slider",
				-1,
				target.BrushStrength);
		}

		if (state.CurrentConfig.Square != target.Square)
		{
			TerrainTutorialToolConfig next = state.CurrentConfig.Clone();
			next.Square = target.Square;
			CommitConfigAdjustment(
				state,
				next,
				"square",
				$"B  Brush shape: {(target.Square ? "Square" : "Circle")}",
				"BtnBrushShape",
				"brush_shape",
				-1,
				target.Square ? 1f : 0f);
		}

		if (state.CurrentConfig.BlockMode != target.BlockMode)
		{
			TerrainTutorialToolConfig next = state.CurrentConfig.Clone();
			next.BlockMode = target.BlockMode;
			CommitConfigAdjustment(
				state,
				next,
				"blockMode",
				$"M  Block mode: {(target.BlockMode ? "On" : "Off")}",
				"ChkBlockMode",
				"toggle",
				-1,
				target.BlockMode ? 1f : 0f);
		}

		if (MathF.Abs(state.CurrentConfig.BlockLevelHeight - target.BlockLevelHeight) > 0.0001f)
		{
			TerrainTutorialToolConfig next = state.CurrentConfig.Clone();
			next.BlockLevelHeight = target.BlockLevelHeight;
			CommitConfigAdjustment(
				state,
				next,
				"blockLevelHeight",
				$"Alt + MouseWheel  Block step: {FormatDisplayNumber(target.BlockLevelHeight)}m",
				"SldBlockStep",
				"slider",
				-1,
				target.BlockLevelHeight);
		}

		if (MathF.Abs(state.CurrentConfig.ExactHeight - target.ExactHeight) > 0.0001f)
		{
			TerrainTutorialToolConfig next = state.CurrentConfig.Clone();
			next.ExactHeight = target.ExactHeight;
			CommitConfigAdjustment(
				state,
				next,
				"exactHeight",
				$"Alt + MouseWheel  Height: {FormatDisplayNumber(target.ExactHeight)}m",
				"SldHeight",
				"slider",
				-1,
				target.ExactHeight);
		}

		if (state.CurrentConfig.WaterProfileIndex != target.WaterProfileIndex)
		{
			TerrainTutorialToolConfig next = state.CurrentConfig.Clone();
			next.WaterProfileIndex = target.WaterProfileIndex;
			CommitConfigAdjustment(
				state,
				next,
				"waterProfile",
				string.Empty,
				"OptWaterMode",
				"water_profile",
				target.WaterProfileIndex,
				0f);
		}

		if (!string.Equals(state.CurrentConfig.PropTemplate, target.PropTemplate, StringComparison.Ordinal))
		{
			TerrainTutorialToolConfig next = state.CurrentConfig.Clone();
			next.PropTemplate = target.PropTemplate;
			CommitConfigAdjustment(
				state,
				next,
				"propTemplate",
				string.Empty,
				"OptCategoryItems",
				"prop_template",
				0,
				0f);
		}

		if (MathF.Abs(state.CurrentConfig.PropRotation - target.PropRotation) > 0.0001f)
		{
			TerrainTutorialToolConfig next = state.CurrentConfig.Clone();
			next.PropRotation = target.PropRotation;
			CommitConfigAdjustment(
				state,
				next,
				"propRotation",
				$"Shift + MouseWheel  Rotation: {FormatDisplayNumber(target.PropRotation)} deg",
				"SldPlacementRotate",
				"slider",
				-1,
				target.PropRotation);
		}

		if (MathF.Abs(state.CurrentConfig.PropScale - target.PropScale) > 0.0001f)
		{
			TerrainTutorialToolConfig next = state.CurrentConfig.Clone();
			next.PropScale = target.PropScale;
			CommitConfigAdjustment(
				state,
				next,
				"propScale",
				$"Alt + MouseWheel  Scale: {FormatDisplayNumber(target.PropScale)}x",
				"SldPlacementScale",
				"slider",
				-1,
				target.PropScale);
		}
	}

	private static void EmitModuleSwitch(TimelineState state, string module)
	{
		double actionTime = state.Time + UxAdjustmentDuration;
		state.Events.Add(new TerrainTutorialEvent
		{
			Kind = "module",
			Time = actionTime,
			ToolConfigHash = state.CurrentConfig.ComputeHash(),
			Module = module,
			AdjustmentField = "module",
			AdjustmentRoute = "ux",
			UxControlName = "OptModule",
			UxAction = "module",
			SwatchIndex = -1,
			GroundSwatchIndex = -1,
			CliffSwatchIndex = -1,
			WaterProfileIndex = -1,
			PaintChannel = string.Empty
		});
		state.Time = actionTime + state.Context.ActionDuration;
		state.CurrentModule = module;
	}

	private static bool ShouldUseUxRoute(
		TimelineState state,
		TerrainTutorialToolConfig nextConfig,
		string field)
	{
		if (!FieldHasHotkey(field))
		{
			return true;
		}

		if (field == "tool" && string.IsNullOrEmpty(DescribeToolShortcut(nextConfig.Tool)))
		{
			return true;
		}

		string hash = nextConfig.ComputeHash();
		if (!state.LastConfigUseTimeByHash.TryGetValue(hash, out double lastUseTime))
		{
			return true;
		}

		return state.Time - lastUseTime > ToolConfigUxDebounceSeconds;
	}

	private static void CommitConfigAdjustment(
		TimelineState state,
		TerrainTutorialToolConfig nextConfig,
		string field,
		string hotkeyLabel,
		string uxControlName,
		string uxAction,
		int uxIndex,
		float uxValue)
	{
		string hash = nextConfig.ComputeHash();
		bool hasHotkey = FieldHasHotkey(field) && (field != "tool" || !string.IsNullOrEmpty(hotkeyLabel));
		bool useUx = ShouldUseUxRoute(state, nextConfig, field);

		double actionTime;
		var adjustmentEvent = new TerrainTutorialEvent
		{
			Kind = "tool_adjust",
			Tool = nextConfig.Tool,
			ToolConfigHash = hash,
			AdjustmentField = field,
			AdjustmentRoute = useUx ? "ux" : "hotkey",
			HotkeyLabel = hasHotkey ? hotkeyLabel : string.Empty,
			UxControlName = useUx ? uxControlName : string.Empty,
			UxAction = useUx ? uxAction : string.Empty,
			UxIndex = useUx ? uxIndex : -1,
			UxValue = uxValue,
			SwatchIndex = -1,
			GroundSwatchIndex = nextConfig.GroundSwatchIndex,
			CliffSwatchIndex = nextConfig.CliffSwatchIndex,
			WaterProfileIndex = nextConfig.WaterProfileIndex,
			WaterHeight = nextConfig.WaterHeight,
			PaintChannel = nextConfig.PaintChannel,
			BrushRadius = nextConfig.BrushRadius,
			BrushStrength = nextConfig.BrushStrength,
			Square = nextConfig.Square,
			BlockMode = nextConfig.BlockMode,
			BlockLevelHeight = nextConfig.BlockLevelHeight,
			ExactHeight = nextConfig.ExactHeight,
			PropTemplate = nextConfig.PropTemplate,
			PropRotation = nextConfig.PropRotation,
			PropScale = nextConfig.PropScale
		};
		if (useUx)
		{
			actionTime = state.Time + UxAdjustmentDuration;
			adjustmentEvent.Time = actionTime;
			state.Events.Add(adjustmentEvent);
			state.LastConfigUseTimeByHash[hash] = actionTime;
			state.Time = actionTime + state.Context.ActionDuration;
		}
		else
		{
			double earliestHotkeyTime = state.LastHotkeyTime + HotkeyLabelThrottleSeconds;
			actionTime = Math.Max(state.Time, earliestHotkeyTime);
			adjustmentEvent.Time = actionTime;
			state.Events.Add(adjustmentEvent);
			state.LastHotkeyTime = actionTime;
			state.LastConfigUseTimeByHash[hash] = actionTime;
			state.Time = actionTime + state.Context.ActionDuration;
		}

		state.CurrentConfig = nextConfig;
	}

	private static string GetToolModule(string tool)
	{
		return tool switch
		{
			"Raise" or "Lower" or "Height" or "Smooth" or "Plateau" or "Ramp" or "Noise" or "Water" or "HeightFill" => "Terrain",
			"PaintTexture" or "FloodFill" => "TextureDeco",
			"PaintPathing" or "FloodFillPathing" => "Pathing",
			"PlaceUnit" or "PlaceProp" or "PlacePropClump" or "PlaceDecal" or "PlaceItem" or "DeleteObject" or "SelectMove" => "Objects",
			"SelectArea" or "PasteArea" => "Clipboard",
			"DrawCoordinate" => "Coordinates",
			_ => "Terrain"
		};
	}

	private static bool FieldHasHotkey(string field)
	{
		return field == "tool"
		       || field == "paintChannel"
		       || field == "brushRadius"
		       || field == "brushStrength"
		       || field == "square"
		       || field == "blockMode"
		       || field == "blockLevelHeight"
		       || field == "exactHeight"
		       || field == "propRotation"
		       || field == "propScale";
	}

	private static string DescribeToolShortcut(string tool)
	{
		return tool switch
		{
			"Raise" => "1  Raise",
			"Lower" => "2  Lower",
			"Height" => "3  Height",
			"Smooth" => "4  Smooth",
			"Plateau" => "5  Flatten",
			"Ramp" => "6  Ramp",
			"Noise" => "7  Noise",
			"PaintTexture" => "8  Paint Texture",
			"FloodFill" => string.Empty,
			"Water" => "0  Water",
			"PlaceProp" => "9  Place Object",
			"PaintPathing" => "F3  Paint Pathing",
			_ => tool
		};
	}

	private static string GetToolButtonName(string tool)
	{
		return tool switch
		{
			"Raise" => "BtnRaise",
			"Lower" => "BtnLower",
			"Height" => "BtnHeight",
			"Smooth" => "BtnSmooth",
			"Plateau" => "BtnPlateau",
			"Ramp" => "BtnRamp",
			"Noise" => "BtnNoise",
			"PaintTexture" => "BtnTextureBrush",
			"FloodFill" => "BtnFloodFill",
			"Water" => "BtnWater",
			"PlaceProp" => "BtnAddObject",
			"PaintPathing" => "BtnPathingBrush",
			_ => "BtnRaise"
		};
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
		if (edit.ToolFamily == "PaintTexture" || edit.ToolFamily == "FloodFill")
		{
			cursor.SwatchIndex = edit.SwatchIndex;
			cursor.CliffSwatchIndex = edit.CliffSwatchIndex;
			cursor.Channel = edit.Channel;
		}
		else if (edit.ToolFamily == "Height")
		{
			if (edit.Kind == EditKind.HeightUniform || edit.Kind == EditKind.HeightMacroExact)
			{
				cursor.SwatchIndex = edit.SwatchIndex;
				cursor.CliffSwatchIndex = edit.CliffSwatchIndex;
				cursor.Channel = PaintChannel.Both;
			}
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

		if ((edit.ToolFamily == "PaintTexture" || edit.ToolFamily == "FloodFill")
		    && (cursor.ToolFamily == "PaintTexture" || cursor.ToolFamily == "FloodFill"))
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

		if ((edit.Kind == EditKind.HeightUniform || edit.Kind == EditKind.HeightMacroExact) && cursor.ToolFamily == "Height")
		{
			if (cursor.SwatchIndex != edit.SwatchIndex)
			{
				cost += 0.9f;
			}

			if (cursor.CliffSwatchIndex != edit.CliffSwatchIndex)
			{
				cost += 0.5f;
			}

			if (cursor.Channel != PaintChannel.Both)
			{
				cost += 0.3f;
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
