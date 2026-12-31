using System;
using System.Collections.Generic;
using System.Globalization;
using Realm.Shared.Maps;

namespace Realm.MapGeneration;

public static partial class TerrainTutorialPlanner
{
	private const int BlankPathingCode = 44;
	private const float QuadSize = 2f;
	private const double UxAdjustmentDuration = 1.0;
	private const double ToolConfigUxDebounceSeconds = 10.0;
	private const double HotkeyLabelThrottleSeconds = 1.0;
	private const double HotkeyLabelVisibleSeconds = 5.0;
	private const double WaterBasinDelaySeconds = 1.0;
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
	private const float ReplayCameraRotationDegreesPerSecond = 90f;
	private const double CameraRotationThrottleSeconds = 15.0;
	private const double CameraRotationThrottlePenaltySeconds = 60.0;
	private const float CameraRaycastMaximumStepWorld = 0.75f;
	private const int CameraRaycastMaximumSteps = 128;
	private const int CameraVisibilitySampleLimit = 64;
	private const float CameraRotationMinimumSeconds = 0.35f;

	private enum EditKind
	{
		HeightUniform,
		HeightMacroExact,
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
		Both,
		None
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
		public string PseudoTool = string.Empty;
		public int[]? AffectedVertices;
		public int[]? AffectedCells;
		public int VisibilityTerrainVersion = -1;
		public int[]? VisibilityVisibleCounts;
		public int[]? VisibilityTotalCounts;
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
		public double WallTime;
		public double LastHotkeyTime;
		public double LastConfigAdjustmentTime;
		public float CameraYaw;
		public double LastCameraRotationWallTime;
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
		public double CameraRotationSeconds;
		public bool CameraRotationBlocked;
		public int UxAdjustments;
		public int HotkeyAdjustments;

		public double TotalSeconds => Math.Max(ScheduleSeconds, CursorGlideSeconds + UxPointerSeconds) + CameraPanSeconds + CameraZoomSeconds + CameraRotationSeconds;
	}

	private struct ToolAccess
	{
		public bool Height;
		public bool Raise;
		public bool Lower;
		public bool PaintTexture;
		public bool FloodFill;
		public bool HeightFill;
		public bool Water;
		public bool PlaceProp;
		public bool PaintPathing;
		public bool SelectArea;
		public bool PasteArea;
		public bool Ramp;
		public bool Smooth;
		public bool Plateau;
		public bool PathingFloodFill;

		public static ToolAccess All => new()
		{
			Height = true,
			Raise = true,
			Lower = true,
			PaintTexture = true,
			FloodFill = true,
			HeightFill = true,
			Water = true,
			PlaceProp = true,
			PaintPathing = true,
			SelectArea = true,
			PasteArea = true,
			Ramp = true,
			Smooth = true,
			Plateau = true,
			PathingFloodFill = true
		};

		public static ToolAccess FromAllowedTools(IReadOnlyList<string>? allowedTools)
		{
			if (allowedTools == null)
			{
				return All;
			}

			var access = new ToolAccess();
			for (int index = 0; index < allowedTools.Count; index++)
			{
				string tool = allowedTools[index];
				if (string.IsNullOrWhiteSpace(tool))
				{
					continue;
				}

				string normalizedTool = MapPseudoToolCatalog.Normalize(tool);
				if (MapPseudoToolCatalog.TryParse(normalizedTool, out MapPseudoToolDefinition pseudoDefinition))
				{
					for (int requirementIndex = 0; requirementIndex < pseudoDefinition.RequiredMacroTools.Count; requirementIndex++)
					{
						EnableMacroTool(ref access, pseudoDefinition.RequiredMacroTools[requirementIndex], tool, allowedTools);
					}

					continue;
				}

				EnableMacroTool(ref access, normalizedTool, tool, allowedTools);
			}

			return access;
		}

		private static void EnableMacroTool(ref ToolAccess access, string normalizedTool, string originalTool, IReadOnlyList<string> allowedTools)
		{
			switch (normalizedTool)
			{
				case MapReplayToolNames.TexturePaint:
				case "painttexture":
					access.PaintTexture = true;
					break;
				case MapReplayToolNames.TextureFloodFill:
				case "floodfill":
				case "flood_fill":
					access.FloodFill = true;
					break;
				case MapReplayToolNames.TerrainHeight:
				case "height":
					access.Height = true;
					break;
				case MapReplayToolNames.TerrainRaise:
				case "raise":
					access.Raise = true;
					break;
				case MapReplayToolNames.TerrainLower:
				case "lower":
					access.Lower = true;
					break;
				case MapReplayToolNames.TerrainHeightFloodFill:
				case "heightfill":
				case "height_flood_fill":
					access.HeightFill = true;
					break;
				case MapReplayToolNames.WaterFloodFill:
				case "water":
					access.Water = true;
					break;
				case MapReplayToolNames.PlaceProp:
				case "placeprop":
					access.PlaceProp = true;
					break;
				case MapReplayToolNames.PathingPaint:
				case "paintpathing":
					access.PaintPathing = true;
					break;
				case MapReplayToolNames.SelectArea:
				case "selectarea":
					access.SelectArea = true;
					break;
				case MapReplayToolNames.PasteArea:
				case "pastearea":
				case "copy_area":
				case "clipboard":
					access.PasteArea = true;
					access.SelectArea = true;
					break;
				case MapReplayToolNames.Ramp:
					access.Ramp = true;
					break;
				case MapReplayToolNames.Smooth:
					access.Smooth = true;
					break;
				case MapReplayToolNames.Plateau:
				case "flatten":
					access.Plateau = true;
					break;
				case MapReplayToolNames.PathingFloodFill:
				case "pathingfloodfill":
				case "flood_fill_pathing":
					access.PathingFloodFill = true;
					break;
				default:
					throw new ArgumentException($"Unknown macro tool '{originalTool}'.", nameof(allowedTools));
			}
		}
	}

	private class BuildResult
	{
		public TerrainTutorialReplay Replay = null!;
		public TimelineSimulation Timeline;
		public CursorState Cursor = new();
		public int SequenceCounter;
	}

	private class BuildContext
	{
		public MapFolderTerrain Start;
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
		public byte[] TargetWaterModes;
		public byte[] TargetWaterProfiles;
		public float[] TargetWaterFields;
		public byte[] CurrentWaterModes;
		public byte[] CurrentWaterProfiles;
		public float[] CurrentWaterFields;
		public byte[] TargetPathing;
		public byte[] CurrentPathing;
		public List<MapPlacedProp> CurrentProps;
		public float MapSpan;
		public double ActionDuration;
		public double PlaybackSpeed;
		public TerrainTutorialReplay Replay;
		public TimelineSimulation Timeline;
		public CursorState Cursor = new();
		public int SequenceCounter;
		public bool AllowHeight;
		public bool AllowRaise;
		public bool AllowLower;
		public bool AllowPaintTexture;
		public bool AllowFloodFillTexture;
		public bool AllowHeightFill;
		public bool AllowWater;
		public bool AllowPlaceProp;
		public bool AllowPaintPathing;
		public bool AllowSelectArea;
		public bool AllowPasteArea;
		public bool AllowRamp;
		public bool AllowSmooth;
		public bool AllowPlateau;
		public bool AllowPathingFloodFill;
		public double EstimatedVideoSeconds;
		public double EstimatedScheduleSeconds;
		public double EstimatedCursorGlideSeconds;
		public double EstimatedUxPointerSeconds;
		public double EstimatedCameraPanSeconds;
		public double EstimatedCameraZoomSeconds;
		public double EstimatedCameraRotationSeconds;
		public int PlannedUxAdjustmentCount;
		public int PlannedHotkeyAdjustmentCount;
		public int GroundMatchCount;
		public int CliffMatchCount;
		public int TerrainGeometryVersion;
		public List<PendingActionToken> PendingVisibleWitnesses = new();

		public BuildContext(
			MapFolderTerrain start,
			MapFolderTerrain target,
			string mapName,
			int apm,
			double actionDuration,
			double playbackSpeed,
			ToolAccess access,
			BuildResult? continuation)
		{
			Start = start;
			Target = target;
			Width = target.Width;
			Depth = target.Depth;
			Stride = Width + 1;
			VertexCount = Stride * (Depth + 1);
			(DefaultGround, DefaultCliff) = TerrainHiddenDataFileCleaner.ResolveDefaultSwatchIndices(target);
			ActionDuration = actionDuration;
			PlaybackSpeed = playbackSpeed;
			TargetHeights = FitFloatArray(target.VertexHeights, VertexCount, 0f);
			TargetGround = FitIntArray(target.SplatIndices, VertexCount, DefaultGround);
			TargetCliff = FitIntArray(target.CliffSplatIndices, VertexCount, DefaultCliff);
			CurrentHeights = FitFloatArray(start.VertexHeights, VertexCount, 0f);
			CurrentGround = FitIntArray(start.SplatIndices, VertexCount, DefaultGround);
			CurrentCliff = FitIntArray(start.CliffSplatIndices, VertexCount, DefaultCliff);
			int cellCount = Width * Depth;
			TargetWaterModes = FitByteArray(target.WaterModes, cellCount, 0);
			TargetWaterProfiles = FitByteArray(target.WaterProfileIndices, cellCount, 0);
			TargetWaterFields = FitFloatArray(target.WaterSurfaceHeights, cellCount, 0f);
			CurrentWaterModes = FitByteArray(start.WaterModes, cellCount, 0);
			CurrentWaterProfiles = FitByteArray(start.WaterProfileIndices, cellCount, 0);
			CurrentWaterFields = FitFloatArray(start.WaterSurfaceHeights, cellCount, 0f);
			TargetPathing = FitByteArray(target.PathingCodes, cellCount, BlankPathingCode);
			CurrentPathing = FitByteArray(start.PathingCodes, cellCount, BlankPathingCode);
			CurrentProps = new List<MapPlacedProp>(start.Props);
			AllowHeight = access.Height;
			AllowRaise = access.Raise;
			AllowLower = access.Lower;
			AllowPaintTexture = access.PaintTexture;
			AllowFloodFillTexture = access.FloodFill;
			AllowHeightFill = access.HeightFill;
			AllowWater = access.Water;
			AllowPlaceProp = access.PlaceProp;
			AllowPaintPathing = access.PaintPathing;
			AllowSelectArea = access.SelectArea;
			AllowPasteArea = access.PasteArea;
			AllowRamp = access.Ramp;
			AllowSmooth = access.Smooth;
			AllowPlateau = access.Plateau;
			AllowPathingFloodFill = access.PathingFloodFill;
			MapSpan = Math.Max(1f, Math.Max(Width, Depth) * QuadSize);
			Replay = new TerrainTutorialReplay
			{
				MapName = mapName,
				Width = Width,
				Depth = Depth,
				QuadSize = QuadSize,
				Apm = apm,
				StartMapFolder = start.FolderPath
			};
			if (continuation != null)
			{
				Timeline = continuation.Timeline;
				Cursor = CloneCursor(continuation.Cursor);
				SequenceCounter = continuation.SequenceCounter;
			}
			else
			{
				Timeline = new TimelineSimulation
				{
					Config = ToolConfigState.CreateInitial(DefaultGround, DefaultCliff),
					CurrentModule = "Terrain",
					Time = actionDuration,
					WallTime = actionDuration,
					LastHotkeyTime = double.NegativeInfinity,
					LastConfigAdjustmentTime = double.NegativeInfinity,
					CameraYaw = 0f,
					LastCameraRotationWallTime = double.NegativeInfinity
				};
			}
		}

		public bool IsTextureVertexVisible(PaintChannel channel, int vertex)
		{
			if (vertex < 0 || vertex >= VertexCount)
			{
				return true;
			}

			bool[] visibility = channel == PaintChannel.Ground ? Target.GroundVertexVisible : Target.CliffVertexVisible;
			return vertex >= visibility.Length || visibility[vertex];
		}

		public bool ChannelTargetIsUniform(PaintChannel channel)
		{
			int[] targetMaterials = channel == PaintChannel.Ground ? TargetGround : TargetCliff;
			int firstSwatch = int.MinValue;
			bool hasVisibleVertex = false;
			for (int vertex = 0; vertex < VertexCount; vertex++)
			{
				if (!IsTextureVertexVisible(channel, vertex))
				{
					continue;
				}

				int swatch = targetMaterials[vertex];
				if (!hasVisibleVertex)
				{
					firstSwatch = swatch;
					hasVisibleVertex = true;
				}
				else if (swatch != firstSwatch)
				{
					return false;
				}
			}

			return hasVisibleVertex;
		}

		public bool ShouldUseHeightTextureWrites(PaintChannel channel)
		{
			if (channel != PaintChannel.Ground && channel != PaintChannel.Cliff)
			{
				return false;
			}

			int[] currentMaterials = channel == PaintChannel.Ground ? CurrentGround : CurrentCliff;
			int[] targetMaterials = channel == PaintChannel.Ground ? TargetGround : TargetCliff;
			for (int vertex = 0; vertex < VertexCount; vertex++)
			{
				if (IsTextureVertexVisible(channel, vertex) && currentMaterials[vertex] != targetMaterials[vertex])
				{
					return true;
				}
			}

			return false;
		}
	}

	public static TerrainTutorialReplay BuildReplay(
		MapFolderTerrain startMap,
		MapFolderTerrain endMap,
		string mapName,
		int apm,
		double playbackSpeed = 1.0,
		IReadOnlyList<string>? allowedTools = null)
	{
		if (startMap == null)
		{
			throw new ArgumentNullException(nameof(startMap));
		}

		if (endMap == null)
		{
			throw new ArgumentNullException(nameof(endMap));
		}

		if (startMap.Width != endMap.Width || startMap.Depth != endMap.Depth)
		{
			throw new ArgumentException($"Start map is {startMap.Width}x{startMap.Depth} but end map is {endMap.Width}x{endMap.Depth}.");
		}

		int clampedApm = Math.Clamp(apm, 30, 400);
		double actionDuration = Math.Max(0.05, 60.0 / clampedApm);
		double clampedPlaybackSpeed = Math.Clamp(playbackSpeed, 0.15, 20.0);
		ToolAccess access = ToolAccess.FromAllowedTools(allowedTools);
		return BuildReplayCore(startMap, endMap, mapName, clampedApm, actionDuration, clampedPlaybackSpeed, access, null).Replay;
	}

	public static TerrainTutorialReplay BuildReplay(
		string startMapFolder,
		string endMapFolder,
		string mapName,
		int apm,
		double playbackSpeed = 1.0,
		IReadOnlyList<string>? allowedTools = null)
	{
		MapFolderTerrain startMap = MapFolderTerrainReader.Read(startMapFolder);
		MapFolderTerrain endMap = MapFolderTerrainReader.Read(endMapFolder);
		return BuildReplay(startMap, endMap, mapName, apm, playbackSpeed, allowedTools);
	}

	private static BuildResult BuildReplayCore(
		MapFolderTerrain startMap,
		MapFolderTerrain endMap,
		string mapName,
		int apm,
		double actionDuration,
		double playbackSpeed,
		ToolAccess access,
		BuildResult? continuation)
	{
		var context = new BuildContext(startMap, endMap, mapName, apm, actionDuration, playbackSpeed, access, continuation);
		SearchAndApplyClipboardCompositeTools(context);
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
		context.Replay.EstimatedCameraRotationSeconds = context.EstimatedCameraRotationSeconds;
		context.Replay.EstimatedVideoSeconds = context.EstimatedVideoSeconds;
		context.Replay.PlannedUxAdjustmentCount = context.PlannedUxAdjustmentCount;
		context.Replay.PlannedHotkeyAdjustmentCount = context.PlannedHotkeyAdjustmentCount;
		return new BuildResult
		{
			Replay = context.Replay,
			Timeline = context.Timeline,
			Cursor = context.Cursor,
			SequenceCounter = context.SequenceCounter
		};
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

	private static byte[] FitByteArray(byte[] source, int length, byte defaultValue)
	{
		var result = new byte[length];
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

	private static string PaintChannelName(PaintChannel channel)
	{
		return channel switch
		{
			PaintChannel.Ground => "Ground",
			PaintChannel.Cliff => "Cliff",
			PaintChannel.Both => "Both",
			_ => "None"
		};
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

	private static void BuildPaint(BuildContext context)
	{
		if (!context.AllowPaintTexture && !context.AllowFloodFillTexture)
		{
			return;
		}

		context.GroundMatchCount = 0;
		context.CliffMatchCount = 0;
		for (int vertex = 0; vertex < context.VertexCount; vertex++)
		{
			if (context.IsTextureVertexVisible(PaintChannel.Ground, vertex)
			    && context.CurrentGround[vertex] == context.TargetGround[vertex])
			{
				context.GroundMatchCount++;
			}

			if (context.IsTextureVertexVisible(PaintChannel.Cliff, vertex)
			    && context.CurrentCliff[vertex] == context.TargetCliff[vertex])
			{
				context.CliffMatchCount++;
			}
		}

		SearchAndApplyTextureBorderFloodStamps(context);
		BuildExactBlockPaintPass(context);
		context.GroundMatchCount = 0;
		context.CliffMatchCount = 0;
		for (int vertex = 0; vertex < context.VertexCount; vertex++)
		{
			if (context.IsTextureVertexVisible(PaintChannel.Ground, vertex)
			    && context.CurrentGround[vertex] == context.TargetGround[vertex])
			{
				context.GroundMatchCount++;
			}

			if (context.IsTextureVertexVisible(PaintChannel.Cliff, vertex)
			    && context.CurrentCliff[vertex] == context.TargetCliff[vertex])
			{
				context.CliffMatchCount++;
			}
		}
	}

	private static bool TryConsumeMatchingProp(List<MapPlacedProp> remainingStartProps, MapPlacedProp targetProp)
	{
		for (int index = 0; index < remainingStartProps.Count; index++)
		{
			MapPlacedProp startProp = remainingStartProps[index];
			if (!string.Equals(startProp.TemplateId, targetProp.TemplateId, StringComparison.OrdinalIgnoreCase)
			    || MathF.Abs(startProp.X - targetProp.X) > 0.05f
			    || MathF.Abs(startProp.Y - targetProp.Y) > 0.05f
			    || MathF.Abs(startProp.Z - targetProp.Z) > 0.05f
			    || MathF.Abs(startProp.RotationY - targetProp.RotationY) > 0.05f
			    || MathF.Abs(startProp.Scale - targetProp.Scale) > 0.05f)
			{
				continue;
			}

			remainingStartProps.RemoveAt(index);
			return true;
		}

		return false;
	}

	private static void BuildProps(BuildContext context)
	{
		if (!context.AllowPlaceProp)
		{
			return;
		}

		var remainingStartProps = new List<MapPlacedProp>(context.CurrentProps);
		var edits = new List<PlannedEdit>();
		foreach (MapPlacedProp prop in context.Target.Props)
		{
			if (TryConsumeMatchingProp(remainingStartProps, prop))
			{
				continue;
			}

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
			if (edit.Prop != null)
			{
				context.CurrentProps.Add(new MapPlacedProp(
					edit.Prop.TemplateId,
					edit.Prop.X,
					edit.Prop.Y,
					edit.Prop.Z,
					edit.Prop.RotationY,
					edit.Prop.Scale));
			}
		}
	}

	private static void BuildPathing(BuildContext context)
	{
		if (context.AllowPathingFloodFill)
		{
			SearchAndApplyPathingFloodStamps(context);
		}

		if (!context.AllowRaise)
		{
			return;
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
		else if (edit.Tool == "Height")
		{
			groundSwatchIndex = edit.GroundSwatchIndex;
			cliffSwatchIndex = edit.CliffSwatchIndex;
			paintChannel = PaintChannelName(edit.Channel);
		}
		else if (edit.Tool == "Ramp")
		{
			groundSwatchIndex = edit.GroundSwatchIndex;
			cliffSwatchIndex = edit.CliffSwatchIndex;
			paintChannel = PaintChannelName(edit.Channel);
		}
		else if (edit.Tool == "Plateau")
		{
			cliffSwatchIndex = edit.CliffSwatchIndex;
			paintChannel = "Cliff";
		}
		else if (edit.Tool == "Water")
		{
			waterProfileIndex = edit.SwatchIndex;
		}

		var rawEvent = new TerrainTutorialEvent
		{
			Kind = "patch",
			Tool = edit.Tool,
			PseudoTool = edit.PseudoTool,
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
		TimelineSimulation simulatedTimeline = context.Timeline;
		if (edit != null)
		{
			EvaluateActionCostSeconds(
				context,
				context.Cursor,
				context.Timeline,
				edit,
				out simulatedTimeline,
				out ActionCostBreakdown breakdown,
				out CameraRotationDecision rotationDecision);
			double playbackScale = 1.0 / context.PlaybackSpeed;
			context.EstimatedVideoSeconds += breakdown.TotalSeconds * playbackScale;
			context.EstimatedScheduleSeconds += breakdown.ScheduleSeconds * playbackScale;
			context.EstimatedCursorGlideSeconds += breakdown.CursorGlideSeconds * playbackScale;
			context.EstimatedUxPointerSeconds += breakdown.UxPointerSeconds * playbackScale;
			context.EstimatedCameraPanSeconds += breakdown.CameraPanSeconds * playbackScale;
			context.EstimatedCameraZoomSeconds += breakdown.CameraZoomSeconds * playbackScale;
			context.EstimatedCameraRotationSeconds += breakdown.CameraRotationSeconds * playbackScale;
			context.PlannedUxAdjustmentCount += breakdown.UxAdjustments;
			context.PlannedHotkeyAdjustmentCount += breakdown.HotkeyAdjustments;
			if (rotationDecision.ShouldRotate)
			{
				EmitCameraRotationEvent(context, edit, rotationDecision);
			}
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

		if (edit != null)
		{
			context.Timeline.WallTime = simulatedTimeline.WallTime;
			context.Timeline.CameraYaw = simulatedTimeline.CameraYaw;
			context.Timeline.LastCameraRotationWallTime = simulatedTimeline.LastCameraRotationWallTime;
			if (edit.Kind == EditKind.HeightUniform
			    || edit.Kind == EditKind.HeightMacroExact
			    || edit.Kind == EditKind.HeightExact
			    || edit.Kind == EditKind.HeightFill
			    || edit.Kind == EditKind.Prop
			    || edit.Tool == "PasteArea")
			{
				context.TerrainGeometryVersion++;
			}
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

			if (!string.IsNullOrEmpty(rawEvent.PaintChannel))
			{
				target.PaintChannel = rawEvent.PaintChannel;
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

			if (!string.IsNullOrEmpty(rawEvent.PaintChannel))
			{
				target.PaintChannel = rawEvent.PaintChannel;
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
		else if (rawEvent.Tool == "Ramp")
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
		}
		else if (rawEvent.Tool == "Plateau")
		{
			target.BlockMode = false;
			target.BlockLevelHeight = 2f;
			target.BrushRadius = rawEvent.BrushRadius;
			target.BrushStrength = rawEvent.BrushStrength;
			target.Square = rawEvent.Square;
			if (rawEvent.CliffSwatchIndex >= 0)
			{
				target.CliffSwatchIndex = rawEvent.CliffSwatchIndex;
			}
		}
		else if (rawEvent.Tool == "Water")
		{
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
			target.PaintChannel = PaintChannelName(edit.Channel);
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
				target.PaintChannel = "Ground";
			}
			else
			{
				target.CliffSwatchIndex = edit.MaterialSwatch;
				target.PaintChannel = "Cliff";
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
		else if (edit.Tool == "Ramp")
		{
			target.BlockMode = false;
			target.BlockLevelHeight = 2f;
			target.BrushRadius = edit.BrushRadius;
			target.BrushStrength = edit.BrushStrength;
			target.Square = edit.Square;
			if (edit.GroundSwatchIndex >= 0)
			{
				target.GroundSwatchIndex = edit.GroundSwatchIndex;
			}

			if (edit.CliffSwatchIndex >= 0)
			{
				target.CliffSwatchIndex = edit.CliffSwatchIndex;
			}
		}
		else if (edit.Tool == "Plateau")
		{
			target.BlockMode = false;
			target.BlockLevelHeight = 2f;
			target.BrushRadius = edit.BrushRadius;
			target.BrushStrength = edit.BrushStrength;
			target.Square = edit.Square;
			if (edit.CliffSwatchIndex >= 0)
			{
				target.CliffSwatchIndex = edit.CliffSwatchIndex;
			}
		}
		else if (edit.Tool == "Water")
		{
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
		bool hasHotkey = FieldHasHotkey(field)
			&& (field != "tool" || !string.IsNullOrEmpty(toolShortcut))
			&& (field != "paintChannel" || nextConfig.Tool == "PaintTexture");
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
			double hotkeyThrottleSeconds = field == "exactHeight" ? 0.0 : HotkeyLabelThrottleSeconds;
			double earliestHotkeyTime = timeline.LastHotkeyTime + hotkeyThrottleSeconds;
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
				uxIndex = nextConfig.PaintChannel == "Cliff" ? 2 : nextConfig.PaintChannel == "Both" ? 1 : nextConfig.PaintChannel == "None" ? 3 : 0;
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
			"FloodFillPathing" => string.Empty,
			"SelectArea" => string.Empty,
			"PasteArea" => string.Empty,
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
			"FloodFillPathing" => "BtnFloodFillPathing",
			"SelectArea" => "BtnSelectArea",
			"PasteArea" => "BtnPaste",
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
			if (edit.GroundSwatchIndex >= 0)
			{
				cursor.SwatchIndex = edit.GroundSwatchIndex;
			}

			if (edit.CliffSwatchIndex >= 0)
			{
				cursor.CliffSwatchIndex = edit.CliffSwatchIndex;
			}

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

	private static double EstimateActionCostSeconds(
		BuildContext context,
		CursorState cursor,
		in TimelineSimulation timelineBefore,
		PlannedEdit edit,
		out TimelineSimulation timelineAfter,
		out ActionCostBreakdown breakdown)
	{
		return EvaluateActionCostSeconds(context, cursor, timelineBefore, edit, out timelineAfter, out breakdown, out _);
	}

	private static double EvaluateActionCostSeconds(
		BuildContext context,
		CursorState cursor,
		in TimelineSimulation timelineBefore,
		PlannedEdit edit,
		out TimelineSimulation timelineAfter,
		out ActionCostBreakdown breakdown,
		out CameraRotationDecision rotationDecision)
	{
		TimelineSimulation simulation = timelineBefore;
		rotationDecision = PlanCameraRotation(context, timelineBefore, edit);
		double rotationSeconds = rotationDecision.ShouldRotate ? rotationDecision.Seconds : 0.0;
		if (rotationDecision.ShouldRotate)
		{
			simulation.CameraYaw = rotationDecision.TargetYaw;
			simulation.LastCameraRotationWallTime = timelineBefore.WallTime + rotationSeconds;
		}

		ToolConfigState targetConfig = BuildTargetConfigStateForEdit(simulation.Config, edit);
		double transitionStartTime = simulation.Time;
		RunConfigTransition(context, ref simulation, targetConfig, null, out TransitionMetrics transitionMetrics);
		double rawEventDuration = edit.Kind == EditKind.Water
			? Math.Max(context.ActionDuration, WaterBasinDelaySeconds)
			: context.ActionDuration;
		timelineAfter = simulation;
		timelineAfter.Time = simulation.Time + rawEventDuration;
		double authoredSeconds = simulation.Time - transitionStartTime + rawEventDuration;
		double scheduleSeconds = authoredSeconds;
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
			CameraRotationSeconds = rotationSeconds,
			CameraRotationBlocked = rotationDecision.BlockedByThrottle,
			UxAdjustments = transitionMetrics.UxAdjustmentCount,
			HotkeyAdjustments = transitionMetrics.HotkeyAdjustmentCount
		};
		timelineAfter.WallTime = timelineBefore.WallTime + breakdown.TotalSeconds;
		double heuristicCost = breakdown.TotalSeconds;
		if (rotationDecision.BlockedByThrottle)
		{
			heuristicCost += CameraRotationThrottlePenaltySeconds;
		}

		return heuristicCost;
	}

	private static double EstimateActionComplexity(PlannedEdit edit)
	{
		double complexity = 1.0;
		if (edit.Kind == EditKind.PaintFloodFill)
		{
			complexity = 0.5;
		}
		else if (edit.Kind == EditKind.PaintUniform)
		{
			complexity += MathF.Max(1f, edit.BrushRadius) * 0.1;
		}

		if (!string.IsNullOrEmpty(edit.DragPhase))
		{
			complexity += 1.0;
		}

		return complexity;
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

}
