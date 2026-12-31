using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using Realm.Client.Core;
using Realm.Client.UI;
using Realm.Ecs.Components.Core;
using Realm.EditorAPI;
using Realm.MapGeneration;

namespace Realm.Client.Services;

public class MapEditorReplayService : IDisposable
{
	private const string ReplayKind = "map_editor";
	private const double MaxIdleSeconds = 1.0;

	private readonly List<TerrainTutorialEvent> _events = new();
	private readonly List<MapEditorReplayInputRecorder> _inputRecorders = new();
	private SceneTree? _recorderTree;
	private string _recordingPath = string.Empty;
	private string _snapshotDirectory = string.Empty;
	private string _mapName = string.Empty;
	private int _width;
	private int _depth;
	private float _quadSize = 2f;
	private bool _recording;
	private bool _hasRecordedInput;
	private double _recordingStartRealTime;
	private double _lastInputRealTime;
	private double _replayTime;
	private TerrainTutorialCameraState? _cameraState;
	private TerrainTutorialEditorState? _editorState;
	private long _timestamp;

	public bool IsRecording => _recording;

	public string CurrentReplayPath => _recordingPath;

	public bool StartRecording(string sourceMapDirectory)
	{
		StopRecording();

		if (GameContext.SessionState.IsPlayingMapEditorReplay)
		{
			return false;
		}

		if (string.IsNullOrWhiteSpace(sourceMapDirectory) || !Directory.Exists(sourceMapDirectory))
		{
			return false;
		}

		GameHost? host = GameContext.Host;
		if (host == null || host.GroundTerrain == null)
		{
			return false;
		}

		string replayDirectory = GameContext.ReplayStorageService.ReplayDirectory;
		GameContext.ReplayStorageService.EnsureReplayDirectory();
		string baseName = $"editor_{DateTime.Now:yyyyMMdd_HHmmss}";
		string replayPath = Path.Combine(replayDirectory, baseName + ".json");
		int suffix = 1;
		while (File.Exists(replayPath) || Directory.Exists(GameContext.ReplayStorageService.GetSnapshotDirectory(replayPath)))
		{
			replayPath = Path.Combine(replayDirectory, $"{baseName}_{suffix}.json");
			suffix++;
		}

		string snapshotDirectory = GameContext.ReplayStorageService.GetSnapshotDirectory(replayPath);

		try
		{
			GameContext.ReplayStorageService.CopyMapSnapshot(sourceMapDirectory, snapshotDirectory);
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[MapEditorReplayService] Could not copy the start map for the replay: {exception}");
			return false;
		}

		_events.Clear();
		_recordingPath = replayPath;
		_snapshotDirectory = snapshotDirectory;
		_mapName = GameContext.MapEditorHud?.GetMapNameFromMetadata(true) ?? Path.GetFileName(sourceMapDirectory);
		if (string.IsNullOrWhiteSpace(_mapName))
		{
			_mapName = Path.GetFileName(sourceMapDirectory);
		}

		_width = host.GroundTerrain.Width;
		_depth = host.GroundTerrain.Depth;
		_quadSize = host.GroundTerrain.QuadSize;
		_cameraState = CaptureCameraState();
		_editorState = CaptureEditorState(host);
		_timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
		_hasRecordedInput = false;
		_recordingStartRealTime = Time.GetTicksMsec() / 1000.0;
		_lastInputRealTime = _recordingStartRealTime;
		_replayTime = 0.0;
		_recording = true;
		AttachInputRecorder();
		return true;
	}

	public void RecordInput(InputEvent @event, Window? sourceWindow = null)
	{
		if (!_recording)
		{
			return;
		}

		TerrainTutorialInputEvent? inputEvent = SerializeInputEvent(@event, sourceWindow);
		if (inputEvent == null)
		{
			return;
		}

		double now = Time.GetTicksMsec() / 1000.0;
		if (!_hasRecordedInput)
		{
			_replayTime = Math.Min(Math.Max(now - _recordingStartRealTime, 0.0), MaxIdleSeconds);
			_hasRecordedInput = true;
		}
		else
		{
			double gap = Math.Max(now - _lastInputRealTime, 0.0);
			_replayTime += Math.Min(gap, MaxIdleSeconds);
		}

		_lastInputRealTime = now;
		GameHost? host = GameContext.Host;
		TerrainTutorialToolConfig config = host != null ? CaptureToolConfig(host) : new TerrainTutorialToolConfig();
		EditorInteractionState? interaction = GameContext.EditorService?.Interaction;
		var replayEvent = new TerrainTutorialEvent
		{
			Kind = "input",
			Time = _replayTime,
			Tool = config.Tool,
			ToolConfigHash = config.ComputeHash(),
			GroundSwatchIndex = config.GroundSwatchIndex,
			CliffSwatchIndex = config.CliffSwatchIndex,
			SwatchIndex = config.GroundSwatchIndex,
			WaterProfileIndex = config.WaterProfileIndex,
			WaterHeight = config.WaterHeight,
			PaintChannel = config.PaintChannel,
			PropTemplate = config.PropTemplate,
			PropRotation = config.PropRotation,
			PropScale = config.PropScale,
			BrushRadius = config.BrushRadius,
			BrushStrength = config.BrushStrength,
			Square = config.Square,
			BlockMode = config.BlockMode,
			HeightFillRaises = config.HeightFillRaises,
			BlockLevelHeight = config.BlockLevelHeight,
			ExactHeight = config.ExactHeight,
			PathingMask = config.PathingMask,
			PathingAdd = config.PathingAdd,
			PasteLayers = DescribePasteLayers(config),
			PasteRotation = config.PasteRotation,
			PasteReflection = config.PasteReflection,
			Config = config,
			Camera = CaptureCameraState(),
			PlacementRandomState = interaction?.PlacementRandomState ?? 0UL,
			CachedPlacementRandomRotation = interaction?.CachedRandomRotation ?? 0f,
			CachedPlacementRandomScale = interaction?.CachedRandomScale ?? 1f,
			HasCachedPlacementRandom = interaction?.HasCachedRandom ?? false,
			Input = inputEvent
		};
		CaptureSelectionIntoEvent(replayEvent);
		_events.Add(replayEvent);
	}

	private static void CaptureSelectionIntoEvent(TerrainTutorialEvent replayEvent)
	{
		EditorInteractionState? interaction = GameContext.EditorService?.Interaction;
		if (interaction?.SelectionStart == null || interaction.SelectionEnd == null)
		{
			return;
		}

		(int minX, int minZ, int maxX, int maxZ) = interaction.GetSelectionBounds();
		replayEvent.SelectionMinX = minX;
		replayEvent.SelectionMinZ = minZ;
		replayEvent.SelectionMaxX = maxX;
		replayEvent.SelectionMaxZ = maxZ;
	}

	private static string DescribePasteLayers(TerrainTutorialToolConfig config)
	{
		var layers = new List<string>();
		if (config.PasteHeights) layers.Add("Heights");
		if (config.PasteTextures) layers.Add("Textures");
		if (config.PasteWater) layers.Add("Water");
		if (config.PastePathing) layers.Add("Pathing");
		if (config.PasteEntities) layers.Add("Entities");
		return string.Join(",", layers);
	}

	public void StopRecording(bool save = true)
	{
		if (!_recording)
		{
			return;
		}

		_recording = false;
		DetachInputRecorder();

		if (!save || string.IsNullOrEmpty(_recordingPath))
		{
			if (!string.IsNullOrEmpty(_recordingPath))
			{
				GameContext.ReplayStorageService.DeleteReplay(_recordingPath);
			}

			_recordingPath = string.Empty;
			_snapshotDirectory = string.Empty;
			_events.Clear();
			return;
		}

		var replay = new TerrainTutorialReplay
		{
			Version = 1,
			MapName = _mapName,
			Width = _width,
			Depth = _depth,
			QuadSize = _quadSize,
			Apm = 240,
			ReplayKind = ReplayKind,
			StartMapFolder = Path.GetFileName(_snapshotDirectory),
			Timestamp = _timestamp,
			Camera = _cameraState,
			EditorState = _editorState,
			Events = new List<TerrainTutorialEvent>(_events)
		};

		try
		{
			TerrainTutorialReplayStore.Save(_recordingPath, replay);
			GameLog.LogToConsole($"[MapEditorReplayService] Saved replay to {_recordingPath}");
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[MapEditorReplayService] Could not save replay '{_recordingPath}': {exception}");
			GameContext.ReplayStorageService.DeleteReplay(_recordingPath);
		}

		_recordingPath = string.Empty;
		_snapshotDirectory = string.Empty;
		_events.Clear();
	}

	public void Dispose()
	{
		StopRecording();
	}

	private void AttachInputRecorder()
	{
		DetachInputRecorder();
		SceneTree? tree = GameContext.MapEditorHud?.GetTree() ?? Engine.GetMainLoop() as SceneTree;
		if (tree?.Root == null)
		{
			return;
		}

		_recorderTree = tree;
		tree.NodeAdded += OnRecorderTreeNodeAdded;
		AttachRecorderToHost(tree.Root, null);
		AttachRecordersToExistingWindows(tree.Root);
	}

	private void AttachRecordersToExistingWindows(Node node)
	{
		if (node != _recorderTree?.Root && node is Window window)
		{
			AttachRecorderToHost(window, window);
		}

		foreach (Node child in node.GetChildren(true))
		{
			AttachRecordersToExistingWindows(child);
		}
	}

	private void OnRecorderTreeNodeAdded(Node node)
	{
		if (!_recording || node is not Window window || window == _recorderTree?.Root)
		{
			return;
		}

		AttachRecorderToHost(window, window);
	}

	private void AttachRecorderToHost(Node host, Window? sourceWindow)
	{
		var recorder = new MapEditorReplayInputRecorder
		{
			Name = "MapEditorReplayInputRecorder",
			SourceWindow = sourceWindow
		};
		host.AddChild(recorder);
		_inputRecorders.Add(recorder);
	}

	private void DetachInputRecorder()
	{
		if (_recorderTree != null)
		{
			_recorderTree.NodeAdded -= OnRecorderTreeNodeAdded;
			_recorderTree = null;
		}

		foreach (MapEditorReplayInputRecorder recorder in _inputRecorders)
		{
			if (!GodotObject.IsInstanceValid(recorder))
			{
				continue;
			}

			recorder.GetParent()?.RemoveChild(recorder);
			recorder.QueueFree();
		}

		_inputRecorders.Clear();
	}

	private static TerrainTutorialCameraState? CaptureCameraState()
	{
		CameraControl? camera = GameContext.Host?.MainCamera;
		if (camera == null)
		{
			return null;
		}

		var state = new TerrainTutorialCameraState
		{
			PositionX = camera.Position.X,
			PositionY = camera.Position.Y,
			PositionZ = camera.Position.Z,
			IsFreeCamera = camera.IsFreeCamera,
			TargetHeight = camera.TargetHeight,
			CurrentHeight = camera.CurrentHeight
		};

		if (GameContext.World is { } world && world.IsAlive(GameContext.Simulation.WorldEntity) && world.Has<CameraState>(GameContext.Simulation.WorldEntity))
		{
			CameraState cameraState = world.Get<CameraState>(GameContext.Simulation.WorldEntity);
			state.TargetYaw = cameraState.TargetYaw;
			state.CurrentYaw = cameraState.CurrentYaw;
			state.TargetPitch = cameraState.TargetPitch;
			state.CurrentPitch = cameraState.CurrentPitch;
			state.IsTopDown = cameraState.IsTopDown;
			state.YawSwing = cameraState.YawSwing;
			state.PitchSwing = cameraState.PitchSwing;
		}

		return state;
	}

	private static TerrainTutorialEditorState? CaptureEditorState(GameHost host)
	{
		TerrainTutorialToolConfig config = CaptureToolConfig(host);
		return new TerrainTutorialEditorState
		{
			ActiveTool = host.ActiveEditorTool.ToString(),
			ActivePlaceId = host.ActivePlaceId,
			BrushRadius = host.EditorBrushRadius,
			BrushStrength = host.EditorBrushStrength,
			BrushIsSquare = host.EditorBrushIsSquare,
			BlockMode = host.EditorBlockMode,
			BlockLevelHeight = host.EditorBlockLevelHeight,
			ExactHeight = host.EditorExactHeight,
			WaterProfileIndex = host.ActiveWaterProfileIndex,
			WaterHeight = config.WaterHeight,
			GroundSwatchIndex = config.GroundSwatchIndex,
			CliffSwatchIndex = config.CliffSwatchIndex,
			PaintChannel = config.PaintChannel,
			PropRotation = config.PropRotation,
			PropScale = config.PropScale,
			MouseMode = (int)Input.MouseMode,
			ToolConfigHash = config.ComputeHash(),
			Config = config
		};
	}

	private static TerrainTutorialToolConfig CaptureToolConfig(GameHost host)
	{
		var tools = GameContext.EditorService?.Tools;
		string paintChannel = GameContext.MapEditorHud?.GetPaintSurfaceMode() switch
		{
			EditorPaintSurfaceMode.GroundOnly => "Ground",
			EditorPaintSurfaceMode.CliffOnly => "Cliff",
			EditorPaintSurfaceMode.None => "None",
			_ => "Both"
		};
		return new TerrainTutorialToolConfig
		{
			Tool = host.ActiveEditorTool.ToString(),
			MirrorMode = host.EditorMirrorMode.ToString(),
			BlockMode = host.EditorBlockMode,
			HeightFillRaises = tools?.HeightFillRaises ?? true,
			BlockLevelHeight = host.EditorBlockLevelHeight,
			ExactHeight = host.EditorExactHeight,
			BrushRadius = host.EditorBrushRadius,
			BrushStrength = host.EditorBrushStrength,
			Square = host.EditorBrushIsSquare,
			GroundSwatchIndex = tools?.PaintTextureIndex ?? 0,
			CliffSwatchIndex = tools?.CliffPaintTextureIndex ?? 0,
			WaterProfileIndex = host.ActiveWaterProfileIndex,
			WaterHeight = tools?.WaterHeight ?? 0.9f,
			WaterRemove = tools?.IsWaterRemove ?? false,
			WaterMode = host.EditorWaterMode.ToString(),
			PaintChannel = paintChannel,
			PropTemplate = host.ActivePlaceId ?? string.Empty,
			PropRotation = tools?.PlacementRotation ?? 0f,
			PropScale = host.EditorPlacementScale,
			PlaceUnitPlayerIndex = tools?.PlaceUnitPlayerIndex ?? 0,
			ClumpMode = host.EditorClumpMode,
			ClumpCount = host.EditorClumpCount,
			ClumpScale = host.EditorClumpScale,
			RandomRotation = tools?.RandomRotation ?? false,
			RandomScale = tools?.RandomScale ?? false,
			SnapToGrid = host.EditorSnapToGrid,
			EyedropperMode = GameContext.MapEditorHud?.GetEyedropperMode() ?? "all",
			PathingMask = GameContext.MapEditorHud?.GetSelectedPathingMask() ?? 1,
			PathingAdd = GameContext.MapEditorHud?.IsPathingAddMode() ?? true,
			PasteHeights = tools?.PasteHeights ?? true,
			PasteWater = tools?.PasteWater ?? true,
			PasteTextures = tools?.PasteTextures ?? true,
			PasteEntities = tools?.PasteEntities ?? true,
			PastePathing = host.PasteOptionPathing,
			PasteRotation = tools?.PasteRotation ?? 0f,
			PasteReflection = tools?.PasteReflectionMode.ToString() ?? "None",
			PasteAnchorIndex = GameContext.EditorService?.Clipboard.PasteAnchorIndex ?? 0
		};
	}

	private static TerrainTutorialInputEvent? SerializeInputEvent(InputEvent @event, Window? sourceWindow)
	{
		Vector2 windowOffset = Vector2.Zero;
		if (sourceWindow != null && sourceWindow.GetTree()?.Root != sourceWindow)
		{
			windowOffset = new Vector2(sourceWindow.Position.X, sourceWindow.Position.Y);
		}

		switch (@event)
		{
			case InputEventMouseMotion mouseMotion:
				return new TerrainTutorialInputEvent
				{
					Kind = "mouse_motion",
					PositionX = mouseMotion.Position.X + windowOffset.X,
					PositionY = mouseMotion.Position.Y + windowOffset.Y,
					GlobalPositionX = mouseMotion.GlobalPosition.X + windowOffset.X,
					GlobalPositionY = mouseMotion.GlobalPosition.Y + windowOffset.Y,
					RelativeX = mouseMotion.Relative.X,
					RelativeY = mouseMotion.Relative.Y,
					ButtonMask = (int)mouseMotion.ButtonMask,
					Pressure = mouseMotion.Pressure,
					ShiftPressed = mouseMotion.ShiftPressed,
					CtrlPressed = mouseMotion.CtrlPressed,
					AltPressed = mouseMotion.AltPressed,
					MetaPressed = mouseMotion.MetaPressed
				};
			case InputEventMouseButton mouseButton:
				return new TerrainTutorialInputEvent
				{
					Kind = "mouse_button",
					PositionX = mouseButton.Position.X + windowOffset.X,
					PositionY = mouseButton.Position.Y + windowOffset.Y,
					GlobalPositionX = mouseButton.GlobalPosition.X + windowOffset.X,
					GlobalPositionY = mouseButton.GlobalPosition.Y + windowOffset.Y,
					ButtonIndex = (int)mouseButton.ButtonIndex,
					ButtonMask = (int)mouseButton.ButtonMask,
					Pressed = mouseButton.Pressed,
					Canceled = mouseButton.Canceled,
					DoubleClick = mouseButton.DoubleClick,
					Factor = mouseButton.Factor,
					ShiftPressed = mouseButton.ShiftPressed,
					CtrlPressed = mouseButton.CtrlPressed,
					AltPressed = mouseButton.AltPressed,
					MetaPressed = mouseButton.MetaPressed
				};
			case InputEventKey keyEvent:
				return new TerrainTutorialInputEvent
				{
					Kind = "key",
					Keycode = (long)keyEvent.Keycode,
					PhysicalKeycode = (long)keyEvent.PhysicalKeycode,
					KeyLabel = (long)keyEvent.KeyLabel,
					Unicode = keyEvent.Unicode,
					Pressed = keyEvent.Pressed,
					Echo = keyEvent.Echo,
					ShiftPressed = keyEvent.ShiftPressed,
					CtrlPressed = keyEvent.CtrlPressed,
					AltPressed = keyEvent.AltPressed,
					MetaPressed = keyEvent.MetaPressed
				};
			default:
				return null;
		}
	}
}
