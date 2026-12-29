using System;
using System.Collections.Generic;
using System.Globalization;
using Realm.Shared.Maps;

namespace Realm.MapGeneration;

public static partial class TerrainTutorialPlanner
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
	private const int FloodFillExactMinimumVertices = 16;
	private const float FloodFillMaxCorruptionToCorrectRatio = 0.01f;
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
	private const int TargetOutlineMinimumComponentVertices = 16;
	private const int CoarseTextureFloodFillMinimumVertices = 16;
	private const int CoarseTextureFloodFillMaximumEvents = 128;
	private const float PaintHeightVariationMinimumRange = 0.5f;
	private const float PaintBaseSpillWeight = 4.0f;
	private const float PaintLargeCursorSpillWeight = 4.0f;
	private const float PaintHeightVariationSpillWeight = 2.5f;
	private const float PaintMaximumHeightVariation = 4.0f;
	private const double PaintSpillPenaltySecondsPerWeightedVertex = 0.08;

	private enum EditKind
	{
		HeightUniform,
		HeightMacroExact,
		HeightSmoothExact,
		HeightExact,
		HeightFill,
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
		public bool HeightFillRaises = true;
		public float BlockLevelHeight = 2f;
		public float BrushRadius = 4f;
		public float BrushStrength = 1f;
		public bool Square = true;
		public int SwatchIndex;
		public int GroundSwatchIndex = -1;
		public int CliffSwatchIndex = -1;
		public int CellX;
		public int CellZ;
		public int CellWidth;
		public int CellDepth;
		public float ExactHeight;
		public float WaterHeight = 0.9f;
		public int Gain;
		public int Spill;
		public float PaintHeightVariation;
		public double SelectionPenaltySeconds;
		public PaintChannel Channel;
		public int MaterialSwatch;
		public TerrainTutorialPropPlacement? Prop;
		public string PropTemplate = string.Empty;
		public float PropRotation;
		public float PropScale = 1f;
		public float WorldX;
		public float WorldY;
		public float WorldZ;
		public int Sequence;
		public string DragPhase = string.Empty;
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
		public bool HeightFillRaises;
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

		public static ToolConfigState CreateInitial(int defaultGround, int defaultCliff)
		{
			return new ToolConfigState
			{
				Tool = "Raise",
				BlockMode = false,
				HeightFillRaises = true,
				BlockLevelHeight = 2f,
				ExactHeight = 0f,
				BrushRadius = 2f,
				BrushStrength = 0.5f,
				Square = true,
				GroundSwatchIndex = defaultGround,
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
				HeightFillRaises,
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

	private struct PaintFootprintMetrics
	{
		public int Gain;
		public int Spill;
		public int Modified;
		public float HeightVariation;

		public int NetGain => Gain - Spill;
	}

	private class BuildContext
	{
		public MapFolderTerrain Target;
		public int Width;
		public int Depth;
		public int Stride;
		public int VertexCount;
		public int DefaultCliff;
		public int DefaultGround;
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
			DefaultGround = target.Textures.Count > 0 ? target.Textures[0].SwatchIndex : 0;
			DefaultCliff = target.Textures.Count > 1 ? target.Textures[1].SwatchIndex : DefaultGround;
			ActionDuration = actionDuration;
			PlaybackSpeed = playbackSpeed;
			TargetHeights = FitFloatArray(target.VertexHeights, VertexCount, 0f);
			TargetGround = FitIntArray(target.SplatIndices, VertexCount, DefaultGround);
			TargetCliff = FitIntArray(target.CliffSplatIndices, VertexCount, DefaultCliff);
			CurrentHeights = new float[VertexCount];
			CurrentGround = new int[VertexCount];
			CurrentCliff = new int[VertexCount];
			Array.Fill(CurrentGround, DefaultGround);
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
				Config = ToolConfigState.CreateInitial(DefaultGround, DefaultCliff),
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
		BuildHeightsWithRealTools(context);
		BuildPaint(context);
		BuildWaterWithRealTools(context);
		BuildProps(context);
		BuildPathing(context);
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

	private class CoarseTextureComponent
	{
		public int Material;
		public List<int> Nodes = new();
		public int MinimumX;
		public int MaximumX;
		public int MinimumZ;
		public int MaximumZ;
	}

	private static void TryApplyCoarseTargetTextureFloodFills(BuildContext context, PaintChannel channel)
	{
		int[] currentMaterials = channel == PaintChannel.Ground ? context.CurrentGround : context.CurrentCliff;
		int[] targetMaterials = channel == PaintChannel.Ground ? context.TargetGround : context.TargetCliff;
		bool[] visible = channel == PaintChannel.Ground ? context.GroundVisible : context.CliffVisible;
		int width = context.Width;
		int depth = context.Depth;
		int stride = context.Stride;
		int vertexCount = context.VertexCount;
		var visited = new bool[vertexCount];
		var queue = new Queue<int>();
		var components = new List<CoarseTextureComponent>();
		for (int start = 0; start < vertexCount; start++)
		{
			if (visited[start] || !visible[start])
			{
				continue;
			}

			int material = targetMaterials[start];
			visited[start] = true;
			queue.Clear();
			queue.Enqueue(start);
			var component = new CoarseTextureComponent
			{
				Material = material,
				MinimumX = width,
				MaximumX = 0,
				MinimumZ = depth,
				MaximumZ = 0
			};
			bool hasMismatch = false;
			while (queue.Count > 0)
			{
				int vertex = queue.Dequeue();
				component.Nodes.Add(vertex);
				int vertexX = vertex % stride;
				int vertexZ = vertex / stride;
				component.MinimumX = Math.Min(component.MinimumX, vertexX);
				component.MaximumX = Math.Max(component.MaximumX, vertexX);
				component.MinimumZ = Math.Min(component.MinimumZ, vertexZ);
				component.MaximumZ = Math.Max(component.MaximumZ, vertexZ);
				if (currentMaterials[vertex] != material)
				{
					hasMismatch = true;
				}

				if (vertexX > 0)
				{
					TryEnqueueCoarseTextureNeighbor(vertex - 1, material, targetMaterials, visible, visited, queue);
				}

				if (vertexX < width)
				{
					TryEnqueueCoarseTextureNeighbor(vertex + 1, material, targetMaterials, visible, visited, queue);
				}

				if (vertexZ > 0)
				{
					TryEnqueueCoarseTextureNeighbor(vertex - stride, material, targetMaterials, visible, visited, queue);
				}

				if (vertexZ < depth)
				{
					TryEnqueueCoarseTextureNeighbor(vertex + stride, material, targetMaterials, visible, visited, queue);
				}
			}

			if (hasMismatch && component.Nodes.Count >= CoarseTextureFloodFillMinimumVertices)
			{
				components.Add(component);
			}
		}

		components.Sort((first, second) => second.Nodes.Count.CompareTo(first.Nodes.Count));
		int emittedCount = 0;
		for (int componentIndex = 0; componentIndex < components.Count && emittedCount < CoarseTextureFloodFillMaximumEvents; componentIndex++)
		{
			CoarseTextureComponent component = components[componentIndex];
			int material = component.Material;
			bool stillMismatch = false;
			double averageX = 0.0;
			double averageZ = 0.0;
			for (int nodeIndex = 0; nodeIndex < component.Nodes.Count; nodeIndex++)
			{
				int vertex = component.Nodes[nodeIndex];
				if (currentMaterials[vertex] != material)
				{
					stillMismatch = true;
				}

				averageX += vertex % stride;
				averageZ += vertex / stride;
			}

			if (!stillMismatch)
			{
				continue;
			}

			averageX /= component.Nodes.Count;
			averageZ /= component.Nodes.Count;
			int clickVertex = component.Nodes[0];
			double bestDistance = double.MaxValue;
			for (int nodeIndex = 0; nodeIndex < component.Nodes.Count; nodeIndex++)
			{
				int vertex = component.Nodes[nodeIndex];
				if (currentMaterials[vertex] == material)
				{
					continue;
				}

				double deltaX = vertex % stride - averageX;
				double deltaZ = vertex / stride - averageZ;
				double distance = deltaX * deltaX + deltaZ * deltaZ;
				if (distance < bestDistance)
				{
					bestDistance = distance;
					clickVertex = vertex;
				}
			}

			for (int nodeIndex = 0; nodeIndex < component.Nodes.Count; nodeIndex++)
			{
				currentMaterials[component.Nodes[nodeIndex]] = material;
			}

			int cellX = Math.Min(component.MinimumX, width - 1);
			int cellZ = Math.Min(component.MinimumZ, depth - 1);
			int cellWidth = Math.Min(Math.Max(1, component.MaximumX - component.MinimumX), width - cellX);
			int cellDepth = Math.Min(Math.Max(1, component.MaximumZ - component.MinimumZ), depth - cellZ);
			int vertexWidth = cellWidth + 1;
			int vertexDepth = cellDepth + 1;
			var values = new int[vertexWidth * vertexDepth];
			for (int localZ = 0; localZ < vertexDepth; localZ++)
			{
				int globalZ = cellZ + localZ;
				int vertexRow = globalZ * stride;
				for (int localX = 0; localX < vertexWidth; localX++)
				{
					values[localZ * vertexWidth + localX] = currentMaterials[vertexRow + cellX + localX];
				}
			}

			var patch = new TerrainTutorialPatch
			{
				CellX = cellX,
				CellZ = cellZ,
				CellWidth = cellWidth,
				CellDepth = cellDepth
			};
			if (channel == PaintChannel.Ground)
			{
				patch.GroundMaterials = values;
			}
			else
			{
				patch.CliffMaterials = values;
			}

			int clickX = clickVertex % stride;
			int clickZ = clickVertex / stride;
			var edit = new PlannedEdit
			{
				Kind = EditKind.PaintFloodFill,
				Tool = "FloodFill",
				ToolFamily = "FloodFill",
				BlockMode = false,
				BlockLevelHeight = 2f,
				BrushRadius = LargeCursorBrushRadius,
				BrushStrength = 10f,
				Square = false,
				Channel = channel,
				MaterialSwatch = material,
				SwatchIndex = material,
				CliffSwatchIndex = channel == PaintChannel.Cliff ? material : 0,
				CellX = cellX,
				CellZ = cellZ,
				CellWidth = cellWidth,
				CellDepth = cellDepth,
				WorldX = (clickX - width * 0.5f) * QuadSize,
				WorldY = context.CurrentHeights[clickVertex],
				WorldZ = (clickZ - depth * 0.5f) * QuadSize,
				Sequence = NextSequence(context)
			};
			EmitPatch(context, edit, patch);
			UpdateCursor(context.Cursor, edit);
			emittedCount++;
		}
	}

	private static void TryEnqueueCoarseTextureNeighbor(
		int vertex,
		int material,
		int[] targetMaterials,
		bool[] visible,
		bool[] visited,
		Queue<int> queue)
	{
		if (visited[vertex] || !visible[vertex] || targetMaterials[vertex] != material)
		{
			return;
		}

		visited[vertex] = true;
		queue.Enqueue(vertex);
	}

	private static void BuildPaint(BuildContext context)
	{
		TryApplyCoarseTargetTextureFloodFills(context, PaintChannel.Ground);
		TryApplyCoarseTargetTextureFloodFills(context, PaintChannel.Cliff);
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
		if (!IsPaintMatchSufficient(context, PaintChannel.Ground))
		{
			TryApplyFloodFillCandidates(context, PaintChannel.Ground, groundCovered, cursorSizes, minimumFloodVertices);
		}
		if (!IsPaintMatchSufficient(context, PaintChannel.Cliff))
		{
			TryApplyFloodFillCandidates(context, PaintChannel.Cliff, cliffCovered, cursorSizes, minimumFloodVertices);
		}
		if (!IsPaintMatchSufficient(context, PaintChannel.Ground))
		{
			TryApplyTargetOutlineFloodFills(context, PaintChannel.Ground, groundCovered);
		}
		if (!IsPaintMatchSufficient(context, PaintChannel.Cliff))
		{
			TryApplyTargetOutlineFloodFills(context, PaintChannel.Cliff, cliffCovered);
		}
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

	private static void TryApplyTargetOutlineFloodFills(BuildContext context, PaintChannel channel, bool[] covered)
	{
		int[] currentMaterials = channel == PaintChannel.Ground ? context.CurrentGround : context.CurrentCliff;
		int[] targetMaterials = channel == PaintChannel.Ground ? context.TargetGround : context.TargetCliff;
		bool[] visible = channel == PaintChannel.Ground ? context.GroundVisible : context.CliffVisible;
		int width = context.Width;
		int depth = context.Depth;
		int stride = context.Stride;
		int vertexCount = context.VertexCount;
		HeightFillPaintShape[] shapes = CreateHeightFillPaintShapes();
		int prefixStride = width + 2;
		int[] badPrefix = new int[(width + 2) * (depth + 2)];
		int[] uncoveredPrefix = new int[(width + 2) * (depth + 2)];
		int[] mark = new int[vertexCount];
		bool[] outlineCovered = new bool[vertexCount];
		bool[] outlinePainted = new bool[vertexCount];
		bool[] visited = new bool[vertexCount];
		var queue = new Queue<int>();
		var plannedComponents = new List<(int Material, List<int> Nodes, List<HeightFillPaintOperation> Operations, int FloodClickVertex)>();
		int generation = 0;
		for (int start = 0; start < vertexCount; start++)
		{
			if (visited[start] || !visible[start])
			{
				continue;
			}

			int targetMaterial = targetMaterials[start];
			if (currentMaterials[start] == targetMaterial)
			{
				continue;
			}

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
					TryEnqueueOutlineComponentNeighbor(vertex - 1, targetMaterial, currentMaterials, targetMaterials, visible, visited, mark, generation, queue);
				}
				if (vertexX < width)
				{
					TryEnqueueOutlineComponentNeighbor(vertex + 1, targetMaterial, currentMaterials, targetMaterials, visible, visited, mark, generation, queue);
				}
				if (vertexZ > 0)
				{
					TryEnqueueOutlineComponentNeighbor(vertex - stride, targetMaterial, currentMaterials, targetMaterials, visible, visited, mark, generation, queue);
				}
				if (vertexZ < depth)
				{
					TryEnqueueOutlineComponentNeighbor(vertex + stride, targetMaterial, currentMaterials, targetMaterials, visible, visited, mark, generation, queue);
				}
			}

			if (nodes.Count < TargetOutlineMinimumComponentVertices)
			{
				continue;
			}

			List<HeightFillPaintOperation>? operations = BuildHeightFillOutlineOperations(
				context,
				visible,
				mark,
				generation,
				nodes,
				shapes,
				outlineCovered,
				outlinePainted,
				badPrefix,
				uncoveredPrefix,
				prefixStride,
				queue,
				out int floodClickVertex);
			if (operations == null)
			{
				continue;
			}

			int eventCount = operations.Count + (floodClickVertex >= 0 ? 1 : 0);
			if (eventCount <= 0 || eventCount >= nodes.Count)
			{
				continue;
			}

			plannedComponents.Add((targetMaterial, nodes, operations, floodClickVertex));
		}

		var outlineEdits = new List<PlannedEdit>();
		foreach (var planned in plannedComponents)
		{
			foreach (HeightFillPaintOperation operation in planned.Operations)
			{
				float worldX = (operation.CenterX - width * 0.5f) * QuadSize;
				float worldZ = (operation.CenterZ - depth * 0.5f) * QuadSize;
				outlineEdits.Add(new PlannedEdit
				{
					Kind = EditKind.PaintUniform,
					Tool = "PaintTexture",
					ToolFamily = "PaintTexture",
					BlockMode = true,
					BlockLevelHeight = 2f,
					BrushRadius = operation.Shape.BrushRadius,
					BrushStrength = 10f,
					Square = operation.Shape.Square,
					Channel = channel,
					MaterialSwatch = planned.Material,
					SwatchIndex = planned.Material,
					CliffSwatchIndex = channel == PaintChannel.Cliff ? planned.Material : 0,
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

		if (outlineEdits.Count > 0)
		{
			SortAndExecutePaintUniform(context, outlineEdits, covered, covered);
		}

		if (IsPaintMatchSufficient(context, channel))
		{
			return;
		}

		var pendingFloods = new List<int>();
		for (int plannedIndex = 0; plannedIndex < plannedComponents.Count; plannedIndex++)
		{
			if (plannedComponents[plannedIndex].FloodClickVertex >= 0)
			{
				pendingFloods.Add(plannedIndex);
			}
		}

		while (pendingFloods.Count > 0 && !IsPaintMatchSufficient(context, channel))
		{
			int bestPendingIndex = 0;
			if (context.Cursor.HasState)
			{
				double bestDistance = double.MaxValue;
				for (int pendingIndex = 0; pendingIndex < pendingFloods.Count; pendingIndex++)
				{
					var candidate = plannedComponents[pendingFloods[pendingIndex]];
					int candidateClickX = candidate.FloodClickVertex % stride;
					int candidateClickZ = candidate.FloodClickVertex / stride;
					float candidateWorldX = (candidateClickX - width * 0.5f) * QuadSize;
					float candidateWorldZ = (candidateClickZ - depth * 0.5f) * QuadSize;
					double deltaX = candidateWorldX - context.Cursor.WorldX;
					double deltaZ = candidateWorldZ - context.Cursor.WorldZ;
					double distance = deltaX * deltaX + deltaZ * deltaZ;
					if (distance < bestDistance)
					{
						bestDistance = distance;
						bestPendingIndex = pendingIndex;
					}
				}
			}

			var planned = plannedComponents[pendingFloods[bestPendingIndex]];
			pendingFloods.RemoveAt(bestPendingIndex);
			int minimumX = int.MaxValue;
			int maximumX = int.MinValue;
			int minimumZ = int.MaxValue;
			int maximumZ = int.MinValue;
			for (int nodeIndex = 0; nodeIndex < planned.Nodes.Count; nodeIndex++)
			{
				int vertex = planned.Nodes[nodeIndex];
				int vertexX = vertex % stride;
				int vertexZ = vertex / stride;
				minimumX = Math.Min(minimumX, vertexX);
				maximumX = Math.Max(maximumX, vertexX);
				minimumZ = Math.Min(minimumZ, vertexZ);
				maximumZ = Math.Max(maximumZ, vertexZ);
			}

			int clickX = planned.FloodClickVertex % stride;
			int clickZ = planned.FloodClickVertex / stride;
			float clickWorldX = (clickX - width * 0.5f) * QuadSize;
			float clickWorldZ = (clickZ - depth * 0.5f) * QuadSize;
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
				Channel = channel,
				MaterialSwatch = planned.Material,
				SwatchIndex = planned.Material,
				CliffSwatchIndex = channel == PaintChannel.Cliff ? planned.Material : 0,
				CellX = minimumX,
				CellZ = minimumZ,
				CellWidth = maximumX - minimumX,
				CellDepth = maximumZ - minimumZ,
				WorldX = clickWorldX,
				WorldY = context.CurrentHeights[planned.FloodClickVertex],
				WorldZ = clickWorldZ,
				Sequence = NextSequence(context)
			};
			TerrainTutorialPatch? floodPatch = ApplyPaintFloodFill(context, floodEdit, planned.Nodes, covered);
			if (floodPatch == null)
			{
				continue;
			}

			EmitPatch(context, floodEdit, floodPatch);
			UpdateCursor(context.Cursor, floodEdit);
		}
	}

	private static void TryEnqueueOutlineComponentNeighbor(
		int vertex,
		int targetMaterial,
		int[] currentMaterials,
		int[] targetMaterials,
		bool[] visible,
		bool[] visited,
		int[] mark,
		int generation,
		Queue<int> queue)
	{
		if (visited[vertex] || !visible[vertex] || currentMaterials[vertex] == targetMaterial || targetMaterials[vertex] != targetMaterial)
		{
			return;
		}

		visited[vertex] = true;
		mark[vertex] = generation;
		queue.Enqueue(vertex);
	}

	private static PaintFootprintMetrics MeasureBlockPaintFootprint(
		BuildContext context,
		PaintChannel channel,
		float worldX,
		float worldZ,
		float brushRadiusValue,
		bool square,
		int swatch)
	{
		int[] currentMaterials = channel == PaintChannel.Ground ? context.CurrentGround : context.CurrentCliff;
		int[] targetMaterials = channel == PaintChannel.Ground ? context.TargetGround : context.TargetCliff;
		int brushRadius = Math.Max(1, (int)MathF.Round(brushRadiusValue));
		float reach = brushRadius + 0.001f;
		int minimumPaintX = Math.Clamp((int)MathF.Floor((worldX - brushRadius) / QuadSize + context.Width * 0.5f), 0, context.Width);
		int maximumPaintX = Math.Clamp((int)MathF.Ceiling((worldX + brushRadius) / QuadSize + context.Width * 0.5f), 0, context.Width);
		int minimumPaintZ = Math.Clamp((int)MathF.Floor((worldZ - brushRadius) / QuadSize + context.Depth * 0.5f), 0, context.Depth);
		int maximumPaintZ = Math.Clamp((int)MathF.Ceiling((worldZ + brushRadius) / QuadSize + context.Depth * 0.5f), 0, context.Depth);
		var metrics = new PaintFootprintMetrics();
		float minimumHeight = float.MaxValue;
		float maximumHeight = float.MinValue;
		float heightSum = 0f;
		float heightSquareSum = 0f;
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

				int vertex = paintZ * context.Stride + paintX;
				if (!IsVertexVisible(context, channel, vertex) || currentMaterials[vertex] == swatch)
				{
					continue;
				}

				metrics.Modified++;
				if (targetMaterials[vertex] == swatch)
				{
					metrics.Gain++;
				}
				else
				{
					metrics.Spill++;
				}

				float height = context.CurrentHeights[vertex];
				minimumHeight = MathF.Min(minimumHeight, height);
				maximumHeight = MathF.Max(maximumHeight, height);
				heightSum += height;
				heightSquareSum += height * height;
			}
		}

		if (metrics.Modified > 1)
		{
			float heightRange = maximumHeight - minimumHeight;
			if (heightRange > PaintHeightVariationMinimumRange)
			{
				float meanHeight = heightSum / metrics.Modified;
				float variance = MathF.Max(0f, heightSquareSum / metrics.Modified - meanHeight * meanHeight);
				float standardDeviation = MathF.Sqrt(variance);
				metrics.HeightVariation = MathF.Min(
					PaintMaximumHeightVariation,
					MathF.Max(heightRange / TerrainCellTierHeight, standardDeviation / (TerrainCellTierHeight * 0.5f)));
			}
		}

		return metrics;
	}

	private static double ComputePaintSpillWeight(float brushRadius, float heightVariation)
	{
		float radiusFactor = Math.Clamp((brushRadius - 2f) / (LargeCursorBrushRadius - 2f), 0f, 1f);
		double sizeWeight = PaintBaseSpillWeight + PaintLargeCursorSpillWeight * radiusFactor;
		double heightWeight = 1.0 + PaintHeightVariationSpillWeight * heightVariation;
		return sizeWeight * heightWeight;
	}

	private static bool IsPaintSpillAcceptable(in PaintFootprintMetrics metrics, float brushRadius)
	{
		if (metrics.Modified <= 0 || metrics.Gain <= 0)
		{
			return false;
		}

		if (metrics.Spill == 0)
		{
			return true;
		}

		double spillWeight = ComputePaintSpillWeight(brushRadius, metrics.HeightVariation);
		return metrics.Gain > metrics.Spill * spillWeight;
	}

	private static double ComputePaintSelectionPenaltySeconds(in PaintFootprintMetrics metrics, float brushRadius)
	{
		if (metrics.Spill <= 0 || metrics.Gain <= 0)
		{
			return 0.0;
		}

		return metrics.Spill * ComputePaintSpillWeight(brushRadius, metrics.HeightVariation) * PaintSpillPenaltySecondsPerWeightedVertex;
	}

	private static float ComputeFloodFillHeightVariation(BuildContext context, List<int> component)
	{
		if (component.Count <= 1)
		{
			return 0f;
		}

		float minimumHeight = float.MaxValue;
		float maximumHeight = float.MinValue;
		float heightSum = 0f;
		float heightSquareSum = 0f;
		for (int componentIndex = 0; componentIndex < component.Count; componentIndex++)
		{
			float height = context.CurrentHeights[component[componentIndex]];
			minimumHeight = MathF.Min(minimumHeight, height);
			maximumHeight = MathF.Max(maximumHeight, height);
			heightSum += height;
			heightSquareSum += height * height;
		}

		float heightRange = maximumHeight - minimumHeight;
		if (heightRange <= PaintHeightVariationMinimumRange)
		{
			return 0f;
		}

		float meanHeight = heightSum / component.Count;
		float variance = MathF.Max(0f, heightSquareSum / component.Count - meanHeight * meanHeight);
		float standardDeviation = MathF.Sqrt(variance);
		return MathF.Min(
			PaintMaximumHeightVariation,
			MathF.Max(heightRange / TerrainCellTierHeight, standardDeviation / (TerrainCellTierHeight * 0.5f)));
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
		int[] componentVertexTags = new int[context.VertexCount];
		int componentTag = 0;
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
				componentTag++;
				componentVertexTags[startVertex] = componentTag;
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
					componentVertexTags[vertex] = componentTag;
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

				if (clickVertex < 0 || component.Count < FloodFillExactMinimumVertices || targetCounts.Count == 0)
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
				float floodHeightVariation = ComputeFloodFillHeightVariation(context, component);
				double floodHeightWeight = 1.0 + PaintHeightVariationSpillWeight * floodHeightVariation;
				if (dominantCount == 0 || corruptCount > dominantCount * FloodFillMaxCorruptionToCorrectRatio / floodHeightWeight)
				{
					continue;
				}

				bool walledByOtherTargets = true;
				for (int componentIndex = 0; componentIndex < component.Count && walledByOtherTargets; componentIndex++)
				{
					int vertex = component[componentIndex];
					int vertexX = vertex % context.Stride;
					int vertexZ = vertex / context.Stride;
					if (vertexX > 0)
					{
						int neighbor = vertex - 1;
						walledByOtherTargets = componentVertexTags[neighbor] == componentTag || targetMaterials[neighbor] != dominantMaterial;
					}

					if (walledByOtherTargets && vertexX < context.Width)
					{
						int neighbor = vertex + 1;
						walledByOtherTargets = componentVertexTags[neighbor] == componentTag || targetMaterials[neighbor] != dominantMaterial;
					}

					if (walledByOtherTargets && vertexZ > 0)
					{
						int neighbor = vertex - context.Stride;
						walledByOtherTargets = componentVertexTags[neighbor] == componentTag || targetMaterials[neighbor] != dominantMaterial;
					}

					if (walledByOtherTargets && vertexZ < context.Depth)
					{
						int neighbor = vertex + context.Stride;
						walledByOtherTargets = componentVertexTags[neighbor] == componentTag || targetMaterials[neighbor] != dominantMaterial;
					}
				}

				bool exactWalledComponent = corruptCount == 0 && walledByOtherTargets;
				if (!exactWalledComponent)
				{
					if (component.Count < minimumVertexCount)
					{
						continue;
					}

					if (FloodFillAreaCloselyFitsCursor(context, component, minX, minZ, maxX, maxZ, cursorSizes))
					{
						continue;
					}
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
			SortAndExecutePaintUniform(context, edits, groundCovered, cliffCovered, true);
			edits.Clear();
			if (!IsPaintMatchSufficient(context, PaintChannel.Ground))
			{
				CollectPaintRepairOps(context, PaintChannel.Ground, size, -1, edits);
			}
			if (!IsPaintMatchSufficient(context, PaintChannel.Cliff))
			{
				CollectPaintRepairOps(context, PaintChannel.Cliff, size, -1, edits);
			}
			SortAndExecutePaintUniform(context, edits, groundCovered, cliffCovered, true);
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
				PaintFootprintMetrics metrics = MeasureBlockPaintFootprint(context, channel, worldX, worldZ, size, true, dominantMaterial);
				if (metrics.NetGain <= 0)
				{
					continue;
				}

				edits.Add(new PlannedEdit
				{
					Kind = EditKind.PaintUniform,
					Tool = "PaintTexture",
					ToolFamily = "PaintTexture",
					BlockMode = true,
					BrushRadius = size,
					BrushStrength = 10f,
					Square = true,
					Channel = channel,
					MaterialSwatch = dominantMaterial,
					SwatchIndex = dominantMaterial,
					CliffSwatchIndex = channel == PaintChannel.Cliff ? dominantMaterial : 0,
					Gain = metrics.Gain,
					Spill = metrics.Spill,
					PaintHeightVariation = metrics.HeightVariation,
					SelectionPenaltySeconds = ComputePaintSelectionPenaltySeconds(metrics, size),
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
				PaintFootprintMetrics metrics = MeasureBlockPaintFootprint(context, channel, worldX, worldZ, size, square, dominantMaterial);
				if (metrics.NetGain <= 0)
				{
					continue;
				}

				var edit = new PlannedEdit
				{
					Kind = EditKind.PaintUniform,
					Tool = "PaintTexture",
					ToolFamily = "PaintTexture",
					BlockMode = true,
					BrushRadius = size,
					BrushStrength = 10f,
					Square = square,
					Channel = channel,
					MaterialSwatch = dominantMaterial,
					SwatchIndex = dominantMaterial,
					CliffSwatchIndex = channel == PaintChannel.Cliff ? dominantMaterial : 0,
					Gain = metrics.Gain,
					Spill = metrics.Spill,
					PaintHeightVariation = metrics.HeightVariation,
					SelectionPenaltySeconds = ComputePaintSelectionPenaltySeconds(metrics, size),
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

	private static void SortAndExecutePaintUniform(BuildContext context, List<PlannedEdit> edits, bool[] groundCovered, bool[] cliffCovered, bool allowRecoverySpill = false)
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
			TerrainTutorialPatch? patch = ApplyPaintUniform(context, edit, covered, allowRecoverySpill);
			if (patch == null)
			{
				continue;
			}

			EmitPatch(context, edit, patch);
			UpdateCursor(context.Cursor, edit);
		}
	}


	private static TerrainTutorialPatch? ApplyPaintUniform(BuildContext context, PlannedEdit edit, bool[] covered, bool allowRecoverySpill = false)
	{
		return ApplyBlockPaintTool(context, edit, covered, true, allowRecoverySpill);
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
		else if (edit.Tool == "Height")
		{
			groundSwatchIndex = edit.GroundSwatchIndex;
			cliffSwatchIndex = edit.CliffSwatchIndex;
			paintChannel = "Both";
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
			WaterHeight = edit.WaterHeight,
			PaintChannel = paintChannel,
			BrushRadius = edit.BrushRadius,
			BrushStrength = edit.BrushStrength,
			Square = edit.Square,
			BlockMode = edit.BlockMode,
			HeightFillRaises = edit.HeightFillRaises,
			BlockLevelHeight = edit.BlockLevelHeight,
			ExactHeight = edit.ExactHeight,
			PropTemplate = edit.PropTemplate,
			PropRotation = edit.PropRotation,
			PropScale = edit.PropScale,
			WorldX = edit.WorldX,
			WorldY = edit.WorldY,
			WorldZ = edit.WorldZ,
			DragPhase = edit.DragPhase,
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
			target.BlockMode = rawEvent.BlockMode;
			target.BlockLevelHeight = rawEvent.BlockLevelHeight;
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
		else if (rawEvent.Tool == "HeightFill")
		{
			target.BlockMode = false;
			target.BlockLevelHeight = 2f;
			target.BrushRadius = rawEvent.BrushRadius;
			target.BrushStrength = rawEvent.BrushStrength;
			target.Square = rawEvent.Square;
			target.HeightFillRaises = rawEvent.HeightFillRaises;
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

			target.WaterHeight = rawEvent.WaterHeight;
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
			if (edit.GroundSwatchIndex >= 0)
			{
				target.GroundSwatchIndex = edit.GroundSwatchIndex;
			}

			if (edit.CliffSwatchIndex >= 0)
			{
				target.CliffSwatchIndex = edit.CliffSwatchIndex;
			}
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
			target.BlockMode = edit.BlockMode;
			target.BlockLevelHeight = edit.BlockLevelHeight;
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
		else if (edit.Tool == "HeightFill")
		{
			target.BlockMode = false;
			target.BlockLevelHeight = 2f;
			target.BrushRadius = edit.BrushRadius;
			target.BrushStrength = edit.BrushStrength;
			target.Square = edit.Square;
			target.HeightFillRaises = edit.HeightFillRaises;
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

			target.WaterHeight = edit.WaterHeight;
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

		if (timeline.Config.HeightFillRaises != target.HeightFillRaises)
		{
			ToolConfigState next = timeline.Config;
			next.HeightFillRaises = target.HeightFillRaises;
			CommitTransitionField(context, ref timeline, next, "heightFillRaises", null, events, ref metrics);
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

		if (MathF.Abs(timeline.Config.WaterHeight - target.WaterHeight) > 0.0001f)
		{
			ToolConfigState next = timeline.Config;
			next.WaterHeight = target.WaterHeight;
			CommitTransitionField(context, ref timeline, next, "waterHeight", null, events, ref metrics);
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
				HeightFillRaises = nextConfig.HeightFillRaises,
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
			case "heightFillRaises":
				uxControlName = "OptHeightFillDirection";
				uxAction = "option";
				uxIndex = nextConfig.HeightFillRaises ? 0 : 1;
				uxValue = nextConfig.HeightFillRaises ? 1f : 0f;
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
			case "waterHeight":
				uxControlName = "SldWaterHeight";
				uxAction = "slider";
				uxValue = nextConfig.WaterHeight;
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
			"HeightFill" => string.Empty,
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
			"HeightFill" => "BtnHeightFill",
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
				double selectionCost = cost + Math.Max(0.0, edits[index].SelectionPenaltySeconds);
				if (selectionCost < bestCost - 0.0001 || (Math.Abs(selectionCost - bestCost) <= 0.0001 && edits[index].Sequence < bestSequence))
				{
					bestIndex = index;
					bestCost = selectionCost;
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
			if (edit.GroundSwatchIndex >= 0)
			{
				cursor.SwatchIndex = edit.GroundSwatchIndex;
			}

			if (edit.CliffSwatchIndex >= 0)
			{
				cursor.CliffSwatchIndex = edit.CliffSwatchIndex;
			}

			cursor.Channel = PaintChannel.Both;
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
