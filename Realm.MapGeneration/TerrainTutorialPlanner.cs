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
	private const double EstimatedUxPointerOverheadSeconds = 0.9;
	private const double EstimatedUxPointerStepSeconds = 0.15;
	private const float ViewportWidth = 1920f;
	private const float ViewportHeight = 1080f;
	private const float CameraPitchDegrees = 55f;
	private const float CameraFieldOfViewDegrees = 75f;
	private const float PointerGlidePixelsPerSecond = 1200f;
	private const float SmallCursorBrushRadius = 4f;
	private const float LargeCursorBrushRadius = 20f;
	private const float SmallCursorZoomScale = 0.5f;
	private const float CameraHeightSettleToleranceFraction = 0.005f;
	private const float ReplayCameraZoomSpeed = 15f;
	private const float CameraPanMarginFraction = 0.15f;
	private const float CameraPanMaxMarginX = 280f;
	private const float CameraPanMaxMarginY = 140f;
	private const float CameraMoveSpeed = 35f;
	private const float ReplayCameraPanSpeedMultiplier = 8f;

	private enum EditKind
	{
		HeightUniform,
		HeightMacroExact,
		HeightSmoothExact,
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
		public int Gain;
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

	private struct ToolConfigState
	{
		public string Tool;
		public bool BlockMode;
		public float BlockLevelHeight;
		public float ExactHeight;
		public float BrushRadius;
		public float BrushStrength;
		public bool Square;
		public int GroundSwatchIndex;
		public int CliffSwatchIndex;
		public int WaterProfileIndex;
		public float WaterHeight;
		public string PaintChannel;
		public string PropTemplate;
		public float PropRotation;
		public float PropScale;

		public static ToolConfigState CreateInitial(int defaultCliff)
		{
			return new ToolConfigState
			{
				Tool = "Raise",
				BlockMode = false,
				BlockLevelHeight = 2f,
				ExactHeight = 0f,
				BrushRadius = 2f,
				BrushStrength = 0.5f,
				Square = true,
				GroundSwatchIndex = 0,
				CliffSwatchIndex = defaultCliff,
				WaterProfileIndex = 0,
				WaterHeight = 0.9f,
				PaintChannel = "Both",
				PropTemplate = string.Empty,
				PropRotation = 0f,
				PropScale = 1f
			};
		}

		public ulong ComputeHashValue()
		{
			return TerrainTutorialToolConfig.ComputeHashValue(
				Tool,
				BlockMode,
				BlockLevelHeight,
				ExactHeight,
				BrushRadius,
				BrushStrength,
				Square,
				GroundSwatchIndex,
				CliffSwatchIndex,
				WaterProfileIndex,
				WaterHeight,
				PaintChannel,
				PropTemplate,
				PropRotation,
				PropScale);
		}

		public string ComputeHashString()
		{
			return ComputeHashValue().ToString("X16", CultureInfo.InvariantCulture);
		}
	}

	private struct TimelineSimulation
	{
		public ToolConfigState Config;
		public string CurrentModule;
		public double Time;
		public double LastHotkeyTime;
		public double LastConfigAdjustmentTime;
	}

	private struct TransitionMetrics
	{
		public int UxAdjustmentCount;
		public int HotkeyAdjustmentCount;
		public bool BrushRadiusChanged;
	}

	private struct ActionCostBreakdown
	{
		public double ScheduleSeconds;
		public double CursorGlideSeconds;
		public double UxPointerSeconds;
		public double CameraPanSeconds;
		public double CameraZoomSeconds;
		public int UxAdjustments;
		public int HotkeyAdjustments;

		public double TotalSeconds => Math.Max(ScheduleSeconds, CursorGlideSeconds + UxPointerSeconds) + CameraPanSeconds + CameraZoomSeconds;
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
		public double PlaybackSpeed;
		public TerrainTutorialReplay Replay;
		public TimelineSimulation Timeline;
		public CursorState Cursor = new();
		public int SequenceCounter;
		public double EstimatedVideoSeconds;
		public double EstimatedScheduleSeconds;
		public double EstimatedCursorGlideSeconds;
		public double EstimatedUxPointerSeconds;
		public double EstimatedCameraPanSeconds;
		public double EstimatedCameraZoomSeconds;
		public int PlannedUxAdjustmentCount;
		public int PlannedHotkeyAdjustmentCount;
		public int GroundMatchCount;
		public int CliffMatchCount;

		public BuildContext(MapFolderTerrain target, string mapName, int apm, double actionDuration, double playbackSpeed)
		{
			Target = target;
			Width = target.Width;
			Depth = target.Depth;
			Stride = Width + 1;
			VertexCount = Stride * (Depth + 1);
			DefaultCliff = target.Textures.Count > 1 ? 1 : 0;
			ActionDuration = actionDuration;
			PlaybackSpeed = playbackSpeed;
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
			Timeline = new TimelineSimulation
			{
				Config = ToolConfigState.CreateInitial(DefaultCliff),
				CurrentModule = "Terrain",
				Time = actionDuration,
				LastHotkeyTime = double.NegativeInfinity,
				LastConfigAdjustmentTime = double.NegativeInfinity
			};
		}
	}

	public static TerrainTutorialReplay Build(MapFolderTerrain target, string mapName, int apm, double playbackSpeed = 1.0)
	{
		int clampedApm = Math.Clamp(apm, 30, 400);
		double actionDuration = Math.Max(0.05, 60.0 / clampedApm);
		double clampedPlaybackSpeed = Math.Clamp(playbackSpeed, 0.15, 20.0);
		var context = new BuildContext(target, mapName, clampedApm, actionDuration, clampedPlaybackSpeed);
		BuildHeightMacro(context);
		BuildHeightMicro(context);
		BuildPaint(context);
		BuildWater(context);
		BuildProps(context);
		BuildPathing(context);
		MarkHeightDrags(context.Replay.Events);
		context.Replay.EstimatedScheduleSeconds = context.EstimatedScheduleSeconds;
		context.Replay.EstimatedCursorGlideSeconds = context.EstimatedCursorGlideSeconds;
		context.Replay.EstimatedUxPointerSeconds = context.EstimatedUxPointerSeconds;
		context.Replay.EstimatedCameraPanSeconds = context.EstimatedCameraPanSeconds;
		context.Replay.EstimatedCameraZoomSeconds = context.EstimatedCameraZoomSeconds;
		context.Replay.EstimatedVideoSeconds = context.EstimatedVideoSeconds;
		context.Replay.PlannedUxAdjustmentCount = context.PlannedUxAdjustmentCount;
		context.Replay.PlannedHotkeyAdjustmentCount = context.PlannedHotkeyAdjustmentCount;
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
		return Math.Clamp(Math.Min(context.Width, context.Depth) / 8, 4, 20);
	}

	private static void BuildHeightMacro(BuildContext context)
	{
		int coarseSpan = ChooseCoarseSpan(context);
		BuildHeightMacroBlocks(context, coarseSpan);
		BuildHeightSmoothCarve(context);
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
		edit.SwatchIndex = 0;
		edit.CliffSwatchIndex = context.DefaultCliff;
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
					edit.SwatchIndex = 0;
		edit.CliffSwatchIndex = context.DefaultCliff;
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
		edit.SwatchIndex = 0;
		edit.CliffSwatchIndex = context.DefaultCliff;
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

		List<PlannedEdit> sorted = SortEdits(context, edits);
		foreach (PlannedEdit edit in sorted)
		{
			TerrainTutorialPatch? patch = edit.Kind switch
			{
				EditKind.HeightUniform => ApplyHeightUniform(context, edit),
				EditKind.HeightMacroExact => ApplyHeightMacroExact(context, edit),
				EditKind.HeightSmoothExact => ApplyHeightSmoothExact(context, edit),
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
				if (!mask[localVertex])
				{
					continue;
				}

				if (MathF.Abs(context.CurrentHeights[globalVertex] - edit.UniformHeight) > 0.0001f)
				{
					changed = true;
				}

				context.CurrentHeights[globalVertex] = edit.UniformHeight;
				heightValues[localVertex] = edit.UniformHeight;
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
			VertexHeights = heightValues
		};
	}

	private static TerrainTutorialPatch? ApplyHeightMacroExact(BuildContext context, PlannedEdit edit)
	{
		int nodeWidth = edit.CellWidth + 1;
		int nodeHeight = edit.CellDepth + 1;
		bool[] mask = BuildNodeMask(edit);
		var heightValues = new float[nodeWidth * nodeHeight];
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
				if (!mask[localVertex])
				{
					continue;
				}

				float targetHeight = RoundToStep(context.TargetHeights[globalVertex], MacroHeightStep);
				if (MathF.Abs(context.CurrentHeights[globalVertex] - targetHeight) > 0.0001f)
				{
					changed = true;
				}

				context.CurrentHeights[globalVertex] = targetHeight;
				heightValues[localVertex] = targetHeight;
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
			VertexHeights = heightValues
		};
	}

	private static void BuildHeightSmoothCarve(BuildContext context)
	{
		int maximumSize = Math.Min(20, Math.Min(context.Width, context.Depth));
		int[] sizes = { maximumSize, Math.Min(16, maximumSize), Math.Min(12, maximumSize), Math.Min(8, maximumSize), Math.Min(6, maximumSize), Math.Min(4, maximumSize), 2, 1 };
		var rowPrefix = new int[(context.Depth + 1) * (context.Stride + 1)];
		int lastCenterX = 0;
		int lastCenterZ = 0;
		bool hasLastCenter = false;
		for (int sizeIndex = 0; sizeIndex < sizes.Length; sizeIndex++)
		{
			int size = sizes[sizeIndex];
			if (size < 1 || size > context.Width || size > context.Depth)
			{
				continue;
			}

			if (sizeIndex > 0 && size == sizes[sizeIndex - 1])
			{
				continue;
			}

			bool[] footprintMask = BuildNodeMask(new PlannedEdit
			{
				CellX = 0,
				CellZ = 0,
				CellWidth = size,
				CellDepth = size,
				Square = false
			});
			int nodeWidth = size + 1;
			int nodeHeight = size + 1;
			int[] rowMinX = new int[nodeHeight];
			int[] rowMaxX = new int[nodeHeight];
			for (int localZ = 0; localZ < nodeHeight; localZ++)
			{
				rowMinX[localZ] = int.MaxValue;
				rowMaxX[localZ] = -1;
				for (int localX = 0; localX < nodeWidth; localX++)
				{
					if (!footprintMask[localZ * nodeWidth + localX])
					{
						continue;
					}

					rowMinX[localZ] = Math.Min(rowMinX[localZ], localX);
					rowMaxX[localZ] = Math.Max(rowMaxX[localZ], localX);
				}
			}

			int minimumMismatchCount = size <= 4 ? 1 : Math.Max(2, (size * size) / 12);
			int candidateStep = size >= 12 ? Math.Max(1, size / 4) : (size >= 6 ? Math.Max(1, size / 3) : 1);
			int maxCellX = context.Width - size;
			int maxCellZ = context.Depth - size;
			int safety = context.VertexCount + 1;
			while (safety-- > 0)
			{
				BuildHeightResidualRowPrefix(context, rowPrefix);
				int bestCount = 0;
				int bestCellX = -1;
				int bestCellZ = -1;
				long bestDistance = long.MaxValue;
				for (int cellZ = 0; cellZ <= maxCellZ; cellZ += candidateStep)
				{
					int effectiveCellZ = cellZ + candidateStep > maxCellZ ? maxCellZ : cellZ;
					for (int cellX = 0; cellX <= maxCellX; cellX += candidateStep)
					{
						int effectiveCellX = cellX + candidateStep > maxCellX ? maxCellX : cellX;
						int mismatchCount = CountHeightMismatchInFootprint(rowPrefix, context.Stride + 1, effectiveCellX, effectiveCellZ, rowMinX, rowMaxX);
						if (mismatchCount <= 0)
						{
							continue;
						}

						long dx = effectiveCellX - lastCenterX;
						long dz = effectiveCellZ - lastCenterZ;
						long distance = hasLastCenter ? dx * dx + dz * dz : 0;
						if (mismatchCount > bestCount || (mismatchCount == bestCount && distance < bestDistance))
						{
							bestCount = mismatchCount;
							bestCellX = effectiveCellX;
							bestCellZ = effectiveCellZ;
							bestDistance = distance;
						}
					}

					if (effectiveCellZ == maxCellZ)
					{
						break;
					}
				}

				if (bestCellX < 0 || bestCount < minimumMismatchCount)
				{
					break;
				}

				PlannedEdit edit = CreateHeightSmoothEdit(context, bestCellX, bestCellZ, size, footprintMask);
				TerrainTutorialPatch? patch = ApplyHeightSmoothExact(context, edit, footprintMask);
				if (patch == null)
				{
					break;
				}

				EmitPatch(context, edit, patch);
				UpdateCursor(context.Cursor, edit);
				lastCenterX = bestCellX + size / 2;
				lastCenterZ = bestCellZ + size / 2;
				hasLastCenter = true;
			}
		}
	}

	private static void BuildHeightResidualRowPrefix(BuildContext context, int[] rowPrefix)
	{
		int prefixStride = context.Stride + 1;
		for (int globalZ = 0; globalZ <= context.Depth; globalZ++)
		{
			int vertexRow = globalZ * context.Stride;
			int prefixRow = globalZ * prefixStride;
			rowPrefix[prefixRow] = 0;
			for (int globalX = 0; globalX <= context.Width; globalX++)
			{
				int vertex = vertexRow + globalX;
				bool mismatch = MathF.Abs(context.TargetHeights[vertex] - context.CurrentHeights[vertex]) > HeightTolerance;
				rowPrefix[prefixRow + globalX + 1] = rowPrefix[prefixRow + globalX] + (mismatch ? 1 : 0);
			}
		}
	}

	private static int CountHeightMismatchInFootprint(int[] rowPrefix, int prefixStride, int cellX, int cellZ, int[] rowMinX, int[] rowMaxX)
	{
		int count = 0;
		for (int localZ = 0; localZ < rowMinX.Length; localZ++)
		{
			int minX = rowMinX[localZ];
			if (minX > rowMaxX[localZ])
			{
				continue;
			}

			int prefixRow = (cellZ + localZ) * prefixStride;
			count += rowPrefix[prefixRow + cellX + rowMaxX[localZ] + 1] - rowPrefix[prefixRow + cellX + minX];
		}

		return count;
	}

	private static PlannedEdit CreateHeightSmoothEdit(BuildContext context, int cellX, int cellZ, int size, bool[] footprintMask)
	{
		int nodeWidth = size + 1;
		int nodeHeight = size + 1;
		float targetSum = 0f;
		int targetCount = 0;
		for (int localZ = 0; localZ < nodeHeight; localZ++)
		{
			int globalZ = cellZ + localZ;
			for (int localX = 0; localX < nodeWidth; localX++)
			{
				if (!footprintMask[localZ * nodeWidth + localX])
				{
					continue;
				}

				int globalVertex = globalZ * context.Stride + cellX + localX;
				targetSum += context.TargetHeights[globalVertex];
				targetCount++;
			}
		}

		GetFootprintWorldCenter(context, cellX, cellZ, size, size, out float worldX, out float worldZ);
		return new PlannedEdit
		{
			Kind = EditKind.HeightSmoothExact,
			Tool = "Smooth",
			ToolFamily = "Height",
			BlockMode = false,
			BlockLevelHeight = 2f,
			BrushRadius = size,
			BrushStrength = 0.5f,
			Square = false,
			SwatchIndex = -1,
			CliffSwatchIndex = -1,
			CellX = cellX,
			CellZ = cellZ,
			CellWidth = size,
			CellDepth = size,
			WorldX = worldX,
			WorldY = targetCount > 0 ? targetSum / targetCount : 0f,
			WorldZ = worldZ,
			Sequence = NextSequence(context)
		};
	}

	private static TerrainTutorialPatch? ApplyHeightSmoothExact(BuildContext context, PlannedEdit edit, bool[]? precomputedMask = null)
	{
		int nodeWidth = edit.CellWidth + 1;
		int nodeHeight = edit.CellDepth + 1;
		bool[] mask = precomputedMask ?? BuildNodeMask(edit);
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
		float[] thresholds = { 0.6f, 0.6f, 0.55f, 0.5f, 0.5f };
		var groundCovered = new bool[context.VertexCount];
		var cliffCovered = new bool[context.VertexCount];
		context.GroundMatchCount = 0;
		context.CliffMatchCount = 0;
		for (int vertex = 0; vertex < context.VertexCount; vertex++)
		{
			bool groundMatches = context.CurrentGround[vertex] == context.TargetGround[vertex];
			bool cliffMatches = context.CurrentCliff[vertex] == context.TargetCliff[vertex];
			if (groundMatches) context.GroundMatchCount++;
			if (cliffMatches) context.CliffMatchCount++;
			groundCovered[vertex] = !context.GroundVisible[vertex] || groundMatches;
			cliffCovered[vertex] = !context.CliffVisible[vertex] || cliffMatches;
		}

		int minimumFloodVertices = Math.Max(FloodFillMinimumVertices, coarseSpan * coarseSpan);
		int[] cursorSizes = { coarseSpan, mediumSpan, fineSpan, 2, 1 };
		for (int scaleIndex = 0; scaleIndex < sizes.Length; scaleIndex++)
		{
			if (IsPaintMatchSufficient(context, PaintChannel.Ground) && IsPaintMatchSufficient(context, PaintChannel.Cliff))
			{
				break;
			}

			if (!IsPaintMatchSufficient(context, PaintChannel.Ground))
			{
				TryApplyFloodFillCandidates(context, PaintChannel.Ground, groundCovered, cursorSizes, minimumFloodVertices);
			}
			if (!IsPaintMatchSufficient(context, PaintChannel.Cliff))
			{
				TryApplyFloodFillCandidates(context, PaintChannel.Cliff, cliffCovered, cursorSizes, minimumFloodVertices);
			}
			var edits = new List<PlannedEdit>();
			if (!IsPaintMatchSufficient(context, PaintChannel.Ground))
			{
				CollectPaintScaleOps(
					context,
					PaintChannel.Ground,
					sizes[scaleIndex],
					squareShapes[scaleIndex],
					thresholds[scaleIndex],
					groundCovered,
					edits);
			}
			if (!IsPaintMatchSufficient(context, PaintChannel.Cliff))
			{
				CollectPaintScaleOps(
					context,
					PaintChannel.Cliff,
					sizes[scaleIndex],
					squareShapes[scaleIndex],
					thresholds[scaleIndex],
					cliffCovered,
					edits);
			}
			SortAndExecutePaintUniform(context, edits, groundCovered, cliffCovered);
		}

		if (!IsPaintMatchSufficient(context, PaintChannel.Ground))
		{
			TryApplyFloodFillCandidates(context, PaintChannel.Ground, groundCovered, cursorSizes, minimumFloodVertices);
		}
		if (!IsPaintMatchSufficient(context, PaintChannel.Cliff))
		{
			TryApplyFloodFillCandidates(context, PaintChannel.Cliff, cliffCovered, cursorSizes, minimumFloodVertices);
		}
		BuildPaintRepair(context, fineSpan, groundCovered, cliffCovered);
	}

	private static bool IsPaintMatchSufficient(BuildContext context, PaintChannel channel)
	{
		int matched = channel == PaintChannel.Ground ? context.GroundMatchCount : context.CliffMatchCount;
		int threshold = (int)Math.Ceiling(context.VertexCount * 0.985f);
		return matched >= threshold;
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
			double bestCost = double.MaxValue;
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
				double cost = EstimateActionCostSeconds(context, context.Cursor, context.Timeline, edit, out _, out _);
				if (cost < bestCost - 0.0001 || (Math.Abs(cost - bestCost) <= 0.0001 && edit.Sequence < bestSequence))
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

			bool matchedBefore = currentMaterials[vertex] == targetMaterials[vertex];
			currentMaterials[vertex] = edit.MaterialSwatch;
			bool matchedAfter = currentMaterials[vertex] == targetMaterials[vertex];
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
			bool groundDone = IsPaintMatchSufficient(context, PaintChannel.Ground);
			bool cliffDone = IsPaintMatchSufficient(context, PaintChannel.Cliff);
			if (groundDone && cliffDone)
			{
				return;
			}

			int size = repairSizes[sizeIndex];
			var edits = new List<PlannedEdit>();
			if (!groundDone)
			{
				CollectPaintRepairOps(context, PaintChannel.Ground, size, 0, edits);
			}
			if (!cliffDone)
			{
				CollectPaintRepairOps(context, PaintChannel.Cliff, size, context.DefaultCliff, edits);
			}
			SortAndExecutePaintUniform(context, edits, groundCovered, cliffCovered);
			edits.Clear();
			if (!IsPaintMatchSufficient(context, PaintChannel.Ground))
			{
				CollectPaintRepairOps(context, PaintChannel.Ground, size, -1, edits);
			}
			if (!IsPaintMatchSufficient(context, PaintChannel.Cliff))
			{
				CollectPaintRepairOps(context, PaintChannel.Cliff, size, -1, edits);
			}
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

				int candidateGain = 0;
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
						int currentMaterial = currentMaterials[globalVertex];
						if (targetMaterial == dominantMaterial)
						{
							if (currentMaterial != dominantMaterial) candidateGain++;
						}
						else if (currentMaterial == targetMaterial)
						{
							candidateGain--;
						}
					}
				}

				if (candidateGain <= 0)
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
					Gain = candidateGain,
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

		List<PlannedEdit> sorted = SortEdits(context, edits);
		foreach (PlannedEdit edit in sorted)
		{
			if (IsPaintMatchSufficient(context, edit.Channel))
			{
				continue;
			}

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
		int gained = 0;
		int lost = 0;
		for (int localZ = 0; localZ < nodeHeight; localZ++)
		{
			int globalZ = edit.CellZ + localZ;
			for (int localX = 0; localX < nodeWidth; localX++)
			{
				if (!mask[localZ * nodeWidth + localX])
				{
					continue;
				}

				int globalVertex = globalZ * context.Stride + edit.CellX + localX;
				if (!IsVertexVisible(context, edit.Channel, globalVertex))
				{
					continue;
				}

				int targetMaterial = targetMaterials[globalVertex];
				if (targetMaterial == edit.MaterialSwatch)
				{
					if (currentMaterials[globalVertex] != edit.MaterialSwatch) gained++;
				}
				else if (currentMaterials[globalVertex] == targetMaterial)
				{
					lost++;
				}
			}
		}

		if (gained <= lost)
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

				bool matchedBefore = currentMaterials[globalVertex] == targetMaterials[globalVertex];
				int newMaterial = edit.MaterialSwatch;
				currentMaterials[globalVertex] = newMaterial;
				bool matchedAfter = newMaterial == targetMaterials[globalVertex];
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

				covered[globalVertex] = matchedAfter;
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

		List<PlannedEdit> sorted = SortEdits(context, edits);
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

		List<PlannedEdit> sorted = SortEdits(context, edits);
		foreach (PlannedEdit edit in sorted)
		{
			var rawEvent = new TerrainTutorialEvent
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
			};
			EmitRawEvent(context, rawEvent, edit);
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

		EmitRawEvent(context, new TerrainTutorialEvent
		{
			Kind = "mode",
			Tool = "Raise"
		}, null);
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
		if (edit.Tool == "PaintTexture" || edit.Tool == "FloodFill")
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

		var rawEvent = new TerrainTutorialEvent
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
		};
		EmitRawEvent(context, rawEvent, edit);
	}

	private static void EmitRawEvent(BuildContext context, TerrainTutorialEvent rawEvent, PlannedEdit? edit)
	{
		if (edit != null)
		{
			EstimateActionCostSeconds(context, context.Cursor, context.Timeline, edit, out _, out ActionCostBreakdown breakdown);
			context.EstimatedVideoSeconds += breakdown.TotalSeconds;
			context.EstimatedScheduleSeconds += breakdown.ScheduleSeconds;
			context.EstimatedCursorGlideSeconds += breakdown.CursorGlideSeconds;
			context.EstimatedUxPointerSeconds += breakdown.UxPointerSeconds;
			context.EstimatedCameraPanSeconds += breakdown.CameraPanSeconds;
			context.EstimatedCameraZoomSeconds += breakdown.CameraZoomSeconds;
			context.PlannedUxAdjustmentCount += breakdown.UxAdjustments;
			context.PlannedHotkeyAdjustmentCount += breakdown.HotkeyAdjustments;
		}

		if (rawEvent.Kind == "mode")
		{
			ToolConfigState targetConfig = context.Timeline.Config;
			targetConfig.Tool = rawEvent.Tool;
			RunConfigTransition(context, ref context.Timeline, targetConfig, context.Replay.Events, out _);
			return;
		}

		ToolConfigState eventTargetConfig = BuildTargetConfigState(context.Timeline.Config, rawEvent);
		RunConfigTransition(context, ref context.Timeline, eventTargetConfig, context.Replay.Events, out _);
		rawEvent.Time = context.Timeline.Time;
		rawEvent.ToolConfigHash = context.Timeline.Config.ComputeHashString();
		context.Replay.Events.Add(rawEvent);
		double eventTime = context.Timeline.Time;
		if (rawEvent.Tool == "Water")
		{
			context.Timeline.Time = eventTime + Math.Max(context.ActionDuration, WaterBasinDelaySeconds);
		}
		else
		{
			context.Timeline.Time = eventTime + context.ActionDuration;
		}
	}

	private static void MarkHeightDrags(List<TerrainTutorialEvent> events)
	{
		int chainLastIndex = -1;
		for (int index = 0; index < events.Count; index++)
		{
			TerrainTutorialEvent tutorialEvent = events[index];
			bool isHeightPatch = tutorialEvent.Kind == "patch"
				&& (tutorialEvent.Tool == "Height" || tutorialEvent.Tool == "Smooth")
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
				bool sameHeight = tutorialEvent.Tool == "Smooth" || MathF.Abs(previous.ExactHeight - tutorialEvent.ExactHeight) <= 0.0001f;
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

	private static ToolConfigState BuildTargetConfigState(ToolConfigState currentConfig, TerrainTutorialEvent rawEvent)
	{
		ToolConfigState target = currentConfig;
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

	private static ToolConfigState BuildTargetConfigStateForEdit(ToolConfigState currentConfig, PlannedEdit edit)
	{
		ToolConfigState target = currentConfig;
		if (edit.Kind == EditKind.Prop || edit.Tool == "PlaceProp")
		{
			target.Tool = "PlaceProp";
			if (edit.Prop != null)
			{
				target.PropTemplate = edit.Prop.TemplateId;
				target.PropRotation = edit.Prop.RotationY;
				target.PropScale = edit.Prop.Scale;
			}
			else
			{
				target.PropTemplate = edit.PropTemplate;
				target.PropRotation = edit.PropRotation;
				target.PropScale = edit.PropScale;
			}

			target.BlockMode = false;
			target.BlockLevelHeight = 2f;
			target.BrushRadius = edit.BrushRadius;
			target.BrushStrength = edit.BrushStrength;
			target.Square = edit.Square;
			return target;
		}

		target.Tool = edit.Tool;
		if (edit.Tool == "Height")
		{
			target.BlockMode = false;
			target.BlockLevelHeight = 2f;
			target.BrushRadius = edit.BrushRadius;
			target.BrushStrength = edit.BrushStrength;
			target.Square = edit.Square;
			target.ExactHeight = edit.ExactHeight;
			target.PaintChannel = "Both";
		}
		else if (edit.Tool == "Raise" || edit.Tool == "Lower")
		{
			target.BlockMode = false;
			target.BlockLevelHeight = 2f;
			target.BrushRadius = edit.BrushRadius;
			target.BrushStrength = edit.BrushStrength;
			target.Square = edit.Square;
		}
		else if (edit.Tool == "PaintTexture")
		{
			target.BlockMode = false;
			target.BlockLevelHeight = 2f;
			target.BrushRadius = edit.BrushRadius;
			target.BrushStrength = edit.BrushStrength;
			target.Square = edit.Square;
			if (edit.Channel == PaintChannel.Ground)
			{
				target.GroundSwatchIndex = edit.MaterialSwatch;
				target.PaintChannel = "Ground";
			}
			else
			{
				target.CliffSwatchIndex = edit.MaterialSwatch;
				target.PaintChannel = "Cliff";
			}
		}
		else if (edit.Tool == "FloodFill")
		{
			if (edit.Channel == PaintChannel.Ground)
			{
				target.GroundSwatchIndex = edit.MaterialSwatch;
			}
			else
			{
				target.CliffSwatchIndex = edit.MaterialSwatch;
			}
		}
		else if (edit.Tool == "Water")
		{
			target.BlockMode = false;
			target.BlockLevelHeight = 2f;
			target.BrushRadius = edit.BrushRadius;
			target.BrushStrength = edit.BrushStrength;
			target.Square = edit.Square;
			if (edit.SwatchIndex >= 0)
			{
				target.WaterProfileIndex = edit.SwatchIndex;
			}
		}
		else if (edit.Tool == "PaintPathing")
		{
			target.BlockMode = false;
			target.BlockLevelHeight = 2f;
			target.BrushRadius = edit.BrushRadius;
			target.BrushStrength = edit.BrushStrength;
			target.Square = edit.Square;
		}
		else
		{
			target.BlockMode = edit.BlockMode;
			target.BlockLevelHeight = edit.BlockLevelHeight;
			target.BrushRadius = edit.BrushRadius;
			target.BrushStrength = edit.BrushStrength;
			target.Square = edit.Square;
		}

		return target;
	}

	private static TransitionMetrics RunConfigTransition(
		BuildContext context,
		ref TimelineSimulation timeline,
		ToolConfigState target,
		List<TerrainTutorialEvent>? events,
		out TransitionMetrics metrics)
	{
		metrics = default;
		if (timeline.Config.Tool != target.Tool)
		{
			string hotkeyLabel = DescribeToolShortcut(target.Tool);
			bool hasHotkey = FieldHasHotkey("tool") && !string.IsNullOrEmpty(hotkeyLabel);
			bool useUx = ShouldUseUxRoute(timeline.Time, timeline.LastConfigAdjustmentTime, hasHotkey);
			string targetModule = GetToolModule(target.Tool);
			if (!string.Equals(timeline.CurrentModule, targetModule, StringComparison.Ordinal) && useUx)
			{
				EmitModuleSwitch(context, ref timeline, targetModule, events, ref metrics);
			}

			ToolConfigState next = timeline.Config;
			next.Tool = target.Tool;
			CommitTransitionField(context, ref timeline, next, "tool", useUx, events, ref metrics);
			timeline.CurrentModule = targetModule;
		}

		if (timeline.Config.PaintChannel != target.PaintChannel)
		{
			ToolConfigState next = timeline.Config;
			next.PaintChannel = target.PaintChannel;
			CommitTransitionField(context, ref timeline, next, "paintChannel", null, events, ref metrics);
		}

		if (timeline.Config.GroundSwatchIndex != target.GroundSwatchIndex)
		{
			ToolConfigState next = timeline.Config;
			next.GroundSwatchIndex = target.GroundSwatchIndex;
			CommitTransitionField(context, ref timeline, next, "groundSwatch", null, events, ref metrics);
		}

		if (timeline.Config.CliffSwatchIndex != target.CliffSwatchIndex)
		{
			ToolConfigState next = timeline.Config;
			next.CliffSwatchIndex = target.CliffSwatchIndex;
			CommitTransitionField(context, ref timeline, next, "cliffSwatch", null, events, ref metrics);
		}

		if (MathF.Abs(timeline.Config.BrushRadius - target.BrushRadius) > 0.0001f)
		{
			ToolConfigState next = timeline.Config;
			next.BrushRadius = target.BrushRadius;
			CommitTransitionField(context, ref timeline, next, "brushRadius", null, events, ref metrics);
		}

		if (MathF.Abs(timeline.Config.BrushStrength - target.BrushStrength) > 0.0001f)
		{
			ToolConfigState next = timeline.Config;
			next.BrushStrength = target.BrushStrength;
			CommitTransitionField(context, ref timeline, next, "brushStrength", null, events, ref metrics);
		}

		if (timeline.Config.Square != target.Square)
		{
			ToolConfigState next = timeline.Config;
			next.Square = target.Square;
			CommitTransitionField(context, ref timeline, next, "square", null, events, ref metrics);
		}

		if (timeline.Config.BlockMode != target.BlockMode)
		{
			ToolConfigState next = timeline.Config;
			next.BlockMode = target.BlockMode;
			CommitTransitionField(context, ref timeline, next, "blockMode", null, events, ref metrics);
		}

		if (MathF.Abs(timeline.Config.BlockLevelHeight - target.BlockLevelHeight) > 0.0001f)
		{
			ToolConfigState next = timeline.Config;
			next.BlockLevelHeight = target.BlockLevelHeight;
			CommitTransitionField(context, ref timeline, next, "blockLevelHeight", null, events, ref metrics);
		}

		if (MathF.Abs(timeline.Config.ExactHeight - target.ExactHeight) > 0.0001f)
		{
			ToolConfigState next = timeline.Config;
			next.ExactHeight = target.ExactHeight;
			CommitTransitionField(context, ref timeline, next, "exactHeight", null, events, ref metrics);
		}

		if (timeline.Config.WaterProfileIndex != target.WaterProfileIndex)
		{
			ToolConfigState next = timeline.Config;
			next.WaterProfileIndex = target.WaterProfileIndex;
			CommitTransitionField(context, ref timeline, next, "waterProfile", null, events, ref metrics);
		}

		if (!string.Equals(timeline.Config.PropTemplate, target.PropTemplate, StringComparison.Ordinal))
		{
			ToolConfigState next = timeline.Config;
			next.PropTemplate = target.PropTemplate;
			CommitTransitionField(context, ref timeline, next, "propTemplate", null, events, ref metrics);
		}

		if (MathF.Abs(timeline.Config.PropRotation - target.PropRotation) > 0.0001f)
		{
			ToolConfigState next = timeline.Config;
			next.PropRotation = target.PropRotation;
			CommitTransitionField(context, ref timeline, next, "propRotation", null, events, ref metrics);
		}

		if (MathF.Abs(timeline.Config.PropScale - target.PropScale) > 0.0001f)
		{
			ToolConfigState next = timeline.Config;
			next.PropScale = target.PropScale;
			CommitTransitionField(context, ref timeline, next, "propScale", null, events, ref metrics);
		}

		return metrics;
	}

	private static void EmitModuleSwitch(
		BuildContext context,
		ref TimelineSimulation timeline,
		string module,
		List<TerrainTutorialEvent>? events,
		ref TransitionMetrics metrics)
	{
		double actionTime = timeline.Time + UxAdjustmentDuration;
		if (events != null)
		{
			events.Add(new TerrainTutorialEvent
			{
				Kind = "module",
				Time = actionTime,
				ToolConfigHash = timeline.Config.ComputeHashString(),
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
		}

		timeline.LastConfigAdjustmentTime = actionTime;
		timeline.Time = actionTime + context.ActionDuration;
		timeline.CurrentModule = module;
		metrics.UxAdjustmentCount++;
	}

	private static bool ShouldUseUxRoute(double currentTime, double lastConfigAdjustmentTime, bool hasHotkey)
	{
		if (!hasHotkey)
		{
			return true;
		}

		return currentTime - lastConfigAdjustmentTime > ToolConfigUxDebounceSeconds;
	}

	private static void CommitTransitionField(
		BuildContext context,
		ref TimelineSimulation timeline,
		ToolConfigState nextConfig,
		string field,
		bool? forcedUseUx,
		List<TerrainTutorialEvent>? events,
		ref TransitionMetrics metrics)
	{
		string toolShortcut = field == "tool" ? DescribeToolShortcut(nextConfig.Tool) : string.Empty;
		bool hasHotkey = FieldHasHotkey(field) && (field != "tool" || !string.IsNullOrEmpty(toolShortcut));
		bool useUx = forcedUseUx ?? ShouldUseUxRoute(timeline.Time, timeline.LastConfigAdjustmentTime, hasHotkey);
		double actionTime;
		if (useUx)
		{
			actionTime = timeline.Time + UxAdjustmentDuration;
			timeline.LastConfigAdjustmentTime = actionTime;
			timeline.Time = actionTime + context.ActionDuration;
			metrics.UxAdjustmentCount++;
		}
		else
		{
			double earliestHotkeyTime = timeline.LastHotkeyTime + HotkeyLabelThrottleSeconds;
			actionTime = Math.Max(timeline.Time, earliestHotkeyTime);
			timeline.LastHotkeyTime = actionTime;
			timeline.LastConfigAdjustmentTime = actionTime;
			timeline.Time = actionTime + context.ActionDuration;
			metrics.HotkeyAdjustmentCount++;
		}

		if (events != null)
		{
			GetTransitionMetadata(field, nextConfig, out string hotkeyLabel, out string uxControlName, out string uxAction, out int uxIndex, out float uxValue);
			events.Add(new TerrainTutorialEvent
			{
				Kind = "tool_adjust",
				Time = actionTime,
				Tool = nextConfig.Tool,
				ToolConfigHash = nextConfig.ComputeHashString(),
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
			});
		}

		if (field == "brushRadius")
		{
			metrics.BrushRadiusChanged = true;
		}

		timeline.Config = nextConfig;
	}

	private static void GetTransitionMetadata(
		string field,
		ToolConfigState nextConfig,
		out string hotkeyLabel,
		out string uxControlName,
		out string uxAction,
		out int uxIndex,
		out float uxValue)
	{
		hotkeyLabel = string.Empty;
		uxControlName = string.Empty;
		uxAction = string.Empty;
		uxIndex = -1;
		uxValue = 0f;
		switch (field)
		{
			case "tool":
				hotkeyLabel = DescribeToolShortcut(nextConfig.Tool);
				uxControlName = GetToolButtonName(nextConfig.Tool);
				uxAction = "tool";
				uxIndex = 0;
				break;
			case "paintChannel":
				hotkeyLabel = $"Q  Paint surface: {nextConfig.PaintChannel}";
				uxControlName = nextConfig.PaintChannel == "Cliff" ? "ChkApplyCliffTexture" : "ChkApplyGroundTexture";
				uxAction = "paint_channel";
				uxIndex = nextConfig.PaintChannel == "Cliff" ? 2 : nextConfig.PaintChannel == "Both" ? 1 : 0;
				break;
			case "groundSwatch":
				uxControlName = $"Swatch{nextConfig.GroundSwatchIndex + 1}";
				uxAction = "swatch";
				uxIndex = nextConfig.GroundSwatchIndex;
				break;
			case "cliffSwatch":
				uxControlName = $"Swatch{nextConfig.CliffSwatchIndex + 1}";
				uxAction = "swatch";
				uxIndex = nextConfig.CliffSwatchIndex;
				break;
			case "brushRadius":
				hotkeyLabel = $"Shift + MouseWheel / [ ]  Brush size: {FormatDisplayNumber(nextConfig.BrushRadius)}";
				uxControlName = "SldBrushSize";
				uxAction = "slider";
				uxValue = nextConfig.BrushRadius;
				break;
			case "brushStrength":
				hotkeyLabel = $"Ctrl + MouseWheel / - =  Brush strength: {FormatDisplayNumber(nextConfig.BrushStrength)}";
				uxControlName = "SldBrushStrength";
				uxAction = "slider";
				uxValue = nextConfig.BrushStrength;
				break;
			case "square":
				hotkeyLabel = $"B  Brush shape: {(nextConfig.Square ? "Square" : "Circle")}";
				uxControlName = "BtnBrushShape";
				uxAction = "brush_shape";
				uxValue = nextConfig.Square ? 1f : 0f;
				break;
			case "blockMode":
				hotkeyLabel = $"M  Block mode: {(nextConfig.BlockMode ? "On" : "Off")}";
				uxControlName = "ChkBlockMode";
				uxAction = "toggle";
				uxValue = nextConfig.BlockMode ? 1f : 0f;
				break;
			case "blockLevelHeight":
				hotkeyLabel = $"Alt + MouseWheel  Block step: {FormatDisplayNumber(nextConfig.BlockLevelHeight)}m";
				uxControlName = "SldBlockStep";
				uxAction = "slider";
				uxValue = nextConfig.BlockLevelHeight;
				break;
			case "exactHeight":
				hotkeyLabel = $"Alt + MouseWheel  Height: {FormatDisplayNumber(nextConfig.ExactHeight)}m";
				uxControlName = "SldHeight";
				uxAction = "slider";
				uxValue = nextConfig.ExactHeight;
				break;
			case "waterProfile":
				uxControlName = "OptWaterMode";
				uxAction = "water_profile";
				uxIndex = nextConfig.WaterProfileIndex;
				break;
			case "propTemplate":
				uxControlName = "OptCategoryItems";
				uxAction = "prop_template";
				uxIndex = 0;
				break;
			case "propRotation":
				hotkeyLabel = $"Shift + MouseWheel  Rotation: {FormatDisplayNumber(nextConfig.PropRotation)} deg";
				uxControlName = "SldPlacementRotate";
				uxAction = "slider";
				uxValue = nextConfig.PropRotation;
				break;
			case "propScale":
				hotkeyLabel = $"Alt + MouseWheel  Scale: {FormatDisplayNumber(nextConfig.PropScale)}x";
				uxControlName = "SldPlacementScale";
				uxAction = "slider";
				uxValue = nextConfig.PropScale;
				break;
		}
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

	private static List<PlannedEdit> SortEdits(BuildContext context, List<PlannedEdit> edits)
	{
		var result = new List<PlannedEdit>(edits.Count);
		if (edits.Count == 0)
		{
			return result;
		}

		CursorState workingCursor = CloneCursor(context.Cursor);
		TimelineSimulation workingTimeline = context.Timeline;
		var used = new bool[edits.Count];
		for (int step = 0; step < edits.Count; step++)
		{
			int bestIndex = -1;
			double bestCost = double.MaxValue;
			int bestSequence = int.MaxValue;
			TimelineSimulation bestTimeline = workingTimeline;
			for (int index = 0; index < edits.Count; index++)
			{
				if (used[index])
				{
					continue;
				}

				double cost = EstimateActionCostSeconds(context, workingCursor, workingTimeline, edits[index], out TimelineSimulation candidateTimeline, out _);
				if (cost < bestCost - 0.0001 || (Math.Abs(cost - bestCost) <= 0.0001 && edits[index].Sequence < bestSequence))
				{
					bestIndex = index;
					bestCost = cost;
					bestSequence = edits[index].Sequence;
					bestTimeline = candidateTimeline;
				}
			}

			used[bestIndex] = true;
			result.Add(edits[bestIndex]);
			UpdateCursor(workingCursor, edits[bestIndex]);
			workingTimeline = bestTimeline;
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

	private static double EstimateActionCostSeconds(
		BuildContext context,
		CursorState cursor,
		in TimelineSimulation timelineBefore,
		PlannedEdit edit,
		out TimelineSimulation timelineAfter,
		out ActionCostBreakdown breakdown)
	{
		TimelineSimulation simulation = timelineBefore;
		ToolConfigState targetConfig = BuildTargetConfigStateForEdit(simulation.Config, edit);
		double transitionStartTime = simulation.Time;
		RunConfigTransition(context, ref simulation, targetConfig, null, out TransitionMetrics transitionMetrics);
		timelineAfter = simulation;
		double rawEventDuration = edit.Kind == EditKind.Water
			? Math.Max(context.ActionDuration, WaterBasinDelaySeconds)
			: context.ActionDuration;
		double authoredSeconds = simulation.Time - transitionStartTime + rawEventDuration;
		double scheduleSeconds = authoredSeconds / context.PlaybackSpeed;
		float startZoomHeight = ComputeCursorZoomHeight(context, timelineBefore.Config.BrushRadius);
		float endZoomHeight = ComputeCursorZoomHeight(context, simulation.Config.BrushRadius);
		double zoomSeconds = EstimateCameraZoomSeconds(startZoomHeight, endZoomHeight);
		float referenceX = cursor.HasState ? cursor.WorldX : 0f;
		float referenceZ = cursor.HasState ? cursor.WorldZ : 0f;
		double dx = edit.WorldX - referenceX;
		double dz = edit.WorldZ - referenceZ;
		double cursorGlideSeconds = EstimateCursorGlideSeconds(dx, dz, endZoomHeight);
		double panSeconds = EstimateCameraPanSeconds(context, dx, dz, endZoomHeight);
		double uxPointerSeconds = transitionMetrics.UxAdjustmentCount > 0
			? EstimatedUxPointerOverheadSeconds + EstimatedUxPointerStepSeconds * (transitionMetrics.UxAdjustmentCount - 1)
			: 0.0;
		breakdown = new ActionCostBreakdown
		{
			ScheduleSeconds = scheduleSeconds,
			CursorGlideSeconds = cursorGlideSeconds,
			UxPointerSeconds = uxPointerSeconds,
			CameraPanSeconds = panSeconds,
			CameraZoomSeconds = zoomSeconds,
			UxAdjustments = transitionMetrics.UxAdjustmentCount,
			HotkeyAdjustments = transitionMetrics.HotkeyAdjustmentCount
		};
		return breakdown.TotalSeconds;
	}

	private static float ComputeCursorZoomHeight(BuildContext context, float brushRadius)
	{
		float baseCameraHeight = MathF.Max(40f, context.MapSpan * 0.85f * 0.5f);
		float normalized = Math.Clamp((brushRadius - SmallCursorBrushRadius) / (LargeCursorBrushRadius - SmallCursorBrushRadius), 0f, 1f);
		float zoomScale = SmallCursorZoomScale + (1f - SmallCursorZoomScale) * normalized;
		return MathF.Max(20f, baseCameraHeight * zoomScale);
	}

	private static double EstimateCameraZoomSeconds(float startHeight, float targetHeight)
	{
		if (MathF.Abs(startHeight - targetHeight) <= 0.001f)
		{
			return 0.0;
		}

		float tolerance = MathF.Max(0.05f, targetHeight * CameraHeightSettleToleranceFraction);
		float referenceRate = ReplayCameraZoomSpeed * 0.55f;
		double duration = MathF.Log(1f + MathF.Abs(targetHeight - startHeight) / tolerance) / referenceRate;
		return Math.Max(0.2, duration);
	}

	private static double EstimateCursorGlideSeconds(double dx, double dz, float cameraHeight)
	{
		float pitchRadians = CameraPitchDegrees * MathF.PI / 180f;
		float halfFovRadians = CameraFieldOfViewDegrees * MathF.PI / 360f;
		float focalPixels = (ViewportHeight * 0.5f) / MathF.Tan(halfFovRadians);
		float xPixelsPerWorld = focalPixels * MathF.Sin(pitchRadians) / MathF.Max(1f, cameraHeight);
		float zPixelsPerWorld = xPixelsPerWorld * MathF.Sin(pitchRadians);
		double pixelDx = dx * xPixelsPerWorld;
		double pixelDz = dz * zPixelsPerWorld;
		double distancePixels = Math.Sqrt(pixelDx * pixelDx + pixelDz * pixelDz);
		return distancePixels / PointerGlidePixelsPerSecond;
	}

	private static double EstimateCameraPanSeconds(BuildContext context, double dx, double dz, float cameraHeight)
	{
		float pitchRadians = CameraPitchDegrees * MathF.PI / 180f;
		float halfFovRadians = CameraFieldOfViewDegrees * MathF.PI / 360f;
		float focalPixels = (ViewportHeight * 0.5f) / MathF.Tan(halfFovRadians);
		float xPixelsPerWorld = focalPixels * MathF.Sin(pitchRadians) / MathF.Max(1f, cameraHeight);
		float zPixelsPerWorld = xPixelsPerWorld * MathF.Sin(pitchRadians);
		float marginX = MathF.Min(ViewportWidth * CameraPanMarginFraction, CameraPanMaxMarginX);
		float marginY = MathF.Min(ViewportHeight * CameraPanMarginFraction, CameraPanMaxMarginY);
		double safeHalfPixelsX = ViewportWidth * 0.5 - marginX;
		double safeHalfPixelsZ = ViewportHeight * 0.5 - marginY;
		double pixelDx = Math.Abs(dx) * xPixelsPerWorld;
		double pixelDz = Math.Abs(dz) * zPixelsPerWorld;
		if (pixelDx <= safeHalfPixelsX && pixelDz <= safeHalfPixelsZ)
		{
			return 0.0;
		}

		double worldDistance = Math.Sqrt(dx * dx + dz * dz);
		if (worldDistance < 0.01)
		{
			return 0.0;
		}

		float baseCameraHeight = MathF.Max(40f, context.MapSpan * 0.85f * 0.5f);
		float overviewHeight = MathF.Max(baseCameraHeight, context.MapSpan * 0.85f);
		float maxZoom = MathF.Max(90f, baseCameraHeight);
		double directPanSpeed = ComputeTutorialPanSpeed(cameraHeight, maxZoom);
		double directPanSeconds = worldDistance / directPanSpeed;
		double overviewPanSpeed = ComputeTutorialPanSpeed(overviewHeight, maxZoom);
		double overviewPanSeconds = EstimateCameraZoomSeconds(cameraHeight, overviewHeight)
			+ worldDistance / overviewPanSpeed
			+ EstimateCameraZoomSeconds(overviewHeight, cameraHeight);
		if (worldDistance > 30.0 && overviewPanSeconds < directPanSeconds)
		{
			return overviewPanSeconds;
		}

		double excessWorldX = Math.Max(0.0, Math.Abs(dx) - safeHalfPixelsX / xPixelsPerWorld);
		double excessWorldZ = Math.Max(0.0, Math.Abs(dz) - safeHalfPixelsZ / zPixelsPerWorld);
		double requiredPanDistance = 0.0;
		if (excessWorldX > 0.0 && Math.Abs(dx) > 0.0001)
		{
			requiredPanDistance = Math.Max(requiredPanDistance, excessWorldX * worldDistance / Math.Abs(dx));
		}

		if (excessWorldZ > 0.0 && Math.Abs(dz) > 0.0001)
		{
			requiredPanDistance = Math.Max(requiredPanDistance, excessWorldZ * worldDistance / Math.Abs(dz));
		}

		requiredPanDistance = Math.Min(requiredPanDistance, worldDistance);
		return requiredPanDistance / directPanSpeed;
	}

	private static double ComputeTutorialPanSpeed(float cameraHeight, float maxZoom)
	{
		float zoomFactor = Math.Clamp(cameraHeight / (maxZoom * 5f), 0.2f, 3f);
		float speed = CameraMoveSpeed * (0.5f + zoomFactor) * ReplayCameraPanSpeedMultiplier;
		return Math.Max(1.0, speed);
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
