using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using Godot;
using Realm.Client.Core;
using Realm.Client.Services;
using Realm.Client.UI;
using Realm.Ecs.Components.Terrain;
using Realm.EditorAPI;
using Realm.MapGeneration;
using Realm.Shared.Maps;
using Realm.Shared.Terrain;

namespace Realm.Client.Testing;

[GlobalClass]
public partial class TerrainTutorialReplay : Node
{
	private const float PointerGlidePixelsPerSecond = 1200f;
	private const float CameraPanMarginFraction = 0.15f;
	private const float CameraPanMaxMarginX = 280f;
	private const float CameraPanMaxMarginY = 140f;
	private const float ClickPulseDebounceSeconds = 0.5f;
	private const float ClickPulseExpandSeconds = 0.15f;
	private const float ClickPulseFadeSeconds = 0.25f;
	private const float SmallCursorBrushRadius = 4f;
	private const float LargeCursorBrushRadius = 20f;
	private const float SmallCursorZoomScale = 0.5f;
	private const float CameraHeightSettleToleranceFraction = 0.005f;
	private const float ReplayCameraZoomSpeed = 15f;
	private const float ReplayCameraPanSpeedMultiplier = 8f;

	private enum CameraPanPhase
	{
		None,
		ZoomOut,
		Pan,
		ZoomIn
	}

	private class VirtualEditorPointerSource : IEditorPointerSource
	{
		public Vector2 Position { get; set; }

		public Vector2 GetPosition() => Position;
	}

	private string _startMap = string.Empty;
	private string _outputDirectory = string.Empty;
	private string _replayPath = string.Empty;
	private double _playbackSpeed = 1.0;
	private Realm.MapGeneration.TerrainTutorialReplay? _replay;
	private TerrainTutorialOverlay? _overlay;
	private readonly VirtualEditorPointerSource _virtualPointer = new();
	private float[] _heights = Array.Empty<float>();
	private int[] _groundMaterials = Array.Empty<int>();
	private int[] _cliffMaterials = Array.Empty<int>();
	private byte[] _waterModes = Array.Empty<byte>();
	private byte[] _waterProfiles = Array.Empty<byte>();
	private float[] _waterSurfaces = Array.Empty<float>();
	private float[] _absoluteWaterSurfaces = Array.Empty<float>();
	private int[] _pathingCodes = Array.Empty<int>();
	private int _eventIndex;
	private double _elapsed;
	private Vector2 _pointerScreen;
	private Vector2 _pointerGlideFrom;
	private Vector2 _pointerGlideTo;
	private float _pointerGlideElapsed;
	private float _pointerGlideDuration;
	private bool _pointerGlideActive;
	private int _defaultGroundIndex;
	private int _defaultCliffIndex;
	private bool _playing;
	private bool _cameraFramed;
	private float _postRollSeconds = 2.5f;
	private float _clickPulse;
	private float _clickPulseHoldRemaining;
	private float _baseCameraHeight;
	private float _overviewCameraHeight;
	private float _cursorZoomHeight;
	private bool _cameraZoomAnimating;
	private float _cameraZoomStartHeight;
	private float _cameraZoomTargetHeight;
	private float _cameraZoomElapsed;
	private float _cameraZoomDuration;
	private bool _cameraRotationAnimating;
	private float _cameraRotationStartYaw;
	private float _cameraRotationTargetYaw;
	private float _cameraRotationElapsed;
	private float _cameraRotationDuration;
	private float _cameraRotationRadius;
	private float _cameraRotationStartAzimuth;
	private float _cameraRotationTargetAzimuth;
	private Vector3 _cameraRotationPivot;
	private CameraPanPhase _cameraPanPhase;
	private float _labelRemaining;
	private float _lastProcessDelta;
	private string _labelText = string.Empty;
	private string _activeTool = string.Empty;
	private int _appliedEvents;
	private int _placedProps;
	private bool _dragCursorActive;
	private bool _finished;
	private readonly Stopwatch _playbackStopwatch = new();
	private double _measuredPointerGlideSeconds;
	private double _measuredCameraPanSeconds;
	private double _measuredCameraZoomSeconds;
	private double _measuredCameraRotationSeconds;
	private int _appliedCameraRotations;
	private int _appliedUxAdjustments;
	private int _appliedHotkeyAdjustments;
	private int _appliedModuleSwitches;
	private int _appliedPatchEvents;
	private int _appliedPropEvents;
	private int _appliedWaterEvents;

	public override void _Ready()
	{
		_ = RunAsync();
	}

	private async Task RunAsync()
	{
		int exitCode = 1;
		try
		{
			ParseArguments();
			ApplyArguments();
			ReadReplay();
			await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
			GameContext.SessionState.IsPlayingMapEditorReplay = true;
			CreateOverlay();
			EditorPointer.SetSource(_virtualPointer);
			Input.MouseMode = Input.MouseModeEnum.Hidden;
			await StartEditorAsync();
			PrepareState();
			ApplyBaselineToolConfig();
			FrameCamera();
			await ToSignal(GetTree().CreateTimer(1.0), SceneTreeTimer.SignalName.Timeout);
			_pointerGlideActive = false;
			_playing = true;
			_playbackStopwatch.Restart();
			while (!_finished)
			{
				await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
			}

			_playbackStopwatch.Stop();
			SaveMap();
			exitCode = WriteReport(null) ? 0 : 1;
		}
		catch (Exception exception)
		{
			WriteReport(exception);
			GameLog.LogError($"[TERRAIN_TUTORIAL] {exception}");
		}
		finally
		{
			GameContext.SessionState.SuppressStartupMapOnEditorOpen = false;
			GameContext.SessionState.IsPlayingMapEditorReplay = false;
			EditorPointer.Reset();
			Input.MouseMode = Input.MouseModeEnum.Visible;
			GetTree().Quit(exitCode);
		}
	}

	private void ApplyArguments()
	{
		if (string.IsNullOrWhiteSpace(_startMap))
		{
			throw new InvalidOperationException("Missing --map argument.");
		}

		if (string.IsNullOrWhiteSpace(_replayPath))
		{
			string? parent = Path.GetDirectoryName(Path.GetFullPath(_startMap));
			_replayPath = Path.Combine(parent ?? string.Empty, "replay.json");
		}

		if (string.IsNullOrWhiteSpace(_outputDirectory))
		{
			string? parent = Path.GetDirectoryName(Path.GetFullPath(_startMap));
			_outputDirectory = Path.Combine(parent ?? string.Empty, "result");
		}
	}

	private void ParseArguments()
	{
		foreach (string argument in OS.GetCmdlineUserArgs())
		{
			int separatorIndex = argument.IndexOf('=');
			if (separatorIndex <= 0)
			{
				continue;
			}

			string key = argument.Substring(0, separatorIndex);
			string value = argument.Substring(separatorIndex + 1);
			switch (key)
			{
				case "--map":
					_startMap = value;
					break;
				case "--output":
					_outputDirectory = value;
					break;
				case "--replay":
					_replayPath = value;
					break;
			}
		}

		string speedText = System.Environment.GetEnvironmentVariable("REALM_TUTORIAL_SPEED") ?? string.Empty;
		if (double.TryParse(speedText, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsedSpeed))
		{
			_playbackSpeed = Math.Clamp(parsedSpeed, 0.15, 20.0);
		}
	}

	private void ReadReplay()
	{
		_replay = TerrainTutorialReplayStore.Load(_replayPath);
	}

	private async Task StartEditorAsync()
	{
		GameContext.Steam.ContinueWithoutSteam();
		PackedScene hostScene = GD.Load<PackedScene>("res://GameHost.tscn");
		Node editorHost = hostScene.Instantiate();
		editorHost.Name = "Main";
		GetTree().Root.AddChild(editorHost);
		bool hostReady = await WaitUntilAsync(() => GameContext.Host != null && GameContext.UserInterface is { HasVisibleScreen: true }, 30.0);
		if (!hostReady)
		{
			throw new InvalidOperationException("The editor world and UI did not start.");
		}

		GameContext.SessionState.SuppressStartupMapOnEditorOpen = true;
		GameContext.UserInterface!.TransitionTo(GameScreen.MapEditorHUD);
		bool hudReady = await WaitUntilAsync(() => GameContext.MapEditorHud != null, 10.0);
		if (!hudReady)
		{
			throw new InvalidOperationException("The map editor HUD did not open.");
		}

		MapEditorHUD hud = GameContext.MapEditorHud!;
		GameContext.SessionState.PendingNewMapOnEditorOpen = false;
		GameContext.SessionState.SuppressStartupMapOnEditorOpen = false;
		await AcceptCreatorAgreementAsync(hud);
		await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
		if (!hud.LoadMapFolder(_startMap))
		{
			throw new InvalidOperationException($"The editor could not load the start map at '{_startMap}'.");
		}

		await ToSignal(GetTree().CreateTimer(0.5), SceneTreeTimer.SignalName.Timeout);
	}

	private async Task AcceptCreatorAgreementAsync(MapEditorHUD hud)
	{
		Control? overlay = null;
		for (int attempt = 0; attempt < 60 && overlay == null; attempt++)
		{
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
			throw new InvalidOperationException("The Realm Creator Agreement accept button was not found.");
		}

		Rect2 acceptRect = acceptButton.GetGlobalRect();
		Vector2 acceptCenter = acceptRect.Position + acceptRect.Size * 0.5f;
		await GlidePointerToAsync(acceptCenter);
		await ToSignal(GetTree().CreateTimer(0.25), SceneTreeTimer.SignalName.Timeout);
		_clickPulse = 1f;
		if (_overlay != null)
		{
			_overlay.ClickPulse = _clickPulse;
			_overlay.QueueRedraw();
		}

		await ToSignal(GetTree().CreateTimer(0.12), SceneTreeTimer.SignalName.Timeout);
		acceptButton.EmitSignal(BaseButton.SignalName.Pressed);
		for (int attempt = 0; attempt < 60 && GodotObject.IsInstanceValid(overlay) && overlay.IsInsideTree(); attempt++)
		{
			await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
		}

		_clickPulse = 0f;
		_clickPulseHoldRemaining = 0f;
		if (_overlay != null)
		{
			_overlay.ClickPulse = 0f;
			_overlay.QueueRedraw();
		}

		await ToSignal(GetTree().CreateTimer(0.35), SceneTreeTimer.SignalName.Timeout);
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

	private void PrepareState()
	{
		if (_replay == null)
		{
			throw new InvalidOperationException("The replay was not loaded.");
		}

		MapFolderTerrain start = MapFolderTerrainReader.Read(_startMap);
		if (start.Width != _replay.Width || start.Depth != _replay.Depth)
		{
			throw new InvalidOperationException($"Replay grid {_replay.Width}x{_replay.Depth} does not match start map {start.Width}x{start.Depth}.");
		}

		_heights = (float[])start.VertexHeights.Clone();
		_groundMaterials = (int[])start.SplatIndices.Clone();
		_cliffMaterials = (int[])start.CliffSplatIndices.Clone();
		_waterModes = (byte[])start.WaterModes.Clone();
		_waterProfiles = start.WaterProfileIndices.Length == start.Width * start.Depth
			? (byte[])start.WaterProfileIndices.Clone()
			: new byte[start.Width * start.Depth];
		_waterSurfaces = (float[])start.WaterSurfaceHeights.Clone();
		_absoluteWaterSurfaces = new float[start.Width * start.Depth];
		_pathingCodes = new int[start.Width * start.Depth];
		for (int index = 0; index < _pathingCodes.Length; index++)
		{
			_pathingCodes[index] = start.PathingCodes.Length == _pathingCodes.Length ? start.PathingCodes[index] : 44;
		}

		_defaultGroundIndex = start.Textures.Count > 0 ? start.Textures[0].SwatchIndex : 0;
		_defaultCliffIndex = start.Textures.Count > 1 ? start.Textures[1].SwatchIndex : _defaultGroundIndex;
	}

	private void ApplyBaselineToolConfig()
	{
		GameHost? editor = GameContext.Host;
		MapEditorHUD? hud = GameContext.MapEditorHud;
		if (editor == null)
		{
			return;
		}

		if (hud != null)
		{
			hud.SelectToolFromHotkey(EditorTool.Raise);
		}
		else
		{
			editor.ActiveEditorTool = EditorTool.Raise;
		}

		editor.EditorBrushRadius = 2f;
		editor.EditorBrushStrength = 0.5f;
		editor.EditorBrushIsSquare = true;
		editor.EditorBlockMode = false;
		editor.EditorBlockLevelHeight = 2f;
		editor.EditorExactHeight = 0f;
		editor.ActiveWaterProfileIndex = 0;
		editor.ActivePlaceId = string.Empty;
		if (GameContext.EditorService != null)
		{
			GameContext.EditorService.Tools.PaintTextureIndex = _defaultGroundIndex;
			GameContext.EditorService.Tools.CliffPaintTextureIndex = _defaultCliffIndex;
			GameContext.EditorService.Tools.WaterHeight = 0.9f;
			GameContext.EditorService.Tools.HeightFillRaises = true;
		}

		hud?.SetPaintSurfaceModeExternal(EditorPaintSurfaceMode.GroundAndCliff);
		hud?.UpdateBrushSizeExternal(2f);
		hud?.UpdateBrushStrengthExternal(0.5f);
		hud?.UpdateBrushShapeExternal(true);
		hud?.UpdateBlockModeExternal(false);
		hud?.UpdateBlockLevelHeightExternal(2f);
		hud?.UpdateExactHeightExternal(0f);
		hud?.UpdateHeightFillRaisesExternal(true);
		hud?.UpdateTextureLabels();
		_activeTool = "Raise";
	}

	private void FrameCamera()
	{
		if (_replay == null)
		{
			return;
		}

		CameraControl? camera = GameContext.Host?.MainCamera;
		if (camera == null)
		{
			return;
		}

		float mapSpan = Math.Max(_replay.Width, _replay.Depth) * _replay.QuadSize;
		_baseCameraHeight = Math.Max(40f, mapSpan * 0.85f * 0.5f);
		_overviewCameraHeight = Math.Max(_baseCameraHeight, mapSpan * 0.85f);
		_cursorZoomHeight = ComputeCursorZoomHeight(2f);
		_cameraPanPhase = CameraPanPhase.None;
		_cameraZoomAnimating = false;
		_cameraZoomStartHeight = _cursorZoomHeight;
		_cameraZoomTargetHeight = _cursorZoomHeight;
		_cameraZoomElapsed = 0f;
		_cameraZoomDuration = 0f;
		_cameraRotationAnimating = false;
		_cameraRotationElapsed = 0f;
		_cameraRotationDuration = 0f;
		camera.SetScriptCameraYawImmediate(0f);
		camera.ZoomSpeed = ReplayCameraZoomSpeed;
		camera.MaxZoom = Math.Max(camera.MaxZoom, _baseCameraHeight);
		camera.TargetHeight = _cursorZoomHeight;
		camera.CurrentHeight = _cursorZoomHeight;
		Vector3 cameraPosition = camera.Position;
		cameraPosition.Y = _cursorZoomHeight;
		camera.Position = cameraPosition;
		camera.FocusOnPosition(Vector3.Zero);
		_cameraFramed = true;
	}

	private void CreateOverlay()
	{
		var layer = new CanvasLayer();
		layer.Name = "TerrainTutorialOverlayLayer";
		layer.Layer = 100;
		AddChild(layer);
		_overlay = new TerrainTutorialOverlay();
		_overlay.Name = "TerrainTutorialOverlay";
		_overlay.MouseFilter = Control.MouseFilterEnum.Ignore;
		Vector2 center = GetViewport().GetVisibleRect().Size * 0.5f;
		_pointerScreen = center;
		_pointerGlideActive = false;
		_virtualPointer.Position = center;
		_overlay.PointerPosition = center;
		layer.AddChild(_overlay);
		_overlay.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
	}

	public override void _Process(double delta)
	{
		_lastProcessDelta = (float)delta;
		if (!_playing || _replay == null)
		{
			return;
		}

		float deltaSeconds = (float)(delta * _playbackSpeed);
		float realDeltaSeconds = (float)delta;
		CameraControl? camera = GameContext.Host?.MainCamera;
		if (camera != null)
		{
			AdvanceReplayCameraZoom(camera, deltaSeconds);
			if (_cameraRotationAnimating)
			{
				_measuredCameraRotationSeconds += realDeltaSeconds;
				AdvanceReplayCameraRotation(camera, deltaSeconds);
				if (_dragCursorActive)
				{
					GameContext.Host?.ShowEditorPaintCursorAtScreenPosition(_pointerScreen);
				}
			}
		}

		if (_cameraRotationAnimating)
		{
			UpdateClickPulse(realDeltaSeconds);
			_labelRemaining = Math.Max(0f, _labelRemaining - deltaSeconds);
			if (_overlay != null)
			{
				_overlay.ClickPulse = _clickPulse;
				_overlay.LabelRemaining = _labelRemaining;
				_overlay.LabelText = _labelText;
				_overlay.QueueRedraw();
			}

			return;
		}

		if (_eventIndex < _replay.Events.Count)
		{
			TerrainTutorialEvent nextEvent = _replay.Events[_eventIndex];
			if (nextEvent.Kind == "camera_rotate")
			{
				UpdateCursorCameraZoom(nextEvent.BrushRadius);
			}

			bool waitingForCamera = IsWorldTargetEvent(nextEvent)
				&& !EnsureWorldTargetVisible(nextEvent, deltaSeconds, allowPan: true);
			if (waitingForCamera)
			{
				bool zoomOrSettleActive = camera != null
					&& (_cameraZoomAnimating || !IsCameraHeightSettled(camera, _cursorZoomHeight));
				if (_cameraPanPhase != CameraPanPhase.None || !zoomOrSettleActive)
				{
					_measuredCameraPanSeconds += realDeltaSeconds;
				}
				else
				{
					_measuredCameraZoomSeconds += realDeltaSeconds;
				}

				if (_dragCursorActive)
				{
					GameContext.Host?.ShowEditorPaintCursorAtScreenPosition(_pointerScreen);
				}
			}
			else
			{
				Vector2 targetScreen = ResolveEventTargetScreen(nextEvent);
				bool pointerArrived = UpdatePointerGlide(targetScreen, deltaSeconds);
				_elapsed += delta * _playbackSpeed;
				if (!pointerArrived && _elapsed > nextEvent.Time)
				{
					_elapsed = nextEvent.Time;
				}

				bool dragCursorAppliedThisFrame = false;
				while (_eventIndex < _replay.Events.Count && _elapsed >= _replay.Events[_eventIndex].Time)
				{
					TerrainTutorialEvent currentEvent = _replay.Events[_eventIndex];
					if (currentEvent.Kind == "camera_rotate")
					{
						UpdateCursorCameraZoom(currentEvent.BrushRadius);
					}

					if (IsWorldTargetEvent(currentEvent)
					    && !EnsureWorldTargetVisible(currentEvent, deltaSeconds, allowPan: false))
					{
						break;
					}

					Vector2 currentTarget = ResolveEventTargetScreen(currentEvent);
					if (_pointerScreen.DistanceSquaredTo(currentTarget) > 1.0f)
					{
						break;
					}

					ApplyEvent(currentEvent);
					_eventIndex++;
					if (_cameraRotationAnimating)
					{
						_dragCursorActive = false;
						dragCursorAppliedThisFrame = false;
						break;
					}

					if (IsHeightDragCursorEvent(currentEvent))
					{
						_dragCursorActive = !string.Equals(currentEvent.DragPhase, "end", StringComparison.Ordinal);
						dragCursorAppliedThisFrame = true;
						GameContext.Host?.ShowEditorPaintCursorAtWorldPosition(new Vector3(currentEvent.WorldX, currentEvent.WorldY, currentEvent.WorldZ));
					}
					else
					{
						_dragCursorActive = false;
						dragCursorAppliedThisFrame = false;
					}

					if (_eventIndex >= _replay.Events.Count)
					{
						break;
					}

					TerrainTutorialEvent followingEvent = _replay.Events[_eventIndex];
					if (followingEvent.Kind == "camera_rotate")
					{
						UpdateCursorCameraZoom(followingEvent.BrushRadius);
					}

					if (IsWorldTargetEvent(followingEvent)
					    && !EnsureWorldTargetVisible(followingEvent, deltaSeconds, allowPan: false))
					{
						break;
					}

					Vector2 followingTarget = ResolveEventTargetScreen(followingEvent);
					if (_pointerScreen.DistanceSquaredTo(followingTarget) > 1.0f)
					{
						break;
					}
				}

				if (_dragCursorActive && !dragCursorAppliedThisFrame)
				{
					GameContext.Host?.ShowEditorPaintCursorAtScreenPosition(_pointerScreen);
				}
			}
		}
		else
		{
			_postRollSeconds -= deltaSeconds;
			if (_postRollSeconds <= 0f)
			{
				_finished = true;
			}
		}

		UpdateClickPulse(realDeltaSeconds);
		_labelRemaining = Math.Max(0f, _labelRemaining - deltaSeconds);
		if (_overlay != null)
		{
			_overlay.ClickPulse = _clickPulse;
			_overlay.LabelRemaining = _labelRemaining;
			_overlay.LabelText = _labelText;
			_overlay.QueueRedraw();
		}
	}

	private static bool IsHeightDragCursorEvent(TerrainTutorialEvent tutorialEvent)
	{
		return tutorialEvent.Kind == "patch"
		       && (tutorialEvent.Tool == "Height" || tutorialEvent.Tool == "Smooth" || tutorialEvent.Tool == "Raise" || tutorialEvent.Tool == "Lower")
		       && !string.IsNullOrEmpty(tutorialEvent.DragPhase);
	}

	private static bool IsWorldTargetEvent(TerrainTutorialEvent tutorialEvent)
	{
		return tutorialEvent.Kind == "patch" || tutorialEvent.Kind == "prop" || tutorialEvent.Kind == "camera_rotate";
	}

	private async Task GlidePointerToAsync(Vector2 target)
	{
		StartPointerGlide(target);
		while (_pointerGlideActive)
		{
			await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
			float frameDelta = (_lastProcessDelta > 0f ? _lastProcessDelta : 1f / 60f) * (float)_playbackSpeed;
			UpdatePointerGlide(_pointerGlideTo, frameDelta);
			if (_overlay != null)
			{
				_overlay.PointerPosition = _pointerScreen;
				_overlay.QueueRedraw();
			}
		}
	}

	private bool UpdatePointerGlide(Vector2 target, float deltaSeconds)
	{
		if (!_pointerGlideActive || _pointerGlideTo.DistanceSquaredTo(target) > 1.0f)
		{
			StartPointerGlide(target);
		}

		if (!_pointerGlideActive)
		{
			return true;
		}

		if (_playing)
		{
			_measuredPointerGlideSeconds += deltaSeconds / Math.Max(0.0001, _playbackSpeed);
		}

		_pointerGlideElapsed += deltaSeconds;
		float progress = _pointerGlideDuration > 0.0001f
			? Mathf.Clamp(_pointerGlideElapsed / _pointerGlideDuration, 0f, 1f)
			: 1f;
		float eased = progress * progress * (3f - 2f * progress);
		_pointerScreen = _pointerGlideFrom.Lerp(_pointerGlideTo, eased);
		UpdatePointerScreen(_pointerScreen);
		if (progress < 1f)
		{
			return false;
		}

		_pointerScreen = _pointerGlideTo;
		UpdatePointerScreen(_pointerScreen);
		_pointerGlideActive = false;
		return true;
	}

	private void StartPointerGlide(Vector2 target)
	{
		float distance = _pointerScreen.DistanceTo(target);
		if (distance <= 0.75f)
		{
			_pointerScreen = target;
			UpdatePointerScreen(_pointerScreen);
			_pointerGlideActive = false;
			return;
		}

		_pointerGlideFrom = _pointerScreen;
		_pointerGlideTo = target;
		_pointerGlideElapsed = 0f;
		_pointerGlideDuration = distance / PointerGlidePixelsPerSecond;
		_pointerGlideActive = true;
	}

	private void TriggerClickPulse()
	{
		_clickPulseHoldRemaining = ClickPulseDebounceSeconds;
	}

	private void UpdateClickPulse(float realDeltaSeconds)
	{
		if (_clickPulseHoldRemaining > 0f)
		{
			_clickPulseHoldRemaining = Mathf.Max(0f, _clickPulseHoldRemaining - realDeltaSeconds);
			_clickPulse = Mathf.Min(1f, _clickPulse + realDeltaSeconds / ClickPulseExpandSeconds);
			return;
		}

		_clickPulse = Mathf.Max(0f, _clickPulse - realDeltaSeconds / ClickPulseFadeSeconds);
	}

	private float ComputeCursorZoomHeight(float brushRadius)
	{
		float normalized = Mathf.InverseLerp(SmallCursorBrushRadius, LargeCursorBrushRadius, brushRadius);
		float zoomScale = Mathf.Lerp(SmallCursorZoomScale, 1f, normalized);
		return Mathf.Max(20f, _baseCameraHeight * zoomScale);
	}

	private void UpdateCursorCameraZoom(float brushRadius)
	{
		_cursorZoomHeight = ComputeCursorZoomHeight(brushRadius);
		CameraControl? camera = GameContext.Host?.MainCamera;
		if (camera == null || !_cameraFramed || _cameraPanPhase != CameraPanPhase.None)
		{
			return;
		}

		SetReplayCameraZoomTarget(camera, _cursorZoomHeight);
	}

	private void SetReplayCameraZoomTarget(CameraControl camera, float targetHeight)
	{
		if (_cameraZoomAnimating && Mathf.Abs(_cameraZoomTargetHeight - targetHeight) <= 0.001f)
		{
			return;
		}

		float startHeight = _cameraZoomAnimating ? camera.CurrentHeight : camera.Position.Y;
		if (Mathf.Abs(startHeight - targetHeight) <= 0.001f)
		{
			ApplyReplayCameraZoomHeight(camera, targetHeight);
			_cameraZoomAnimating = false;
			_cameraZoomTargetHeight = targetHeight;
			return;
		}

		_cameraZoomAnimating = true;
		_cameraZoomStartHeight = startHeight;
		_cameraZoomTargetHeight = targetHeight;
		_cameraZoomElapsed = 0f;
		_cameraZoomDuration = (float)EstimateReplayZoomSeconds(startHeight, targetHeight);
		ApplyReplayCameraZoomHeight(camera, startHeight);
	}

	private static double EstimateReplayZoomSeconds(float startHeight, float targetHeight)
	{
		if (Mathf.Abs(startHeight - targetHeight) <= 0.001f)
		{
			return 0.0;
		}

		float tolerance = Mathf.Max(0.05f, targetHeight * CameraHeightSettleToleranceFraction);
		float referenceRate = ReplayCameraZoomSpeed * 0.55f;
		float duration = Mathf.Log(1f + Mathf.Abs(targetHeight - startHeight) / tolerance) / referenceRate;
		return Math.Max(0.2, duration);
	}

	private void AdvanceReplayCameraZoom(CameraControl camera, float deltaSeconds)
	{
		if (!_cameraZoomAnimating)
		{
			return;
		}

		_cameraZoomElapsed += deltaSeconds;
		float t = Mathf.Clamp(_cameraZoomElapsed / _cameraZoomDuration, 0f, 1f);
		float eased = t * t * (3f - 2f * t);
		float height = Mathf.Lerp(_cameraZoomStartHeight, _cameraZoomTargetHeight, eased);
		ApplyReplayCameraZoomHeight(camera, height);
		if (t >= 1f)
		{
			_cameraZoomAnimating = false;
		}
	}

	private static void ApplyReplayCameraZoomHeight(CameraControl camera, float height)
	{
		camera.TargetHeight = height;
		camera.CurrentHeight = height;
		Vector3 position = camera.Position;
		position.Y = height;
		camera.Position = position;
	}

	private void StartReplayCameraRotation(TerrainTutorialEvent tutorialEvent)
	{
		CameraControl? camera = GameContext.Host?.MainCamera;
		if (camera == null)
		{
			return;
		}

		_cameraZoomAnimating = false;
		_cameraPanPhase = CameraPanPhase.None;
		float startYaw = camera.GetScriptCameraYaw();
		float targetYaw = tutorialEvent.CameraYaw;
		float angle = Mathf.Abs(Mathf.AngleDifference(Mathf.DegToRad(startYaw), Mathf.DegToRad(targetYaw))) * 180f / Mathf.Pi;
		if (angle <= 0.05f)
		{
			camera.SetScriptCameraYawImmediate(targetYaw);
			_cameraRotationAnimating = false;
			return;
		}

		_cameraRotationStartYaw = startYaw;
		_cameraRotationTargetYaw = targetYaw;
		_cameraRotationElapsed = 0f;
		_cameraRotationDuration = tutorialEvent.CameraRotationDuration > 0f
			? tutorialEvent.CameraRotationDuration
			: Mathf.Max(0.35f, angle / 90f);
		_cameraRotationPivot = new Vector3(tutorialEvent.CameraPivotX, tutorialEvent.CameraPivotY, tutorialEvent.CameraPivotZ);
		Vector3 position = camera.Position;
		float offsetX = position.X - _cameraRotationPivot.X;
		float offsetZ = position.Z - _cameraRotationPivot.Z;
		_cameraRotationRadius = Mathf.Sqrt(offsetX * offsetX + offsetZ * offsetZ);
		float startYawRadians = Mathf.DegToRad(startYaw);
		float targetYawRadians = Mathf.DegToRad(targetYaw);
		float currentAzimuth = _cameraRotationRadius > 0.001f ? Mathf.Atan2(offsetX, offsetZ) : startYawRadians;
		float azimuthOffset = currentAzimuth - startYawRadians;
		_cameraRotationStartAzimuth = currentAzimuth;
		_cameraRotationTargetAzimuth = targetYawRadians + azimuthOffset;
		_cameraRotationAnimating = true;
	}

	private void AdvanceReplayCameraRotation(CameraControl camera, float deltaSeconds)
	{
		if (!_cameraRotationAnimating)
		{
			return;
		}

		_cameraRotationElapsed += deltaSeconds;
		float progress = _cameraRotationDuration > 0.0001f
			? Mathf.Clamp(_cameraRotationElapsed / _cameraRotationDuration, 0f, 1f)
			: 1f;
		float eased = progress * progress * (3f - 2f * progress);
		float yaw = Mathf.RadToDeg(Mathf.LerpAngle(Mathf.DegToRad(_cameraRotationStartYaw), Mathf.DegToRad(_cameraRotationTargetYaw), eased));
		camera.SetScriptCameraYawImmediate(yaw);
		if (_cameraRotationRadius > 0.001f)
		{
			float azimuth = Mathf.LerpAngle(_cameraRotationStartAzimuth, _cameraRotationTargetAzimuth, eased);
			Vector3 position = camera.Position;
			position.X = _cameraRotationPivot.X + Mathf.Sin(azimuth) * _cameraRotationRadius;
			position.Z = _cameraRotationPivot.Z + Mathf.Cos(azimuth) * _cameraRotationRadius;
			camera.Position = position;
		}

		if (progress >= 1f)
		{
			camera.SetScriptCameraYawImmediate(_cameraRotationTargetYaw);
			_cameraRotationAnimating = false;
		}
	}

	private bool IsWorldTargetInsideSafeView(CameraControl camera, Vector3 targetWorld, Vector2 viewportSize, out Vector2 targetScreen)
	{
		float marginX = Mathf.Min(viewportSize.X * CameraPanMarginFraction, CameraPanMaxMarginX);
		float marginY = Mathf.Min(viewportSize.Y * CameraPanMarginFraction, CameraPanMaxMarginY);
		targetScreen = camera.UnprojectPosition(targetWorld);
		bool behind = camera.IsPositionBehind(targetWorld);
		return !behind
		       && targetScreen.X >= marginX
		       && targetScreen.X <= viewportSize.X - marginX
		       && targetScreen.Y >= marginY
		       && targetScreen.Y <= viewportSize.Y - marginY;
	}

	private bool IsCameraHeightSettled(CameraControl camera, float targetHeight)
	{
		if (_cameraZoomAnimating)
		{
			return false;
		}

		float tolerance = Mathf.Max(0.05f, targetHeight * CameraHeightSettleToleranceFraction);
		return Mathf.Abs(camera.CurrentHeight - targetHeight) <= tolerance;
	}

	private bool EnsureWorldTargetVisible(TerrainTutorialEvent tutorialEvent, float deltaSeconds, bool allowPan)
	{
		if (_cameraRotationAnimating)
		{
			return false;
		}

		CameraControl? camera = GameContext.Host?.MainCamera;
		if (camera == null)
		{
			return true;
		}

		Vector3 targetWorld = new(tutorialEvent.WorldX, tutorialEvent.WorldY, tutorialEvent.WorldZ);
		Vector2 viewportSize = GetViewport().GetVisibleRect().Size;
		if (_cameraPanPhase != CameraPanPhase.None)
		{
			return allowPan && AdvanceCameraPan(camera, targetWorld, deltaSeconds, viewportSize);
		}

		if (_cameraZoomAnimating)
		{
			return false;
		}

		if (!IsCameraHeightSettled(camera, _cursorZoomHeight))
		{
			if (!allowPan)
			{
				return false;
			}

			SetReplayCameraZoomTarget(camera, _cursorZoomHeight);
			return false;
		}

		if (IsWorldTargetInsideSafeView(camera, targetWorld, viewportSize, out _))
		{
			return true;
		}

		if (!allowPan)
		{
			return false;
		}

		Vector3 focusWorld = ResolveCameraGroundFocus(camera, viewportSize * 0.5f);
		Vector3 worldDelta = targetWorld - focusWorld;
		worldDelta.Y = 0f;
		float worldDistance = worldDelta.Length();
		if (worldDistance < 0.01f)
		{
			return true;
		}

		double directPanSeconds = worldDistance / ComputeTutorialPanDistancePerSecond(camera, camera.CurrentHeight);
		double overviewPanSeconds = EstimateReplayZoomSeconds(camera.CurrentHeight, _overviewCameraHeight)
			+ worldDistance / ComputeTutorialPanDistancePerSecond(camera, _overviewCameraHeight)
			+ EstimateReplayZoomSeconds(_overviewCameraHeight, _cursorZoomHeight);
		if (worldDistance > 30f && overviewPanSeconds < directPanSeconds)
		{
			_cameraPanPhase = CameraPanPhase.ZoomOut;
			SetReplayCameraZoomTarget(camera, _overviewCameraHeight);
			return AdvanceCameraPan(camera, targetWorld, deltaSeconds, viewportSize);
		}

		float panDistance = Mathf.Min(ComputeTutorialPanDistance(camera, deltaSeconds), worldDistance);
		PanTutorialCamera(camera, worldDelta / worldDistance, panDistance);
		return false;
	}

	private bool AdvanceCameraPan(CameraControl camera, Vector3 targetWorld, float deltaSeconds, Vector2 viewportSize)
	{
		if (_cameraPanPhase == CameraPanPhase.ZoomOut)
		{
			SetReplayCameraZoomTarget(camera, _overviewCameraHeight);
			if (!IsCameraHeightSettled(camera, _overviewCameraHeight))
			{
				return false;
			}

			_cameraPanPhase = CameraPanPhase.Pan;
			return false;
		}

		if (_cameraPanPhase == CameraPanPhase.Pan)
		{
			Vector3 focusWorld = ResolveCameraGroundFocus(camera, viewportSize * 0.5f);
			Vector3 worldDelta = targetWorld - focusWorld;
			worldDelta.Y = 0f;
			float worldDistance = worldDelta.Length();
			float stopDistance = Mathf.Max(1f, _baseCameraHeight * 0.02f);
			if (worldDistance <= stopDistance)
			{
				_cameraPanPhase = CameraPanPhase.ZoomIn;
				SetReplayCameraZoomTarget(camera, _cursorZoomHeight);
				camera.FocusOnPosition(targetWorld);
				return false;
			}

			float panDistance = Mathf.Min(ComputeTutorialPanDistance(camera, deltaSeconds), worldDistance);
			PanTutorialCamera(camera, worldDelta / worldDistance, panDistance);
			return false;
		}

		if (_cameraPanPhase == CameraPanPhase.ZoomIn)
		{
			SetReplayCameraZoomTarget(camera, _cursorZoomHeight);
			camera.FocusOnPosition(targetWorld);
			if (!IsCameraHeightSettled(camera, _cursorZoomHeight))
			{
				return false;
			}

			_cameraPanPhase = CameraPanPhase.None;
			return IsWorldTargetInsideSafeView(camera, targetWorld, viewportSize, out _);
		}

		_cameraPanPhase = CameraPanPhase.None;
		return true;
	}

	private static Vector3 ResolveCameraGroundFocus(Camera3D camera, Vector2 screenCenter)
	{
		Vector3 rayOrigin = camera.ProjectRayOrigin(screenCenter);
		Vector3 rayDirection = camera.ProjectRayNormal(screenCenter);
		if (Mathf.Abs(rayDirection.Y) > 0.0001f)
		{
			float distance = -rayOrigin.Y / rayDirection.Y;
			if (distance > 0f)
			{
				return rayOrigin + rayDirection * distance;
			}
		}

		return camera.Position;
	}

	private static float ComputeTutorialPanDistancePerSecond(CameraControl camera, float height)
	{
		float maxZoom = camera.MaxZoom * 5f;
		float zoomFactor = Mathf.Clamp(height / maxZoom, 0.2f, 3f);
		return camera.MoveSpeed * Mathf.Lerp(0.5f, 1.5f, zoomFactor) * ReplayCameraPanSpeedMultiplier;
	}

	private static float ComputeTutorialPanDistance(CameraControl camera, float deltaSeconds)
	{
		return ComputeTutorialPanDistancePerSecond(camera, camera.CurrentHeight) * deltaSeconds;
	}

	private static void PanTutorialCamera(CameraControl camera, Vector3 direction, float distance)
	{
		camera.Position += direction * distance;
	}

	private Vector2 ResolveEventTargetScreen(TerrainTutorialEvent tutorialEvent)
	{
		if (tutorialEvent.Kind == "camera_rotate")
		{
			return _pointerScreen;
		}

		if (tutorialEvent.Kind == "module")
		{
			return ResolveUxControlCenter(tutorialEvent.UxControlName);
		}

		if (tutorialEvent.Kind == "tool_adjust")
		{
			if (tutorialEvent.AdjustmentRoute == "ux")
			{
				return ResolveUxControlCenter(tutorialEvent.UxControlName);
			}

			return _pointerScreen;
		}

		Camera3D? camera = GameContext.Host?.GetViewport().GetCamera3D();
		if (camera == null)
		{
			return _pointerScreen;
		}

		return camera.UnprojectPosition(new Vector3(tutorialEvent.WorldX, tutorialEvent.WorldY, tutorialEvent.WorldZ));
	}

	private Vector2 ResolveUxControlCenter(string controlName)
	{
		MapEditorHUD? hud = GameContext.MapEditorHud;
		if (hud != null && !string.IsNullOrEmpty(controlName))
		{
			Control? control = FindVisibleNamedDescendant<Control>(hud, controlName);
			if (control == null)
			{
				string fallbackName = controlName switch
				{
					"OptCategoryItems" => "BtnAddObject",
					"OptWaterMode" => "BtnWater",
					_ => string.Empty
				};
				if (!string.IsNullOrEmpty(fallbackName))
				{
					control = FindVisibleNamedDescendant<Control>(hud, fallbackName);
				}
			}

			if (control != null)
			{
				Rect2 rect = control.GetGlobalRect();
				if (rect.Size.X > 1f && rect.Size.Y > 1f)
				{
					return rect.Position + rect.Size * 0.5f;
				}
			}
		}

		return GetViewport().GetVisibleRect().Size * 0.5f;
	}

	private static T? FindVisibleNamedDescendant<T>(Node root, string name) where T : Control
	{
		if (root.Name == name && root is T typed && typed.IsVisibleInTree())
		{
			Rect2 rect = typed.GetGlobalRect();
			if (rect.Size.X > 1f && rect.Size.Y > 1f)
			{
				return typed;
			}
		}

		foreach (Node child in root.GetChildren())
		{
			T? found = FindVisibleNamedDescendant<T>(child, name);
			if (found != null)
			{
				return found;
			}
		}

		return null;
	}

	private void UpdatePointerScreen(Vector2 screenPosition)
	{
		_virtualPointer.Position = screenPosition;
		if (_overlay != null)
		{
			_overlay.PointerPosition = screenPosition;
			_overlay.QueueRedraw();
		}
	}

	private void ApplyEvent(TerrainTutorialEvent tutorialEvent)
	{
		GameHost? editor = GameContext.Host;
		MapEditorHUD? hud = GameContext.MapEditorHud;
		if (editor == null)
		{
			return;
		}

		if (tutorialEvent.Kind == "patch")
		{
			_appliedPatchEvents++;
			if (string.Equals(tutorialEvent.Tool, "Water", StringComparison.Ordinal))
			{
				_appliedWaterEvents++;
			}
		}
		else if (tutorialEvent.Kind == "prop")
		{
			_appliedPropEvents++;
		}

		if (tutorialEvent.Kind == "camera_rotate")
		{
			StartReplayCameraRotation(tutorialEvent);
			_appliedCameraRotations++;
			_appliedEvents++;
			return;
		}

		if (tutorialEvent.Kind == "module")
		{
			if (hud != null && Enum.TryParse(tutorialEvent.Module, true, out Realm.Client.UI.EditorModule module))
			{
				hud.SwitchModuleView(module);
			}

			TriggerClickPulse();
			_appliedModuleSwitches++;
			_appliedEvents++;
			return;
		}

		if (tutorialEvent.Kind == "tool_adjust")
		{
			ApplyToolAdjustment(editor, hud, tutorialEvent);
			if (string.Equals(tutorialEvent.AdjustmentRoute, "ux", StringComparison.Ordinal))
			{
				_appliedUxAdjustments++;
			}
			else
			{
				_appliedHotkeyAdjustments++;
			}

			_appliedEvents++;
			return;
		}

		EnsureTool(editor, hud, tutorialEvent);
		if (!string.IsNullOrEmpty(tutorialEvent.Tool) && !string.Equals(_activeTool, tutorialEvent.Tool, StringComparison.Ordinal))
		{
			_activeTool = tutorialEvent.Tool;
			_labelText = DescribeShortcut(tutorialEvent.Tool);
			_labelRemaining = 5.0f;
		}

		if (tutorialEvent.Kind == "prop" && tutorialEvent.Prop != null)
		{
			TerrainTutorialPropPlacement prop = tutorialEvent.Prop;
			editor.ActivePlaceId = prop.TemplateId;
			if (GameContext.EditorService.PlaceProp(prop.TemplateId, prop.X, prop.Y, prop.Z, prop.RotationY, prop.Scale))
			{
				_placedProps++;
			}

			TriggerClickPulse();
		}
		else
		{
			ApplyPatchEventFields(editor, hud, tutorialEvent);
			if (tutorialEvent.Patch != null)
			{
				ApplyPatch(tutorialEvent.Patch);
				if (tutorialEvent.Patch.Props != null)
				{
					foreach (TerrainTutorialPropPlacement prop in tutorialEvent.Patch.Props)
					{
						editor.ActivePlaceId = prop.TemplateId;
						if (GameContext.EditorService.PlaceProp(prop.TemplateId, prop.X, prop.Y, prop.Z, prop.RotationY, prop.Scale))
						{
							_placedProps++;
						}
					}
				}
			}

			if (string.Equals(tutorialEvent.DragPhase, "end", StringComparison.Ordinal))
			{
				_clickPulse = 0f;
				_clickPulseHoldRemaining = 0f;
			}
			else
			{
				TriggerClickPulse();
			}
		}

		_appliedEvents++;
	}

	private void ApplyToolAdjustment(GameHost editor, MapEditorHUD? hud, TerrainTutorialEvent tutorialEvent)
	{
		if (!string.IsNullOrEmpty(tutorialEvent.Tool) && !string.Equals(_activeTool, tutorialEvent.Tool, StringComparison.Ordinal))
		{
			if (hud != null)
			{
				hud.SelectToolFromHotkey(ParseTool(tutorialEvent.Tool));
			}
			else
			{
				editor.ActiveEditorTool = ParseTool(tutorialEvent.Tool);
			}

			_activeTool = tutorialEvent.Tool;
		}

		ApplyToolConfig(editor, hud, tutorialEvent);
		if (string.Equals(tutorialEvent.AdjustmentRoute, "hotkey", StringComparison.Ordinal))
		{
			_labelText = tutorialEvent.HotkeyLabel;
			_labelRemaining = 5.0f;
		}
		else
		{
			TriggerClickPulse();
		}
	}

	private void ApplyToolConfig(GameHost editor, MapEditorHUD? hud, TerrainTutorialEvent tutorialEvent)
	{
		editor.EditorBrushRadius = Math.Max(0.5f, tutorialEvent.BrushRadius);
		editor.EditorBrushStrength = Math.Max(0.1f, tutorialEvent.BrushStrength);
		editor.EditorBrushIsSquare = tutorialEvent.Square;
		editor.EditorBlockMode = tutorialEvent.BlockMode;
		editor.EditorBlockLevelHeight = Math.Max(0.5f, tutorialEvent.BlockLevelHeight);
		editor.EditorExactHeight = tutorialEvent.ExactHeight;
		hud?.UpdateBrushSizeExternal(editor.EditorBrushRadius);
		hud?.UpdateBrushStrengthExternal(editor.EditorBrushStrength);
		hud?.UpdateBrushShapeExternal(editor.EditorBrushIsSquare);
		hud?.UpdateBlockModeExternal(editor.EditorBlockMode);
		hud?.UpdateBlockLevelHeightExternal(editor.EditorBlockLevelHeight);
		hud?.UpdateExactHeightExternal(editor.EditorExactHeight);
		if (tutorialEvent.GroundSwatchIndex >= 0)
		{
			hud?.SetGroundSwatchView(tutorialEvent.GroundSwatchIndex);
		}

		if (tutorialEvent.CliffSwatchIndex >= 0)
		{
			hud?.SetCliffSwatchView(tutorialEvent.CliffSwatchIndex);
		}

		if (!string.IsNullOrEmpty(tutorialEvent.PaintChannel))
		{
			hud?.SetPaintSurfaceModeExternal(ParsePaintChannelMode(tutorialEvent.PaintChannel));
		}

		if (tutorialEvent.WaterProfileIndex >= 0)
		{
			editor.ActiveWaterProfileIndex = (byte)Math.Clamp(tutorialEvent.WaterProfileIndex, 0, 255);
		}

		if (GameContext.EditorService != null)
		{
			GameContext.EditorService.Tools.WaterHeight = tutorialEvent.WaterHeight;
			GameContext.EditorService.Tools.HeightFillRaises = tutorialEvent.HeightFillRaises;
			ApplyPasteSettings(tutorialEvent);
		}

		hud?.UpdateHeightFillRaisesExternal(tutorialEvent.HeightFillRaises);

		if (!string.IsNullOrEmpty(tutorialEvent.PropTemplate))
		{
			editor.ActivePlaceId = tutorialEvent.PropTemplate;
		}

		if (tutorialEvent.Tool == "PlaceProp" || !string.IsNullOrEmpty(tutorialEvent.PropTemplate))
		{
			hud?.UpdateRotationExternal(tutorialEvent.PropRotation);
			hud?.UpdateScaleExternal(tutorialEvent.PropScale);
		}

		UpdateCursorCameraZoom(editor.EditorBrushRadius);
	}

	private void ApplyPatchEventFields(GameHost editor, MapEditorHUD? hud, TerrainTutorialEvent tutorialEvent)
	{
		if (tutorialEvent.Tool == "FloodFill")
		{
			return;
		}

		editor.EditorBrushRadius = Math.Max(0.5f, tutorialEvent.BrushRadius);
		editor.EditorBrushStrength = Math.Max(0.1f, tutorialEvent.BrushStrength);
		editor.EditorBrushIsSquare = tutorialEvent.Square;
		editor.EditorBlockMode = tutorialEvent.BlockMode;
		editor.EditorBlockLevelHeight = Math.Max(0.5f, tutorialEvent.BlockLevelHeight);
		if (tutorialEvent.Tool == "Height")
		{
			editor.EditorExactHeight = tutorialEvent.ExactHeight;
		}

		hud?.UpdateBrushSizeExternal(editor.EditorBrushRadius);
		hud?.UpdateBrushStrengthExternal(editor.EditorBrushStrength);
		hud?.UpdateBrushShapeExternal(tutorialEvent.Square);
		hud?.UpdateBlockModeExternal(editor.EditorBlockMode);
		hud?.UpdateBlockLevelHeightExternal(editor.EditorBlockLevelHeight);
		if (tutorialEvent.Tool == "Height")
		{
			hud?.UpdateExactHeightExternal(editor.EditorExactHeight);
		}

		if (tutorialEvent.Tool == "HeightFill")
		{
			if (GameContext.EditorService != null)
			{
				GameContext.EditorService.Tools.HeightFillRaises = tutorialEvent.HeightFillRaises;
			}

			hud?.UpdateHeightFillRaisesExternal(tutorialEvent.HeightFillRaises);
		}

		if (tutorialEvent.Tool == "PasteArea")
		{
			ApplyPasteSettings(tutorialEvent);
		}

		if (tutorialEvent.Tool == "FloodFillPathing" && tutorialEvent.PathingMask != 0)
		{
			hud?.SetPathingSelectionExternal(tutorialEvent.PathingMask, tutorialEvent.PathingAdd);
		}

		UpdateCursorCameraZoom(editor.EditorBrushRadius);
	}

	private static void ApplyPasteSettings(TerrainTutorialEvent tutorialEvent)
	{
		if (tutorialEvent.Tool != "PasteArea" || GameContext.EditorService == null)
		{
			return;
		}

		string pasteLayers = tutorialEvent.PasteLayers;
		GameContext.EditorService.Tools.PasteHeights = pasteLayers.Contains("Heights", StringComparison.Ordinal);
		GameContext.EditorService.Tools.PasteTextures = pasteLayers.Contains("Textures", StringComparison.Ordinal);
		GameContext.EditorService.Tools.PasteWater = pasteLayers.Contains("Water", StringComparison.Ordinal);
		GameContext.EditorService.Tools.PasteEntities = pasteLayers.Contains("Entities", StringComparison.Ordinal);
		GameContext.EditorService.Tools.PastePathing = pasteLayers.Contains("Pathing", StringComparison.Ordinal);
		GameContext.EditorService.Tools.PasteRotation = tutorialEvent.PasteRotation;
		GameContext.EditorService.Tools.PasteReflectionMode = Enum.TryParse(tutorialEvent.PasteReflection, true, out Realm.Ecs.Components.Core.PasteReflection reflection)
			? reflection
			: Realm.Ecs.Components.Core.PasteReflection.None;
	}

	private static EditorPaintSurfaceMode ParsePaintChannelMode(string paintChannel)
	{
		return paintChannel switch
		{
			"Ground" => EditorPaintSurfaceMode.GroundOnly,
			"Cliff" => EditorPaintSurfaceMode.CliffOnly,
			"None" => EditorPaintSurfaceMode.None,
			_ => EditorPaintSurfaceMode.GroundAndCliff
		};
	}

	private void EnsureTool(GameHost editor, MapEditorHUD? hud, TerrainTutorialEvent tutorialEvent)
	{
		EditorTool tool = ParseTool(tutorialEvent.Tool);
		if (!string.Equals(_activeTool, tutorialEvent.Tool, StringComparison.Ordinal))
		{
			if (hud != null)
			{
				hud.SelectToolFromHotkey(tool);
			}
			else
			{
				editor.ActiveEditorTool = tool;
			}
		}

		if (tool == EditorTool.PaintTexture || tool == EditorTool.FloodFill)
		{
			if (tutorialEvent.GroundSwatchIndex >= 0)
			{
				hud?.SetGroundSwatchView(tutorialEvent.GroundSwatchIndex);
			}
			else if (tool == EditorTool.PaintTexture)
			{
				hud?.SelectPaintSwatchByIndexView(tutorialEvent.SwatchIndex);
			}

			if (tutorialEvent.CliffSwatchIndex >= 0)
			{
				hud?.SetCliffSwatchView(tutorialEvent.CliffSwatchIndex);
			}
		}
		else if (tool == EditorTool.Height)
		{
			if (tutorialEvent.GroundSwatchIndex >= 0)
			{
				hud?.SetGroundSwatchView(tutorialEvent.GroundSwatchIndex);
			}

			if (tutorialEvent.CliffSwatchIndex >= 0)
			{
				hud?.SetCliffSwatchView(tutorialEvent.CliffSwatchIndex);
			}
		}
		else if (tool == EditorTool.Water)
		{
			int profile = tutorialEvent.WaterProfileIndex >= 0 ? tutorialEvent.WaterProfileIndex : tutorialEvent.SwatchIndex;
			editor.ActiveWaterProfileIndex = (byte)Math.Clamp(profile, 0, 255);
		}
	}

	private static EditorTool ParseTool(string tool)
	{
		return tool switch
		{
			"Raise" => EditorTool.Raise,
			"Lower" => EditorTool.Lower,
			"Height" => EditorTool.Height,
			"Smooth" => EditorTool.Smooth,
			"Plateau" => EditorTool.Plateau,
			"Ramp" => EditorTool.Ramp,
			"Noise" => EditorTool.Noise,
			"PaintTexture" => EditorTool.PaintTexture,
			"FloodFill" => EditorTool.FloodFill,
			"HeightFill" => EditorTool.HeightFill,
			"Water" => EditorTool.Water,
			"PlaceProp" => EditorTool.PlaceProp,
			"PaintPathing" => EditorTool.PaintPathing,
			"FloodFillPathing" => EditorTool.FloodFillPathing,
			"SelectArea" => EditorTool.SelectArea,
			"PasteArea" => EditorTool.PasteArea,
			_ => EditorTool.None
		};
	}

	private static string DescribeShortcut(string tool)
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
			"FloodFill" => "Flood Fill",
			"HeightFill" => "Height Fill",
			"Water" => "0  Water",
			"PlaceProp" => "9  Place Object",
			"PaintPathing" => "F3  Paint Pathing",
			"FloodFillPathing" => "Flood Fill Pathing",
			"SelectArea" => "Select Tool",
			"PasteArea" => "Paste Tool",
			_ => tool
		};
	}

	private void ApplyPatch(TerrainTutorialPatch patch)
	{
		if (_replay == null)
		{
			return;
		}

		int width = _replay.Width;
		int depth = _replay.Depth;
		int vertexStride = width + 1;
		int patchVertexStride = patch.CellWidth + 1;
		if (patch.VertexHeights != null)
		{
			for (int localZ = 0; localZ <= patch.CellDepth; localZ++)
			{
				int globalZ = patch.CellZ + localZ;
				for (int localX = 0; localX <= patch.CellWidth; localX++)
				{
					int globalX = patch.CellX + localX;
					if (globalX < 0 || globalZ < 0 || globalX > width || globalZ > depth)
					{
						continue;
					}

					_heights[globalZ * vertexStride + globalX] = patch.VertexHeights[localZ * patchVertexStride + localX];
				}
			}
		}

		if (patch.GroundMaterials != null)
		{
			CopyVertexMaterials(patch.GroundMaterials, patch, _groundMaterials, vertexStride, patchVertexStride);
		}

		if (patch.CliffMaterials != null)
		{
			CopyVertexMaterials(patch.CliffMaterials, patch, _cliffMaterials, vertexStride, patchVertexStride);
		}

		if (patch.WaterModes != null)
		{
			CopyCells(patch.WaterModes, patch, _waterModes, width, patch.CellWidth);
		}

		if (patch.WaterProfiles != null)
		{
			CopyCells(patch.WaterProfiles, patch, _waterProfiles, width, patch.CellWidth);
		}

		if (patch.WaterSurfaceHeights != null)
		{
			CopyCells(patch.WaterSurfaceHeights, patch, _waterSurfaces, width, patch.CellWidth);
		}

		if (patch.PathingCodes != null)
		{
			CopyCells(patch.PathingCodes, patch, _pathingCodes, width, patch.CellWidth);
		}

		PushTerrainState(patch);
	}

	private static void CopyVertexMaterials(int[] source, TerrainTutorialPatch patch, int[] destination, int vertexStride, int patchVertexStride)
	{
		for (int localZ = 0; localZ <= patch.CellDepth; localZ++)
		{
			int globalZ = patch.CellZ + localZ;
			for (int localX = 0; localX <= patch.CellWidth; localX++)
			{
				int globalX = patch.CellX + localX;
				int destinationIndex = globalZ * vertexStride + globalX;
				if (globalX < 0 || globalZ < 0 || destinationIndex < 0 || destinationIndex >= destination.Length)
				{
					continue;
				}

				destination[destinationIndex] = source[localZ * patchVertexStride + localX];
			}
		}
	}

	private static void CopyCells<T>(T[] source, TerrainTutorialPatch patch, T[] destination, int mapWidth, int patchWidth)
	{
		for (int localZ = 0; localZ < patch.CellDepth; localZ++)
		{
			int globalZ = patch.CellZ + localZ;
			for (int localX = 0; localX < patch.CellWidth; localX++)
			{
				int globalX = patch.CellX + localX;
				int destinationIndex = globalZ * mapWidth + globalX;
				if (globalX < 0 || globalZ < 0 || destinationIndex < 0 || destinationIndex >= destination.Length)
				{
					continue;
				}

				destination[destinationIndex] = source[localZ * patchWidth + localX];
			}
		}
	}

	private void PushTerrainState(TerrainTutorialPatch patch)
	{
		if (_replay == null)
		{
			return;
		}

		RuntimeTerrain? terrain = GameContext.Host?.GroundTerrain;
		if (terrain?.Cells == null || terrain.SplatMap == null || terrain.CliffSplatMap == null || terrain.PathingCodes == null)
		{
			return;
		}

		int width = _replay.Width;
		int depth = _replay.Depth;
		int vertexStride = width + 1;
		int dirtyMinX = Math.Max(0, patch.CellX - 1);
		int dirtyMinZ = Math.Max(0, patch.CellZ - 1);
		int dirtyMaxX = Math.Min(width - 1, patch.CellX + patch.CellWidth);
		int dirtyMaxZ = Math.Min(depth - 1, patch.CellZ + patch.CellDepth);
		bool waterChanged = patch.WaterModes != null || patch.WaterProfiles != null || patch.WaterSurfaceHeights != null;

		for (int z = dirtyMinZ; z <= dirtyMaxZ; z++)
		{
			for (int x = dirtyMinX; x <= dirtyMaxX; x++)
			{
				int vertexIndex = z * vertexStride + x;
				float nw = _heights[vertexIndex];
				float ne = _heights[vertexIndex + 1];
				float se = _heights[vertexIndex + vertexStride + 1];
				float sw = _heights[vertexIndex + vertexStride];
				var cell = new TerrainCell(nw, ne, se, sw);
				int cellIndex = z * width + x;
				float centerHeight = (nw + ne + se + sw) * 0.25f;
				int macroTier = Math.Clamp((int)MathF.Round(centerHeight / TerrainCell.TIER_HEIGHT), TerrainCell.MIN_MACRO_TIER, TerrainCell.MAX_MACRO_TIER);
				_absoluteWaterSurfaces[cellIndex] = _waterSurfaces[cellIndex] + macroTier * TerrainCell.TIER_HEIGHT;
				byte waterMode = _waterModes[cellIndex];
				if (waterMode > 0)
				{
					float waterHeightAboveTier = _absoluteWaterSurfaces[cellIndex] - cell.MacroTier * TerrainCell.TIER_HEIGHT;
					cell.WaterMode = (WaterType)waterMode;
					cell.WaterProfileIndex = _waterProfiles[cellIndex];
					cell.WaterHeight = waterHeightAboveTier;
				}

				terrain.Cells[x, z] = cell;
			}
		}

		if (patch.GroundMaterials != null || patch.CliffMaterials != null)
		{
			int swatchCount = GameContext.EditorService.Swatches.DisplayNames.Count;
			for (int localZ = 0; localZ <= patch.CellDepth; localZ++)
			{
				int globalZ = patch.CellZ + localZ;
				if (globalZ < 0 || globalZ > depth)
				{
					continue;
				}

				for (int localX = 0; localX <= patch.CellWidth; localX++)
				{
					int globalX = patch.CellX + localX;
					if (globalX < 0 || globalX > width)
					{
						continue;
					}

					int nodeIndex = globalZ * vertexStride + globalX;
					if (patch.GroundMaterials != null)
					{
						terrain.SplatMap[globalX, globalZ] = TerrainSplatWeights.CreateSolid(ClampMaterialIndex(_groundMaterials[nodeIndex], swatchCount));
					}

					if (patch.CliffMaterials != null)
					{
						terrain.CliffSplatMap[globalX, globalZ] = TerrainSplatWeights.CreateSolid(ClampMaterialIndex(_cliffMaterials[nodeIndex], swatchCount));
					}
				}
			}

			GameContext.EditorService.Surface.AttachSplatMaps(terrain.SplatMap, terrain.CliffSplatMap);
		}

		if (patch.PathingCodes != null)
		{
			int[,] runtimePathing = terrain.PathingCodes;
			for (int z = 0; z < depth; z++)
			{
				for (int x = 0; x < width; x++)
				{
					runtimePathing[x, z] = _pathingCodes[z * width + x];
				}
			}

			terrain.PathingCodes = runtimePathing;
		}

		var dirtyRegion = new Rect2I(dirtyMinX, dirtyMinZ, dirtyMaxX - dirtyMinX + 1, dirtyMaxZ - dirtyMinZ + 1);
		terrain.UpdateMeshAndPhysics(false, false, dirtyRegion, waterChanged);
		if (patch.PathingCodes != null || waterChanged)
		{
			terrain.UpdatePathingTexture();
			GameContext.Host?.UpdatePathingOverlay();
		}
	}

	private static int ClampMaterialIndex(int materialIndex, int swatchCount)
	{
		if (swatchCount <= 0)
		{
			return 0;
		}

		return Math.Clamp(materialIndex, 0, swatchCount - 1);
	}

	private void SaveMap()
	{
		string terrainPath = Path.Combine(_startMap, "terrain.json");
		GameContext.Host?.SaveMapToFile(terrainPath, performReload: false);
	}

	private bool WriteReport(Exception? exception)
	{
		try
		{
			if (string.IsNullOrWhiteSpace(_outputDirectory))
			{
				return false;
			}

			Directory.CreateDirectory(_outputDirectory);
			int totalEvents = _replay?.Events.Count ?? 0;
			string error = exception != null
				? exception.Message
				: !_cameraFramed
					? "The editor camera was not framed."
					: _appliedEvents != totalEvents
						? $"Only {_appliedEvents} of {totalEvents} replay events were applied."
						: string.Empty;
			bool passed = string.IsNullOrEmpty(error);
			double lastEventTime = _replay != null && _replay.Events.Count > 0 ? _replay.Events[_replay.Events.Count - 1].Time : 0.0;
			var lines = new List<string>
			{
				$"start_map={_startMap}",
				$"replay={_replayPath}",
				$"events_total={totalEvents}",
				$"events_applied={_appliedEvents}",
				$"props_placed={_placedProps}",
				$"apm={(_replay?.Apm ?? 0)}",
				$"playback_speed={_playbackSpeed.ToString(CultureInfo.InvariantCulture)}",
				$"camera framed={_cameraFramed}",
				$"playback_real_seconds={_playbackStopwatch.Elapsed.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture)}",
				$"authored_last_event_seconds={lastEventTime.ToString("0.###", CultureInfo.InvariantCulture)}",
				$"measured_pointer_glide_seconds={_measuredPointerGlideSeconds.ToString("0.###", CultureInfo.InvariantCulture)}",
				$"measured_camera_pan_seconds={_measuredCameraPanSeconds.ToString("0.###", CultureInfo.InvariantCulture)}",
				$"measured_camera_zoom_wait_seconds={_measuredCameraZoomSeconds.ToString("0.###", CultureInfo.InvariantCulture)}",
				$"measured_camera_rotation_seconds={_measuredCameraRotationSeconds.ToString("0.###", CultureInfo.InvariantCulture)}",
				$"applied_camera_rotations={_appliedCameraRotations}",
				$"applied_ux_adjustments={_appliedUxAdjustments}",
				$"applied_hotkey_adjustments={_appliedHotkeyAdjustments}",
				$"applied_module_switches={_appliedModuleSwitches}",
				$"applied_patch_events={_appliedPatchEvents}",
				$"applied_prop_events={_appliedPropEvents}",
				$"applied_water_events={_appliedWaterEvents}",
				$"planned_estimated_video_seconds={(_replay?.EstimatedVideoSeconds ?? 0.0).ToString("0.###", CultureInfo.InvariantCulture)}",
				$"planned_estimated_schedule_seconds={(_replay?.EstimatedScheduleSeconds ?? 0.0).ToString("0.###", CultureInfo.InvariantCulture)}",
				$"planned_estimated_cursor_glide_seconds={(_replay?.EstimatedCursorGlideSeconds ?? 0.0).ToString("0.###", CultureInfo.InvariantCulture)}",
				$"planned_estimated_ux_pointer_seconds={(_replay?.EstimatedUxPointerSeconds ?? 0.0).ToString("0.###", CultureInfo.InvariantCulture)}",
				$"planned_estimated_camera_pan_seconds={(_replay?.EstimatedCameraPanSeconds ?? 0.0).ToString("0.###", CultureInfo.InvariantCulture)}",
				$"planned_estimated_camera_zoom_seconds={(_replay?.EstimatedCameraZoomSeconds ?? 0.0).ToString("0.###", CultureInfo.InvariantCulture)}",
				$"planned_estimated_camera_rotation_seconds={(_replay?.EstimatedCameraRotationSeconds ?? 0.0).ToString("0.###", CultureInfo.InvariantCulture)}",
				$"planned_ux_adjustments={(_replay?.PlannedUxAdjustmentCount ?? 0)}",
				$"planned_hotkey_adjustments={(_replay?.PlannedHotkeyAdjustmentCount ?? 0)}",
				passed ? "result=PASS" : $"result=FAIL error={error}"
			};
			File.WriteAllLines(Path.Combine(_outputDirectory, "tutorial_report.txt"), lines);
			return passed;
		}
		catch (Exception)
		{
			return false;
		}
	}
}
