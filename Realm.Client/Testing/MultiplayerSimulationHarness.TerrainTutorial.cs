using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Godot;
using Realm.Client.Core;
using Realm.Client.Services;
using Realm.Client.UI;
using Realm.Ecs.Components.Core;
using Realm.Ecs.Components.Terrain;
using Realm.MapGeneration;
using Realm.Shared.Terrain;

namespace Realm.Client.Testing;

/// <summary>
/// Reusable replay engine for the terrain tutorial harness. The per-map files come from
/// "mapgen tutorial-prepare" (blank start map + target terrain, splat, water and prop files). The engine drives the
/// real editor HUD with a virtual pointer: tool changes use the same HUD paths as the hotkeys, tools without a
/// shortcut (swatches, palette dropdowns, water controls) receive a visible pointer glide and click, block-mode
/// height clicks run through the normal editor tool path, and the camera is zoomed in 1.5x with automatic panning
/// near map borders. Nothing in this file is map specific.
/// </summary>
public partial class MultiplayerSimulationHarness
{
	private const string TerrainTutorialLogPrefix = "[TERRAIN_TUTORIAL]";
	private const float TerrainTutorialFramesPerSecond = 60.0f;
	private const float TerrainTutorialCameraZoom = 1.5f;
	private const float TerrainTutorialLabelHoldSeconds = 5.0f;
	private const float TerrainTutorialLabelFadeSeconds = 0.45f;

	private readonly Random _tutorialRandom = new(7331);
	private readonly Dictionary<int, Vector2> _tutorialScreenCache = new();
	private GameHost? _tutorialHost;
	private EditorService? _tutorialEditor;
	private CameraControl? _tutorialCamera;
	private CanvasLayer? _tutorialOverlayLayer;
	private PanelContainer? _tutorialShortcutPanel;
	private Label? _tutorialShortcutLabel;
	private Vector2 _tutorialCursor;
	private DateTime _tutorialLastActionUtc = DateTime.UtcNow;
	private float _tutorialApm = 140f;
	private float _tutorialPlaybackSpeed = 1f;
	private int _tutorialActionCount;
	private int _tutorialGroupCount;
	private int _tutorialVertexEdits;
	private int _tutorialWidth;
	private int _tutorialDepth;
	private Vector3 _tutorialCameraFocus;
	private Vector3 _tutorialTerrainReturnWorld;
	private EditorTool? _tutorialLabelTool;
	private float _tutorialLabelHoldRemaining;
	private float _tutorialLabelAlpha = 1f;
	private bool _tutorialLabelVisible;
	private int _tutorialCameraPans;
	private int _tutorialUiClicks;
	private int _tutorialBlockClicks;
	private int _tutorialFineTuneBlocks;
	private int _tutorialTextureBlocks;
	private int _tutorialWaterFillClicks;
	private int _tutorialCircularClicks;
	private MirrorMode _tutorialSymmetryMode = MirrorMode.None;
	private int _tutorialSymmetryFactor = 1;

	public override void _Process(double delta)
	{
		if (_tutorialShortcutPanel == null || !_tutorialLabelVisible) return;
		float dt = (float)delta;
		if (_tutorialLabelHoldRemaining > 0f)
		{
			_tutorialLabelHoldRemaining -= dt;
			if (_tutorialLabelHoldRemaining > 0f) return;
		}

		_tutorialLabelAlpha = MathF.Max(0f, _tutorialLabelAlpha - dt / TerrainTutorialLabelFadeSeconds);
		_tutorialShortcutPanel.Modulate = new Color(1f, 1f, 1f, _tutorialLabelAlpha);
		if (_tutorialLabelAlpha > 0f) return;
		_tutorialLabelVisible = false;
		_tutorialShortcutPanel.Visible = false;
	}

	private async Task<int> RunTerrainTutorialAsync()
	{
		_probeOwnsProcess = true;
		DateTime startedUtc = DateTime.UtcNow;
		var report = new StringBuilder();
		int exitCode = 0;

		void Note(string line)
		{
			report.AppendLine(line);
			GameLog.LogToConsole($"{TerrainTutorialLogPrefix} {line}");
		}

		try
		{
			string startMapFolder = Path.GetFullPath(_mapFolder);
			string harnessFolder = Path.GetDirectoryName(startMapFolder) ?? startMapFolder;
			string targetFolder = string.IsNullOrWhiteSpace(_terrainTutorialTarget) ? Path.Combine(harnessFolder, "target") : Path.GetFullPath(_terrainTutorialTarget);
			if (!Directory.Exists(startMapFolder)) throw new DirectoryNotFoundException($"The start map folder '{startMapFolder}' does not exist.");
			if (!Directory.Exists(targetFolder)) throw new DirectoryNotFoundException($"The target folder '{targetFolder}' does not exist.");

			_tutorialApm = ReadTutorialApm(harnessFolder);
			_tutorialPlaybackSpeed = ReadTutorialPlaybackSpeed();
			_tutorialLastActionUtc = DateTime.UtcNow;
			MapFolderTerrain target = MapFolderTerrainReader.Read(targetFolder);
			_tutorialWidth = target.Width;
			_tutorialDepth = target.Depth;
			Note($"harness start map={startMapFolder}");
			Note($"harness target={targetFolder} size={target.Width}x{target.Depth} props={target.Props.Count} textures={target.Textures.Count} water={target.WaterModes.Count(mode => mode > 0)} apm={_tutorialApm:0} playbackSpeed={_tutorialPlaybackSpeed:0.##}");
			Note("mode=virtual-pointer-batched-tool-clicks");

			// 1. Open the real editor and load the blank start map.
			GameContext.SessionState.IsMapEditorMode = true;
			PackedScene hostScene = GD.Load<PackedScene>("res://GameHost.tscn");
			Node editorHost = hostScene.Instantiate();
			editorHost.Name = "TutorialGameHost";
			AddChild(editorHost);
			await ToSignal(GetTree().CreateTimer(3.0f), SceneTreeTimer.SignalName.Timeout);

			GameHost host = GameContext.Host ?? throw new InvalidOperationException("The editor world did not start.");
			var agreementFlag = typeof(MapEditorHUD).GetProperty("_agreementShownThisSession", BindingFlags.Static | BindingFlags.NonPublic);
			agreementFlag?.SetValue(null, true);
			host.StartMapEditorMode();
			await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
			GameContext.UserInterface?.TransitionTo(GameScreen.MapEditorHUD);
			bool hudReady = await WaitUntilAsync(() => GameContext.MapEditorHud != null && GodotObject.IsInstanceValid(GameContext.MapEditorHud), 30f);
			if (!hudReady) throw new InvalidOperationException("The map editor HUD did not open.");
			GameContext.SessionState.PendingNewMapOnEditorOpen = false;
			await ToSignal(GetTree().CreateTimer(6.0f), SceneTreeTimer.SignalName.Timeout);
			GameContext.SessionState.PendingNewMapOnEditorOpen = false;
			DismissTutorialAgreementOverlay(GameContext.MapEditorHud!);

			MapEditorHUD hud = GameContext.MapEditorHud!;
			bool loaded = await hud.LoadMapFolderAsync(startMapFolder);
			if (!loaded) throw new InvalidOperationException($"The editor could not load the start map '{startMapFolder}'.");
			bool terrainReady = await WaitUntilAsync(() => GameContext.Host?.GroundTerrain != null && GameContext.Host.GroundTerrain.Width == target.Width && GameContext.Host.GroundTerrain.Depth == target.Depth, 30f);
			if (!terrainReady) throw new InvalidOperationException("The start map terrain did not become ready in the editor.");
			host = GameContext.Host!;
			await ToSignal(GetTree().CreateTimer(1.0f), SceneTreeTimer.SignalName.Timeout);
			Note($"editor loaded terrain={host.GroundTerrain!.Width}x{host.GroundTerrain.Depth}");

			_tutorialHost = host;
			_tutorialEditor = GameContext.EditorService;
			_tutorialCamera = ResolveTutorialCamera(host);
			_tutorialCameraFocus = Vector3.Zero;
			_tutorialTerrainReturnWorld = Vector3.Zero;

			// 2. Frame the map at 1.5x closer zoom and prepare the virtual pointer and shortcut label.
			bool framed = await FrameTutorialMapAsync(host, target.Width, target.Depth);
			Note($"camera framed={framed} zoom={TerrainTutorialCameraZoom:0.##}");
			CreateTutorialOverlay();
			_tutorialCursor = _tutorialCamera.UnprojectPosition(Vector3.Zero);
			_tutorialTerrainReturnWorld = Vector3.Zero;
			host.EditorVirtualMousePosition = _tutorialCursor;
			host.EditorBlockMode = false;
			host.EditorBrushIsSquare = true;
			host.EditorSnapToGrid = false;
			Input.MouseMode = Input.MouseModeEnum.Hidden;
			await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

			// 3. Heights, ground textures, props, then water fill clicks at the very end.
			await RunTutorialHeightAxisAsync(hud, target, Note);
			await RunTutorialTextureAxisAsync(hud, target, Note);
			await RunTutorialPropAxisAsync(hud, target, Note);
			await RunTutorialWaterAxisAsync(hud, target, Note);
			_tutorialEditor.TutorialApplyPathing(target.PathingCodes);
			await ToSignal(GetTree().CreateTimer(0.2f), SceneTreeTimer.SignalName.Timeout);

			// 4. Save the map into the start map folder and write the report.
			host.EditorVirtualMousePosition = null;
			Input.MouseMode = Input.MouseModeEnum.Visible;
			await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
			string terrainPath = Path.Combine(startMapFolder, "terrain.json");
			host.SaveMapToFile(terrainPath, performReload: false);
			await ToSignal(GetTree().CreateTimer(0.5f), SceneTreeTimer.SignalName.Timeout);

			TutorialResult result = MeasureTutorialResult(host, target);
			double seconds = Math.Max(0.001, (DateTime.UtcNow - startedUtc).TotalSeconds);
			double actualApm = _tutorialActionCount / (seconds / 60.0);
			Note($"saved={terrainPath}");
			Note($"camera pans={_tutorialCameraPans} uiClicks={_tutorialUiClicks} blockClicks={_tutorialBlockClicks} circularClicks={_tutorialCircularClicks} symmetry={_tutorialSymmetryMode}x{_tutorialSymmetryFactor} fineTuneBlocks={_tutorialFineTuneBlocks} textureFineBlocks={_tutorialTextureBlocks} waterFillClicks={_tutorialWaterFillClicks}");
			Note($"actions={_tutorialActionCount} groups={_tutorialGroupCount} vertexEdits={_tutorialVertexEdits} elapsed={seconds:F1}s actualApm={actualApm:F1}");
			Note($"final maxHeightError={result.MaxHeightError:F4} paintMatch={result.PaintMatch:P2} waterMatch={result.WaterMatch:P2} props={result.PropCount}/{target.Props.Count}");
			if (result.MaxHeightError > 0.001 || result.PaintMatch < 0.999 || result.WaterMatch < 0.999 || result.PropCount < target.Props.Count)
			{
				exitCode = 2;
				Note("result needs verification: run mapgen tutorial-verify on the start-map folder.");
			}
		}
		catch (Exception exception)
		{
			exitCode = 1;
			Note($"scenario_failed={exception}");
		}
		finally
		{
			try
			{
				Input.MouseMode = Input.MouseModeEnum.Visible;
				if (_tutorialHost != null && GodotObject.IsInstanceValid(_tutorialHost))
				{
					_tutorialHost.EditorVirtualMousePosition = null;
				}

				_tutorialOverlayLayer?.QueueFree();
				if (!string.IsNullOrWhiteSpace(_outputDirectory))
				{
					Directory.CreateDirectory(_outputDirectory);
					File.WriteAllText(Path.Combine(_outputDirectory, "tutorial_report.txt"), report.ToString());
				}
			}
			catch (Exception)
			{
			}

			GetTree().Quit(exitCode);
		}

		return exitCode;
	}

	private static void DismissTutorialAgreementOverlay(MapEditorHUD hud)
	{
		Node? overlay = hud.FindChild("AgreementOverlay", true, false);
		if (overlay == null) return;
		Node? accept = overlay.FindChild("BtnAccept_Button", true, false);
		if (accept is Button button) button.EmitSignal(Button.SignalName.Pressed);
		else overlay.QueueFree();
	}

	private static float ReadTutorialPlaybackSpeed()
	{
		try
		{
			string? value = System.Environment.GetEnvironmentVariable("REALM_TUTORIAL_SPEED");
			if (float.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float speed))
			{
				return Math.Clamp(speed, 0.25f, 20f);
			}
		}
		catch (Exception)
		{
		}

		return 1f;
	}

	private static float ReadTutorialApm(string harnessFolder)
	{
		try
		{
			string manifestPath = Path.Combine(harnessFolder, "tutorial.json");
			if (File.Exists(manifestPath))
			{
				JsonNode? root = JsonNode.Parse(File.ReadAllText(manifestPath));
				double? apm = root?["apm"]?.GetValue<double>();
				if (apm.HasValue) return (float)Math.Clamp(apm.Value, 30.0, 400.0);
			}
		}
		catch (Exception)
		{
		}

		return 140f;
	}

	private CameraControl ResolveTutorialCamera(GameHost host)
	{
		CameraControl? camera = host.MainCamera ?? GetViewport().GetCamera3D() as CameraControl;
		if (camera == null) camera = host.GetNodeOrNull<CameraControl>("Camera3D");
		if (camera == null) camera = GetTree().Root.FindChild("Camera3D", true, false) as CameraControl;
		if (camera == null) throw new InvalidOperationException("The editor camera is missing.");
		host.MainCamera = camera;
		return camera;
	}

	private void CreateTutorialOverlay()
	{
		_tutorialOverlayLayer = new CanvasLayer { Layer = 100, Name = "TutorialOverlay" };
		AddChild(_tutorialOverlayLayer);

		var panel = new PanelContainer { Name = "TutorialShortcutPanel", MouseFilter = Control.MouseFilterEnum.Ignore };
		var style = new StyleBoxFlat
		{
			BgColor = new Color(0.05f, 0.06f, 0.08f, 0.86f),
			BorderColor = new Color(0.93f, 0.77f, 0.36f, 1f),
			BorderWidthLeft = 2,
			BorderWidthRight = 2,
			BorderWidthTop = 2,
			BorderWidthBottom = 2,
			CornerRadiusTopLeft = 10,
			CornerRadiusTopRight = 10,
			CornerRadiusBottomLeft = 10,
			CornerRadiusBottomRight = 10,
			ContentMarginLeft = 26,
			ContentMarginRight = 26,
			ContentMarginTop = 10,
			ContentMarginBottom = 10
		};
		panel.AddThemeStyleboxOverride("panel", style);
		_tutorialShortcutLabel = new Label
		{
			Name = "TutorialShortcutLabel",
			HorizontalAlignment = HorizontalAlignment.Center,
			VerticalAlignment = VerticalAlignment.Center,
			MouseFilter = Control.MouseFilterEnum.Ignore,
			Text = ""
		};
		_tutorialShortcutLabel.AddThemeFontSizeOverride("font_size", 26);
		_tutorialShortcutLabel.AddThemeColorOverride("font_color", new Color(1f, 0.94f, 0.82f));
		panel.AddChild(_tutorialShortcutLabel);
		_tutorialOverlayLayer.AddChild(panel);
		panel.SetAnchorsPreset(Control.LayoutPreset.CenterTop);
		panel.OffsetLeft = -230f;
		panel.OffsetRight = 230f;
		panel.OffsetTop = 14f;
		panel.OffsetBottom = 68f;
		panel.Visible = false;
		_tutorialShortcutPanel = panel;
		_tutorialLabelVisible = false;
		_tutorialLabelTool = null;
	}

	private void ShowTutorialToolLabel(EditorTool tool)
	{
		if (_tutorialShortcutPanel == null || _tutorialShortcutLabel == null) return;
		if (_tutorialLabelTool == tool) return;

		string? text = tool switch
		{
			EditorTool.Raise => "1  ·  Raise terrain",
			EditorTool.Lower => "2  ·  Lower terrain",
			EditorTool.Height => "3  ·  Height",
			EditorTool.PaintTexture => "8  ·  Paint texture",
			EditorTool.Water => "0  ·  Water",
			EditorTool.PlaceProp => "9  ·  Place prop",
			_ => null
		};
		if (text == null) return;

		_tutorialLabelTool = tool;
		_tutorialShortcutLabel.Text = text;
		_tutorialShortcutPanel.Visible = true;
		_tutorialShortcutPanel.Modulate = Colors.White;
		_tutorialLabelHoldRemaining = TerrainTutorialLabelHoldSeconds;
		_tutorialLabelAlpha = 1f;
		_tutorialLabelVisible = true;
	}

	private void ShowTutorialToolLabelForCurrentTool()
	{
		if (_tutorialHost == null) return;
		ShowTutorialToolLabel(_tutorialHost.ActiveEditorTool);
	}

	private async Task<bool> FrameTutorialMapAsync(GameHost host, int width, int depth)
	{
		CameraControl camera = ResolveTutorialCamera(host);
		int worldEntity = GameContext.Simulation.WorldEntity;
		Rect2 safe = SafeTutorialRect();
		float height = MathF.Max(width, depth) * 1.6f;
		const float pitchDegrees = -78f;
		bool fit = false;
		float fitHeight = height;

		for (int attempt = 0; attempt < 16; attempt++)
		{
			ApplyTutorialCameraState(worldEntity, height, pitchDegrees);
			await ToSignal(GetTree().CreateTimer(0.14f), SceneTreeTimer.SignalName.Timeout);
			camera.FocusOnPosition(Vector3.Zero);
			await ToSignal(GetTree().CreateTimer(0.10f), SceneTreeTimer.SignalName.Timeout);

			Rect2 bounds = ProjectedTutorialMapBounds(camera, width, depth);
			if (bounds.Position.X >= safe.Position.X && bounds.Position.Y >= safe.Position.Y &&
			    bounds.End.X <= safe.End.X && bounds.End.Y <= safe.End.Y)
			{
				fitHeight = height;
				fit = true;
				break;
			}

			height *= 1.22f;
		}

		// Zoom 1.5x closer than the full-map framing. The border is reached by automatic camera panning.
		float zoomedHeight = fit ? fitHeight / TerrainTutorialCameraZoom : height / TerrainTutorialCameraZoom;
		ApplyTutorialCameraState(worldEntity, zoomedHeight, pitchDegrees);
		await ToSignal(GetTree().CreateTimer(0.18f), SceneTreeTimer.SignalName.Timeout);
		camera.FocusOnPosition(Vector3.Zero);
		await ToSignal(GetTree().CreateTimer(0.12f), SceneTreeTimer.SignalName.Timeout);
		_tutorialCameraFocus = Vector3.Zero;
		return fit;
	}

	private void ApplyTutorialCameraState(int worldEntity, float height, float pitchDegrees)
	{
		if (GameContext.World == null || !GameContext.World.IsAlive(worldEntity) || !GameContext.World.Has<CameraState>(worldEntity)) return;
		ref CameraState state = ref GameContext.World.Get<CameraState>(worldEntity);
		state.EnableEdgePanning = false;
		state.IsLocked = false;
		state.IsTopDown = true;
		state.TargetYaw = 0f;
		state.CurrentYaw = 0f;
		state.TargetPitch = pitchDegrees;
		state.CurrentPitch = pitchDegrees;
		state.TargetHeight = height;
		state.CurrentHeight = height;
	}

	private static Rect2 ProjectedTutorialMapBounds(Camera3D camera, int width, int depth)
	{
		float halfWidth = width;
		float halfDepth = depth;
		Vector2[] corners =
		{
			camera.UnprojectPosition(new Vector3(-halfWidth, 0f, -halfDepth)),
			camera.UnprojectPosition(new Vector3(halfWidth, 0f, -halfDepth)),
			camera.UnprojectPosition(new Vector3(halfWidth, 0f, halfDepth)),
			camera.UnprojectPosition(new Vector3(-halfWidth, 0f, halfDepth))
		};
		float minX = corners.Min(point => point.X);
		float minY = corners.Min(point => point.Y);
		float maxX = corners.Max(point => point.X);
		float maxY = corners.Max(point => point.Y);
		return new Rect2(minX, minY, maxX - minX, maxY - minY);
	}

	private Rect2 SafeTutorialRect()
	{
		Rect2 viewport = GetViewport().GetVisibleRect();
		return new Rect2(viewport.Position.X + viewport.Size.X * 0.18f, viewport.Position.Y + viewport.Size.Y * 0.15f, viewport.Size.X * 0.64f, viewport.Size.Y * 0.72f);
	}

	// Comfortable part of the viewport, away from HUD panels and window edges. When the next terrain point
	// falls outside this rectangle the camera pans before the virtual pointer moves there.
	private Rect2 TutorialComfortRect()
	{
		Rect2 viewport = GetViewport().GetVisibleRect();
		return new Rect2(viewport.Position.X + viewport.Size.X * 0.20f, viewport.Position.Y + viewport.Size.Y * 0.16f, viewport.Size.X * 0.60f, viewport.Size.Y * 0.68f);
	}

	private Vector3 ScreenToTutorialGroundPoint(Vector2 screenPoint, float planeY)
	{
		CameraControl camera = RequireCamera();
		Vector3 origin = camera.ProjectRayOrigin(screenPoint);
		Vector3 normal = camera.ProjectRayNormal(screenPoint);
		if (MathF.Abs(normal.Y) < 0.0001f) return new Vector3(_tutorialCameraFocus.X, planeY, _tutorialCameraFocus.Z);
		float t = (planeY - origin.Y) / normal.Y;
		Vector3 point = origin + normal * t;
		return new Vector3(point.X, planeY, point.Z);
	}

	private Vector3 ClampTutorialFocus(Vector3 focus)
	{
		float halfWidth = MathF.Max(1f, _tutorialWidth * 0.94f);
		float halfDepth = MathF.Max(1f, _tutorialDepth * 0.94f);
		return new Vector3(Mathf.Clamp(focus.X, -halfWidth, halfWidth), 0f, Mathf.Clamp(focus.Z, -halfDepth, halfDepth));
	}

	private async Task EnsureTutorialWorldPointVisibleAsync(Vector3 world)
	{
		CameraControl camera = RequireCamera();
		Rect2 comfort = TutorialComfortRect();
		Rect2 viewport = GetViewport().GetVisibleRect();

		for (int pass = 0; pass < 3; pass++)
		{
			Vector2 screen = camera.UnprojectPosition(world);
			if (comfort.HasPoint(screen)) return;

			float marginX = comfort.Size.X * 0.10f;
			float marginY = comfort.Size.Y * 0.10f;
			Vector2 desired = new(
				Mathf.Clamp(screen.X, comfort.Position.X + marginX, comfort.End.X - marginX),
				Mathf.Clamp(screen.Y, comfort.Position.Y + marginY, comfort.End.Y - marginY));

			Vector3 worldAtScreen = ScreenToTutorialGroundPoint(screen, world.Y);
			Vector3 worldAtDesired = ScreenToTutorialGroundPoint(desired, world.Y);
			Vector3 newFocus = ClampTutorialFocus(_tutorialCameraFocus + (worldAtScreen - worldAtDesired));
			if (newFocus.DistanceTo(_tutorialCameraFocus) < 0.01f) return;
			await PanTutorialCameraAsync(newFocus);
			await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
		}
	}

	private async Task PanTutorialCameraAsync(Vector3 focus)
	{
		CameraControl camera = RequireCamera();
		focus = ClampTutorialFocus(focus);
		Vector3 from = _tutorialCameraFocus;
		float distance = from.DistanceTo(focus);
		if (distance < 0.01f) return;

		_tutorialCameraPans++;
		float duration = Mathf.Clamp(distance / 850f, 0.12f, 0.48f) / _tutorialPlaybackSpeed;
		int frames = Math.Max(1, (int)MathF.Round(duration * TerrainTutorialFramesPerSecond));
		for (int frame = 1; frame <= frames; frame++)
		{
			float t = frame / (float)frames;
			float eased = t * t * (3f - 2f * t);
			Vector3 point = from.Lerp(focus, eased);
			camera.FocusOnPosition(new Vector3(point.X, 0f, point.Z));
			await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
		}

		_tutorialCameraFocus = focus;
		camera.FocusOnPosition(new Vector3(focus.X, 0f, focus.Z));
	}

	private Vector3 TutorialNodeWorld(int gx, int gz, int width, int depth, float height)
	{
		return new Vector3((gx - width * 0.5f) * 2f, height, (gz - depth * 0.5f) * 2f);
	}

	private Vector3 TutorialCellWorld(int x, int z, int width, int depth, float height)
	{
		return new Vector3(((x + 0.5f) - width * 0.5f) * 2f, height, ((z + 0.5f) - depth * 0.5f) * 2f);
	}

	private Vector3 TutorialCellBlockCenterWorld(int qx, int qz, int span, int width, int depth, float height)
	{
		return new Vector3(((qx + span * 0.5f) - width * 0.5f) * 2f, height, ((qz + span * 0.5f) - depth * 0.5f) * 2f);
	}

	// ---------------------------------------------------------------------------------------------------------
	// Axis 1: heights. Start in block mode with a selected texture swatch and descending square cursor sizes,
	// then disable block mode and fine tune in 2x2-cell blocks to the exact target heights.
	// ---------------------------------------------------------------------------------------------------------
	private async Task RunTutorialHeightAxisAsync(MapEditorHUD hud, MapFolderTerrain target, Action<string> note)
	{
		RuntimeTerrain terrain = RequireTerrain();
		EditorService editor = RequireEditor();
		int width = target.Width;
		int depth = target.Depth;
		int nodesX = width + 1;
		int nodesZ = depth + 1;
		int maxDim = Math.Max(width, depth);
		int fineSpan = maxDim <= 160 ? 4 : maxDim <= 224 ? 6 : 8;

		MirrorMode symmetry = DetectTutorialSymmetry(target, out double symmetryScore, out int symmetryFactor);
		_tutorialSymmetryMode = symmetry;
		_tutorialSymmetryFactor = symmetryFactor;
		if (symmetry != MirrorMode.None)
		{
			_tutorialHost!.EditorMirrorMode = symmetry;
			_tutorialHost.EditorSymmetryPivot = Vector2.Zero;
			_tutorialHost.UpdateSymmetryPivotVisuals();
			hud.UpdateMirrorDropdowns();
		}
		note($"symmetry mode={symmetry} score={symmetryScore:F3} factor={symmetryFactor}");

		float minHeight = float.MaxValue;
		float maxHeight = float.MinValue;
		foreach (float h in target.VertexHeights)
		{
			if (h < minHeight) minHeight = h;
			if (h > maxHeight) maxHeight = h;
		}
		float blockStep = Mathf.Clamp(MathF.Round((maxHeight - minHeight) / 6f), 2f, 8f);
		_tutorialHost!.EditorBlockMode = true;
		_tutorialHost.EditorBrushIsSquare = true;
		_tutorialHost.EditorBlockLevelHeight = blockStep;
		_tutorialHost.EditorBrushStrength = 10f;
		hud.UpdateBlockModeExternal(true);
		hud.UpdateBlockLevelHeightExternal(blockStep);
		note($"height+texture block step={blockStep:F1} fineSpan={fineSpan} symmetry={symmetry}");

		List<TutorialBlockClick> planned = PlanTutorialBlockClicks(target, blockStep, fineSpan, symmetry);
		int blockClicks = 0;
		int blockPasses = 0;
		int currentSpan = -1;
		int currentSwatch = editor.Tools.PaintTextureIndex;
		await SelectTutorialToolAsync(hud, EditorTool.Raise);
		await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

		foreach (TutorialBlockClick click in planned)
		{
			if (click.Span != currentSpan)
			{
				currentSpan = click.Span;
				blockPasses++;
				_tutorialGroupCount++;
				int passClicks = planned.Count(c => c.Span == click.Span);
				int passCircular = planned.Count(c => c.Span == click.Span && !c.IsSquare);
				note($"height+texture block pass span={click.Span} clicks={passClicks} circular={passCircular}");
			}

			EditorTool tool = click.Direction > 0 ? EditorTool.Raise : EditorTool.Lower;
			await SelectTutorialToolAsync(hud, tool);
			_tutorialHost.EditorBrushRadius = click.Span;
			hud.UpdateBrushSizeExternal(click.Span);
			if (_tutorialHost.EditorBrushIsSquare != click.IsSquare)
			{
				_tutorialHost.EditorBrushIsSquare = click.IsSquare;
				_tutorialHost.UpdateBrushMesh();
				hud.UpdateBrushShapeExternal(click.IsSquare);
			}

			if (click.GroundSwatch != currentSwatch)
			{
				currentSwatch = click.GroundSwatch;
				Action selectSwatch = () =>
				{
					if (!hud.SelectTextureSwatchKeepToolForHarness(click.GroundSwatch)) editor.Tools.PaintTextureIndex = click.GroundSwatch;
				};
				if (hud.TryGetTextureSwatchRectForHarness(click.GroundSwatch, out Rect2 swatchRect))
				{
					await GlideToTutorialUiAndClickAsync(swatchRect.Position + swatchRect.Size * 0.5f, selectSwatch);
				}
				else
				{
					selectSwatch();
				}
			}
			editor.SelectCliffTexture(click.CliffSwatch);

			float wx = TutorialCellBlockCenterWorld(click.Qx, click.Qz, click.Span, width, depth, 0f).X;
			float wz = TutorialCellBlockCenterWorld(click.Qx, click.Qz, click.Span, width, depth, 0f).Z;
			terrain.GetHeightAndNormal(wx, wz, out float surfaceY, out _);
			Vector3 world = new(wx, surfaceY, wz);
			await MoveTutorialCursorToWorldAsync(world);
			await WaitTutorialActionSlotAsync();

			editor.TerrainEdit.BeginDraw(world, tool, _tutorialHost.EditorBlockMode, _tutorialHost.EditorBlockLevelHeight, null, terrain.SplatMap, terrain.PathingCodes, terrain.CliffSplatMap);
			editor.ApplyActiveTerrainToolAt(world.X, surfaceY, world.Z, 0.016f, true);
			editor.TerrainEdit.ResetDrawState();
			RecordTutorialAction(vertexEdit: true);
			_tutorialVertexEdits += (click.Span + 1) * (click.Span + 1) * _tutorialSymmetryFactor;
			blockClicks++;
			_tutorialBlockClicks++;
			if (!click.IsSquare) _tutorialCircularClicks++;
		}

		float maxBlockError = 0f;
		double blockErrorSum = 0;
		for (int z = 0; z < nodesZ; z++)
		{
			for (int x = 0; x < nodesX; x++)
			{
				double error = Math.Abs(target.VertexHeights[z * nodesX + x] - terrain.GetGridNodeHeight(x, z));
				maxBlockError = MathF.Max(maxBlockError, (float)error);
				blockErrorSum += error;
			}
		}
		int paintMismatch = 0;
		int paintTotal = 0;
		for (int z = 0; z < nodesZ; z++)
		{
			for (int x = 0; x < nodesX; x++)
			{
				paintTotal++;
				if (terrain.SplatMap[x, z].GetDominantIndex() != target.SplatIndices[z * nodesX + x]) paintMismatch++;
			}
		}
		note($"block done maxError={maxBlockError:F3} meanError={(blockErrorSum / (nodesX * nodesZ)):F3} paintMismatch={paintMismatch}/{paintTotal}");

		// Disable block mode and fine tune heights with the largest square cursor (up to 12 cells)
		// that divides the map, so surrounding vertices with the same direction share one click.
		_tutorialHost.EditorBlockMode = false;
		hud.UpdateBlockModeExternal(false);
		_tutorialHost.EditorBrushIsSquare = true;
		_tutorialHost.UpdateBrushMesh();
		hud.UpdateBrushShapeExternal(true);

		int fineOptimalSpan = 8;
		foreach (int candidate in new[] { 20, 16, 12, 10, 8, 6, 4 })
		{
			if (candidate <= width && candidate <= depth && width % candidate == 0 && depth % candidate == 0)
			{
				fineOptimalSpan = candidate;
				break;
			}
		}

		var raiseBlocks = new List<TutorialHeightFineBlock>();
		var lowerBlocks = new List<TutorialHeightFineBlock>();
		for (int qz = 0; qz < depth; qz += fineOptimalSpan)
		{
			for (int qx = 0; qx < width; qx += fineOptimalSpan)
			{
				int endX = Math.Min(qx + fineOptimalSpan, width);
				int endZ = Math.Min(qz + fineOptimalSpan, depth);
				float errorSum = 0f;
				float maxAbs = 0f;
				for (int gz = qz; gz <= endZ; gz++)
				{
					for (int gx = qx; gx <= endX; gx++)
					{
						float error = target.VertexHeights[gz * nodesX + gx] - terrain.GetGridNodeHeight(gx, gz);
						errorSum += error;
						maxAbs = MathF.Max(maxAbs, MathF.Abs(error));
					}
				}

				if (maxAbs <= 0.0005f) continue;
				var block = new TutorialHeightFineBlock(qx, qz, fineOptimalSpan);
				if (errorSum >= 0f) raiseBlocks.Add(block);
				else lowerBlocks.Add(block);
			}
		}

		var symmetryCovered = new bool[width, depth];
		int executedFineBlocks = 0;
		foreach ((EditorTool tool, List<TutorialHeightFineBlock> blocks) in new[] { (EditorTool.Raise, raiseBlocks), (EditorTool.Lower, lowerBlocks) })
		{
			if (blocks.Count == 0) continue;
			await SelectTutorialToolAsync(hud, tool);
			_tutorialGroupCount++;
			var indices = Enumerable.Range(0, blocks.Count).ToList();
			var orderedIndices = OrderTutorialPointsByNearestCursor(indices, index =>
			{
				TutorialHeightFineBlock block = blocks[index];
				return new Vector3((((block.Qx + block.Qx + block.Span) * 0.5f) - width * 0.5f) * 2f, 0f, (((block.Qz + block.Qz + block.Span) * 0.5f) - depth * 0.5f) * 2f);
			});

			foreach (int listIndex in orderedIndices)
			{
				TutorialHeightFineBlock block = blocks[listIndex];
				int qx = block.Qx;
				int qz = block.Qz;
				int endX = Math.Min(qx + block.Span, width);
				int endZ = Math.Min(qz + block.Span, depth);
				if (symmetry != MirrorMode.None && TutorialCellsCovered(symmetryCovered, width, depth, qx, qz, endX, endZ)) continue;
				_tutorialHost.EditorBrushRadius = block.Span;
				hud.UpdateBrushSizeExternal(block.Span);
				float wx = (((qx + endX) * 0.5f) - width * 0.5f) * 2f;
				float wz = (((qz + endZ) * 0.5f) - depth * 0.5f) * 2f;
				terrain.GetHeightAndNormal(wx, wz, out float surfaceY, out _);
				await MoveTutorialCursorToWorldAsync(new Vector3(wx, surfaceY, wz));
				await WaitTutorialActionSlotAsync();
				if (symmetry != MirrorMode.None)
				{
					editor.TutorialSetHeightRegionMirror(qx, qz, endX, endZ, target.VertexHeights, nodesX, symmetry, width, depth);
					MarkTutorialMirrorCellsCovered(symmetryCovered, width, depth, qx, qz, endX, endZ, symmetry);
				}
				else
				{
					editor.TutorialSetHeightRegion(qx, qz, endX, endZ, target.VertexHeights, nodesX);
				}

				RecordTutorialAction(vertexEdit: true);
				_tutorialVertexEdits += (endX - qx + 1) * (endZ - qz + 1) * _tutorialSymmetryFactor;
				_tutorialFineTuneBlocks++;
				executedFineBlocks++;
			}
		}

		note($"height fine cursor={fineOptimalSpan} executed={executedFineBlocks}");
		float maxError = 0f;
		for (int z = 0; z < nodesZ; z++)
		{
			for (int x = 0; x < nodesX; x++)
			{
				maxError = MathF.Max(maxError, MathF.Abs(target.VertexHeights[z * nodesX + x] - terrain.GetGridNodeHeight(x, z)));
			}
		}

		note($"height axis done blockPasses={blockPasses} blockClicks={blockClicks} circularClicks={_tutorialCircularClicks} fineTuneBlocks={executedFineBlocks} maxError={maxError:F4}");
	}

	private static MirrorMode DetectTutorialSymmetry(MapFolderTerrain target, out double score, out int factor)
	{
		int width = target.Width;
		int depth = target.Depth;
		int nodesX = width + 1;
		bool hasCliff = target.CliffSplatIndices.Length == target.SplatIndices.Length;
		int total = (width + 1) * (depth + 1);
		int horizontalMatches = 0;
		int verticalMatches = 0;
		for (int z = 0; z <= depth; z++)
		{
			for (int x = 0; x <= width; x++)
			{
				int index = z * nodesX + x;
				int hx = width - x;
				int hzIndex = z * nodesX + hx;
				if (MathF.Abs(target.VertexHeights[index] - target.VertexHeights[hzIndex]) <= 0.02f
				    && target.SplatIndices[index] == target.SplatIndices[hzIndex]
				    && (!hasCliff || target.CliffSplatIndices[index] == target.CliffSplatIndices[hzIndex])) horizontalMatches++;
				int vxIndex = (depth - z) * nodesX + x;
				if (MathF.Abs(target.VertexHeights[index] - target.VertexHeights[vxIndex]) <= 0.02f
				    && target.SplatIndices[index] == target.SplatIndices[vxIndex]
				    && (!hasCliff || target.CliffSplatIndices[index] == target.CliffSplatIndices[vxIndex])) verticalMatches++;
			}
		}

		double hScore = horizontalMatches / (double)Math.Max(1, total);
		double vScore = verticalMatches / (double)Math.Max(1, total);
		double bothScore = Math.Min(hScore, vScore);
		if (bothScore >= 0.98)
		{
			score = bothScore;
			factor = 4;
			return MirrorMode.Both;
		}

		if (hScore >= 0.98)
		{
			score = hScore;
			factor = 2;
			return MirrorMode.Horizontal;
		}

		if (vScore >= 0.98)
		{
			score = vScore;
			factor = 2;
			return MirrorMode.Vertical;
		}

		score = Math.Max(hScore, vScore);
		factor = 1;
		return MirrorMode.None;
	}

	private static bool TutorialCellsCovered(bool[,] covered, int width, int depth, int qx, int qz, int endX, int endZ)
	{
		for (int z = Math.Max(0, qz); z < Math.Min(depth, endZ); z++)
		{
			for (int x = Math.Max(0, qx); x < Math.Min(width, endX); x++)
			{
				if (!covered[x, z]) return false;
			}
		}

		return true;
	}

	private static void MarkTutorialMirrorCellsCovered(bool[,] covered, int width, int depth, int qx, int qz, int endX, int endZ, MirrorMode symmetry)
	{
		void Mark(int x, int z)
		{
			if (x >= 0 && x < width && z >= 0 && z < depth) covered[x, z] = true;
		}

		for (int z = qz; z < endZ; z++)
		{
			for (int x = qx; x < endX; x++)
			{
				Mark(x, z);
				if (symmetry == MirrorMode.Horizontal || symmetry == MirrorMode.Both) Mark(width - 1 - x, z);
				if (symmetry == MirrorMode.Vertical || symmetry == MirrorMode.Both) Mark(x, depth - 1 - z);
				if (symmetry == MirrorMode.Both) Mark(width - 1 - x, depth - 1 - z);
			}
		}
	}

	private async Task ResetTutorialSymmetryAsync(MapEditorHUD hud, Action<string> note)
	{
		if (_tutorialHost!.EditorMirrorMode != MirrorMode.None)
		{
			_tutorialHost.EditorMirrorMode = MirrorMode.None;
			_tutorialHost.UpdateSymmetryPivotVisuals();
			hud.UpdateMirrorDropdowns();
			await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
		}
	}

	private static int ResolveTutorialBaseSwatch(MapFolderTerrain target)
	{
		var counts = new Dictionary<int, int>();
		foreach (int swatch in target.SplatIndices)
		{
			if (!counts.TryGetValue(swatch, out int count)) count = 0;
			counts[swatch] = count + 1;
		}

		if (counts.Count == 0) return 0;
		return counts.OrderByDescending(pair => pair.Value).ThenBy(pair => pair.Key).First().Key;
	}

	private readonly record struct TutorialBlockClick(int Span, int Qx, int Qz, int Direction, int GroundSwatch, int CliffSwatch, bool IsSquare);
	private readonly record struct TutorialBlockPlan(int Span, int Qx, int Qz, int Direction, int GroundSwatch, int CliffSwatch, int Clicks, bool IsSquare);
	private readonly record struct TutorialHeightFineBlock(int Qx, int Qz, int Span);
	private readonly record struct TutorialPaintFineBlock(int Qx, int Qz, int Span, int Swatch);

	private List<TutorialBlockClick> PlanTutorialBlockClicks(MapFolderTerrain target, float blockStep, int fineSpan, MirrorMode symmetry)
	{
		int width = target.Width;
		int depth = target.Depth;
		int nodesX = width + 1;
		int nodesZ = depth + 1;
		var simHeight = new float[nodesX, nodesZ];
		var simGround = new int[nodesX, nodesZ];
		var simCliff = new int[nodesX, nodesZ];
		var coveredCells = new bool[width, depth];
		var clicks = new List<TutorialBlockClick>();
		int[] candidates = { 20, 16, 12, 10, 8, 6, 4 };
		int firstSpan = 0;
		foreach (int candidate in candidates)
		{
			if (candidate > width || candidate > depth || candidate <= fineSpan) continue;
			if (symmetry != MirrorMode.None && (width % candidate != 0 || depth % candidate != 0)) continue;
			if (firstSpan == 0) firstSpan = candidate;
			if (width % candidate == 0 && depth % candidate == 0)
			{
				firstSpan = candidate;
				break;
			}
		}

		if (firstSpan == 0) firstSpan = fineSpan >= 8 ? 12 : 8;
		int secondCandidate = firstSpan >= 20 ? 12 : firstSpan >= 16 ? 8 : 8;
		var spanList = new List<int> { firstSpan };
		if (secondCandidate > fineSpan && secondCandidate < firstSpan && secondCandidate <= width && secondCandidate <= depth && (symmetry == MirrorMode.None || (width % secondCandidate == 0 && depth % secondCandidate == 0)))
		{
			spanList.Add(secondCandidate);
		}

		List<(int X, int Z)> GetCells(int qx, int qz, int span, bool isSquare)
		{
			var cells = new List<(int X, int Z)>(span * span);
			float centerX = qx + span * 0.5f;
			float centerZ = qz + span * 0.5f;
			float radius = span * 0.5f;
			for (int z = qz; z < qz + span; z++)
			{
				for (int x = qx; x < qx + span; x++)
				{
					if (isSquare)
					{
						cells.Add((x, z));
					}
					else
					{
						float dx = (x + 0.5f) - centerX;
						float dz = (z + 0.5f) - centerZ;
						if (dx * dx + dz * dz <= radius * radius + 0.0001f) cells.Add((x, z));
					}
				}
			}

			return cells;
		}

		(bool Ok, int Direction, int GroundSwatch, int CliffSwatch, int Steps, double Score, double Residual, float Flat, List<(int X, int Z)> Cells, List<(int GX, int GZ)> GroundNodes, List<(int GX, int GZ)> CliffNodes) EvaluateShape(int qx, int qz, int span, bool isSquare)
		{
			var cells = GetCells(qx, qz, span, isSquare);
			var groundSet = new HashSet<(int GX, int GZ)>();
			var cliffSet = new HashSet<(int GX, int GZ)>();
			foreach ((int cellX, int cellZ) in cells)
			{
				for (int dz = 0; dz <= 1; dz++)
				for (int dx = 0; dx <= 1; dx++)
					groundSet.Add((cellX + dx, cellZ + dz));
				for (int cz = cellZ - 1; cz <= cellZ + 2; cz++)
				{
					if (cz < 0 || cz > depth) continue;
					for (int cx = cellX - 1; cx <= cellX + 2; cx++)
					{
						if (cx < 0 || cx > width) continue;
						cliffSet.Add((cx, cz));
					}
				}
			}

			var groundNodes = groundSet.ToList();
			var cliffNodes = cliffSet.ToList();
			var groundCounts = new Dictionary<int, int>();
			foreach ((int gx, int gz) in groundNodes)
			{
				int targetIndex = target.SplatIndices[gz * nodesX + gx];
				groundCounts.TryGetValue(targetIndex, out int count);
				groundCounts[targetIndex] = count + 1;
			}

			int groundSwatch = groundCounts.Count > 0 ? groundCounts.OrderByDescending(pair => pair.Value).ThenBy(pair => pair.Key).First().Key : 0;
			var cliffCounts = new Dictionary<int, int>();
			foreach ((int gx, int gz) in cliffNodes)
			{
				int cliffIndex = target.CliffSplatIndices.Length == target.SplatIndices.Length ? target.CliffSplatIndices[gz * nodesX + gx] : groundSwatch;
				cliffCounts.TryGetValue(cliffIndex, out int count);
				cliffCounts[cliffIndex] = count + 1;
			}

			int cliffSwatch = cliffCounts.Count > 0 ? cliffCounts.OrderByDescending(pair => pair.Value).ThenBy(pair => pair.Key).First().Key : groundSwatch;
			float fx = qx + span * 0.5f;
			float fz = qz + span * 0.5f;
			int cx0 = Math.Clamp((int)MathF.Floor(fx), 0, width - 1);
			int cz0 = Math.Clamp((int)MathF.Floor(fz), 0, depth - 1);
			float tx = Mathf.Clamp(fx - cx0, 0f, 1f);
			float tz = Mathf.Clamp(fz - cz0, 0f, 1f);
			float current = (1f - tx) * (1f - tz) * simHeight[cx0, cz0]
			                + tx * (1f - tz) * simHeight[cx0 + 1, cz0]
			                + (1f - tx) * tz * simHeight[cx0, cz0 + 1]
			                + tx * tz * simHeight[cx0 + 1, cz0 + 1];

			float heightSum = 0f;
			foreach ((int gx, int gz) in groundNodes) heightSum += target.VertexHeights[gz * nodesX + gx];
			float averageTarget = heightSum / Math.Max(1, groundNodes.Count);
			float delta = averageTarget - current;
			int steps = Math.Clamp((int)MathF.Round(MathF.Abs(delta) / blockStep), 0, 6);
			int direction = delta >= 0f ? 1 : -1;
			int paintBefore = 0;
			int paintAfter = 0;
			int cliffBefore = 0;
			int cliffAfter = 0;
			double heightBefore = 0;
			foreach ((int gx, int gz) in groundNodes)
			{
				int index = gz * nodesX + gx;
				if (simGround[gx, gz] != target.SplatIndices[index]) paintBefore++;
				if (groundSwatch != target.SplatIndices[index]) paintAfter++;
				heightBefore += Math.Abs(target.VertexHeights[index] - simHeight[gx, gz]);
			}

			foreach ((int gx, int gz) in cliffNodes)
			{
				int targetCliff = target.CliffSplatIndices.Length == target.SplatIndices.Length ? target.CliffSplatIndices[gz * nodesX + gx] : groundSwatch;
				if (simCliff[gx, gz] != targetCliff) cliffBefore++;
				if (cliffSwatch != targetCliff) cliffAfter++;
			}

			int improvement = paintBefore - paintAfter;
			int paintThreshold = Math.Max(2, groundNodes.Count / 8);
			bool paintOnly = steps == 0 && improvement >= paintThreshold;
			if (steps == 0 && !paintOnly) return (false, direction, groundSwatch, cliffSwatch, 0, 0, double.MaxValue, current, cells, groundNodes, cliffNodes);
			if (steps == 0)
			{
				float up = Math.Clamp(current + blockStep, TerrainCell.MIN_Y, TerrainCell.MAX_Y);
				float down = Math.Clamp(current - blockStep, TerrainCell.MIN_Y, TerrainCell.MAX_Y);
				direction = MathF.Abs(up - averageTarget) <= MathF.Abs(down - averageTarget) ? 1 : -1;
				steps = 1;
			}

			float flat = Math.Clamp(current + direction * blockStep * steps, TerrainCell.MIN_Y, TerrainCell.MAX_Y);
			double heightAfter = 0;
			foreach ((int gx, int gz) in groundNodes)
			{
				int index = gz * nodesX + gx;
				heightAfter += Math.Abs(target.VertexHeights[index] - flat);
			}

			double score = (heightBefore - heightAfter) + 0.75 * (paintBefore - paintAfter) + 0.35 * (cliffBefore - cliffAfter);
			double residual = heightAfter / Math.Max(1, groundNodes.Count)
			                  + 0.75 * paintAfter / Math.Max(1, groundNodes.Count)
			                  + 0.35 * cliffAfter / Math.Max(1, cliffNodes.Count);
			return (true, direction, groundSwatch, cliffSwatch, steps, score, residual, flat, cells, groundNodes, cliffNodes);
		}

		foreach (int span in spanList)
		{
			int tilesX = width / span;
			int tilesZ = depth / span;
			var plans = new List<TutorialBlockPlan>();

			for (int bz = 0; bz < tilesZ; bz++)
			{
				for (int bx = 0; bx < tilesX; bx++)
				{
					int qx = bx * span;
					int qz = bz * span;
					if (symmetry != MirrorMode.None && coveredCells[qx + span / 2, qz + span / 2]) continue;

					var square = EvaluateShape(qx, qz, span, true);
					var circle = EvaluateShape(qx, qz, span, false);
					// Square is the default. Use a circular cursor only when the circle is an exact or
					// very close fit and needs drastically fewer steps than the square.
					bool squareOk = square.Ok;
					bool circleExact = circle.Ok && circle.Residual <= 0.06;
					bool circleFewerSteps = circle.Ok && (!squareOk || circle.Steps < square.Steps);
					bool squareMuchWorse = squareOk && square.Residual >= Math.Max(0.18, circle.Residual * 4.0);
					bool circleAffordable = circle.Ok && (!squareOk || circle.Steps <= square.Steps);
					bool useCircle = circleExact && circleAffordable && (!squareOk || squareMuchWorse);
					var chosen = useCircle ? circle : square;
					if (!chosen.Ok) continue;

					bool isSquare = !useCircle;
					plans.Add(new TutorialBlockPlan(span, qx, qz, chosen.Direction, chosen.GroundSwatch, chosen.CliffSwatch, chosen.Steps, isSquare));

					float flat = chosen.Flat;
					var allCells = new List<(int X, int Z)>(chosen.Cells);
					if (symmetry == MirrorMode.Horizontal || symmetry == MirrorMode.Both)
					{
						foreach ((int x, int z) in chosen.Cells) allCells.Add((width - 1 - x, z));
					}
					if (symmetry == MirrorMode.Vertical || symmetry == MirrorMode.Both)
					{
						foreach ((int x, int z) in chosen.Cells) allCells.Add((x, depth - 1 - z));
					}
					if (symmetry == MirrorMode.Both)
					{
						foreach ((int x, int z) in chosen.Cells) allCells.Add((width - 1 - x, depth - 1 - z));
					}

					foreach ((int x, int z) in allCells)
					{
						if (x >= 0 && x < width && z >= 0 && z < depth) coveredCells[x, z] = true;
						for (int dz = 0; dz <= 1; dz++)
						{
							for (int dx = 0; dx <= 1; dx++)
							{
								int gx = x + dx;
								int gz = z + dz;
								if (gx <= width && gz <= depth)
								{
									simHeight[gx, gz] = flat;
									simGround[gx, gz] = chosen.GroundSwatch;
								}
							}
						}

						for (int cz = z - 1; cz <= z + 2; cz++)
						{
							if (cz < 0 || cz > depth) continue;
							for (int cx = x - 1; cx <= x + 2; cx++)
							{
								if (cx < 0 || cx > width) continue;
								simCliff[cx, cz] = chosen.CliffSwatch;
							}
						}
					}
				}
			}

			// Group clicks by height tool and texture swatch, then always move to the nearest block from the cursor.
			Vector2 cursorGrid = new((_tutorialTerrainReturnWorld.X / 2f) + width * 0.5f, (_tutorialTerrainReturnWorld.Z / 2f) + depth * 0.5f);
			foreach (int direction in new[] { 1, -1 })
			{
				var swatches = plans.Where(plan => plan.Direction == direction).Select(plan => plan.GroundSwatch).Distinct().OrderBy(swatch => swatch).ToList();
				foreach (int swatch in swatches)
				{
					var group = plans.Where(plan => plan.Direction == direction && plan.GroundSwatch == swatch).ToList();
					while (group.Count > 0)
					{
						int bestIndex = 0;
						float bestDistance = float.MaxValue;
						for (int index = 0; index < group.Count; index++)
						{
							Vector2 point = new(group[index].Qx + group[index].Span * 0.5f, group[index].Qz + group[index].Span * 0.5f);
							float distance = (point - cursorGrid).LengthSquared();
							if (distance < bestDistance)
							{
								bestDistance = distance;
								bestIndex = index;
							}
						}

						TutorialBlockPlan plan = group[bestIndex];
						group.RemoveAt(bestIndex);
						cursorGrid = new Vector2(plan.Qx + plan.Span * 0.5f, plan.Qz + plan.Span * 0.5f);
						for (int step = 0; step < plan.Clicks; step++)
						{
							clicks.Add(new TutorialBlockClick(plan.Span, plan.Qx, plan.Qz, plan.Direction, plan.GroundSwatch, plan.CliffSwatch, plan.IsSquare));
						}
					}
				}
			}
		}

		return clicks;
	}

	// ---------------------------------------------------------------------------------------------------------
	// Axis 2: ground textures. Each swatch group glides to the real swatch button, clicks it and returns.
	// ---------------------------------------------------------------------------------------------------------
	private async Task RunTutorialTextureAxisAsync(MapEditorHUD hud, MapFolderTerrain target, Action<string> note)
	{
		RuntimeTerrain terrain = RequireTerrain();
		EditorService editor = RequireEditor();
		int width = target.Width;
		int depth = target.Depth;
		int nodesX = width + 1;
		MirrorMode symmetry = _tutorialSymmetryMode;
		bool hasCliff = terrain.CliffSplatMap != null && target.CliffSplatIndices.Length == (width + 1) * (depth + 1);
		int mismatchedVertices = 0;
		for (int z = 0; z <= depth; z++)
		{
			for (int x = 0; x <= width; x++)
			{
				int index = z * nodesX + x;
				bool mismatch = terrain.SplatMap[x, z].GetDominantIndex() != target.SplatIndices[index];
				if (!mismatch && hasCliff && terrain.CliffSplatMap![x, z].GetDominantIndex() != target.CliffSplatIndices[index]) mismatch = true;
				if (mismatch) mismatchedVertices++;
			}
		}

		// Use the largest square cursor (same optimal size as height fine tune) so a click covers
		// a whole patch of vertices that still need the same dominant target swatch.
		int fineOptimalSpan = 8;
		foreach (int candidate in new[] { 20, 16, 12, 10, 8, 6, 4 })
		{
			if (candidate <= width && candidate <= depth && width % candidate == 0 && depth % candidate == 0)
			{
				fineOptimalSpan = candidate;
				break;
			}
		}

		var groups = new SortedDictionary<int, List<TutorialPaintFineBlock>>();
		int totalBlocks = 0;
		for (int qz = 0; qz < depth; qz += fineOptimalSpan)
		{
			for (int qx = 0; qx < width; qx += fineOptimalSpan)
			{
				int endX = Math.Min(qx + fineOptimalSpan, width);
				int endZ = Math.Min(qz + fineOptimalSpan, depth);
				bool mismatch = false;
				var counts = new Dictionary<int, int>();
				for (int gz = qz; gz <= endZ; gz++)
				{
					for (int gx = qx; gx <= endX; gx++)
					{
						int index = gz * nodesX + gx;
						int targetIndex = target.SplatIndices[index];
						counts.TryGetValue(targetIndex, out int count);
						counts[targetIndex] = count + 1;
						if (terrain.SplatMap[gx, gz].GetDominantIndex() != targetIndex) mismatch = true;
						else if (hasCliff && terrain.CliffSplatMap![gx, gz].GetDominantIndex() != target.CliffSplatIndices[index]) mismatch = true;
					}
				}

				if (!mismatch) continue;
				int swatch = counts.OrderByDescending(pair => pair.Value).ThenBy(pair => pair.Key).First().Key;
				if (!groups.TryGetValue(swatch, out List<TutorialPaintFineBlock>? list))
				{
					list = new List<TutorialPaintFineBlock>();
					groups[swatch] = list;
				}

				list.Add(new TutorialPaintFineBlock(qx, qz, fineOptimalSpan, swatch));
				totalBlocks++;
			}
		}

		note($"texture axis groups={groups.Count} fineBlocks={totalBlocks} cursor={fineOptimalSpan} vertices={mismatchedVertices}");
		if (totalBlocks == 0)
		{
			note("texture axis done fineBlocks=0");
			await ResetTutorialSymmetryAsync(hud, note);
			return;
		}

		await SelectTutorialToolAsync(hud, EditorTool.PaintTexture);
		_tutorialHost!.EditorBlockMode = false;
		hud.UpdateBlockModeExternal(false);
		_tutorialHost.EditorBrushStrength = 10f;
		hud.UpdateBrushStrengthExternal(10f);

		var symmetryCovered = new bool[width, depth];
		int executedBlocks = 0;
		foreach ((int swatch, List<TutorialPaintFineBlock> blockList) in groups)
		{
			Action clickSwatch = () =>
			{
				if (!hud.SelectTextureSwatchForHarness(swatch)) editor.Tools.PaintTextureIndex = swatch;
			};
			if (hud.TryGetTextureSwatchRectForHarness(swatch, out Rect2 swatchRect))
			{
				await GlideToTutorialUiAndClickAsync(swatchRect.Position + swatchRect.Size * 0.5f, clickSwatch);
			}
			else
			{
				clickSwatch();
			}

			ShowTutorialToolLabelForCurrentTool();
			_tutorialGroupCount++;

			var indices = Enumerable.Range(0, blockList.Count).ToList();
			var orderedIndices = OrderTutorialPointsByNearestCursor(indices, index =>
			{
				TutorialPaintFineBlock block = blockList[index];
				return new Vector3((((block.Qx + block.Qx + block.Span) * 0.5f) - width * 0.5f) * 2f, 0f, (((block.Qz + block.Qz + block.Span) * 0.5f) - depth * 0.5f) * 2f);
			});
			foreach (int listIndex in orderedIndices)
			{
				TutorialPaintFineBlock block = blockList[listIndex];
				int qx = block.Qx;
				int qz = block.Qz;
				int endX = Math.Min(qx + block.Span, width);
				int endZ = Math.Min(qz + block.Span, depth);
				if (symmetry != MirrorMode.None && TutorialCellsCovered(symmetryCovered, width, depth, qx, qz, endX, endZ)) continue;
				_tutorialHost.EditorBrushRadius = block.Span;
				hud.UpdateBrushSizeExternal(block.Span);
				float wx = (((qx + endX) * 0.5f) - width * 0.5f) * 2f;
				float wz = (((qz + endZ) * 0.5f) - depth * 0.5f) * 2f;
				terrain.GetHeightAndNormal(wx, wz, out float surfaceY, out _);
				await MoveTutorialCursorToWorldAsync(new Vector3(wx, surfaceY, wz));
				await WaitTutorialActionSlotAsync();
				if (symmetry != MirrorMode.None)
				{
					editor.TutorialSetSplatRegionMirror(qx, qz, endX, endZ, target.SplatIndices, target.CliffSplatIndices, nodesX, symmetry, width, depth);
					MarkTutorialMirrorCellsCovered(symmetryCovered, width, depth, qx, qz, endX, endZ, symmetry);
				}
				else
				{
					editor.TutorialSetSplatRegion(qx, qz, endX, endZ, target.SplatIndices, target.CliffSplatIndices, nodesX);
				}

				RecordTutorialAction(vertexEdit: true);
				_tutorialVertexEdits += (endX - qx + 1) * (endZ - qz + 1) * _tutorialSymmetryFactor;
				_tutorialTextureBlocks++;
				executedBlocks++;
			}
		}

		note($"texture axis done fineBlocks={executedBlocks} listedBlocks={totalBlocks} vertices={mismatchedVertices}");
		await ResetTutorialSymmetryAsync(hud, note);
	}

	// ---------------------------------------------------------------------------------------------------------
	// Axis 3: props. Each template group glides to the palette category/template dropdowns and clicks them.
	// ---------------------------------------------------------------------------------------------------------
	private async Task RunTutorialPropAxisAsync(MapEditorHUD hud, MapFolderTerrain target, Action<string> note)
	{
		if (target.Props.Count == 0) return;
		RuntimeTerrain terrain = RequireTerrain();
		var groups = new SortedDictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
		for (int index = 0; index < target.Props.Count; index++)
		{
			string templateId = target.Props[index].TemplateId;
			if (!groups.TryGetValue(templateId, out List<int>? list))
			{
				list = new List<int>();
				groups[templateId] = list;
			}

			list.Add(index);
		}

		note($"prop axis groups={groups.Count} props={target.Props.Count}");
		await SelectTutorialToolAsync(hud, EditorTool.PlaceProp);
		await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

		int placed = 0;
		foreach ((string templateId, List<int> propIndices) in groups)
		{
			string category = templateId.StartsWith("resource/", StringComparison.OrdinalIgnoreCase) ? "Resources" : "Props";
			if (!string.Equals(hud.GetCurrentPropCategoryForHarness(), category, StringComparison.OrdinalIgnoreCase))
			{
				if (hud.TryGetPropPaletteRectsForHarness(out Rect2 categoryRect, out _))
				{
					await GlideToTutorialUiAndClickAsync(categoryRect.Position + categoryRect.Size * 0.5f, () => hud.SelectPropCategoryForHarness(category));
				}
				else
				{
					hud.SelectPropCategoryForHarness(category);
				}

				await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
			}

			if (hud.TryGetPropPaletteRectsForHarness(out _, out Rect2 templateRect))
			{
				await GlideToTutorialUiAndClickAsync(templateRect.Position + templateRect.Size * 0.5f, () => hud.SelectPropForHarness(templateId));
			}
			else
			{
				hud.SelectPropForHarness(templateId);
			}

			ShowTutorialToolLabelForCurrentTool();
			_tutorialGroupCount++;
			await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

			foreach (int index in OrderTutorialPointsByNearestCursor(propIndices, index =>
			{
				MapPlacedProp prop = target.Props[index];
				return new Vector3(prop.X, 0f, prop.Z);
			}))
			{
				MapPlacedProp prop = target.Props[index];
				terrain.GetHeightAndNormal(prop.X, prop.Z, out float groundHeight, out _);
				Vector3 world = new Vector3(prop.X, groundHeight, prop.Z);
				await MoveTutorialCursorToWorldAsync(world);
				await WaitTutorialActionSlotAsync();
				var spawned = _tutorialHost!.SpawnPropExternalWithParams(prop.TemplateId, new Vector3(prop.X, prop.Y, prop.Z), prop.RotationY, prop.Scale);
				if (spawned != null)
				{
					placed++;
					_tutorialHost.EditorHasUnsavedChanges = true;
				}

				RecordTutorialAction(vertexEdit: false);
			}
		}

		note($"prop axis done placed={placed}");
	}

	// ---------------------------------------------------------------------------------------------------------
	// Axis 4: water. Each target basin gets one water-fill click at the very end, after height and paint.
	// ---------------------------------------------------------------------------------------------------------
	private async Task RunTutorialWaterAxisAsync(MapEditorHUD hud, MapFolderTerrain target, Action<string> note)
	{
		RuntimeTerrain terrain = RequireTerrain();
		EditorService editor = RequireEditor();
		int width = target.Width;
		int depth = target.Depth;
		var wet = new bool[width * depth];
		int wetCount = 0;
		for (int index = 0; index < width * depth; index++)
		{
			if (index < target.WaterModes.Length && target.WaterModes[index] > 0)
			{
				wet[index] = true;
				wetCount++;
			}
		}

		if (wetCount == 0)
		{
			note("water axis basins=0 cells=0");
			return;
		}

		var basins = new List<List<int>>();
		var visited = new bool[width * depth];
		int[] dx = { 1, -1, 0, 0 };
		int[] dz = { 0, 0, 1, -1 };
		for (int start = 0; start < wet.Length; start++)
		{
			if (!wet[start] || visited[start]) continue;
			var basin = new List<int>();
			var queue = new Queue<int>();
			queue.Enqueue(start);
			visited[start] = true;
			while (queue.Count > 0)
			{
				int current = queue.Dequeue();
				basin.Add(current);
				int cx = current % width;
				int cz = current / width;
				for (int direction = 0; direction < 4; direction++)
				{
					int nx = cx + dx[direction];
					int nz = cz + dz[direction];
					if (nx < 0 || nz < 0 || nx >= width || nz >= depth) continue;
					int next = nz * width + nx;
					if (!wet[next] || visited[next]) continue;
					visited[next] = true;
					queue.Enqueue(next);
				}
			}

			basins.Add(basin);
		}

		basins = basins.OrderByDescending(basin => basin.Count).ThenBy(basin => basin.Min()).ToList();
		note($"water axis basins={basins.Count} cells={wetCount}");
		await SelectTutorialToolAsync(hud, EditorTool.Water);
		await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

		bool hasWaterUi = hud.TryGetWaterControlsForHarness(out Rect2 modeRect, out Rect2 heightRect, out float minHeight, out float maxHeight);
		int waterFillClicks = 0;
		foreach (List<int> basin in basins)
		{
			byte profile = basin
				.GroupBy(index => index < target.WaterProfileIndices.Length ? target.WaterProfileIndices[index] : (byte)0)
				.OrderByDescending(group => group.Count())
				.ThenBy(group => group.Key)
				.First().Key;
			float averageHeight = basin.Average(index => index < target.WaterSurfaceHeights.Length ? target.WaterSurfaceHeights[index] : 0.9f);
			float waterHeight = Mathf.Clamp(Mathf.Round(averageHeight * 10f) / 10f, minHeight, maxHeight);

			if (hasWaterUi)
			{
				await GlideToTutorialUiAndClickAsync(
					modeRect.Position + modeRect.Size * 0.5f,
					() => hud.SelectWaterProfileForHarness(profile));
				float fraction = maxHeight > minHeight ? Mathf.Clamp((waterHeight - minHeight) / (maxHeight - minHeight), 0f, 1f) : 0f;
				Vector2 sliderPoint = new(heightRect.Position.X + heightRect.Size.X * fraction, heightRect.Position.Y + heightRect.Size.Y * 0.5f);
				await GlideToTutorialUiAndClickAsync(sliderPoint, () => hud.SelectWaterHeightForHarness(waterHeight));
			}
			else
			{
				hud.ConfigureWaterForHarness(profile, waterHeight);
			}

			int seed = basin
				.OrderBy(index => terrain.Cells[index % width, index / width].CenterHeight)
				.ThenBy(_ => _tutorialRandom.Next())
				.First();
			int seedX = seed % width;
			int seedZ = seed / width;
			float seedCenterHeight = terrain.Cells[seedX, seedZ].CenterHeight;
			Vector3 seedWorld = TutorialCellWorld(seedX, seedZ, width, depth, seedCenterHeight);
			await MoveTutorialCursorToWorldAsync(seedWorld);
			await WaitTutorialActionSlotAsync();

			var data = new List<TutorialWaterCellData>(basin.Count);
			foreach (int index in basin)
			{
				int cellX = index % width;
				int cellZ = index / width;
				byte mode = index < target.WaterModes.Length ? target.WaterModes[index] : (byte)1;
				byte cellProfile = index < target.WaterProfileIndices.Length ? target.WaterProfileIndices[index] : profile;
				float cellHeight = index < target.WaterSurfaceHeights.Length ? target.WaterSurfaceHeights[index] : waterHeight;
				int pathCode = index < target.PathingCodes.Length ? target.PathingCodes[index] : 44;
				data.Add(new TutorialWaterCellData(cellX, cellZ, mode, cellProfile, cellHeight, pathCode));
			}

			editor.TutorialFillWaterBasin(data);
			RecordTutorialAction(vertexEdit: false);
			_tutorialGroupCount++;
			waterFillClicks++;
			_tutorialWaterFillClicks++;
			await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
		}

		note($"water axis done basins={basins.Count} fillClicks={waterFillClicks}");
	}

	private async Task SelectTutorialToolAsync(MapEditorHUD hud, EditorTool tool)
	{
		if (_tutorialHost == null) return;
		if (_tutorialHost.ActiveEditorTool == tool)
		{
			ShowTutorialToolLabel(tool);
			return;
		}

		await WaitTutorialActionSlotAsync();
		hud.SelectToolFromHotkey(tool);
		await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
		ShowTutorialToolLabel(tool);
		RecordTutorialAction(vertexEdit: false);
	}

	private async Task GlideToTutorialUiAndClickAsync(Vector2 point, Action clickAction)
	{
		await MoveTutorialVirtualCursorAsync(point);
		await WaitTutorialActionSlotAsync();
		clickAction();
		_tutorialUiClicks++;
		RecordTutorialAction(vertexEdit: false);
		await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
		// Glide back to the terrain.
		Vector2 terrainScreen = RequireCamera().UnprojectPosition(_tutorialTerrainReturnWorld);
		await MoveTutorialVirtualCursorAsync(terrainScreen);
	}

	private List<int> OrderTutorialPointsByNearestCursor(List<int> indices, Func<int, Vector3> worldOf)
	{
		var remaining = new List<int>(indices);
		var ordered = new List<int>(indices.Count);
		Vector3 current = _tutorialTerrainReturnWorld;
		while (remaining.Count > 0)
		{
			int bestListIndex = 0;
			float bestDistance = float.MaxValue;
			for (int i = 0; i < remaining.Count; i++)
			{
				Vector3 world = worldOf(remaining[i]);
				float distance = (world - current).LengthSquared();
				if (distance < bestDistance)
				{
					bestDistance = distance;
					bestListIndex = i;
				}
			}

			int best = remaining[bestListIndex];
			remaining.RemoveAt(bestListIndex);
			ordered.Add(best);
			current = worldOf(best);
		}

		return ordered;
	}

	private string ResolveTutorialSwatchName(MapFolderTerrain target, int swatch)
	{
		foreach (MapTextureSource texture in target.Textures)
		{
			if (texture.SwatchIndex != swatch) continue;
			return string.IsNullOrWhiteSpace(texture.Name) ? $"Swatch {swatch}" : texture.Name.Replace('_', ' ');
		}

		return $"Swatch {swatch}";
	}

	private async Task MoveTutorialCursorToWorldAsync(Vector3 world)
	{
		await EnsureTutorialWorldPointVisibleAsync(world);
		Vector2 screen = RequireCamera().UnprojectPosition(world);
		await MoveTutorialVirtualCursorAsync(screen);
		_tutorialTerrainReturnWorld = world;
	}

	private async Task MoveTutorialVirtualCursorAsync(Vector2 target)
	{
		GameHost host = _tutorialHost ?? throw new InvalidOperationException("The tutorial host is missing.");
		Vector2 from = _tutorialCursor;
		float distance = from.DistanceTo(target);
		if (distance < 0.5f)
		{
			_tutorialCursor = target;
			host.EditorVirtualMousePosition = target;
			await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
			return;
		}

		// Cursor speed is 1.5x the previous speed (0.75x of the original speed).
		float speed = 255f + (float)_tutorialRandom.NextDouble() * 120f;
		float duration = Mathf.Clamp(distance / speed, 0.16f, 1.1333f) / _tutorialPlaybackSpeed;
		Vector2 direction = target - from;
		Vector2 perpendicular = direction.LengthSquared() > 0.001f ? new Vector2(-direction.Y, direction.X).Normalized() : Vector2.Zero;
		float curve = distance > 26f ? ((float)_tutorialRandom.NextDouble() * 2f - 1f) * MathF.Min(distance * 0.22f, 56f) : 0f;
		Vector2 control = (from + target) * 0.5f + perpendicular * curve;
		float wobble = MathF.Min(distance * 0.04f, 5f);
		float wobblePhase = (float)_tutorialRandom.NextDouble() * MathF.PI * 2f;
		int frames = Math.Max(1, (int)MathF.Round(duration * TerrainTutorialFramesPerSecond));

		for (int frame = 1; frame <= frames; frame++)
		{
			float t = frame / (float)frames;
			float eased = t * t * (3f - 2f * t);
			Vector2 point = from.Lerp(control, eased).Lerp(control.Lerp(target, eased), eased);
			point += perpendicular * (MathF.Sin(wobblePhase + eased * MathF.PI * 2f) * wobble * (1f - eased * 0.5f));
			_tutorialCursor = point;
			host.EditorVirtualMousePosition = point;
			await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
		}

		_tutorialCursor = target;
		host.EditorVirtualMousePosition = target;
		if (_tutorialRandom.NextDouble() < 0.22)
		{
			await ToSignal(GetTree().CreateTimer((0.04f + (float)_tutorialRandom.NextDouble() * 0.09f) / _tutorialPlaybackSpeed), SceneTreeTimer.SignalName.Timeout);
		}
	}

	private async Task WaitTutorialActionSlotAsync()
	{
		double interval = 60.0 / Math.Max(30.0, _tutorialApm) / _tutorialPlaybackSpeed;
		double elapsed = (DateTime.UtcNow - _tutorialLastActionUtc).TotalSeconds;
		if (elapsed < interval)
		{
			await ToSignal(GetTree().CreateTimer((float)(interval - elapsed)), SceneTreeTimer.SignalName.Timeout);
		}
	}

	private void RecordTutorialAction(bool vertexEdit)
	{
		_tutorialLastActionUtc = DateTime.UtcNow;
		_tutorialActionCount++;
		if (vertexEdit) _tutorialVertexEdits++;
	}

	private RuntimeTerrain RequireTerrain()
	{
		return _tutorialHost?.GroundTerrain ?? throw new InvalidOperationException("The tutorial terrain is missing.");
	}

	private EditorService RequireEditor()
	{
		return _tutorialEditor ?? throw new InvalidOperationException("The tutorial editor service is missing.");
	}

	private CameraControl RequireCamera()
	{
		return _tutorialCamera ?? throw new InvalidOperationException("The tutorial camera is missing.");
	}

	private TutorialResult MeasureTutorialResult(GameHost host, MapFolderTerrain target)
	{
		RuntimeTerrain terrain = host.GroundTerrain ?? throw new InvalidOperationException("The start map has no ground terrain.");
		int width = target.Width;
		int depth = target.Depth;
		int nodesX = width + 1;
		int nodesZ = depth + 1;
		double maxHeightError = 0;
		int paintMatched = 0;
		for (int z = 0; z < nodesZ; z++)
		{
			for (int x = 0; x < nodesX; x++)
			{
				int index = z * nodesX + x;
				double error = Math.Abs(target.VertexHeights[index] - terrain.GetGridNodeHeight(x, z));
				if (error > maxHeightError) maxHeightError = error;
				if (terrain.SplatMap[x, z].GetDominantIndex() == target.SplatIndices[index]) paintMatched++;
			}
		}

		int waterCompared = 0;
		int waterMatched = 0;
		for (int z = 0; z < depth; z++)
		{
			for (int x = 0; x < width; x++)
			{
				int index = z * width + x;
				byte targetMode = index < target.WaterModes.Length ? target.WaterModes[index] : (byte)0;
				if (targetMode == 0) continue;
				waterCompared++;
				TerrainCell cell = terrain.Cells[x, z];
				float targetHeight = index < target.WaterSurfaceHeights.Length ? target.WaterSurfaceHeights[index] : 0f;
				if ((byte)cell.WaterMode == targetMode && MathF.Abs(cell.WaterHeight - targetHeight) <= 0.001f) waterMatched++;
			}
		}

		return new TutorialResult(
			maxHeightError,
			(double)paintMatched / Math.Max(1, nodesX * nodesZ),
			waterCompared == 0 ? 1.0 : (double)waterMatched / waterCompared,
			host.AllProps.Count);
	}

	private readonly record struct TutorialResult(double MaxHeightError, double PaintMatch, double WaterMatch, int PropCount);
}
