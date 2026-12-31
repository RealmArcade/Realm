using System;
using System.IO;
using System.Threading.Tasks;
using Godot;
using Realm.Client.Core;
using Realm.Client.Services;
using Realm.Client.UI;
using Realm.Ecs.Components.Core;
using Realm.Ecs.Components.Terrain;
using Realm.MapGeneration;

namespace Realm.Client.ReplaySystem;

[GlobalClass]
public partial class MapEditorReplayPlayback : Node
{
	public string ReplayPath { get; set; } = string.Empty;

	private TerrainTutorialReplay? _replay;
	private string _snapshotDirectory = string.Empty;
	private string _workingDirectory = string.Empty;
	private double _elapsed;
	private int _eventIndex;
	private bool _playing;
	private bool _finishedShown;
	private bool _stopping;
	private bool _injecting;
	private bool _blockingInput = true;
	private bool _accumulationSaved;
	private bool _previousUseAccumulatedInput;
	private InputEvent? _lastInjectedEvent;
	private Label? _statusLabel;
	private string? _previousMapSaveFolder;
	private string? _previousDefaultSaveFolder;
	private bool _saveFoldersSaved;
	private double _cleanupDelay;

	public override void _Ready()
	{
		SetProcess(true);
		SetProcessInput(true);
		_previousUseAccumulatedInput = Input.UseAccumulatedInput;
		_accumulationSaved = true;
		Input.UseAccumulatedInput = false;
		_ = RunAsync();
	}

	public override void _ExitTree()
	{
		CleanupWorkingDirectory();
		RestoreSaveFolders();
		RestoreAccumulatedInput();
		base._ExitTree();
	}

	private async Task RunAsync()
	{
		try
		{
			_replay = TerrainTutorialReplayStore.Load(ReplayPath);
			_snapshotDirectory = GameContext.ReplayStorageService.ResolveSnapshotDirectory(ReplayPath, _replay.StartMapFolder);
			if (!Directory.Exists(_snapshotDirectory))
			{
				throw new InvalidOperationException($"The replay start map folder '{_snapshotDirectory}' is missing.");
			}

			GameContext.ReplayStorageService.EnsureReplayDirectory();
			_workingDirectory = Path.Combine(GameContext.ReplayStorageService.ReplayDirectory, $"playback_{Guid.NewGuid():N}.map");
			GameContext.ReplayStorageService.CopyMapSnapshot(_snapshotDirectory, _workingDirectory);

			bool hudReady = await WaitUntilAsync(() => GameContext.MapEditorHud != null
			                                             && GodotObject.IsInstanceValid(GameContext.MapEditorHud)
			                                             && GameContext.MapEditorHud.IsInsideTree(), 15.0);
			if (_stopping)
			{
				return;
			}

			if (!hudReady)
			{
				throw new InvalidOperationException("The map editor HUD did not open for the replay.");
			}

			MapEditorHUD hud = GameContext.MapEditorHud!;
			await AcceptCreatorAgreementAsync(hud);
			if (_stopping)
			{
				return;
			}

			GameContext.SessionState.PendingNewMapOnEditorOpen = false;
			GameContext.SessionState.SuppressStartupMapOnEditorOpen = false;
			await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
			if (_stopping)
			{
				return;
			}

			if (!hud.LoadMapFolder(_workingDirectory))
			{
				throw new InvalidOperationException($"The editor could not load the replay start map at '{_workingDirectory}'.");
			}

			_previousMapSaveFolder = MapEditorHUD.mapSaveFolder;
			_previousDefaultSaveFolder = MapEditorHUD.defaultSaveFolder;
			_saveFoldersSaved = true;
			MapEditorHUD.mapSaveFolder = _workingDirectory;
			MapEditorHUD.defaultSaveFolder = _workingDirectory;

			await ToSignal(GetTree().CreateTimer(0.5), SceneTreeTimer.SignalName.Timeout);
			if (_stopping)
			{
				return;
			}

			PositionMouseAtFirstRecordedEvent();
			RestoreCameraState(_replay.Camera, lockCamera: true);
			RestoreEditorState(hud);
			CreateOverlay();
			_elapsed = 0.0;
			_eventIndex = 0;
			_playing = true;
		}
		catch (Exception exception)
		{
			if (_stopping)
			{
				return;
			}

			GameLog.LogError($"[MapEditorReplayPlayback] {exception}");
			StopAndReturn();
		}
	}

	private async Task AcceptCreatorAgreementAsync(MapEditorHUD hud)
	{
		Control? overlay = null;
		for (int attempt = 0; attempt < 60 && overlay == null; attempt++)
		{
			if (_stopping)
			{
				return;
			}

			overlay = FindNamedDescendant<Control>(hud, "AgreementOverlay");
			if (overlay == null)
			{
				await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
			}
		}

		if (overlay == null)
		{
			return;
		}

		Button? acceptButton = FindNamedDescendant<Button>(overlay, "BtnAccept_Button");
		if (acceptButton == null)
		{
			return;
		}

		await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
		if (_stopping)
		{
			return;
		}

		acceptButton.EmitSignal(BaseButton.SignalName.Pressed);
		for (int attempt = 0; attempt < 60 && GodotObject.IsInstanceValid(overlay) && overlay.IsInsideTree(); attempt++)
		{
			if (_stopping)
			{
				return;
			}

			await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
		}

		await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
	}

	private static T? FindNamedDescendant<T>(Node root, string name) where T : Node
	{
		if (root.Name == name && root is T typed)
		{
			return typed;
		}

		foreach (Node child in root.GetChildren())
		{
			T? found = FindNamedDescendant<T>(child, name);
			if (found != null)
			{
				return found;
			}
		}

		return null;
	}

	private async Task<bool> WaitUntilAsync(Func<bool> condition, double timeoutSeconds)
	{
		double elapsed = 0.0;
		const double step = 0.1;
		while (!condition())
		{
			if (elapsed >= timeoutSeconds)
			{
				return false;
			}

			await ToSignal(GetTree().CreateTimer(step), SceneTreeTimer.SignalName.Timeout);
			elapsed += step;
		}

		return true;
	}

	private void PositionMouseAtFirstRecordedEvent()
	{
		if (_replay == null || _replay.Events.Count == 0)
		{
			return;
		}

		foreach (TerrainTutorialEvent replayEvent in _replay.Events)
		{
			TerrainTutorialInputEvent? inputEvent = replayEvent.Input;
			if (inputEvent == null)
			{
				continue;
			}

			if (inputEvent.Kind != "mouse_motion" && inputEvent.Kind != "mouse_button")
			{
				continue;
			}

			Viewport? viewport = GetViewport();
			Transform2D finalTransform = viewport != null ? viewport.GetFinalTransform() : Transform2D.Identity;
			Input.WarpMouse(finalTransform * new Vector2(inputEvent.PositionX, inputEvent.PositionY));
			return;
		}
	}

	private void RestoreCameraState(TerrainTutorialCameraState? cameraState, bool lockCamera)
	{
		CameraControl? camera = GameContext.Host?.MainCamera;
		if (cameraState == null || camera == null)
		{
			return;
		}

		camera.Position = new Vector3(cameraState.PositionX, cameraState.PositionY, cameraState.PositionZ);
		if (GameContext.World is { } world && world.IsAlive(GameContext.Simulation.WorldEntity) && world.Has<CameraState>(GameContext.Simulation.WorldEntity))
		{
			ref CameraState state = ref world.Get<CameraState>(GameContext.Simulation.WorldEntity);
			state.IsFreeCamera = cameraState.IsFreeCamera;
			state.TargetHeight = lockCamera ? cameraState.PositionY : cameraState.TargetHeight;
			state.CurrentHeight = lockCamera ? cameraState.PositionY : cameraState.CurrentHeight;
			state.TargetYaw = lockCamera ? cameraState.CurrentYaw : cameraState.TargetYaw;
			state.CurrentYaw = cameraState.CurrentYaw;
			state.TargetPitch = lockCamera ? cameraState.CurrentPitch : cameraState.TargetPitch;
			state.CurrentPitch = cameraState.CurrentPitch;
			state.IsTopDown = cameraState.IsTopDown;
			state.YawSwing = cameraState.YawSwing;
			state.PitchSwing = cameraState.PitchSwing;
			state.IsLocked = lockCamera;
			state.IsDraggingMouse = false;
		}

		camera.RotationDegrees = new Vector3(cameraState.CurrentPitch + cameraState.PitchSwing, cameraState.CurrentYaw + cameraState.YawSwing, 0f);
	}

	private void RestoreEditorState(MapEditorHUD hud)
	{
		TerrainTutorialEditorState? editorState = _replay?.EditorState;
		GameHost? host = GameContext.Host;
		if (editorState == null || host == null)
		{
			return;
		}

		TerrainTutorialToolConfig config = editorState.Config;
		Input.MouseMode = (Input.MouseModeEnum)editorState.MouseMode;

		if (Enum.TryParse(config.Tool, out EditorTool activeTool))
		{
			hud.SelectToolFromHotkey(activeTool);
		}

		host.ActivePlaceId = string.IsNullOrEmpty(config.PropTemplate) ? editorState.ActivePlaceId : config.PropTemplate;
		host.EditorBrushRadius = config.BrushRadius;
		host.EditorBrushStrength = config.BrushStrength;
		host.EditorBrushIsSquare = config.Square;
		host.EditorBlockMode = config.BlockMode;
		host.EditorBlockLevelHeight = config.BlockLevelHeight;
		host.EditorExactHeight = config.ExactHeight;
		host.EditorWaterMode = ParseWaterMode(config.WaterMode);
		host.ActiveWaterProfileIndex = (byte)Math.Clamp(config.WaterProfileIndex, 0, 255);
		host.EditorPlacementScale = config.PropScale;

		EditorService? editorService = GameContext.EditorService;
		if (editorService != null)
		{
			editorService.SetMirrorModeDomain(ParseMirrorMode(config.MirrorMode));
			editorService.Tools.WaterHeight = config.WaterHeight;
			editorService.Tools.IsWaterRemove = config.WaterRemove;
			editorService.Tools.HeightFillRaises = config.HeightFillRaises;
			editorService.Tools.PlacementRotation = config.PropRotation;
			editorService.Tools.PasteRotation = config.PasteRotation;
			editorService.Tools.PasteReflectionMode = ParsePasteReflection(config.PasteReflection);
		}

		hud.UpdateMirrorDropdowns();
		hud.UpdateBrushSizeExternal(host.EditorBrushRadius);
		hud.UpdateBrushStrengthExternal(host.EditorBrushStrength);
		hud.UpdateBrushShapeExternal(host.EditorBrushIsSquare);
		hud.UpdateBlockModeExternal(host.EditorBlockMode);
		hud.UpdateBlockLevelHeightExternal(host.EditorBlockLevelHeight);
		hud.UpdateExactHeightExternal(host.EditorExactHeight);
		hud.UpdateHeightFillRaisesExternal(config.HeightFillRaises);
		hud.UpdateRotationExternal(config.PropRotation);
		hud.UpdateScaleExternal(config.PropScale);
		hud.SetWaterHeightExternal(config.WaterHeight);
		hud.SetWaterProfileExternal(config.WaterProfileIndex);
		hud.ApplyWaterActionExternal(config.WaterRemove);
		hud.SetGroundSwatchView(config.GroundSwatchIndex);
		hud.SetCliffSwatchView(config.CliffSwatchIndex);
		hud.SetPaintSurfaceModeExternal(ParsePaintChannel(config.PaintChannel));
		hud.SetPathingSelectionExternal(config.PathingMask, config.PathingAdd);
		hud.SetEyedropperModeExternal(config.EyedropperMode);
		hud.ApplyPlacementSettingsExternal(config.RandomRotation, config.RandomScale, config.ClumpMode, config.ClumpCount, config.ClumpScale, config.SnapToGrid, config.PlaceUnitPlayerIndex);
		hud.ApplyPasteSettingsExternal(config.PasteHeights, config.PasteWater, config.PasteTextures, config.PasteEntities, config.PastePathing);
		hud.UpdatePasteRotationExternal(config.PasteRotation);
		hud.UpdatePasteReflectionExternal(ParsePasteReflection(config.PasteReflection));
	}

	private static MirrorMode ParseMirrorMode(string value)
	{
		return Enum.TryParse(value, out MirrorMode mode) ? mode : MirrorMode.None;
	}

	private static WaterType ParseWaterMode(string value)
	{
		return Enum.TryParse(value, out WaterType mode) ? mode : WaterType.None;
	}

	private static PasteReflection ParsePasteReflection(string value)
	{
		return Enum.TryParse(value, out PasteReflection reflection) ? reflection : PasteReflection.None;
	}

	private static EditorPaintSurfaceMode ParsePaintChannel(string paintChannel)
	{
		return paintChannel switch
		{
			"Ground" => EditorPaintSurfaceMode.GroundOnly,
			"Cliff" => EditorPaintSurfaceMode.CliffOnly,
			"None" => EditorPaintSurfaceMode.None,
			_ => EditorPaintSurfaceMode.GroundAndCliff
		};
	}

	private void CreateOverlay()
	{
		CanvasLayer layer = new()
		{
			Name = "MapEditorReplayOverlayLayer",
			Layer = 1000
		};
		AddChild(layer);

		Label statusLabel = new()
		{
			Name = "MapEditorReplayStatusLabel",
			Text = TranslationServer.Translate("Watching map editor replay. Press Esc to stop."),
			HorizontalAlignment = HorizontalAlignment.Center,
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		statusLabel.SetAnchorsPreset(Control.LayoutPreset.TopWide);
		statusLabel.OffsetLeft = 12;
		statusLabel.OffsetRight = -12;
		statusLabel.OffsetTop = 12;
		statusLabel.OffsetBottom = 48;
		statusLabel.AddThemeColorOverride("font_color", UIStyle.ColorGold);
		statusLabel.AddThemeColorOverride("font_outline_color", new Color(0f, 0f, 0f, 0.85f));
		statusLabel.AddThemeConstantOverride("outline_size", 4);
		statusLabel.AddThemeFontSizeOverride("font_size", 16);
		layer.AddChild(statusLabel);
		_statusLabel = statusLabel;
	}

	private void ShowFinishedOverlay()
	{
		if (_finishedShown)
		{
			return;
		}

		_finishedShown = true;
		_blockingInput = false;
		RestoreAccumulatedInput();
		Input.MouseMode = Input.MouseModeEnum.Visible;

		if (_statusLabel != null)
		{
			_statusLabel.Text = TranslationServer.Translate("Map editor replay finished.");
		}

		CanvasLayer? layer = GetNodeOrNull<CanvasLayer>("MapEditorReplayOverlayLayer");
		if (layer == null)
		{
			return;
		}

		PanelContainer panel = new()
		{
			Name = "MapEditorReplayReturnPanel",
			CustomMinimumSize = new Vector2(360, 110),
			MouseFilter = Control.MouseFilterEnum.Stop
		};
		panel.AddThemeStyleboxOverride("panel", UIStyle.CreateStonePanel());
		layer.AddChild(panel);
		panel.SetAnchorsPreset(Control.LayoutPreset.CenterBottom);
		panel.OffsetLeft = -180;
		panel.OffsetRight = 180;
		panel.OffsetTop = -140;
		panel.OffsetBottom = -30;

		VBoxContainer vbox = new()
		{
			Name = "MapEditorReplayReturnVBox"
		};
		vbox.AddThemeConstantOverride("separation", 12);
		panel.AddChild(vbox);

		Label finishedLabel = new()
		{
			Name = "MapEditorReplayFinishedLabel",
			Text = TranslationServer.Translate("Map editor replay finished."),
			HorizontalAlignment = HorizontalAlignment.Center
		};
		finishedLabel.AddThemeColorOverride("font_color", UIStyle.ColorGold);
		finishedLabel.AddThemeFontSizeOverride("font_size", 16);
		vbox.AddChild(finishedLabel);

		Button returnButton = new()
		{
			Name = "ReturnToReplaysButton",
			CustomMinimumSize = new Vector2(220, 40),
			SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter
		};
		UIStyle.ApplyButtonText(returnButton, TranslationServer.Translate("RETURN TO REPLAYS"), 13);
		UIStyle.ApplyButtonStyleBoxes(returnButton);
		returnButton.AddThemeConstantOverride("icon_max_width", 0);
		returnButton.Pressed += () =>
		{
			GameContext.UserInterface?.PlayClickSound();
			StopAndReturn();
		};
		returnButton.MouseEntered += () => GameContext.UserInterface?.PlayHoverSound();
		vbox.AddChild(returnButton);
	}

	public override void _Process(double delta)
	{
		if (_stopping)
		{
			_cleanupDelay -= delta;
			if (_cleanupDelay <= 0.0)
			{
				CleanupWorkingDirectory();
				QueueFree();
			}

			return;
		}

		if (_replay == null)
		{
			return;
		}

		if ((_playing || _finishedShown) && (GameContext.MapEditorHud == null || !GodotObject.IsInstanceValid(GameContext.MapEditorHud) || !GameContext.MapEditorHud.IsInsideTree()))
		{
			StopAndReturn();
			return;
		}

		if (!_playing)
		{
			return;
		}

		_elapsed += delta;
		while (_eventIndex < _replay.Events.Count && _replay.Events[_eventIndex].Time <= _elapsed)
		{
			TerrainTutorialEvent replayEvent = _replay.Events[_eventIndex];
			_eventIndex++;
			if (replayEvent.Camera != null)
			{
				RestoreCameraState(replayEvent.Camera, lockCamera: true);
			}

			RestorePlacementRandomState(replayEvent);

			if (replayEvent.Input != null)
			{
				InjectInput(replayEvent.Input);
			}

			if (_stopping)
			{
				return;
			}
		}

		if (_eventIndex >= _replay.Events.Count)
		{
			_playing = false;
			ShowFinishedOverlay();
		}
	}

	private static void RestorePlacementRandomState(TerrainTutorialEvent replayEvent)
	{
		EditorInteractionState? interaction = GameContext.EditorService?.Interaction;
		interaction?.RestorePlacementRandomState(
			replayEvent.PlacementRandomState,
			replayEvent.CachedPlacementRandomRotation,
			replayEvent.CachedPlacementRandomScale,
			replayEvent.HasCachedPlacementRandom);
	}

	private void InjectInput(TerrainTutorialInputEvent inputEvent)
	{
		Viewport? viewport = GetViewport();
		Transform2D finalTransform = viewport != null ? viewport.GetFinalTransform() : Transform2D.Identity;
		if (inputEvent.Kind == "mouse_motion" || inputEvent.Kind == "mouse_button")
		{
			Vector2 windowPosition = finalTransform * new Vector2(inputEvent.PositionX, inputEvent.PositionY);
			Input.WarpMouse(windowPosition);
		}

		InputEvent? input = BuildInputEvent(inputEvent, finalTransform);
		if (input == null)
		{
			return;
		}

		_injecting = true;
		_lastInjectedEvent = input;
		try
		{
			Input.ParseInputEvent(input);
		}
		finally
		{
			_injecting = false;
		}
	}

	private static InputEvent? BuildInputEvent(TerrainTutorialInputEvent inputEvent, Transform2D finalTransform)
	{
		switch (inputEvent.Kind)
		{
			case "mouse_motion":
				return new InputEventMouseMotion
				{
					Position = finalTransform * new Vector2(inputEvent.PositionX, inputEvent.PositionY),
					GlobalPosition = finalTransform * new Vector2(inputEvent.GlobalPositionX, inputEvent.GlobalPositionY),
					Relative = finalTransform.BasisXform(new Vector2(inputEvent.RelativeX, inputEvent.RelativeY)),
					ButtonMask = (MouseButtonMask)inputEvent.ButtonMask,
					Pressure = inputEvent.Pressure,
					ShiftPressed = inputEvent.ShiftPressed,
					CtrlPressed = inputEvent.CtrlPressed,
					AltPressed = inputEvent.AltPressed,
					MetaPressed = inputEvent.MetaPressed
				};
			case "mouse_button":
				return new InputEventMouseButton
				{
					Position = finalTransform * new Vector2(inputEvent.PositionX, inputEvent.PositionY),
					GlobalPosition = finalTransform * new Vector2(inputEvent.GlobalPositionX, inputEvent.GlobalPositionY),
					ButtonIndex = (MouseButton)inputEvent.ButtonIndex,
					ButtonMask = (MouseButtonMask)inputEvent.ButtonMask,
					Pressed = inputEvent.Pressed,
					Canceled = inputEvent.Canceled,
					DoubleClick = inputEvent.DoubleClick,
					Factor = inputEvent.Factor,
					ShiftPressed = inputEvent.ShiftPressed,
					CtrlPressed = inputEvent.CtrlPressed,
					AltPressed = inputEvent.AltPressed,
					MetaPressed = inputEvent.MetaPressed
				};
			case "key":
				return new InputEventKey
				{
					Keycode = (Key)inputEvent.Keycode,
					PhysicalKeycode = (Key)inputEvent.PhysicalKeycode,
					KeyLabel = (Key)inputEvent.KeyLabel,
					Unicode = inputEvent.Unicode,
					Pressed = inputEvent.Pressed,
					Echo = inputEvent.Echo,
					ShiftPressed = inputEvent.ShiftPressed,
					CtrlPressed = inputEvent.CtrlPressed,
					AltPressed = inputEvent.AltPressed,
					MetaPressed = inputEvent.MetaPressed
				};
			default:
				return null;
		}
	}

	public override void _Input(InputEvent @event)
	{
		if (_stopping || _injecting)
		{
			return;
		}

		if (_lastInjectedEvent != null && ReferenceEquals(@event, _lastInjectedEvent))
		{
			return;
		}

		if (@event is InputEventKey keyEvent && keyEvent.Pressed && !keyEvent.Echo && keyEvent.Keycode == Key.Escape)
		{
			if (_playing || _finishedShown)
			{
				GetViewport().SetInputAsHandled();
				StopAndReturn();
			}
			else if (_blockingInput)
			{
				GetViewport().SetInputAsHandled();
			}

			return;
		}

		if (_blockingInput && (@event is InputEventMouseMotion || @event is InputEventMouseButton || @event is InputEventKey))
		{
			GetViewport().SetInputAsHandled();
		}
	}

	private void StopAndReturn()
	{
		if (_stopping)
		{
			return;
		}

		_stopping = true;
		_playing = false;
		_blockingInput = false;
		if (GetNodeOrNull<CanvasLayer>("MapEditorReplayOverlayLayer") is { } overlayLayer)
		{
			overlayLayer.Visible = false;
			overlayLayer.QueueFree();
		}
		_statusLabel = null;
		GameContext.SessionState.IsPlayingMapEditorReplay = false;
		GameContext.SessionState.SuppressStartupMapOnEditorOpen = false;
		GameContext.SessionState.PendingNewMapOnEditorOpen = false;
		RestoreAccumulatedInput();
		RestoreSaveFolders();
		if (GameContext.Host?.MainCamera is { } camera)
		{
			camera.IsLocked = false;
		}

		Input.MouseMode = Input.MouseModeEnum.Visible;
		_cleanupDelay = 1.2;
		GameContext.UserInterface?.TransitionTo(GameScreen.ReplayList);
	}

	private void RestoreSaveFolders()
	{
		if (!_saveFoldersSaved)
		{
			return;
		}

		_saveFoldersSaved = false;
		MapEditorHUD.mapSaveFolder = _previousMapSaveFolder;
		MapEditorHUD.defaultSaveFolder = _previousDefaultSaveFolder ?? MapEditorHUD.GetDocumentsDirectory();
	}

	private void RestoreAccumulatedInput()
	{
		if (!_accumulationSaved)
		{
			return;
		}

		_accumulationSaved = false;
		Input.UseAccumulatedInput = _previousUseAccumulatedInput;
	}

	private void CleanupWorkingDirectory()
	{
		if (string.IsNullOrEmpty(_workingDirectory))
		{
			return;
		}

		string directory = _workingDirectory;
		_workingDirectory = string.Empty;
		GameContext.ReplayStorageService.DeleteSnapshotDirectory(directory);
	}
}
