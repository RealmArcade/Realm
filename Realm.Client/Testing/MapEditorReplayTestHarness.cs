using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Godot;
using Realm.Client.Core;
using Realm.Client.Services;
using Realm.Client.UI;
using Realm.Ecs.Components.Terrain;
using Realm.MapGeneration;

namespace Realm.Client.Testing;

using ReplayDocument = Realm.MapGeneration.TerrainTutorialReplay;

[GlobalClass]
public partial class MapEditorReplayTestHarness : Node
{
	private class VirtualPointerSource : IEditorPointerSource
	{
		public Vector2 Position { get; set; }

		public Vector2 GetPosition() => Position;
	}

	private readonly VirtualPointerSource _pointer = new();
	private string _category = "probe";
	private string _sourceMap = string.Empty;
	private string _outputDirectory = string.Empty;
	private string _workMap = string.Empty;
	private readonly List<TerrainTutorialInputEvent> _expectedEvents = new();
	private readonly List<double> _expectedEventRealTimes = new();
	private readonly List<string> _reportLines = new();
	private bool _failed;
	private double _recordingStartSeconds;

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
			Directory.CreateDirectory(_outputDirectory);
			PrepareWorkMap();
			await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
			await StartEditorAsync();
			EditorPointer.SetSource(_pointer);
			GameContext.MapEditorReplayService.StopRecording(false);
			FrameCamera();
			await ToSignal(GetTree().CreateTimer(0.75), SceneTreeTimer.SignalName.Timeout);
			await RunCategoryAsync();
			exitCode = _failed ? 1 : 0;
		}
		catch (Exception exception)
		{
			_failed = true;
			Report($"EXCEPTION {exception}");
			GameLog.LogError($"[MAP_EDITOR_REPLAY_TEST] {exception}");
		}
		finally
		{
			EditorPointer.Reset();
			WriteReport(exitCode);
			GetTree().Quit(exitCode);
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
				case "--category":
					_category = value;
					break;
				case "--map":
					_sourceMap = value;
					break;
				case "--output":
					_outputDirectory = value;
					break;
			}
		}
	}

	private void PrepareWorkMap()
	{
		if (string.IsNullOrWhiteSpace(_sourceMap) || !Directory.Exists(_sourceMap))
		{
			throw new InvalidOperationException($"Source map '{_sourceMap}' does not exist.");
		}

		_workMap = Path.Combine(_outputDirectory, "work-map");
		CopyDirectory(_sourceMap, _workMap);
	}

	private static void CopyDirectory(string sourceDirectory, string destinationDirectory)
	{
		if (Directory.Exists(destinationDirectory))
		{
			Directory.Delete(destinationDirectory, recursive: true);
		}

		Directory.CreateDirectory(destinationDirectory);
		foreach (string file in Directory.EnumerateFiles(sourceDirectory))
		{
			File.Copy(file, Path.Combine(destinationDirectory, Path.GetFileName(file)), overwrite: true);
		}

		foreach (string child in Directory.EnumerateDirectories(sourceDirectory))
		{
			string name = Path.GetFileName(child);
			if (name is ".git" or ".godot" or "obj" || name.StartsWith(".build-", StringComparison.OrdinalIgnoreCase))
			{
				continue;
			}

			CopyDirectory(child, Path.Combine(destinationDirectory, name));
		}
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
		if (!hud.LoadMapFolder(_workMap))
		{
			throw new InvalidOperationException($"The editor could not load the map at '{_workMap}'.");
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
			throw new InvalidOperationException("Agreement accept button not found.");
		}

		await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
		acceptButton.EmitSignal(BaseButton.SignalName.Pressed);
		for (int attempt = 0; attempt < 60 && GodotObject.IsInstanceValid(overlay) && overlay.IsInsideTree(); attempt++)
		{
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

	private void FrameCamera()
	{
		RuntimeTerrain? terrain = GameContext.Host?.GroundTerrain;
		CameraControl? camera = GameContext.Host?.MainCamera;
		if (terrain == null || camera == null)
		{
			throw new InvalidOperationException("Editor camera or terrain missing.");
		}

		float mapSpan = Math.Max(terrain.Width, terrain.Depth) * terrain.QuadSize;
		float height = Math.Max(40f, mapSpan * 0.85f);
		camera.MaxZoom = Math.Max(camera.MaxZoom, height);
		camera.TargetHeight = height;
		camera.CurrentHeight = height;
		Vector3 cameraPosition = camera.Position;
		cameraPosition.Y = height;
		camera.Position = cameraPosition;
		camera.FocusOnPosition(Vector3.Zero);
	}

	private async Task RunCategoryAsync()
	{
		if (_category == "probe")
		{
			await RunProbeAsync();
			return;
		}

		if (_category == "raise")
		{
			await RunRaiseAsync();
			return;
		}

		throw new InvalidOperationException($"Unknown category '{_category}'.");
	}

	private async Task RunProbeAsync()
	{
		Camera3D? camera = GameContext.Host?.GetViewport().GetCamera3D();
		if (camera == null)
		{
			throw new InvalidOperationException("No camera.");
		}

		Vector2 center = GetViewport().GetVisibleRect().Size * 0.5f;
		Vector2 worldZero = camera.UnprojectPosition(Vector3.Zero);
		Report($"visible_rect={GetViewport().GetVisibleRect().Size}");
		Report($"window_size={DisplayServer.WindowGetSize()} window_node_size={GetWindow().Size}");
		Report($"screen_size={DisplayServer.ScreenGetSize()}");
		Report($"content_scale_factor={GetWindow().ContentScaleFactor}");
		Report($"final_transform={GetViewport().GetFinalTransform()}");
		Report($"screen_transform={GetWindow().GetScreenTransform()}");
		Report($"world_zero_screen={worldZero}");
		Report($"center={center}");
		Control? hoveredBefore = GetViewport().GuiGetHoveredControl();
		Report($"hovered_before={hoveredBefore?.Name} path={(hoveredBefore != null ? hoveredBefore.GetPath() : "")}");
		Report($"mouse_over_ui_center={GameContext.MapEditorHud?.IsMouseOverUI(center)}");
		Report($"mouse_over_ui_world_zero={GameContext.MapEditorHud?.IsMouseOverUI(worldZero)}");
		Report($"pointer_before={EditorPointer.Position}");
		Report($"viewport_mouse_before={GetViewport().GetMousePosition()}");
		await InjectMouseMotionAsync(worldZero, (MouseButtonMask)0);
		await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
		Control? hoveredAfter = GetViewport().GuiGetHoveredControl();
		Report($"hovered_after={hoveredAfter?.Name} path={(hoveredAfter != null ? hoveredAfter.GetPath() : "")}");
		Report($"pointer_after={EditorPointer.Position}");
		Report($"viewport_mouse_after={GetViewport().GetMousePosition()}");
		Report($"mouse_over_ui_after={GameContext.MapEditorHud?.IsMouseOverUI(center)}");
		Input.WarpMouse(ToInputCoordinate(worldZero));
		await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
		Report($"warped_viewport_mouse={GetViewport().GetMousePosition()}");
		await InjectMouseButtonAsync(worldZero, MouseButton.Left, true, MouseButtonMask.Left);
		Report($"left_down_input_state={Input.IsMouseButtonPressed(MouseButton.Left)}");
		await InjectMouseButtonAsync(worldZero, MouseButton.Left, false, 0);
		Report($"left_up_input_state={Input.IsMouseButtonPressed(MouseButton.Left)}");
	}

	private async Task RunRaiseAsync()
	{
		MapEditorHUD hud = GameContext.MapEditorHud!;
		GameHost host = GameContext.Host!;
		hud.SelectToolFromHotkey(EditorTool.Raise);
		host.EditorBrushRadius = 4f;
		host.EditorBrushStrength = 2f;
		await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

		RuntimeTerrain terrain = host.GroundTerrain!;
		Vector2 center = GetViewport().GetVisibleRect().Size * 0.5f;
		Vector2 worldZeroScreen = GetScreenPosition(Vector3.Zero);
		Report($"raise_world_zero_screen={worldZeroScreen}");
		if (hud.IsMouseOverUI(worldZeroScreen))
		{
			throw new InvalidOperationException("World origin is over UI.");
		}

		float beforeHeight = SampleHeight(terrain, 0, 0);
		StartRecordingForScenario();
		await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
		await InjectKeyPressAsync(Key.Key1);
		await InjectMouseMotionAsync(worldZeroScreen, (MouseButtonMask)0);
		await InjectMouseButtonAsync(worldZeroScreen, MouseButton.Left, true, MouseButtonMask.Left);
		await WaitPhysicsFramesAsync(3);
		for (int i = 1; i <= 4; i++)
		{
			Vector2 moved = worldZeroScreen + new Vector2(i * 8f, 0f);
			await InjectMouseMotionAsync(moved, MouseButtonMask.Left);
			await WaitPhysicsFramesAsync(1);
		}

		await InjectMouseButtonAsync(worldZeroScreen + new Vector2(32f, 0f), MouseButton.Left, false, 0);
		await WaitPhysicsFramesAsync(2);

		float afterHeight = SampleHeight(terrain, 0, 0);
		Report($"raise_height_before={beforeHeight}");
		Report($"raise_height_after={afterHeight}");
		Report($"raise_active_tool={host.ActiveEditorTool}");
		if (Math.Abs(afterHeight - beforeHeight) < 0.0001f)
		{
			Fail("Raise tool did not change terrain height.");
		}

		await FinishRecordingAndVerifyAsync("raise");
	}

	private static float SampleHeight(RuntimeTerrain terrain, int x, int z)
	{
		Vector3 world = new(x * terrain.QuadSize, 0f, z * terrain.QuadSize);
		terrain.TrySampleHeight(world.X, world.Z, out float height);
		return height;
	}

	private void StartRecordingForScenario()
	{
		_expectedEvents.Clear();
		_expectedEventRealTimes.Clear();
		string editingDirectory = GameContext.EditorService._editingDirectory;
		if (!GameContext.MapEditorReplayService.StartRecording(editingDirectory))
		{
			throw new InvalidOperationException("Could not start editor replay recording.");
		}

		_recordingStartSeconds = Time.GetTicksMsec() / 1000.0;
	}

	private async Task FinishRecordingAndVerifyAsync(string scenarioName)
	{
		string replayPath = GameContext.MapEditorReplayService.CurrentReplayPath;
		GameContext.MapEditorReplayService.StopRecording();
		if (!File.Exists(replayPath))
		{
			Fail($"{scenarioName}: replay file '{replayPath}' was not saved.");
			return;
		}

		string replayCopy = Path.Combine(_outputDirectory, $"{scenarioName}.replay.json");
		File.Copy(replayPath, replayCopy, overwrite: true);
		ReplayDocument replay = TerrainTutorialReplayStore.Load(replayCopy);
		Report($"{scenarioName}: replay_kind={replay.ReplayKind} events={replay.Events.Count} expected={_expectedEvents.Count} map={replay.Width}x{replay.Depth} quad={replay.QuadSize} start_map={replay.StartMapFolder}");
		if (replay.ReplayKind != "map_editor")
		{
			Fail($"{scenarioName}: wrong replay kind '{replay.ReplayKind}'.");
		}

		if (string.IsNullOrEmpty(replay.StartMapFolder) || !Directory.Exists(GameContext.ReplayStorageService.ResolveSnapshotDirectory(replayPath, replay.StartMapFolder)))
		{
			Fail($"{scenarioName}: replay start map snapshot is missing.");
		}

		if (replay.Camera == null)
		{
			Fail($"{scenarioName}: replay camera state is missing.");
		}

		if (replay.EditorState == null)
		{
			Fail($"{scenarioName}: replay editor state is missing.");
		}

		if (replay.Events.Count != _expectedEvents.Count)
		{
			Fail($"{scenarioName}: recorded {replay.Events.Count} events, expected {_expectedEvents.Count}.");
		}

		int mismatchCount = 0;
		double? previousTime = null;
		int count = Math.Min(replay.Events.Count, _expectedEvents.Count);
		for (int i = 0; i < count; i++)
		{
			TerrainTutorialEvent actualEvent = replay.Events[i];
			TerrainTutorialInputEvent expected = _expectedEvents[i];
			TerrainTutorialInputEvent? actual = actualEvent.Input;
			if (actual == null || actualEvent.Kind != "input")
			{
				Report($"{scenarioName}: event[{i}] missing input payload (kind={actualEvent.Kind}).");
				mismatchCount++;
				continue;
			}

			string? mismatch = CompareInput(actual, expected);
			if (mismatch != null)
			{
				if (mismatchCount < 12)
				{
					Report($"{scenarioName}: event[{i}] mismatch {mismatch}");
				}

				mismatchCount++;
			}

			if (previousTime.HasValue && actualEvent.Time < previousTime.Value - 0.0001)
			{
				Report($"{scenarioName}: event[{i}] time went backwards ({previousTime.Value:F4} -> {actualEvent.Time:F4}).");
				mismatchCount++;
			}

			previousTime = actualEvent.Time;
		}

		if (mismatchCount > 0)
		{
			Fail($"{scenarioName}: {mismatchCount} replay event mismatches.");
		}
		else
		{
			Pass($"{scenarioName}: replay events match simulated input.");
		}

		GameContext.ReplayStorageService.DeleteReplay(replayPath);
	}

	private static string? CompareInput(TerrainTutorialInputEvent actual, TerrainTutorialInputEvent expected)
	{
		List<string> mismatches = new();
		Check(actual.Kind, expected.Kind, nameof(actual.Kind), mismatches);
		CheckFloat(actual.PositionX, expected.PositionX, nameof(actual.PositionX), mismatches);
		CheckFloat(actual.PositionY, expected.PositionY, nameof(actual.PositionY), mismatches);
		CheckFloat(actual.GlobalPositionX, expected.GlobalPositionX, nameof(actual.GlobalPositionX), mismatches);
		CheckFloat(actual.GlobalPositionY, expected.GlobalPositionY, nameof(actual.GlobalPositionY), mismatches);
		CheckFloat(actual.RelativeX, expected.RelativeX, nameof(actual.RelativeX), mismatches);
		CheckFloat(actual.RelativeY, expected.RelativeY, nameof(actual.RelativeY), mismatches);
		Check(actual.ButtonIndex, expected.ButtonIndex, nameof(actual.ButtonIndex), mismatches);
		Check(actual.ButtonMask, expected.ButtonMask, nameof(actual.ButtonMask), mismatches);
		Check(actual.Pressed, expected.Pressed, nameof(actual.Pressed), mismatches);
		Check(actual.Canceled, expected.Canceled, nameof(actual.Canceled), mismatches);
		Check(actual.DoubleClick, expected.DoubleClick, nameof(actual.DoubleClick), mismatches);
		CheckFloat(actual.Factor, expected.Factor, nameof(actual.Factor), mismatches);
		CheckFloat(actual.Pressure, expected.Pressure, nameof(actual.Pressure), mismatches);
		Check(actual.Keycode, expected.Keycode, nameof(actual.Keycode), mismatches);
		Check(actual.PhysicalKeycode, expected.PhysicalKeycode, nameof(actual.PhysicalKeycode), mismatches);
		Check(actual.KeyLabel, expected.KeyLabel, nameof(actual.KeyLabel), mismatches);
		Check(actual.Unicode, expected.Unicode, nameof(actual.Unicode), mismatches);
		Check(actual.Echo, expected.Echo, nameof(actual.Echo), mismatches);
		Check(actual.ShiftPressed, expected.ShiftPressed, nameof(actual.ShiftPressed), mismatches);
		Check(actual.CtrlPressed, expected.CtrlPressed, nameof(actual.CtrlPressed), mismatches);
		Check(actual.AltPressed, expected.AltPressed, nameof(actual.AltPressed), mismatches);
		Check(actual.MetaPressed, expected.MetaPressed, nameof(actual.MetaPressed), mismatches);
		return mismatches.Count == 0 ? null : string.Join(",", mismatches);
	}

	private static void Check<T>(T actual, T expected, string name, List<string> mismatches)
	{
		if (!EqualityComparer<T>.Default.Equals(actual, expected))
		{
			mismatches.Add($"{name}:{actual}!={expected}");
		}
	}

	private static void CheckFloat(float actual, float expected, string name, List<string> mismatches)
	{
		if (Math.Abs(actual - expected) > 0.001f)
		{
			mismatches.Add($"{name}:{actual}!={expected}");
		}
	}

	private TerrainTutorialInputEvent SerializeExpected(InputEvent @event)
	{
		switch (@event)
		{
			case InputEventMouseMotion mouseMotion:
				return new TerrainTutorialInputEvent
				{
					Kind = "mouse_motion",
					PositionX = mouseMotion.Position.X,
					PositionY = mouseMotion.Position.Y,
					GlobalPositionX = mouseMotion.GlobalPosition.X,
					GlobalPositionY = mouseMotion.GlobalPosition.Y,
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
					PositionX = mouseButton.Position.X,
					PositionY = mouseButton.Position.Y,
					GlobalPositionX = mouseButton.GlobalPosition.X,
					GlobalPositionY = mouseButton.GlobalPosition.Y,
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
				throw new InvalidOperationException("Unsupported input event.");
		}
	}

	private void Inject(InputEvent @event, TerrainTutorialInputEvent? expectedOverride = null)
	{
		_expectedEvents.Add(expectedOverride ?? SerializeExpected(@event));
		_expectedEventRealTimes.Add(Time.GetTicksMsec() / 1000.0);
		Input.ParseInputEvent(@event);
	}

	private async Task InjectMouseMotionAsync(Vector2 position, MouseButtonMask buttonMask)
	{
		Vector2 previous = _pointer.Position;
		Vector2 relative = position - previous;
		_pointer.Position = position;
		InputEventMouseMotion motionEvent = new()
		{
			Position = ToInputCoordinate(position),
			GlobalPosition = ToInputCoordinate(position),
			Relative = ToInputCoordinate(relative),
			ButtonMask = buttonMask,
			Pressure = buttonMask == 0 ? 0f : 1f
		};
		TerrainTutorialInputEvent expected = new()
		{
			Kind = "mouse_motion",
			PositionX = position.X,
			PositionY = position.Y,
			GlobalPositionX = position.X,
			GlobalPositionY = position.Y,
			RelativeX = relative.X,
			RelativeY = relative.Y,
			ButtonMask = (int)buttonMask,
			Pressure = motionEvent.Pressure
		};
		Inject(motionEvent, expected);
		await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
	}

	private async Task InjectMouseButtonAsync(Vector2 position, MouseButton button, bool pressed, MouseButtonMask buttonMask)
	{
		_pointer.Position = position;
		InputEventMouseButton buttonEvent = new()
		{
			Position = ToInputCoordinate(position),
			GlobalPosition = ToInputCoordinate(position),
			ButtonIndex = button,
			ButtonMask = buttonMask,
			Pressed = pressed,
			Factor = 1f
		};
		TerrainTutorialInputEvent expected = new()
		{
			Kind = "mouse_button",
			PositionX = position.X,
			PositionY = position.Y,
			GlobalPositionX = position.X,
			GlobalPositionY = position.Y,
			ButtonIndex = (int)button,
			ButtonMask = (int)buttonMask,
			Pressed = pressed,
			Factor = 1f
		};
		Inject(buttonEvent, expected);
		await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
	}

	private Vector2 ToInputCoordinate(Vector2 viewportPosition)
	{
		Transform2D finalTransform = GetViewport().GetFinalTransform();
		return finalTransform * viewportPosition;
	}

	private Vector2 GetScreenPosition(Vector3 worldPosition)
	{
		Camera3D? camera = GameContext.Host?.GetViewport().GetCamera3D();
		if (camera == null)
		{
			throw new InvalidOperationException("No camera.");
		}

		return camera.UnprojectPosition(worldPosition);
	}

	private async Task InjectKeyPressAsync(Key key)
	{
		Inject(new InputEventKey
		{
			Keycode = key,
			PhysicalKeycode = key,
			Pressed = true
		});
		await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
		Inject(new InputEventKey
		{
			Keycode = key,
			PhysicalKeycode = key,
			Pressed = false
		});
		await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
	}

	private async Task WaitPhysicsFramesAsync(int count)
	{
		for (int i = 0; i < count; i++)
		{
			await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
		}
	}

	private void Report(string line)
	{
		_reportLines.Add(line);
		GameLog.LogToConsole($"[MAP_EDITOR_REPLAY_TEST] {line}");
	}

	private void Pass(string message)
	{
		_reportLines.Add($"PASS {message}");
		GameLog.LogToConsole($"[MAP_EDITOR_REPLAY_TEST] PASS {message}");
	}

	private void Fail(string message)
	{
		_failed = true;
		_reportLines.Add($"FAIL {message}");
		GameLog.LogError($"[MAP_EDITOR_REPLAY_TEST] FAIL {message}");
	}

	private void WriteReport(int exitCode)
	{
		try
		{
			_reportLines.Add($"exit_code={exitCode}");
			File.WriteAllLines(Path.Combine(_outputDirectory, "report.txt"), _reportLines);
		}
		catch (Exception)
		{
		}
	}
}
