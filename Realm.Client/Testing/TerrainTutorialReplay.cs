using System;
using System.Collections.Generic;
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
	private double _lastEventTime;
	private Vector2 _pointerScreen;
	private Vector2 _pointerStartScreen;
	private int _defaultCliffIndex;
	private bool _playing;
	private bool _cameraFramed;
	private float _postRollSeconds = 2.5f;
	private float _clickPulse;
	private float _labelRemaining;
	private string _labelText = string.Empty;
	private string _activeTool = string.Empty;
	private int _appliedEvents;
	private int _placedProps;
	private bool _dragCursorActive;
	private bool _finished;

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
			Vector2 pointerCenter = GetViewport().GetVisibleRect().Size * 0.5f;
			_pointerScreen = pointerCenter;
			_pointerStartScreen = pointerCenter;
			_lastEventTime = 0.0;
			_playing = true;
			while (!_finished)
			{
				await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
			}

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
			_playbackSpeed = Math.Clamp(parsedSpeed, 0.25, 20.0);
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
		_virtualPointer.Position = acceptCenter;
		if (_overlay != null)
		{
			_overlay.PointerPosition = acceptCenter;
			_overlay.QueueRedraw();
		}

		await ToSignal(GetTree().CreateTimer(0.75), SceneTreeTimer.SignalName.Timeout);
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

		_defaultCliffIndex = start.Textures.Count > 1 ? 1 : 0;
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
			GameContext.EditorService.Tools.PaintTextureIndex = 0;
			GameContext.EditorService.Tools.CliffPaintTextureIndex = _defaultCliffIndex;
			GameContext.EditorService.Tools.WaterHeight = 0.9f;
		}

		hud?.SetPaintSurfaceModeExternal(EditorPaintSurfaceMode.GroundAndCliff);
		hud?.UpdateBrushSizeExternal(2f);
		hud?.UpdateBrushStrengthExternal(0.5f);
		hud?.UpdateBrushShapeExternal(true);
		hud?.UpdateBlockModeExternal(false);
		hud?.UpdateBlockLevelHeightExternal(2f);
		hud?.UpdateExactHeightExternal(0f);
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
		float height = Math.Max(40f, mapSpan * 0.85f);
		camera.MaxZoom = Math.Max(camera.MaxZoom, height);
		camera.TargetHeight = height;
		camera.CurrentHeight = height;
		Vector3 cameraPosition = camera.Position;
		cameraPosition.Y = height;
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
		_virtualPointer.Position = center;
		_overlay.PointerPosition = center;
		layer.AddChild(_overlay);
		_overlay.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
	}

	public override void _Process(double delta)
	{
		if (!_playing || _replay == null)
		{
			return;
		}

		float deltaSeconds = (float)(delta * _playbackSpeed);
		_elapsed += delta * _playbackSpeed;
		if (_eventIndex < _replay.Events.Count)
		{
			TerrainTutorialEvent nextEvent = _replay.Events[_eventIndex];
			Vector2 targetScreen = ResolveEventTargetScreen(nextEvent);
			double interval = nextEvent.Time - _lastEventTime;
			float t = interval > 0.0001 ? (float)Math.Clamp((_elapsed - _lastEventTime) / interval, 0.0, 1.0) : 1f;
			t = t * t * (3f - 2f * t);
			_pointerScreen = _pointerStartScreen.Lerp(targetScreen, t);
			UpdatePointerScreen(_pointerScreen);

			bool dragCursorAppliedThisFrame = false;
			while (_eventIndex < _replay.Events.Count && _elapsed >= _replay.Events[_eventIndex].Time)
			{
				TerrainTutorialEvent currentEvent = _replay.Events[_eventIndex];
				_pointerScreen = ResolveEventTargetScreen(currentEvent);
				UpdatePointerScreen(_pointerScreen);
				_pointerStartScreen = _pointerScreen;
				_lastEventTime = currentEvent.Time;
				ApplyEvent(currentEvent);
				_eventIndex++;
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
			}

			if (_dragCursorActive && !dragCursorAppliedThisFrame)
			{
				GameContext.Host?.ShowEditorPaintCursorAtScreenPosition(_pointerScreen);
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

		_clickPulse = Math.Max(0f, _clickPulse - deltaSeconds * 2.5f);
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
		       && tutorialEvent.Tool == "Height"
		       && !string.IsNullOrEmpty(tutorialEvent.DragPhase);
	}

	private Vector2 ResolveEventTargetScreen(TerrainTutorialEvent tutorialEvent)
	{
		if (tutorialEvent.Kind == "tool_adjust")
		{
			if (tutorialEvent.AdjustmentRoute == "ux")
			{
				return ResolveUxControlCenter(tutorialEvent.UxControlName);
			}

			return _pointerStartScreen;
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

		if (tutorialEvent.Kind == "tool_adjust")
		{
			ApplyToolAdjustment(editor, hud, tutorialEvent);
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

			_clickPulse = 1f;
		}
		else
		{
			ApplyPatchEventFields(editor, hud, tutorialEvent);
			if (tutorialEvent.Patch != null)
			{
				ApplyPatch(tutorialEvent.Patch);
			}

			if (string.Equals(tutorialEvent.DragPhase, "drag", StringComparison.Ordinal))
			{
				_clickPulse = Math.Max(_clickPulse, 0.35f);
			}
			else if (string.Equals(tutorialEvent.DragPhase, "end", StringComparison.Ordinal))
			{
				_clickPulse = 0f;
			}
			else
			{
				_clickPulse = 1f;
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
			_clickPulse = 1f;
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
		}

		if (!string.IsNullOrEmpty(tutorialEvent.PropTemplate))
		{
			editor.ActivePlaceId = tutorialEvent.PropTemplate;
		}

		if (tutorialEvent.Tool == "PlaceProp" || !string.IsNullOrEmpty(tutorialEvent.PropTemplate))
		{
			hud?.UpdateRotationExternal(tutorialEvent.PropRotation);
			hud?.UpdateScaleExternal(tutorialEvent.PropScale);
		}
	}

	private void ApplyPatchEventFields(GameHost editor, MapEditorHUD? hud, TerrainTutorialEvent tutorialEvent)
	{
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
	}

	private static EditorPaintSurfaceMode ParsePaintChannelMode(string paintChannel)
	{
		return paintChannel switch
		{
			"Ground" => EditorPaintSurfaceMode.GroundOnly,
			"Cliff" => EditorPaintSurfaceMode.CliffOnly,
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

		if (tool == EditorTool.PaintTexture)
		{
			if (tutorialEvent.GroundSwatchIndex >= 0)
			{
				hud?.SetGroundSwatchView(tutorialEvent.GroundSwatchIndex);
			}
			else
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
			"Water" => EditorTool.Water,
			"PlaceProp" => EditorTool.PlaceProp,
			"PaintPathing" => EditorTool.PaintPathing,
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
			"Water" => "0  Water",
			"PlaceProp" => "9  Place Object",
			"PaintPathing" => "7  Paint Pathing",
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
