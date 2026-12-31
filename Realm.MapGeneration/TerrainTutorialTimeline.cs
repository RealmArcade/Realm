using System;
using System.Collections.Generic;
using System.Globalization;
using Realm.Shared.Terrain;

namespace Realm.MapGeneration;

public class TerrainTutorialTimeline
{
	private const double UxAdjustmentDuration = 1.0;
	private const double ToolConfigUxDebounceSeconds = 10.0;
	private const double HotkeyLabelThrottleSeconds = 1.0;
	private const double WaterBasinDelaySeconds = 1.0;
	private const double DefaultPointerGlidePixelsPerSecond = 1200.0;
	private const double FixedRecordingOverheadSeconds = 6.0;

	private class ToolConfigState
	{
		public string Tool = "Raise";
		public bool BlockMode;
		public bool HeightFillRaises = true;
		public float BlockLevelHeight = 2f;
		public float ExactHeight;
		public float BrushRadius = 2f;
		public float BrushStrength = 0.5f;
		public bool Square = true;
		public int GroundSwatchIndex;
		public int CliffSwatchIndex;
		public int WaterProfileIndex;
		public float WaterHeight = 0.9f;
		public string PaintChannel = "Both";
		public string PropTemplate = string.Empty;
		public float PropRotation;
		public float PropScale = 1f;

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

	private class TimelineState
	{
		public ToolConfigState Config = new();
		public string CurrentModule = "Terrain";
		public double Time;
		public double LastHotkeyTime = double.NegativeInfinity;
		public double LastConfigAdjustmentTime = double.NegativeInfinity;
	}

	private readonly int _width;
	private readonly int _depth;
	private readonly double _actionDuration;
	private readonly double _playbackSpeed;
	private readonly TerrainEditState _state;
	private readonly TimelineState _timeline;
	public readonly TerrainTutorialReplay Replay;

	private double _estimatedScheduleSeconds;
	private double _estimatedCursorGlideSeconds;
	private double _estimatedUxPointerSeconds;
	private double _plannedUxAdjustments;
	private double _plannedHotkeyAdjustments;
	private double _lastPatchWorldX;
	private double _lastPatchWorldZ;
	private bool _hasLastPatch;

	public TerrainTutorialTimeline(TerrainEditState state, string mapName, int apm, double playbackSpeed, int defaultGround, int defaultCliff)
	{
		_state = state;
		_width = state.Width;
		_depth = state.Depth;
		int clampedApm = Math.Clamp(apm, 30, 400);
		_actionDuration = Math.Max(0.05, 60.0 / clampedApm);
		_playbackSpeed = Math.Clamp(playbackSpeed, 0.15, 20.0);
		_timeline = new TimelineState
		{
			Config = new ToolConfigState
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
				PaintChannel = "Both"
			},
			CurrentModule = "Terrain",
			Time = _actionDuration
		};
		Replay = new TerrainTutorialReplay
		{
			MapName = mapName,
			Width = state.Width,
			Depth = state.Depth,
			QuadSize = TerrainToolMath.QuadSize,
			Apm = clampedApm,
			StartMapFolder = string.Empty
		};
	}

	public double CurrentAuthoredTime => _timeline.Time;

	public bool EmitPatch(TerrainToolCall call, TerrainEditDelta delta, string dragPhase = "", string pseudoTool = "")
	{
		if (!delta.Changed)
		{
			return false;
		}

		ToolConfigState target = BuildTargetConfig(_timeline.Config, call);
		RunConfigTransition(target, Replay.Events);
		TerrainTutorialPatch patch = ToReplayPatch(delta);
		int groundSwatchIndex = -1;
		string paintChannel = string.Empty;
		if (call.Tool == "Height" || call.Tool == "PaintTexture" || call.Tool == "FloodFill")
		{
			groundSwatchIndex = call.GroundSwatchIndex;
			paintChannel = call.PaintChannel;
		}

		int cliffSwatchIndex = call.CliffSwatchIndex;

		var patchEvent = new TerrainTutorialEvent
		{
			Kind = "patch",
			Time = _timeline.Time,
			Tool = call.Tool,
			PseudoTool = pseudoTool,
			ToolConfigHash = _timeline.Config.ComputeHashString(),
			SwatchIndex = -1,
			GroundSwatchIndex = groundSwatchIndex,
			CliffSwatchIndex = cliffSwatchIndex,
			WaterProfileIndex = call.Tool == "Water" ? call.WaterProfileIndex : -1,
			WaterHeight = call.WaterHeight,
			PaintChannel = paintChannel,
			BrushRadius = call.BrushRadius,
			BrushStrength = call.BrushStrength,
			Ticks = call.Ticks,
			Square = call.Square,
			BlockMode = call.BlockMode,
			HeightFillRaises = true,
			BlockLevelHeight = call.BlockLevelHeight,
			ExactHeight = call.ExactHeight,
			DragPhase = dragPhase,
			WorldX = call.WorldX,
			WorldY = call.WorldY,
			WorldZ = call.WorldZ,
			PathingMask = call.PathingMask,
			PathingAdd = call.PathingAdd,
			Patch = patch
		};
		Replay.Events.Add(patchEvent);
		_estimatedScheduleSeconds += _actionDuration / _playbackSpeed;
		TrackPatchTravel(call);
		double eventDuration = call.Tool == "Water" ? Math.Max(_actionDuration, WaterBasinDelaySeconds) : _actionDuration;
		_timeline.Time += eventDuration;
		return true;
	}

	public void EmitProp(TerrainTutorialPropPlacement prop)
	{
		ToolConfigState target = _timeline.Config;
		ToolConfigState next = CopyConfig(target);
		next.Tool = "PlaceProp";
		next.PropTemplate = prop.TemplateId;
		next.PropRotation = prop.RotationY;
		next.PropScale = prop.Scale;
		next.BlockMode = false;
		next.BlockLevelHeight = 2f;
		next.BrushRadius = 1f;
		next.BrushStrength = 1f;
		next.Square = true;
		RunConfigTransition(next, Replay.Events);
		Replay.Events.Add(new TerrainTutorialEvent
		{
			Kind = "prop",
			Time = _timeline.Time,
			Tool = "PlaceProp",
			ToolConfigHash = _timeline.Config.ComputeHashString(),
			SwatchIndex = -1,
			GroundSwatchIndex = -1,
			CliffSwatchIndex = -1,
			WaterProfileIndex = -1,
			PaintChannel = string.Empty,
			BrushRadius = 1f,
			BrushStrength = 1f,
			Square = true,
			BlockMode = false,
			BlockLevelHeight = 2f,
			PropTemplate = prop.TemplateId,
			PropRotation = prop.RotationY,
			PropScale = prop.Scale,
			WorldX = prop.X,
			WorldY = prop.Y,
			WorldZ = prop.Z,
			Prop = prop
		});
		_estimatedScheduleSeconds += _actionDuration / _playbackSpeed;
		var call = new TerrainToolCall
		{
			Tool = "PlaceProp",
			BrushRadius = 1f,
			BrushStrength = 1f,
			Square = true,
			WorldX = prop.X,
			WorldZ = prop.Z
		};
		TrackPatchTravel(call);
		_timeline.Time += _actionDuration;
	}

	public void Finish()
	{
		double authoredSeconds = _timeline.Time / _playbackSpeed;
		double scheduleSeconds = _estimatedScheduleSeconds;
		double nonScheduleSeconds = _estimatedCursorGlideSeconds + _estimatedUxPointerSeconds;
		Replay.EstimatedScheduleSeconds = scheduleSeconds;
		Replay.EstimatedCursorGlideSeconds = _estimatedCursorGlideSeconds;
		Replay.EstimatedUxPointerSeconds = _estimatedUxPointerSeconds;
		Replay.EstimatedCameraPanSeconds = 0.0;
		Replay.EstimatedCameraZoomSeconds = 0.0;
		Replay.EstimatedCameraRotationSeconds = 0.0;
		Replay.EstimatedVideoSeconds = Math.Max(scheduleSeconds, nonScheduleSeconds) + FixedRecordingOverheadSeconds;
		Replay.PlannedUxAdjustmentCount = (int)Math.Round(_plannedUxAdjustments);
		Replay.PlannedHotkeyAdjustmentCount = (int)Math.Round(_plannedHotkeyAdjustments);
	}

	private void TrackPatchTravel(TerrainToolCall call)
	{
		if (_hasLastPatch)
		{
			double deltaX = call.WorldX - _lastPatchWorldX;
			double deltaZ = call.WorldZ - _lastPatchWorldZ;
			double worldDistance = Math.Sqrt(deltaX * deltaX + deltaZ * deltaZ);
			double mapSpan = Math.Max(1.0, Math.Max(_width, _depth) * TerrainToolMath.QuadSize);
			double approximatePixels = worldDistance / mapSpan * 1200.0;
			_estimatedCursorGlideSeconds += approximatePixels / DefaultPointerGlidePixelsPerSecond / _playbackSpeed;
		}

		_lastPatchWorldX = call.WorldX;
		_lastPatchWorldZ = call.WorldZ;
		_hasLastPatch = true;
	}

	private static TerrainTutorialPatch ToReplayPatch(TerrainEditDelta delta)
	{
		return new TerrainTutorialPatch
		{
			CellX = delta.CellX,
			CellZ = delta.CellZ,
			CellWidth = delta.CellWidth,
			CellDepth = delta.CellDepth,
			VertexHeights = delta.VertexHeights,
			GroundMaterials = delta.GroundMaterials,
			CliffMaterials = delta.CliffMaterials,
			WaterModes = delta.WaterModes,
			WaterProfiles = delta.WaterProfiles,
			WaterSurfaceHeights = delta.WaterSurfaceHeights,
			PathingCodes = delta.PathingCodes
		};
	}

	private static ToolConfigState CopyConfig(ToolConfigState source)
	{
		return new ToolConfigState
		{
			Tool = source.Tool,
			BlockMode = source.BlockMode,
			HeightFillRaises = source.HeightFillRaises,
			BlockLevelHeight = source.BlockLevelHeight,
			ExactHeight = source.ExactHeight,
			BrushRadius = source.BrushRadius,
			BrushStrength = source.BrushStrength,
			Square = source.Square,
			GroundSwatchIndex = source.GroundSwatchIndex,
			CliffSwatchIndex = source.CliffSwatchIndex,
			WaterProfileIndex = source.WaterProfileIndex,
			WaterHeight = source.WaterHeight,
			PaintChannel = source.PaintChannel,
			PropTemplate = source.PropTemplate,
			PropRotation = source.PropRotation,
			PropScale = source.PropScale
		};
	}

	private static ToolConfigState BuildTargetConfig(ToolConfigState current, TerrainToolCall call)
	{
		ToolConfigState target = CopyConfig(current);
		target.Tool = call.Tool;
		if (call.Tool == "Height")
		{
			target.BlockMode = false;
			target.BlockLevelHeight = 2f;
			target.BrushRadius = call.BrushRadius;
			target.BrushStrength = call.BrushStrength;
			target.Square = call.Square;
			target.ExactHeight = call.ExactHeight;
			target.PaintChannel = call.PaintChannel;
			target.GroundSwatchIndex = call.GroundSwatchIndex;
			target.CliffSwatchIndex = call.CliffSwatchIndex;
		}
		else if (call.Tool == "Raise" || call.Tool == "Lower" || call.Tool == "Smooth")
		{
			target.BlockMode = false;
			target.BlockLevelHeight = 2f;
			target.BrushRadius = call.BrushRadius;
			target.BrushStrength = call.BrushStrength;
			target.Square = call.Square;
		}
		else if (call.Tool == "PaintTexture")
		{
			target.BlockMode = call.BlockMode;
			target.BlockLevelHeight = 2f;
			target.BrushRadius = call.BrushRadius;
			target.BrushStrength = call.BrushStrength;
			target.Square = call.Square;
			target.PaintChannel = call.PaintChannel;
			if (call.PaintChannel == "Cliff")
			{
				target.CliffSwatchIndex = call.CliffSwatchIndex;
			}
			else
			{
				target.GroundSwatchIndex = call.GroundSwatchIndex;
			}
		}
		else if (call.Tool == "FloodFill")
		{
			target.PaintChannel = call.PaintChannel;
			if (call.PaintChannel == "Cliff")
			{
				target.CliffSwatchIndex = call.CliffSwatchIndex;
			}
			else
			{
				target.GroundSwatchIndex = call.GroundSwatchIndex;
			}
		}
		else if (call.Tool == "Water")
		{
			target.WaterProfileIndex = call.WaterProfileIndex;
			target.WaterHeight = call.WaterHeight;
		}
		else
		{
			target.BlockMode = call.BlockMode;
			target.BlockLevelHeight = 2f;
			target.BrushRadius = call.BrushRadius;
			target.BrushStrength = call.BrushStrength;
			target.Square = call.Square;
		}

		return target;
	}

	private void RunConfigTransition(ToolConfigState target, List<TerrainTutorialEvent> events)
	{
		if (_timeline.Config.Tool != target.Tool)
		{
			string hotkeyLabel = DescribeToolShortcut(target.Tool);
			bool hasHotkey = !string.IsNullOrEmpty(hotkeyLabel);
			bool useUx = ShouldUseUxRoute(_timeline.Time, _timeline.LastConfigAdjustmentTime, hasHotkey);
			string targetModule = GetToolModule(target.Tool);
			if (!string.Equals(_timeline.CurrentModule, targetModule, StringComparison.Ordinal) && useUx)
			{
				EmitModuleSwitch(targetModule, events);
			}

			ToolConfigState next = CopyConfig(_timeline.Config);
			next.Tool = target.Tool;
			CommitTransitionField(next, "tool", useUx, events);
			_timeline.CurrentModule = targetModule;
		}

		if (_timeline.Config.PaintChannel != target.PaintChannel)
		{
			ToolConfigState next = CopyConfig(_timeline.Config);
			next.PaintChannel = target.PaintChannel;
			CommitTransitionField(next, "paintChannel", null, events);
		}

		if (_timeline.Config.GroundSwatchIndex != target.GroundSwatchIndex)
		{
			ToolConfigState next = CopyConfig(_timeline.Config);
			next.GroundSwatchIndex = target.GroundSwatchIndex;
			CommitTransitionField(next, "groundSwatch", null, events);
		}

		if (_timeline.Config.CliffSwatchIndex != target.CliffSwatchIndex)
		{
			ToolConfigState next = CopyConfig(_timeline.Config);
			next.CliffSwatchIndex = target.CliffSwatchIndex;
			CommitTransitionField(next, "cliffSwatch", null, events);
		}

		if (MathF.Abs(_timeline.Config.BrushRadius - target.BrushRadius) > 0.0001f)
		{
			ToolConfigState next = CopyConfig(_timeline.Config);
			next.BrushRadius = target.BrushRadius;
			CommitTransitionField(next, "brushRadius", null, events);
		}

		if (MathF.Abs(_timeline.Config.BrushStrength - target.BrushStrength) > 0.0001f)
		{
			ToolConfigState next = CopyConfig(_timeline.Config);
			next.BrushStrength = target.BrushStrength;
			CommitTransitionField(next, "brushStrength", null, events);
		}

		if (_timeline.Config.Square != target.Square)
		{
			ToolConfigState next = CopyConfig(_timeline.Config);
			next.Square = target.Square;
			CommitTransitionField(next, "square", null, events);
		}

		if (_timeline.Config.BlockMode != target.BlockMode)
		{
			ToolConfigState next = CopyConfig(_timeline.Config);
			next.BlockMode = target.BlockMode;
			CommitTransitionField(next, "blockMode", null, events);
		}

		if (_timeline.Config.HeightFillRaises != target.HeightFillRaises)
		{
			ToolConfigState next = CopyConfig(_timeline.Config);
			next.HeightFillRaises = target.HeightFillRaises;
			CommitTransitionField(next, "heightFillRaises", null, events);
		}

		if (MathF.Abs(_timeline.Config.BlockLevelHeight - target.BlockLevelHeight) > 0.0001f)
		{
			ToolConfigState next = CopyConfig(_timeline.Config);
			next.BlockLevelHeight = target.BlockLevelHeight;
			CommitTransitionField(next, "blockLevelHeight", null, events);
		}

		if (MathF.Abs(_timeline.Config.ExactHeight - target.ExactHeight) > 0.0001f)
		{
			ToolConfigState next = CopyConfig(_timeline.Config);
			next.ExactHeight = target.ExactHeight;
			CommitTransitionField(next, "exactHeight", null, events);
		}

		if (_timeline.Config.WaterProfileIndex != target.WaterProfileIndex)
		{
			ToolConfigState next = CopyConfig(_timeline.Config);
			next.WaterProfileIndex = target.WaterProfileIndex;
			CommitTransitionField(next, "waterProfile", null, events);
		}

		if (MathF.Abs(_timeline.Config.WaterHeight - target.WaterHeight) > 0.0001f)
		{
			ToolConfigState next = CopyConfig(_timeline.Config);
			next.WaterHeight = target.WaterHeight;
			CommitTransitionField(next, "waterHeight", null, events);
		}

		if (!string.Equals(_timeline.Config.PropTemplate, target.PropTemplate, StringComparison.Ordinal))
		{
			ToolConfigState next = CopyConfig(_timeline.Config);
			next.PropTemplate = target.PropTemplate;
			CommitTransitionField(next, "propTemplate", null, events);
		}

		if (MathF.Abs(_timeline.Config.PropRotation - target.PropRotation) > 0.0001f)
		{
			ToolConfigState next = CopyConfig(_timeline.Config);
			next.PropRotation = target.PropRotation;
			CommitTransitionField(next, "propRotation", null, events);
		}

		if (MathF.Abs(_timeline.Config.PropScale - target.PropScale) > 0.0001f)
		{
			ToolConfigState next = CopyConfig(_timeline.Config);
			next.PropScale = target.PropScale;
			CommitTransitionField(next, "propScale", null, events);
		}
	}

	private void EmitModuleSwitch(string module, List<TerrainTutorialEvent> events)
	{
		double actionTime = _timeline.Time + UxAdjustmentDuration;
		events.Add(new TerrainTutorialEvent
		{
			Kind = "module",
			Time = actionTime,
			ToolConfigHash = _timeline.Config.ComputeHashString(),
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
		_timeline.LastConfigAdjustmentTime = actionTime;
		_timeline.Time = actionTime + _actionDuration;
		_timeline.CurrentModule = module;
		_plannedUxAdjustments += 1.0;
		_estimatedScheduleSeconds += (UxAdjustmentDuration + _actionDuration) / _playbackSpeed;
	}

	private static bool ShouldUseUxRoute(double currentTime, double lastConfigAdjustmentTime, bool hasHotkey)
	{
		if (!hasHotkey)
		{
			return true;
		}

		return currentTime - lastConfigAdjustmentTime > ToolConfigUxDebounceSeconds;
	}

	private void CommitTransitionField(ToolConfigState nextConfig, string field, bool? forcedUseUx, List<TerrainTutorialEvent> events)
	{
		string toolShortcut = field == "tool" ? DescribeToolShortcut(nextConfig.Tool) : string.Empty;
		bool hasHotkey = FieldHasHotkey(field)
			&& (field != "tool" || !string.IsNullOrEmpty(toolShortcut))
			&& (field != "paintChannel" || nextConfig.Tool == "PaintTexture");
		bool useUx = forcedUseUx ?? ShouldUseUxRoute(_timeline.Time, _timeline.LastConfigAdjustmentTime, hasHotkey);
		double actionTime;
		if (useUx)
		{
			actionTime = _timeline.Time + UxAdjustmentDuration;
			_timeline.LastConfigAdjustmentTime = actionTime;
			_timeline.Time = actionTime + _actionDuration;
			_plannedUxAdjustments += 1.0;
			_estimatedUxPointerSeconds += UxAdjustmentDuration / _playbackSpeed;
			_estimatedScheduleSeconds += _actionDuration / _playbackSpeed;
		}
		else
		{
			double hotkeyThrottleSeconds = field == "exactHeight" ? 0.0 : HotkeyLabelThrottleSeconds;
			double earliestHotkeyTime = _timeline.LastHotkeyTime + hotkeyThrottleSeconds;
			actionTime = Math.Max(_timeline.Time, earliestHotkeyTime);
			_timeline.LastHotkeyTime = actionTime;
			_timeline.LastConfigAdjustmentTime = actionTime;
			_timeline.Time = actionTime + _actionDuration;
			_plannedHotkeyAdjustments += 1.0;
			_estimatedScheduleSeconds += _actionDuration / _playbackSpeed;
		}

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
		_timeline.Config = nextConfig;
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

	private static string FormatDisplayNumber(float value)
	{
		float normalized = MathF.Abs(value) < 0.0001f ? 0f : value;
		return normalized.ToString("0.##", CultureInfo.InvariantCulture);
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
}
