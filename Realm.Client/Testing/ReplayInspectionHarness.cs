using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using Godot;
using Realm.Client.Core;
using Realm.Client.ReplaySystem;
using Realm.Client.Services;
using Realm.Client.UI;
using Realm.Client.VFX;
using Realm.Ecs.Components.Core;
using Realm.Ecs.Components.Terrain;
using Realm.MapGeneration;
using Realm.Shared.Metadata;
using Realm.Shared.Services;

using ReplayDocument = Realm.MapGeneration.TerrainTutorialReplay;

namespace Realm.Client.Testing;

[GlobalClass]
public partial class ReplayInspectionHarness : Node
{
	private partial class InputObserver : Node
	{
		public List<ObservedEvent> Events = new();
		public bool Observing;
		public InputObserver? RootObserver;
		public Window? SourceWindow;

		public override void _Ready()
		{
			SetProcessInput(true);
		}

		public override void _Input(InputEvent @event)
		{
			if (!(RootObserver?.Observing ?? Observing)) return;
			TerrainTutorialInputEvent? input = SerializeInputEvent(@event, SourceWindow);
			if (input == null) return;
			GameHost? host = GameContext.Host;
			TerrainTutorialToolConfig config = host != null ? CaptureConfig(host) : new TerrainTutorialToolConfig();
			Events.Add(new ObservedEvent
			{
				Input = input,
				Tool = host?.ActiveEditorTool.ToString() ?? string.Empty,
				Hash = host != null ? config.ComputeHash() : string.Empty,
				FullConfig = DescribeConfigValues(config),
				Config = config,
				ExtendedState = CaptureExtendedState(),
				WallTime = Time.GetTicksMsec() / 1000.0
			});
		}
	}

	private class ObservedEvent
	{
		public TerrainTutorialInputEvent Input = new();
		public string Tool = string.Empty;
		public string Hash = string.Empty;
		public string FullConfig = string.Empty;
		public TerrainTutorialToolConfig Config = new();
		public string ExtendedState = string.Empty;
		public double WallTime;
	}

	private class PhaseRecord
	{
		public int Index;
		public string Name = string.Empty;
		public string Operation = string.Empty;
		public string Kind = string.Empty;
		public int OperationIndex;
		public int BoundaryIndex;
		public double BoundaryTime;
		public string OriginalPath = string.Empty;
		public string PlaybackPath = string.Empty;
		public string OriginalTool = string.Empty;
		public string OriginalHash = string.Empty;
		public string OriginalConfig = string.Empty;
		public string OriginalCamera = string.Empty;
		public string OriginalDigest = string.Empty;
		public string PlaybackToolAtCapture = string.Empty;
		public string PlaybackConfig = string.Empty;
		public string PlaybackCamera = string.Empty;
		public string PlaybackDigest = string.Empty;
		public double PlaybackElapsedAtCapture;
		public int PlaybackEventIndexAtCapture;
		public bool PlaybackFinishedOverlay;
		public bool PlaybackCaptured;
		public DiffResult Diff = new();
	}

	private class OperationRecord
	{
		public int Index;
		public string Name = string.Empty;
		public string ExpectedTool = string.Empty;
		public string ConfigSummary = string.Empty;
		public string ActionDescription = string.Empty;
		public string ActionViewport = string.Empty;
		public string ActionWorld = string.Empty;
		public int ConfigPhaseIndex = -1;
		public int EffectPhaseIndex = -1;
		public int ActionStartEventIndex;
		public int ActionEndEventIndex;
		public string ExpectedActionTool = string.Empty;
		public string ExpectedActionHash = string.Empty;
		public bool ActionRecordedCorrectly;
		public string ActionRecordCheck = string.Empty;
		public string BeforeDigest = string.Empty;
		public string AfterDigest = string.Empty;
		public string DigestChanges = string.Empty;
		public bool VisualChanged;
		public List<string> Notes = new();
	}

	private class DigestSnapshot
	{
		public string HeightHash = string.Empty;
		public float MinHeight;
		public float MaxHeight;
		public int WaterCells;
		public string WaterHash = string.Empty;
		public int NonZeroPathingCells;
		public string PathingHash = string.Empty;
		public string GroundHash = string.Empty;
		public string CliffHash = string.Empty;
		public int Units;
		public int Props;
		public int Decals;
		public int Vfx;
		public int LootItems;
		public string ObjectTransformHash = string.Empty;
		public int Coordinates;
		public string Selection = string.Empty;
		public bool ClipboardHasArea;
		public int ClipboardWidth;
		public int ClipboardDepth;

		public string ToSummary()
		{
			return $"h[{HeightHash} {MinHeight:F2}..{MaxHeight:F2}] water[{WaterCells} {WaterHash}] path[{NonZeroPathingCells} {PathingHash}] ground[{GroundHash}] cliff[{CliffHash}] objs[{Units},{Props},{Decals},{Vfx},{LootItems} {ObjectTransformHash}] coords[{Coordinates}] sel[{Selection}] clip[{ClipboardHasArea}:{ClipboardWidth}x{ClipboardDepth}]";
		}

		public string DescribeChanges(DigestSnapshot other)
		{
			List<string> changes = new();
			if (HeightHash != other.HeightHash) changes.Add($"height {MinHeight:F2}..{MaxHeight:F2} -> {other.MinHeight:F2}..{other.MaxHeight:F2}");
			if (WaterCells != other.WaterCells || WaterHash != other.WaterHash) changes.Add($"water cells {WaterCells}->{other.WaterCells} hash {WaterHash}->{other.WaterHash}");
			if (NonZeroPathingCells != other.NonZeroPathingCells || PathingHash != other.PathingHash) changes.Add($"pathing cells {NonZeroPathingCells}->{other.NonZeroPathingCells}");
			if (GroundHash != other.GroundHash) changes.Add("ground splat changed");
			if (CliffHash != other.CliffHash) changes.Add("cliff splat changed");
			if (Units != other.Units) changes.Add($"units {Units}->{other.Units}");
			if (Props != other.Props) changes.Add($"props {Props}->{other.Props}");
			if (Decals != other.Decals) changes.Add($"decals {Decals}->{other.Decals}");
			if (Vfx != other.Vfx) changes.Add($"vfx {Vfx}->{other.Vfx}");
			if (LootItems != other.LootItems) changes.Add($"loot {LootItems}->{other.LootItems}");
			if (ObjectTransformHash != other.ObjectTransformHash && Units == other.Units && Props == other.Props && Decals == other.Decals && Vfx == other.Vfx && LootItems == other.LootItems) changes.Add("object transforms changed");
			if (Coordinates != other.Coordinates) changes.Add($"coordinates {Coordinates}->{other.Coordinates}");
			if (Selection != other.Selection) changes.Add($"selection {Selection}->{other.Selection}");
			if (ClipboardHasArea != other.ClipboardHasArea || ClipboardWidth != other.ClipboardWidth || ClipboardDepth != other.ClipboardDepth) changes.Add($"clipboard {ClipboardHasArea}:{ClipboardWidth}x{ClipboardDepth}->{other.ClipboardHasArea}:{other.ClipboardWidth}x{other.ClipboardDepth}");
			return changes.Count == 0 ? "none" : string.Join("; ", changes);
		}
	}

	private class DiffResult
	{
		public bool Compared;
		public int Width;
		public int Height;
		public int DiffPixels;
		public double DiffPercent;
		public double MaskedDiffPercent;
		public int MaskedDiffPixels;
		public double MeanAbsDiff;
		public int MaxChannelDiff;
		public string DiffBounds = "none";
		public string MaskedDiffBounds = "none";
	}

	private struct TerrainPoint
	{
		public Vector2 Viewport;
		public Vector3 World;
	}

	private readonly List<string> _lines = new();
	private readonly List<PhaseRecord> _phases = new();
	private readonly List<OperationRecord> _operations = new();
	private readonly Dictionary<string, int> _exerciseCounts = new();
	private readonly HashSet<string> _exercised = new();
	private readonly List<string> _randomLog = new();
	private readonly List<TerrainPoint> _featurePoints = new();
	private readonly List<Node3D> _placedPickables = new();
	private string _outputDirectory = string.Empty;
	private string _workMap = string.Empty;
	private string _replayPath = string.Empty;
	private string _replayCopyPath = string.Empty;
	private string _snapshotDirectory = string.Empty;
	private string _originalReplayBaseName = string.Empty;
	private string _playbackWorkingDirectory = string.Empty;
	private string _beforeReplayListing = string.Empty;
	private string _afterReplayListing = string.Empty;
	private Random _random = new(20261228);
	private InputObserver _observer = null!;
	private readonly List<InputObserver> _windowObservers = new();
	private SceneTree? _observerTree;
	private string _originalFinalConfigState = string.Empty;
	private DigestSnapshot? _originalFinalDigest;
	private MapEditorHUD _hud = null!;
	private GameHost _host = null!;
	private ScrollContainer? _rightScroll;
	private ScrollContainer? _leftScroll;
	private Vector2 _lastMouseWindow;
	private ReplayDocument? _replay;
	private TerrainTutorialEditorState? _expectedEditorState;
	private TerrainTutorialCameraState? _expectedCameraState;
	private string _initialMapDigest = string.Empty;
	private string _snapshotMapDigest = string.Empty;
	private int _seed = 20261228;
	private double _recordingStartWall;
	private int _initialMissingControlIssues;
	private MapEditorReplayPlayback? _playback;
	private FieldInfo? _playbackElapsedField;
	private FieldInfo? _playbackEventIndexField;
	private FieldInfo? _playbackPlayingField;
	private FieldInfo? _playbackFinishedField;
	private FieldInfo? _playbackWorkingDirectoryField;
	private Rect2 _feedbackRect = new(0, 0, 0, 0);
	private Rect2 _finishedPanelRect = new(740, 900, 440, 180);
	private bool _observerMismatch;
	private int _observerMismatchCount;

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
			Directory.CreateDirectory(Path.Combine(_outputDirectory, "orig"));
			Directory.CreateDirectory(Path.Combine(_outputDirectory, "playback"));
			_workMap = Path.Combine(_outputDirectory, "work-map");
			CopyDirectory(@"D:\git\Realm\Realm\MapTemplate", _workMap);
			SeedTestTemplates(_workMap);
			await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
			await StartEditorAsync();
			EditorPointer.Reset();
			GameContext.MapEditorReplayService.StopRecording(false);
			await ToSignal(GetTree().CreateTimer(4.2), SceneTreeTimer.SignalName.Timeout);
			await SetupRecordingAsync();
			await RunOperationsAsync();
			await StopAndVerifyReplayAsync();
			await RunPlaybackAsync();
			CompareAllScreenshots();
			await CleanupReplayFilesAsync();
			exitCode = _observerMismatch ? 1 : 0;
		}
		catch (Exception exception)
		{
			AddLine($"EXCEPTION {exception}");
		}
		finally
		{
			try
			{
				if (GameContext.MapEditorReplayService.IsRecording)
				{
					GameContext.MapEditorReplayService.StopRecording();
				}
			}
			catch
			{
			}

			EditorPointer.Reset();
			AddLine($"exit_code={exitCode}");
			WriteReports(exitCode);
			GetTree().Quit(exitCode);
		}
	}

	private void ParseArguments()
	{
		foreach (string argument in OS.GetCmdlineUserArgs())
		{
			if (argument.StartsWith("--output=", StringComparison.Ordinal))
			{
				_outputDirectory = argument.Substring("--output=".Length);
			}
			else if (argument.StartsWith("--seed=", StringComparison.Ordinal) && int.TryParse(argument.Substring("--seed=".Length), out int parsedSeed))
			{
				_seed = parsedSeed;
			}
		}

		_random = new Random(_seed);
		AddLine($"seed={_seed} output={_outputDirectory}");
	}

	private static void SeedTestTemplates(string workMap)
	{
		MapMetadata metadata = MapFileService.LoadMetadata(workMap);
		metadata.MapProperties.GrassVisibilityRange = 1f;
		metadata.AddOrUpdateVfx(new VfxAttachmentConfig
		{
			VfxId = "vfx/arcane_surge",
			Name = "Arcane Surge",
			PrimitiveType = VfxPrimitiveType.VortexDisc,
			PlacementMode = VfxPlacementMode.SurfaceSnap,
			BaseTexture = "arcane_surge_sheet.rtex",
			NoiseTexture = "procedural_noise_1.rtex"
		});
		metadata.AddOrUpdateVfx(new VfxAttachmentConfig
		{
			VfxId = "vfx/blaze_streak",
			Name = "Blaze Streak",
			PrimitiveType = VfxPrimitiveType.FunnelCone,
			PlacementMode = VfxPlacementMode.SurfaceSnap,
			BaseTexture = "blaze_streak_sheet.rtex",
			NoiseTexture = "procedural_noise_2.rtex"
		});
		metadata.AddOrUpdateItem(new ItemMetadata
		{
			TemplateID = "item/test_relic",
			Name = "Test Relic",
			Description = "Replay inspection relic.",
			ItemClass = "consumable",
			CanDrop = true,
			ChargeCount = 1
		});
		metadata.AddOrUpdateItem(new ItemMetadata
		{
			TemplateID = "item/test_elixir",
			Name = "Test Elixir",
			Description = "Replay inspection elixir.",
			ItemClass = "consumable",
			CanDrop = true,
			ChargeCount = 1
		});
		MapFileService.SaveMetadata(workMap, metadata);
	}

	private async Task SetupRecordingAsync()
	{
		_hud = GameContext.MapEditorHud!;
		_host = GameContext.Host!;
		_rightScroll = _hud.GetNodeOrNull<ScrollContainer>("RightSlidePanel/RightScroll");
		_leftScroll = _hud.GetNodeOrNull<ScrollContainer>("LeftSlidePanel/LeftScroll");
		Label? feedback = FindNamedDescendant<Label>(_hud, "FeedbackLabel");
		if (feedback != null)
		{
			_feedbackRect = feedback.GetGlobalRect();
			if (_feedbackRect.Size.X < 10f || _feedbackRect.Size.Y < 5f)
			{
				_feedbackRect = new Rect2(520, 315, 880, 55);
			}
		}

		_initialMapDigest = ComputeDirectoryDigest(_workMap);
		_expectedEditorState = CaptureExpectedEditorState();
		_expectedCameraState = CaptureExpectedCameraState();
		_observationSetup();
		AttachObservers();
		await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
		_observer.Observing = true;
		_recordingStartWall = Time.GetTicksMsec() / 1000.0;
		if (!GameContext.MapEditorReplayService.StartRecording(GameContext.EditorService._editingDirectory))
		{
			throw new InvalidOperationException("Could not start editor replay recording.");
		}

		_replayPath = GameContext.MapEditorReplayService.CurrentReplayPath;
		_originalReplayBaseName = Path.GetFileNameWithoutExtension(_replayPath);
		_replayCopyPath = Path.Combine(_outputDirectory, "recorded.replay.json");
		_beforeReplayListing = ListReplayDirectory();
		AddLine($"recording_started path={_replayPath} tool={_host.ActiveEditorTool} hash={CaptureConfig(_host).ComputeHash()} feedback_rect={_feedbackRect}");
	}

	private void _observationSetup()
	{
	}

	private void AttachObservers()
	{
		DetachObservers();
		SceneTree tree = GetTree();
		_observerTree = tree;
		_observer = new InputObserver
		{
			Name = "ReplayTestInputObserver",
			Events = new List<ObservedEvent>()
		};
		tree.Root.AddChild(_observer);
		AttachObserversToWindows(tree.Root);
		tree.NodeAdded += OnObserverTreeNodeAdded;
	}

	private void AttachObserversToWindows(Node node)
	{
		if (node != _observerTree?.Root && node is Window window)
		{
			AddWindowObserver(window);
		}

		foreach (Node child in node.GetChildren(true))
		{
			AttachObserversToWindows(child);
		}
	}

	private void OnObserverTreeNodeAdded(Node node)
	{
		if (node is not Window window || window == _observerTree?.Root)
		{
			return;
		}

		AddWindowObserver(window);
	}

	private void AddWindowObserver(Window window)
	{
		InputObserver observer = new()
		{
			Name = "ReplayTestWindowInputObserver",
			Events = _observer.Events,
			RootObserver = _observer,
			SourceWindow = window
		};
		window.AddChild(observer);
		_windowObservers.Add(observer);
	}

	private void DetachObservers()
	{
		if (_observerTree != null)
		{
			_observerTree.NodeAdded -= OnObserverTreeNodeAdded;
			_observerTree = null;
		}

		foreach (InputObserver observer in _windowObservers)
		{
			if (!GodotObject.IsInstanceValid(observer)) continue;
			observer.GetParent()?.RemoveChild(observer);
			observer.QueueFree();
		}

		_windowObservers.Clear();
		if (_observer != null && GodotObject.IsInstanceValid(_observer))
		{
			_observer.Observing = false;
			_observer.GetParent()?.RemoveChild(_observer);
			_observer.QueueFree();
		}
	}

	private async Task RunOperationsAsync()
	{
		await RunTerrainOperationAsync("Raise", "BtnRaise", 0, async op =>
		{
			await RandomizeBrushAsync(op, forceBlockOn: true);
			await RandomizeTextureAsync(op, fullCheckboxes: true);
			await MarkPhaseAsync(op, "config");
			var before = BeginAction(op);
			TerrainPoint point = PickRandomTerrainPoint();
			op.ActionViewport = point.Viewport.ToString();
			op.ActionWorld = FormatWorld(point.World);
			AddFeaturePoint(point);
			await TerrainClickAsync(point.Viewport, 6);
			EndAction(op, before, "held click");
			await MarkPhaseAsync(op, "effect");
		});

		await RunTerrainOperationAsync("Lower", "BtnLower", 0, async op =>
		{
			await RandomizeBrushAsync(op, forceBlockOn: false);
			await RandomizeTextureAsync(op, fullCheckboxes: true);
			await MarkPhaseAsync(op, "config");
			var before = BeginAction(op);
			TerrainPoint point = PickRandomTerrainPoint();
			op.ActionViewport = point.Viewport.ToString();
			op.ActionWorld = FormatWorld(point.World);
			AddFeaturePoint(point);
			await TerrainClickAsync(point.Viewport, 6);
			EndAction(op, before, "held click");
			await MarkPhaseAsync(op, "effect");
		});

		await RunTerrainOperationAsync("Noise", "BtnNoise", 0, async op =>
		{
			await RandomizeBrushAsync(op, forceBlockOn: false);
			await RandomizeTextureAsync(op, fullCheckboxes: false);
			await MarkPhaseAsync(op, "config");
			var before = BeginAction(op);
			TerrainPoint point = PickRandomTerrainPoint(preferFeature: true);
			op.ActionViewport = point.Viewport.ToString();
			op.ActionWorld = FormatWorld(point.World);
			AddFeaturePoint(point);
			await TerrainClickAsync(point.Viewport, 6);
			EndAction(op, before, "held click");
			await MarkPhaseAsync(op, "effect");
		});

		await RunTerrainOperationAsync("Height", "BtnHeight", 0, async op =>
		{
			await RandomizeBrushAsync(op, forceBlockOn: false);
			await RandomizeTextureAsync(op, fullCheckboxes: false);
			await MarkPhaseAsync(op, "config");
			var before = BeginAction(op);
			TerrainPoint point = PickRandomTerrainPoint(preferFeature: true);
			op.ActionViewport = point.Viewport.ToString();
			op.ActionWorld = FormatWorld(point.World);
			AddFeaturePoint(point);
			await TerrainClickAsync(point.Viewport, 5);
			EndAction(op, before, "held click");
			await MarkPhaseAsync(op, "effect");
		});

		await RunTerrainOperationAsync("Plateau", "BtnPlateau", 0, async op =>
		{
			await RandomizeBrushAsync(op, forceBlockOn: false);
			await RandomizeTextureAsync(op, fullCheckboxes: false);
			await MarkPhaseAsync(op, "config");
			var before = BeginAction(op);
			TerrainPoint point = PickRandomTerrainPoint(preferFeature: true);
			op.ActionViewport = point.Viewport.ToString();
			op.ActionWorld = FormatWorld(point.World);
			await TerrainClickAsync(point.Viewport, 6);
			EndAction(op, before, "held click");
			await MarkPhaseAsync(op, "effect");
		});

		await RunTerrainOperationAsync("Smooth", "BtnSmooth", 0, async op =>
		{
			await RandomizeBrushAsync(op, forceBlockOn: false);
			await RandomizeTextureAsync(op, fullCheckboxes: false);
			await MarkPhaseAsync(op, "config");
			var before = BeginAction(op);
			TerrainPoint point = PickRandomTerrainPoint(preferFeature: true);
			op.ActionViewport = point.Viewport.ToString();
			op.ActionWorld = FormatWorld(point.World);
			await TerrainClickAsync(point.Viewport, 6);
			EndAction(op, before, "held click");
			await MarkPhaseAsync(op, "effect");
		});

		await RunTerrainOperationAsync("Ramp", "BtnRamp", 0, async op =>
		{
			await RandomizeBrushAsync(op, forceBlockOn: false);
			await RandomizeTextureAsync(op, fullCheckboxes: false);
			await MarkPhaseAsync(op, "config");
			var before = BeginAction(op);
			TerrainPoint first = PickRandomTerrainPoint(preferFeature: true);
			TerrainPoint second = PickRandomTerrainPoint();
			if (second.Viewport.DistanceTo(first.Viewport) < 80f)
			{
				second = PickRandomTerrainPoint();
			}

			op.ActionViewport = $"{first.Viewport}->{second.Viewport}";
			op.ActionWorld = $"{FormatWorld(first.World)}->{FormatWorld(second.World)}";
			await TerrainClickAsync(first.Viewport, 2);
			await WaitSecondsAsync(0.12);
			await TerrainClickAsync(second.Viewport, 2);
			EndAction(op, before, "two clicks");
			await MarkPhaseAsync(op, "effect");
		});

		await RunTerrainOperationAsync("Water", "BtnWater", 0, async op =>
		{
			await RandomizeWaterAsync(op);
			await RandomizeTextureAsync(op, fullCheckboxes: false);
			await MarkPhaseAsync(op, "config");
			var before = BeginAction(op);
			TerrainPoint point = PickRandomTerrainPoint(preferFeature: true);
			op.ActionViewport = point.Viewport.ToString();
			op.ActionWorld = FormatWorld(point.World);
			await TerrainClickAsync(point.Viewport, 3);
			EndAction(op, before, "click");
			await MarkPhaseAsync(op, "effect");
		});

		await RunTerrainOperationAsync("HeightFill", "BtnHeightFill", 0, async op =>
		{
			await RandomizeBrushAsync(op, forceBlockOn: false);
			await MarkPhaseAsync(op, "config");
			var before = BeginAction(op);
			TerrainPoint point = PickRandomTerrainPoint(preferFeature: true);
			op.ActionViewport = point.Viewport.ToString();
			op.ActionWorld = FormatWorld(point.World);
			await TerrainClickAsync(point.Viewport, 3);
			EndAction(op, before, "click");
			await MarkPhaseAsync(op, "effect");
		});

		await RunTerrainOperationAsync("PaintTexture", "BtnTextureBrush", 1, async op =>
		{
			await RandomizeBrushAsync(op, forceBlockOn: false);
			await RandomizeTextureAsync(op, fullCheckboxes: true);
			await MarkPhaseAsync(op, "config");
			var before = BeginAction(op);
			TerrainPoint point = PickRandomTerrainPoint(preferFeature: true);
			op.ActionViewport = point.Viewport.ToString();
			op.ActionWorld = FormatWorld(point.World);
			AddFeaturePoint(point);
			await TerrainClickAsync(point.Viewport, 6);
			EndAction(op, before, "held click");
			await MarkPhaseAsync(op, "effect");
		});

		await RunTerrainOperationAsync("FloodFill", "BtnFloodFill", 1, async op =>
		{
			await RandomizeBrushAsync(op, forceBlockOn: false);
			await RandomizeTextureAsync(op, fullCheckboxes: true);
			await MarkPhaseAsync(op, "config");
			var before = BeginAction(op);
			TerrainPoint point = PickRandomTerrainPoint(preferFeature: true);
			op.ActionViewport = point.Viewport.ToString();
			op.ActionWorld = FormatWorld(point.World);
			await TerrainClickAsync(point.Viewport, 3);
			EndAction(op, before, "click");
			await MarkPhaseAsync(op, "effect");
		});

		await RunTerrainOperationAsync("PaintPathing", "BtnPathingBrush", 2, async op =>
		{
			await RandomizeBrushAsync(op, forceBlockOn: false);
			await RandomizePathingAsync(op);
			await MarkPhaseAsync(op, "config");
			var before = BeginAction(op);
			TerrainPoint point = PickRandomTerrainPoint(preferFeature: true);
			op.ActionViewport = point.Viewport.ToString();
			op.ActionWorld = FormatWorld(point.World);
			await TerrainClickAsync(point.Viewport, 6);
			EndAction(op, before, "held click");
			await MarkPhaseAsync(op, "effect");
		});

		await RunTerrainOperationAsync("FloodFillPathing", "BtnFloodFillPathing", 2, async op =>
		{
			await RandomizeBrushAsync(op, forceBlockOn: false);
			await RandomizePathingAsync(op);
			await MarkPhaseAsync(op, "config");
			var before = BeginAction(op);
			TerrainPoint point = PickRandomTerrainPoint(preferFeature: true);
			op.ActionViewport = point.Viewport.ToString();
			op.ActionWorld = FormatWorld(point.World);
			await TerrainClickAsync(point.Viewport, 3);
			EndAction(op, before, "click");
			await MarkPhaseAsync(op, "effect");
		});

		await RunDrawCoordinateOperationAsync();
		await RunPlacementOperationAsync("PlaceProp", "Props", 3, false);
		await RunPlacementOperationAsync("PlacePropClump", "Props", 3, true);
		await RunPlacementOperationAsync("PlaceUnit", "Units", 0, false);
		await RunPlacementOperationAsync("PlaceBuilding", "Buildings", 1, false);
		await RunPlacementOperationAsync("PlaceResource", "Resources", 2, false);
		await RunPlacementOperationAsync("PlaceDecal", "Decals", 4, false);
		await RunPlacementOperationAsync("PlaceVfx", "VFX", 5, false);
		await RunPlacementOperationAsync("PlaceItem", "Items", 6, false);
		await RunSelectMoveOperationAsync();
		await RunDeleteObjectOperationAsync();
		await RunEyedropperOperationAsync();
		await RunSelectAreaAndCopyOperationsAsync();
		await RunPasteOperationAsync();
		await RunEraseAreaOperationAsync();
		await RunMeasureOperationAsync();
	}

	private async Task RunTerrainOperationAsync(string name, string buttonName, int moduleIndex, Func<OperationRecord, Task> body)
	{
		OperationRecord op = BeginOperation(name, ToolNameForButton(buttonName));
		await EnsureModuleAsync(moduleIndex);
		await ClickNamedButtonAsync(buttonName);
		await WaitFramesAsync(2);
		await body(op);
	}

	private static string ToolNameForButton(string buttonName)
	{
		return buttonName switch
		{
			"BtnRaise" => "Raise",
			"BtnLower" => "Lower",
			"BtnNoise" => "Noise",
			"BtnHeight" => "Height",
			"BtnPlateau" => "Plateau",
			"BtnSmooth" => "Smooth",
			"BtnRamp" => "Ramp",
			"BtnWater" => "Water",
			"BtnHeightFill" => "HeightFill",
			"BtnTextureBrush" => "PaintTexture",
			"BtnFloodFill" => "FloodFill",
			"BtnPathingBrush" => "PaintPathing",
			"BtnFloodFillPathing" => "FloodFillPathing",
			_ => string.Empty
		};
	}

	private async Task RunDrawCoordinateOperationAsync()
	{
		OperationRecord op = BeginOperation("DrawCoordinate", "DrawCoordinate");
		await EnsureModuleAsync(4);
		await ClickNamedButtonAsync("BtnDrawCoordinate");
		await WaitFramesAsync(2);
		op.ConfigSummary = DescribeCurrentState();
		await MarkPhaseAsync(op, "config");
		var before = BeginAction(op);
		TerrainPoint first = PickRandomTerrainPoint();
		Vector2 second = new(
			Mathf.Clamp(first.Viewport.X + 80f + (float)_random.NextDouble() * 160f, 420f, 1480f),
			Mathf.Clamp(first.Viewport.Y + 60f + (float)_random.NextDouble() * 120f, 150f, 950f));
		op.ActionViewport = $"{first.Viewport}->{second}";
		op.ActionWorld = FormatWorld(first.World);
		await TerrainDragAsync(first.Viewport, second, 3);
		await WaitSecondsAsync(0.15);
		LineEdit? nameInput = FindNamedDescendant<LineEdit>(_hud, "TxtCoordinateName");
		Button? commitButton = FindNamedDescendant<Button>(_hud, "BtnCommitCoordinate");
		int coordinatesBefore = GameContext.EditorService.EditorCoordinates.Count;
		string coordinateName = $"zone{_random.Next(100, 999)}";
		if (nameInput != null && commitButton != null && commitButton.IsVisibleInTree())
		{
			op.Notes.Add($"coordinate_input_focus={nameInput.HasFocus()} visible={nameInput.IsVisibleInTree()}");
			await TypeTextAsync(coordinateName);
			await WaitFramesAsync(2);
			op.Notes.Add($"coordinate_text='{nameInput.Text}' expected='{coordinateName}'");
			await ClickControlAsync(commitButton);
			await WaitFramesAsync(3);
		}
		else
		{
			op.Notes.Add("coordinate naming panel not found");
		}

		int coordinatesAfter = GameContext.EditorService.EditorCoordinates.Count;
		op.Notes.Add($"coordinates {coordinatesBefore}->{coordinatesAfter} typed={coordinateName}");
		EndAction(op, before, "drag and commit coordinate");
		await MarkPhaseAsync(op, "effect");
	}

	private async Task RunPlacementOperationAsync(string name, string categoryName, int categoryIndex, bool forceClump)
	{
		OperationRecord op = BeginOperation(name, "Placement");
		await EnsureModuleAsync(3);
		await ClickNamedButtonAsync("BtnSelectMove");
		await ClickNamedButtonAsync("BtnAddObject");
		await WaitFramesAsync(2);
		OptionButton? categoryOption = FindNamedDescendant<OptionButton>(_hud, "OptCategory");
		if (categoryOption != null && categoryOption.IsVisibleInTree())
		{
			if (categoryOption.Selected != categoryIndex)
			{
				await SetOptionIndexAsync(categoryOption, "OptCategory", categoryIndex);
			}
			else
			{
				RecordSetting("OptCategory", $"unchanged={categoryIndex}");
			}
		}
		else
		{
			AddLine($"WARN category option not visible for {name}");
		}

		await WaitFramesAsync(3);
		OptionButton? itemOption = FindNamedDescendant<OptionButton>(_hud, "OptCategoryItems");
		int itemCount = itemOption?.ItemCount ?? 0;
		if (itemOption != null && itemCount > 0)
		{
			int itemIndex = _random.Next(itemCount);
			if (itemCount > 1 && itemIndex == itemOption.Selected)
			{
				itemIndex = (itemIndex + 1) % itemCount;
			}

			await SetOptionIndexAsync(itemOption, "OptCategoryItems", itemIndex);
			await WaitFramesAsync(2);
			op.Notes.Add($"category={categoryName} items={itemCount} selected={itemIndex} text='{itemOption.GetItemText(itemOption.Selected)}' placeId='{_host.ActivePlaceId}'");
		}
		else
		{
			op.Notes.Add($"category={categoryName} empty items; no template available");
		}

		string expectedTool = _host.ActiveEditorTool.ToString();
		op.ExpectedTool = expectedTool;
		op.Notes.Add($"active_tool_after_palette={expectedTool}");
		await RandomizePlacementAsync(op, forceClump);
		if (VisibleNode("BrushAccordion"))
		{
			await RandomizeBrushAsync(op, forceBlockOn: false);
		}

		op.ConfigSummary = DescribeCurrentState();
		await MarkPhaseAsync(op, "config");
		var before = BeginAction(op);
		TerrainPoint point = PickRandomTerrainPoint(preferFeature: false);
		op.ActionViewport = point.Viewport.ToString();
		op.ActionWorld = FormatWorld(point.World);
		int unitsBefore = _host.AllUnits.Count;
		int propsBefore = _host.AllProps.Count;
		int decalsBefore = _host.AllDecals.Count;
		int vfxBefore = _host.AllVfx.Count;
		int lootBefore = _host.AllLootItems.Count;
		await TerrainClickAsync(point.Viewport, forceClump ? 8 : 4);
		await WaitSecondsAsync(0.05);
		EndAction(op, before, forceClump ? "held clump click" : "click");
		CollectNewPickables(unitsBefore, propsBefore, decalsBefore, vfxBefore, lootBefore, op);
		await MarkPhaseAsync(op, "effect");
	}

	private void CollectNewPickables(int unitsBefore, int propsBefore, int decalsBefore, int vfxBefore, int lootBefore, OperationRecord op)
	{
		if (_host.AllUnits.Count > unitsBefore)
		{
			for (int index = unitsBefore; index < _host.AllUnits.Count; index++) _placedPickables.Add(_host.AllUnits[index]);
			op.Notes.Add($"new units={_host.AllUnits.Count - unitsBefore}");
		}

		if (_host.AllProps.Count > propsBefore)
		{
			for (int index = propsBefore; index < _host.AllProps.Count; index++) _placedPickables.Add(_host.AllProps[index]);
			op.Notes.Add($"new props={_host.AllProps.Count - propsBefore}");
		}

		if (_host.AllDecals.Count > decalsBefore)
		{
			for (int index = decalsBefore; index < _host.AllDecals.Count; index++) _placedPickables.Add(_host.AllDecals[index]);
			op.Notes.Add($"new decals={_host.AllDecals.Count - decalsBefore}");
		}

		if (_host.AllVfx.Count > vfxBefore)
		{
			for (int index = vfxBefore; index < _host.AllVfx.Count; index++) if (_host.AllVfx[index] is Node3D node) _placedPickables.Add(node);
			op.Notes.Add($"new vfx={_host.AllVfx.Count - vfxBefore}");
		}

		if (_host.AllLootItems.Count > lootBefore)
		{
			for (int index = lootBefore; index < _host.AllLootItems.Count; index++) if (_host.AllLootItems[index] is Node3D node) _placedPickables.Add(node);
			op.Notes.Add($"new loot={_host.AllLootItems.Count - lootBefore}");
		}
	}

	private async Task RunSelectMoveOperationAsync()
	{
		OperationRecord op = BeginOperation("SelectMove", "SelectMove");
		await EnsureModuleAsync(3);
		await ClickNamedButtonAsync("BtnSelectMove");
		await WaitFramesAsync(2);
		Node3D? target = _placedPickables.LastOrDefault(node => GodotObject.IsInstanceValid(node) && node.IsInsideTree() && node is Unit3D);
		target ??= _placedPickables.LastOrDefault(node => GodotObject.IsInstanceValid(node) && node.IsInsideTree());
		op.ConfigSummary = DescribeCurrentState();
		await MarkPhaseAsync(op, "config");
		var before = BeginAction(op);
		if (target == null)
		{
			op.Notes.Add("no pickable object available");
			EndAction(op, before, "no object");
			await MarkPhaseAsync(op, "effect");
			return;
		}

		Camera3D camera = _host.GetViewport().GetCamera3D()!;
		Vector3 startPosition = target.GlobalPosition;
		Vector2 screen = camera.UnprojectPosition(startPosition);
		Vector2 targetScreen = new(Mathf.Clamp(screen.X + 45f, 420f, 1480f), Mathf.Clamp(screen.Y + 12f, 150f, 950f));
		op.ActionViewport = $"{screen}->{targetScreen}";
		op.ActionWorld = FormatWorld(startPosition);
		int eventStart = _observer.Events.Count;
		await TerrainDragAsync(screen, targetScreen, 4);
		await WaitSecondsAsync(0.1);
		Node? selected = _host.SelectedEditorObject;
		Vector3 movedPosition = target.GlobalPosition;
		op.Notes.Add($"selected={(selected != null ? selected.Name.ToString() : "null")} moved={startPosition.DistanceTo(movedPosition) > 0.01f} pos {FormatWorld(startPosition)} -> {FormatWorld(movedPosition)}");
		op.ActionStartEventIndex = eventStart;
		EndAction(op, before, "object drag");
		await MarkPhaseAsync(op, "effect");

		TerrainPoint clearPoint = PickRandomTerrainPoint();
		await TerrainClickAsync(clearPoint.Viewport, 2);
		await WaitFramesAsync(2);
		if (_host.SelectedEditorObject != null)
		{
			await TapKeyAsync(Key.Escape);
			await WaitFramesAsync(2);
			op.Notes.Add($"selection_clear_after_escape={_host.SelectedEditorObject == null}");
		}
		else
		{
			op.Notes.Add("selection_cleared_by_empty_click=True");
		}
	}

	private async Task RunDeleteObjectOperationAsync()
	{
		OperationRecord op = BeginOperation("DeleteObject", "DeleteObject");
		await EnsureModuleAsync(3);
		if (_host.SelectedEditorObject != null)
		{
			await TapKeyAsync(Key.Escape);
			await WaitFramesAsync(2);
		}

		Button? deleteButton = FindNamedDescendant<Button>(_hud, "BtnDeleteObject");
		if (deleteButton != null) await ClickControlAsync(deleteButton);
		await WaitFramesAsync(3);
		op.Notes.Add($"tool_after_delete_button={_host.ActiveEditorTool}");
		op.ExpectedTool = "DeleteObject";
		op.ConfigSummary = DescribeCurrentState();
		await MarkPhaseAsync(op, "config");
		var before = BeginAction(op);
		int deletedTotal = 0;
		Camera3D camera = _host.GetViewport().GetCamera3D()!;
		int attempts = 0;
		foreach (Node3D candidate in _placedPickables.AsEnumerable().Reverse())
		{
			if (attempts >= 3) break;
			if (!GodotObject.IsInstanceValid(candidate) || !candidate.IsInsideTree()) continue;
			if (!StillPresent(candidate)) continue;
			Vector2 screen = camera.UnprojectPosition(candidate.GlobalPosition);
			if (screen.X < 360f || screen.X > 1540f || screen.Y < 120f || screen.Y > 980f) continue;
			attempts++;
			string candidateName = candidate.Name.ToString();
			int totalBefore = _host.AllUnits.Count + _host.AllProps.Count + _host.AllDecals.Count + _host.AllVfx.Count + _host.AllLootItems.Count;
			await TerrainClickAsync(screen, 3);
			await WaitSecondsAsync(0.1);
			int totalAfter = _host.AllUnits.Count + _host.AllProps.Count + _host.AllDecals.Count + _host.AllVfx.Count + _host.AllLootItems.Count;
			op.Notes.Add($"delete_attempt {attempts} at {screen} target={candidateName} total {totalBefore}->{totalAfter}");
			if (totalAfter < totalBefore)
			{
				deletedTotal = totalBefore - totalAfter;
				break;
			}
		}

		op.ActionViewport = $"attempts={attempts}";
		op.Notes.Add($"deleted_total={deletedTotal}");
		EndAction(op, before, "erase object click");
		await MarkPhaseAsync(op, "effect");
	}

	private bool StillPresent(Node3D candidate)
	{
		if (candidate is Unit3D unit) return _host.AllUnits.Contains(unit);
		if (candidate is Prop3D prop) return _host.AllProps.Contains(prop);
		if (candidate is Decal decal) return _host.AllDecals.Contains(decal);
		return candidate.IsInsideTree();
	}

	private async Task RunEyedropperOperationAsync()
	{
		OperationRecord op = BeginOperation("Eyedropper", "Eyedropper");
		Button? eyedropperButton = FindNamedDescendant<Button>(_hud, "BtnEyedropper");
		if (eyedropperButton != null) await ClickControlAsync(eyedropperButton);
		await WaitFramesAsync(3);
		op.Notes.Add($"tool_after_eyedropper_button={_host.ActiveEditorTool}");
		await RandomizeEyedropperAsync(op);
		op.ExpectedTool = _host.ActiveEditorTool.ToString();
		op.ConfigSummary = DescribeCurrentState();
		await MarkPhaseAsync(op, "config");
		var before = BeginAction(op);
		string mode = _hud.GetEyedropperMode();
		TerrainPoint? target = null;
		if (mode is "all" or "3d" or "decal")
		{
			Camera3D camera = _host.GetViewport().GetCamera3D()!;
			foreach (Node3D candidate in _placedPickables.AsEnumerable().Reverse())
			{
				if (!GodotObject.IsInstanceValid(candidate) || !candidate.IsInsideTree() || !StillPresent(candidate)) continue;
				Vector2 screen = camera.UnprojectPosition(candidate.GlobalPosition);
				if (screen.X < 360f || screen.X > 1540f || screen.Y < 120f || screen.Y > 980f) continue;
				target = new TerrainPoint { Viewport = screen, World = candidate.GlobalPosition };
				break;
			}
		}

		if (target == null)
		{
			target = PickRandomTerrainPoint();
		}

		TerrainPoint point = target.Value;
		op.ActionViewport = point.Viewport.ToString();
		op.ActionWorld = FormatWorld(point.World);
		string toolBefore = _host.ActiveEditorTool.ToString();
		string placeBefore = _host.ActivePlaceId;
		int groundBefore = GameContext.EditorService.Tools.PaintTextureIndex;
		float heightBefore = _host.EditorExactHeight;
		await TerrainClickAsync(point.Viewport, 3);
		await WaitSecondsAsync(0.1);
		op.Notes.Add($"mode={mode} tool {toolBefore}->{_host.ActiveEditorTool} place {placeBefore}->{_host.ActivePlaceId} ground {groundBefore}->{GameContext.EditorService.Tools.PaintTextureIndex} exactHeight {heightBefore:F2}->{_host.EditorExactHeight:F2}");
		EndAction(op, before, "eyedropper click");
		await MarkPhaseAsync(op, "effect");
	}

	private async Task RunSelectAreaAndCopyOperationsAsync()
	{
		OperationRecord op = BeginOperation("SelectArea", "SelectArea");
		await EnsureModuleAsync(5);
		await ClickNamedButtonAsync("BtnSelectArea");
		await WaitFramesAsync(2);
		await RandomizePasteAsync(op, anchorAllowed: false);
		op.ConfigSummary = DescribeCurrentState();
		await MarkPhaseAsync(op, "config");
		var before = BeginAction(op);
		TerrainPoint first = PickRandomTerrainPoint();
		Vector2 second = new(
			Mathf.Clamp(first.Viewport.X + 110f + (float)_random.NextDouble() * 170f, 420f, 1480f),
			Mathf.Clamp(first.Viewport.Y + 70f + (float)_random.NextDouble() * 130f, 150f, 940f));
		op.ActionViewport = $"{first.Viewport}->{second}";
		op.ActionWorld = FormatWorld(first.World);
		await TerrainDragAsync(first.Viewport, second, 4);
		await WaitSecondsAsync(0.1);
		op.Notes.Add($"selection={GameContext.EditorService.Interaction.SelectionStart}..{GameContext.EditorService.Interaction.SelectionEnd}");
		EndAction(op, before, "selection drag");
		await MarkPhaseAsync(op, "effect");
		Button? copyButton = FindNamedDescendant<Button>(_hud, "BtnCopy");
		if (copyButton != null)
		{
			await ClickControlAsync(copyButton);
			await WaitFramesAsync(3);
		}

		EditorAreaClipboard clipboard = GameContext.EditorService.Clipboard;
		op.Notes.Add($"clipboard hasArea={clipboard.HasCopiedArea} size={clipboard.CopiedAreaWidth}x{clipboard.CopiedAreaDepth} anchor={clipboard.PasteAnchorIndex}");
	}

	private async Task RunPasteOperationAsync()
	{
		OperationRecord op = BeginOperation("PasteArea", "PasteArea");
		Button? pasteButton = FindNamedDescendant<Button>(_hud, "BtnPaste");
		if (pasteButton != null) await ClickControlAsync(pasteButton);
		await WaitFramesAsync(3);
		op.Notes.Add($"tool_after_paste_button={_host.ActiveEditorTool}");
		await RandomizePasteAsync(op, anchorAllowed: true);
		op.ExpectedTool = _host.ActiveEditorTool.ToString();
		op.ConfigSummary = DescribeCurrentState();
		await MarkPhaseAsync(op, "config");
		var before = BeginAction(op);
		TerrainPoint point = PickRandomTerrainPoint(preferFeature: true);
		op.ActionViewport = point.Viewport.ToString();
		op.ActionWorld = FormatWorld(point.World);
		await TerrainClickAsync(point.Viewport, 3);
		await WaitSecondsAsync(0.1);
		EndAction(op, before, "paste click");
		await MarkPhaseAsync(op, "effect");
	}

	private async Task RunEraseAreaOperationAsync()
	{
		OperationRecord op = BeginOperation("EraseArea", "SelectArea");
		Button? selectAreaButton = FindNamedDescendant<Button>(_hud, "BtnSelectArea");
		if (selectAreaButton != null) await ClickControlAsync(selectAreaButton);
		await WaitFramesAsync(3);
		op.ConfigSummary = DescribeCurrentState();
		await MarkPhaseAsync(op, "config");
		TerrainPoint first = PickRandomTerrainPoint();
		Vector2 second = new(
			Mathf.Clamp(first.Viewport.X + 110f + (float)_random.NextDouble() * 170f, 420f, 1480f),
			Mathf.Clamp(first.Viewport.Y + 70f + (float)_random.NextDouble() * 130f, 150f, 940f));
		await TerrainDragAsync(first.Viewport, second, 4);
		await WaitSecondsAsync(0.1);
		var before = BeginAction(op);
		Button? eraseButton = FindNamedDescendant<Button>(_hud, "BtnEraseArea");
		op.ActionViewport = $"{first.Viewport}->{second}";
		op.ActionWorld = FormatWorld(first.World);
		if (eraseButton != null)
		{
			await ClickControlAsync(eraseButton);
			await WaitFramesAsync(3);
		}

		op.Notes.Add($"selection={GameContext.EditorService.Interaction.SelectionStart}..{GameContext.EditorService.Interaction.SelectionEnd}");
		EndAction(op, before, "erase area click");
		await MarkPhaseAsync(op, "effect");
	}

	private async Task RunMeasureOperationAsync()
	{
		OperationRecord op = BeginOperation("Measure", "Measure");
		Button? measureButton = FindNamedDescendant<Button>(_hud, "BtnTapeMeasure");
		if (measureButton != null) await ClickControlAsync(measureButton);
		await WaitFramesAsync(3);
		op.Notes.Add($"tool_after_measure_button={_host.ActiveEditorTool}");
		op.ConfigSummary = DescribeCurrentState();
		await MarkPhaseAsync(op, "config");
		var before = BeginAction(op);
		TerrainPoint first = PickRandomTerrainPoint();
		TerrainPoint second = PickRandomTerrainPoint();
		op.ActionViewport = $"{first.Viewport}->{second.Viewport}";
		op.ActionWorld = $"{FormatWorld(first.World)}->{FormatWorld(second.World)}";
		await TerrainClickAsync(first.Viewport, 2);
		await WaitSecondsAsync(0.1);
		await TerrainClickAsync(second.Viewport, 2);
		await WaitSecondsAsync(0.1);
		EndAction(op, before, "two measure clicks");
		await MarkPhaseAsync(op, "effect");
	}

	private OperationRecord BeginOperation(string name, string expectedTool)
	{
		OperationRecord op = new()
		{
			Index = _operations.Count + 1,
			Name = name,
			ExpectedTool = expectedTool
		};
		_operations.Add(op);
		AddLine($"=== OP {op.Index:00} {name} expectedTool={expectedTool} ===");
		return op;
	}

	private void RecordSetting(string controlName, string description)
	{
		_exerciseCounts[controlName] = _exerciseCounts.TryGetValue(controlName, out int count) ? count + 1 : 1;
		_exercised.Add(controlName);
		string line = $"UX {controlName}: {description}";
		_randomLog.Add($"[{_operations.Count:00}] {line}");
		AddLine($"  {line}");
	}

	private async Task RandomizeBrushAsync(OperationRecord op, bool forceBlockOn)
	{
		if (!VisibleNode("BrushAccordion") && !VisibleNode("BrushSizeBox")) return;
		if (VisibleNode("BrushSizeBox")) await SliderRandomAsync("SldBrushSize");
		if (VisibleNode("BrushStrengthBox")) await SliderRandomAsync("SldBrushStrength");
		if (VisibleNode("BtnBrushShape")) await ToggleButtonRandomAsync("BtnBrushShape", () => _host.EditorBrushIsSquare);
		if (VisibleNode("OptMirrorMode")) await OptionRandomAsync("OptMirrorMode");
		if (VisibleNode("ChkBlockMode"))
		{
			if (forceBlockOn)
			{
				await SetCheckBoxExactAsync("ChkBlockMode", true);
				RecordSetting("ChkBlockMode", "forced=True (coverage of block step)");
			}
			else
			{
				await SetCheckBoxRandomAsync("ChkBlockMode");
			}
		}

		if (VisibleNode("SldBlockStep")) await SliderRandomAsync("SldBlockStep");
		if (VisibleNode("SldHeight")) await SliderRandomAsync("SldHeight");
		if (VisibleNode("OptHeightFillDirection")) await OptionRandomAsync("OptHeightFillDirection");
	}

	private async Task RandomizeTextureAsync(OperationRecord op, bool fullCheckboxes)
	{
		if (!VisibleNode("ContainerTexture")) return;
		if (fullCheckboxes && VisibleNode("ChkApplyGroundTexture") && VisibleNode("ChkApplyCliffTexture"))
		{
			await SetCheckBoxExactAsync("ChkApplyGroundTexture", false);
			await SetCheckBoxExactAsync("ChkApplyCliffTexture", true);
			await ClickRandomSwatchAsync();
			await SetCheckBoxExactAsync("ChkApplyGroundTexture", true);
			await ClickRandomSwatchAsync();
			bool desiredGround = _random.Next(2) == 0;
			bool desiredCliff = _random.Next(2) == 0;
			if (!desiredGround && !desiredCliff)
			{
				if (_random.Next(2) == 0)
				{
					desiredGround = true;
					await SetCheckBoxExactAsync("ChkApplyGroundTexture", true);
				}
				else
				{
					desiredCliff = true;
					await SetCheckBoxExactAsync("ChkApplyCliffTexture", true);
				}

				RecordSetting("PaintChannel", $"forced non-empty ground={desiredGround} cliff={desiredCliff}");
			}
			else
			{
				await SetCheckBoxExactAsync("ChkApplyGroundTexture", desiredGround);
				await SetCheckBoxExactAsync("ChkApplyCliffTexture", desiredCliff);
			}

			RecordSetting("ChkApplyGroundTexture", $"desired={desiredGround}");
			RecordSetting("ChkApplyCliffTexture", $"desired={desiredCliff}");
		}
		else
		{
			await ClickRandomSwatchAsync();
		}
	}

	private async Task ClickRandomSwatchAsync()
	{
		List<Button> swatches = new();
		for (int index = 1; index <= 64; index++)
		{
			Button? button = FindNamedDescendant<Button>(_hud, $"Swatch{index}");
			if (button != null && button.IsVisibleInTree()) swatches.Add(button);
		}

		if (swatches.Count == 0)
		{
			AddLine("  UX Swatch: none visible");
			return;
		}

		int groundBefore = GameContext.EditorService.Tools.PaintTextureIndex;
		int cliffBefore = GameContext.EditorService.Tools.CliffPaintTextureIndex;
		Button chosen = swatches[_random.Next(swatches.Count)];
		await ClickControlAsync(chosen);
		await WaitFramesAsync(2);
		if (groundBefore == GameContext.EditorService.Tools.PaintTextureIndex && cliffBefore == GameContext.EditorService.Tools.CliffPaintTextureIndex && swatches.Count > 1)
		{
			Button instead = swatches[_random.Next(swatches.Count)];
			if (instead != chosen)
			{
				chosen = instead;
				await ClickControlAsync(chosen);
				await WaitFramesAsync(2);
			}
		}

		RecordSetting("Swatch", $"{chosen.Name} ground {groundBefore}->{GameContext.EditorService.Tools.PaintTextureIndex} cliff {cliffBefore}->{GameContext.EditorService.Tools.CliffPaintTextureIndex}");
	}

	private async Task RandomizePathingAsync(OperationRecord op)
	{
		if (!VisibleNode("ContainerPathing")) return;
		string[] checkNames = { "ChkShallowWater", "ChkDeepWater", "ChkFlying", "ChkGround", "ChkBuildable" };
		foreach (string checkName in checkNames)
		{
			if (VisibleNode(checkName)) await SetCheckBoxRandomAsync(checkName);
		}

		if (_hud.GetSelectedPathingMask() == 0)
		{
			string forcedName = checkNames[_random.Next(checkNames.Length)];
			await SetCheckBoxExactAsync(forcedName, true);
			RecordSetting(forcedName, "forced=True because pathing mask was empty");
		}

		if (VisibleNode("OptPathingMode")) await OptionRandomAsync("OptPathingMode");
	}

	private async Task RandomizeWaterAsync(OperationRecord op)
	{
		if (!VisibleNode("WaterAccordion")) return;
		await ClickNamedButtonAsync("BtnWaterActionRemove");
		await WaitFramesAsync(2);
		RecordSetting("BtnWaterActionRemove", $"IsWaterRemove={GameContext.EditorService.Tools.IsWaterRemove}");
		await ClickNamedButtonAsync("BtnWaterActionAdd");
		await WaitFramesAsync(2);
		RecordSetting("BtnWaterActionAdd", $"IsWaterRemove={GameContext.EditorService.Tools.IsWaterRemove}");
		if (VisibleNode("SldWaterHeight")) await SliderRandomAsync("SldWaterHeight");
		if (VisibleNode("OptWaterMode")) await OptionRandomAsync("OptWaterMode");
		op.Notes.Add($"water_height={GameContext.EditorService.Tools.WaterHeight:F2} profile={_host.ActiveWaterProfileIndex} mode={_host.EditorWaterMode}");
	}

	private async Task RandomizePasteAsync(OperationRecord op, bool anchorAllowed)
	{
		if (!VisibleNode("ContainerPaste")) return;
		string[] checkNames = { "ChkPasteHeights", "ChkPasteWater", "ChkPasteTextures", "ChkPasteEntities", "ChkPastePathing" };
		foreach (string checkName in checkNames)
		{
			if (VisibleNode(checkName)) await SetCheckBoxRandomAsync(checkName);
		}

		EditorToolSettings tools = GameContext.EditorService.Tools;
		if (!tools.PasteHeights && !tools.PasteWater && !tools.PasteTextures && !tools.PasteEntities && !tools.PastePathing)
		{
			string forcedName = checkNames[_random.Next(checkNames.Length)];
			await SetCheckBoxExactAsync(forcedName, true);
			RecordSetting(forcedName, "forced=True because all paste layers were off");
		}

		if (VisibleNode("SldPasteRotation")) await SliderRandomAsync("SldPasteRotation");
		if (VisibleNode("BtnClipboardBrushShape")) await ToggleButtonRandomAsync("BtnClipboardBrushShape", () => _host.EditorBrushIsSquare);
		if (VisibleNode("OptClipboardMirrorMode")) await OptionRandomAsync("OptClipboardMirrorMode");
		if (VisibleNode("BtnPasteReflection"))
		{
			await CycleButtonAsync("BtnPasteReflection", 3, () => (int)GameContext.EditorService.Tools.PasteReflectionMode);
		}

		if (anchorAllowed && GameContext.EditorService.Clipboard.HasCopiedArea && VisibleNode("BtnPasteAnchor"))
		{
			await CycleButtonAsync("BtnPasteAnchor", 5, () => GameContext.EditorService.Clipboard.PasteAnchorIndex);
		}
	}

	private async Task RandomizePlacementAsync(OperationRecord op, bool forceClump)
	{
		if (!VisibleNode("PlacementAccordion")) return;
		await SetCheckBoxExactAsync("ChkClumpMode", false);
		await SetCheckBoxExactAsync("ChkRandomRotation", false);
		if (VisibleNode("SldPlacementRotate")) await SliderRandomAsync("SldPlacementRotate");
		await SetCheckBoxExactAsync("ChkRandomScale", false);
		if (VisibleNode("SldPlacementScale")) await SliderRandomAsync("SldPlacementScale");
		if (VisibleNode("BtnToggleSnap")) await ToggleButtonRandomAsync("BtnToggleSnap", () => _host.EditorSnapToGrid);
		if (VisibleNode("OptPlacementMirrorMode")) await OptionRandomAsync("OptPlacementMirrorMode");
		if (VisibleNode("OptPlacementPlayer")) await OptionRandomAsync("OptPlacementPlayer");
		await SetCheckBoxRandomAsync("ChkRandomRotation");
		await SetCheckBoxRandomAsync("ChkRandomScale");
		bool clumpDesired = forceClump ? true : _random.Next(2) == 0;
		await SetCheckBoxExactAsync("ChkClumpMode", clumpDesired);
		RecordSetting("ChkClumpMode", $"desired={clumpDesired} forceClump={forceClump}");
		await WaitFramesAsync(2);
		if (clumpDesired)
		{
			if (VisibleNode("SldClumpDensity")) await SliderRandomAsync("SldClumpDensity");
			if (VisibleNode("SldClumpScaleVar")) await SliderRandomAsync("SldClumpScaleVar");
		}

		op.Notes.Add($"placement clump={clumpDesired} randomRotation={GameContext.EditorService.Tools.RandomRotation} randomScale={GameContext.EditorService.Tools.RandomScale} snap={_host.EditorSnapToGrid} mirror={_host.EditorMirrorMode} clumpCount={_host.EditorClumpCount:F1} clumpScale={_host.EditorClumpScale:F2} player={GameContext.EditorService.Tools.PlaceUnitPlayerIndex}");
	}

	private async Task RandomizeEyedropperAsync(OperationRecord op)
	{
		if (VisibleNode("OptEyedropperMode")) await OptionRandomAsync("OptEyedropperMode");
		op.Notes.Add($"eyedropper_mode={_hud.GetEyedropperMode()}");
	}

	private async Task SliderRandomAsync(string name)
	{
		Slider? slider = FindNamedDescendant<Slider>(_hud, name);
		if (slider == null || !slider.IsVisibleInTree())
		{
			AddLine($"  UX SKIP slider {name} not visible");
			_initialMissingControlIssues++;
			return;
		}

		if (!await EnsureVisibleAsync(slider))
		{
			AddLine($"  UX SKIP slider {name} could not be scrolled into view");
			_initialMissingControlIssues++;
			return;
		}

		double before = slider.Value;
		double after = before;
		for (int attempt = 0; attempt < 4; attempt++)
		{
			Rect2 rect = slider.GetGlobalRect();
			float fraction = 0.08f + (float)_random.NextDouble() * 0.84f;
			Vector2 clickPoint = new(rect.Position.X + rect.Size.X * fraction, rect.Position.Y + rect.Size.Y * 0.5f);
			await ClickAtViewportAsync(clickPoint);
			await WaitFramesAsync(1);
			after = slider.Value;
			if (Math.Abs(after - before) > 0.0001)
			{
				break;
			}
		}

		RecordSetting(name, $"{before:F2}->{after:F2} range=[{slider.MinValue:F2},{slider.MaxValue:F2}] step={slider.Step}");
	}

	private async Task OptionRandomAsync(string name)
	{
		OptionButton? option = FindNamedDescendant<OptionButton>(_hud, name);
		if (option == null || !option.IsVisibleInTree() || option.ItemCount <= 0)
		{
			AddLine($"  UX SKIP option {name} not visible or empty");
			_initialMissingControlIssues++;
			return;
		}

		int current = option.Selected;
		int count = option.ItemCount;
		int target = _random.Next(count);
		if (count > 1 && target == current)
		{
			target = (target + 1) % count;
		}

		await SetOptionIndexAsync(option, name, target, current, count);
	}

	private async Task<bool> SetOptionIndexAsync(OptionButton option, string label, int target, int? knownCurrent = null, int? knownCount = null)
	{
		int current = knownCurrent ?? option.Selected;
		int count = knownCount ?? option.ItemCount;
		if (target < 0 || target >= count)
		{
			AddLine($"  UX FAIL option {label} target={target} out of range count={count}");
			_initialMissingControlIssues++;
			return false;
		}

		if (!await EnsureVisibleAsync(option))
		{
			AddLine($"  UX FAIL option {label} not scrollable into view");
			_initialMissingControlIssues++;
			return false;
		}

		if (current == target)
		{
			RecordSetting(label, $"unchanged={target} text='{option.GetItemText(target)}'");
			return true;
		}

		bool opened = false;
		for (int attempt = 0; attempt < 3 && !opened; attempt++)
		{
			await ClickAtViewportAsync(option.GetGlobalRect().GetCenter());
			await WaitFramesAsync(2);
			PopupMenu? popup = option.GetPopup();
			opened = popup != null && popup.Visible;
		}

		if (!opened)
		{
			AddLine($"  UX FAIL option {label} popup did not open");
			_initialMissingControlIssues++;
			return false;
		}

		for (int step = 0; step <= target; step++)
		{
			await TapKeyAsync(Key.Down);
		}

		await TapKeyAsync(Key.Enter);
		await WaitFramesAsync(2);
		PopupMenu? afterPopup = option.GetPopup();
		if (afterPopup != null && afterPopup.Visible)
		{
			await TapKeyAsync(Key.Escape);
			await WaitFramesAsync(2);
		}

		bool ok = option.Selected == target;
		RecordSetting(label, $"idx {current}->{option.Selected} target={target} count={count} text='{(option.Selected >= 0 && option.Selected < count ? option.GetItemText(option.Selected) : "?")}'");
		if (!ok)
		{
			AddLine($"  UX FAIL option {label} selected {option.Selected} expected {target}");
			_initialMissingControlIssues++;
		}

		await WaitFramesAsync(2);
		return ok;
	}

	private async Task SetCheckBoxRandomAsync(string name)
	{
		CheckBox? checkBox = FindNamedDescendant<CheckBox>(_hud, name);
		if (checkBox == null || !checkBox.IsVisibleInTree())
		{
			AddLine($"  UX SKIP checkbox {name} not visible");
			_initialMissingControlIssues++;
			return;
		}

		bool before = checkBox.ButtonPressed;
		bool target = _random.Next(2) == 0;
		if (target == before && !_exercised.Contains(name))
		{
			target = !before;
		}

		if (target == before)
		{
			RecordSetting(name, $"unchanged={before}");
			return;
		}

		await SetCheckBoxExactAsync(name, target);
	}

	private async Task SetCheckBoxExactAsync(string name, bool target)
	{
		CheckBox? checkBox = FindNamedDescendant<CheckBox>(_hud, name);
		if (checkBox == null || !checkBox.IsVisibleInTree())
		{
			AddLine($"  UX SKIP checkbox {name} not visible for exact {target}");
			_initialMissingControlIssues++;
			return;
		}

		bool before = checkBox.ButtonPressed;
		if (before == target)
		{
			RecordSetting(name, $"unchanged={before}");
			return;
		}

		await ClickControlAsync(checkBox);
		await WaitFramesAsync(2);
		bool after = checkBox.ButtonPressed;
		RecordSetting(name, $"{before}->{after} target={target}");
		if (after != target)
		{
			AddLine($"  UX FAIL checkbox {name} is {after} expected {target}");
			_initialMissingControlIssues++;
		}
	}

	private async Task ToggleButtonRandomAsync(string name, Func<bool> getState)
	{
		Button? button = FindNamedDescendant<Button>(_hud, name);
		if (button == null || !button.IsVisibleInTree())
		{
			AddLine($"  UX SKIP toggle {name} not visible");
			_initialMissingControlIssues++;
			return;
		}

		bool before = getState();
		bool target = _random.Next(2) == 0;
		if (target == before && !_exercised.Contains(name))
		{
			target = !before;
		}

		if (target == before)
		{
			RecordSetting(name, $"unchanged={before}");
			return;
		}

		await ClickControlAsync(button);
		await WaitFramesAsync(2);
		bool after = getState();
		RecordSetting(name, $"{before}->{after} target={target}");
		if (after != target)
		{
			AddLine($"  UX FAIL toggle {name} is {after} expected {target}");
			_initialMissingControlIssues++;
		}
	}

	private async Task CycleButtonAsync(string name, int cycleCount, Func<int> getState)
	{
		Button? button = FindNamedDescendant<Button>(_hud, name);
		if (button == null || !button.IsVisibleInTree())
		{
			AddLine($"  UX SKIP cycle {name} not visible");
			_initialMissingControlIssues++;
			return;
		}

		int before = getState();
		int target = _random.Next(cycleCount);
		if (target == before)
		{
			target = (target + 1) % cycleCount;
		}

		int clicks = (target - before + cycleCount) % cycleCount;
		for (int step = 0; step < clicks; step++)
		{
			await ClickControlAsync(button);
			await WaitFramesAsync(2);
		}

		int after = getState();
		RecordSetting(name, $"{before}->{after} target={target} clicks={clicks}");
		if (after != target)
		{
			AddLine($"  UX FAIL cycle {name} is {after} expected {target}");
			_initialMissingControlIssues++;
		}
	}

	private async Task<bool> ClickNamedButtonAsync(string name)
	{
		Button? button = FindNamedDescendant<Button>(_hud, name);
		if (button == null || !button.IsVisibleInTree())
		{
			AddLine($"  CLICK SKIP button {name} not visible");
			_initialMissingControlIssues++;
			return false;
		}

		await ClickControlAsync(button);
		await WaitFramesAsync(2);
		return true;
	}

	private async Task EnsureModuleAsync(int moduleIndex)
	{
		OptionButton? moduleOption = FindNamedDescendant<OptionButton>(_hud, "OptModule");
		if (moduleOption == null)
		{
			throw new InvalidOperationException("Module selector is missing.");
		}

		if (moduleOption.Selected != moduleIndex)
		{
			await SetOptionIndexAsync(moduleOption, "OptModule", moduleIndex);
			await WaitSecondsAsync(0.25);
			await WaitFramesAsync(2);
		}
	}

	private async Task RandomizeBrushForTestsOnlyAsync()
	{
		await Task.CompletedTask;
	}

	private async Task MarkPhaseAsync(OperationRecord op, string kind)
	{
		await WaitSecondsAsync(0.22);
		await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
		int boundary = _observer.Events.Count;
		string name = $"P{_phases.Count + 1:00}_{op.Index:00}_{op.Name}_{kind}";
		string path = Path.Combine(_outputDirectory, "orig", name + ".png");
		SaveScreenshot(path);
		PhaseRecord phase = new()
		{
			Index = _phases.Count + 1,
			Name = name,
			Operation = $"{op.Index:00}_{op.Name}",
			Kind = kind,
			OperationIndex = op.Index,
			BoundaryIndex = boundary,
			OriginalPath = path,
			OriginalConfig = DescribeCurrentState(),
			OriginalCamera = DescribeCameraState(),
			OriginalDigest = ComputeDigest().ToSummary()
		};
		if (boundary > 0)
		{
			ObservedEvent last = _observer.Events[boundary - 1];
			phase.OriginalTool = last.Tool;
			phase.OriginalHash = last.Hash;
		}

		if (kind == "config") op.ConfigPhaseIndex = phase.Index;
		else op.EffectPhaseIndex = phase.Index;
		_phases.Add(phase);
		int afterShot = _observer.Events.Count;
		if (afterShot != boundary)
		{
			AddLine($"WARN phase {name} boundary changed during screenshot {boundary}->{afterShot}");
		}

		AddLine($"PHASE {name} boundaryEvents={boundary} lastTool={phase.OriginalTool} lastHash={phase.OriginalHash}");
		await WaitSecondsAsync(0.35);
	}

	private DigestSnapshot BeginAction(OperationRecord op)
	{
		DigestSnapshot digest = ComputeDigest();
		op.ActionStartEventIndex = _observer.Events.Count;
		op.ExpectedActionTool = _host.ActiveEditorTool.ToString();
		op.ExpectedActionHash = CaptureConfig(_host).ComputeHash();
		op.BeforeDigest = digest.ToSummary();
		return digest;
	}

	private void EndAction(OperationRecord op, DigestSnapshot before, string description)
	{
		DigestSnapshot after = ComputeDigest();
		op.ActionDescription = description;
		op.ActionEndEventIndex = _observer.Events.Count;
		op.AfterDigest = after.ToSummary();
		op.DigestChanges = before.DescribeChanges(after);
		op.VisualChanged = op.DigestChanges != "none";
		int pressEvents = 0;
		int matchingPressEvents = 0;
		for (int index = op.ActionStartEventIndex; index < _observer.Events.Count && index < _observer.Events.Count; index++)
		{
			ObservedEvent observed = _observer.Events[index];
			if (observed.Input.Kind == "mouse_button" && observed.Input.Pressed && observed.Input.ButtonIndex == (int)MouseButton.Left)
			{
				pressEvents++;
				if (observed.Tool == op.ExpectedActionTool && observed.Hash == op.ExpectedActionHash)
				{
					matchingPressEvents++;
				}
			}
		}

		if (pressEvents == 0)
		{
			op.ActionRecordedCorrectly = false;
			op.ActionRecordCheck = "NO_LEFT_PRESS_EVENT";
		}
		else
		{
			op.ActionRecordedCorrectly = matchingPressEvents > 0;
			op.ActionRecordCheck = $"leftPressEvents={pressEvents} matchingToolAndHash={matchingPressEvents} expectedTool={op.ExpectedActionTool} expectedHash={op.ExpectedActionHash}";
		}

		AddLine($"ACTION {op.Index:00} {op.Name} {description} viewport={op.ActionViewport} world={op.ActionWorld}");
		AddLine($"  tool={op.ExpectedActionTool} hash={op.ExpectedActionHash} events[{op.ActionStartEventIndex}..{op.ActionEndEventIndex}] {op.ActionRecordCheck}");
		AddLine($"  digestChanges={op.DigestChanges} visualChanged={op.VisualChanged}");
		AddLine($"  before={op.BeforeDigest}");
		AddLine($"  after ={op.AfterDigest}");
		foreach (string note in op.Notes) AddLine($"  note: {note}");
	}

	private DigestSnapshot ComputeDigest()
	{
		RuntimeTerrain terrain = _host.GroundTerrain!;
		int width = terrain.Width;
		int depth = terrain.Depth;
		ulong heightHash = 14695981039346656037UL;
		ulong waterHash = 14695981039346656037UL;
		ulong pathingHash = 14695981039346656037UL;
		ulong groundHash = 14695981039346656037UL;
		ulong cliffHash = 14695981039346656037UL;
		ulong objectHash = 14695981039346656037UL;
		float minHeight = float.MaxValue;
		float maxHeight = float.MinValue;
		int waterCells = 0;
		int nonzeroPathing = 0;
		TerrainCell[,] cells = terrain.Cells;
		for (int z = 0; z < depth; z++)
		{
			for (int x = 0; x < width; x++)
			{
				TerrainCell cell = cells[x, z];
				MixFloat(ref heightHash, cell.Y_NW);
				MixFloat(ref heightHash, cell.Y_NE);
				MixFloat(ref heightHash, cell.Y_SE);
				MixFloat(ref heightHash, cell.Y_SW);
				float center = cell.CenterHeight;
				if (center < minHeight) minHeight = center;
				if (center > maxHeight) maxHeight = center;
				if (cell.WaterMode != WaterType.None || cell.WaterHeight > 0.0001f)
				{
					waterCells++;
					MixInt(ref waterHash, (int)cell.WaterMode);
					MixInt(ref waterHash, cell.WaterProfileIndex);
					MixFloat(ref waterHash, cell.WaterHeight);
				}
			}
		}

		int[,] pathing = terrain.PathingCodes;
		if (pathing != null)
		{
			int pathWidth = pathing.GetLength(0);
			int pathDepth = pathing.GetLength(1);
			for (int z = 0; z < pathDepth; z++)
			{
				for (int x = 0; x < pathWidth; x++)
				{
					int code = pathing[x, z];
					if (code == 0) continue;
					nonzeroPathing++;
					MixInt(ref pathingHash, code);
				}
			}
		}

		if (terrain.SplatMap != null)
		{
			int splatWidth = terrain.SplatMap.GetLength(0);
			int splatDepth = terrain.SplatMap.GetLength(1);
			for (int z = 0; z < splatDepth; z++)
			{
				for (int x = 0; x < splatWidth; x++)
				{
					MixInt(ref groundHash, terrain.SplatMap[x, z].GetDominantIndex());
				}
			}
		}

		if (terrain.CliffSplatMap != null)
		{
			int splatWidth = terrain.CliffSplatMap.GetLength(0);
			int splatDepth = terrain.CliffSplatMap.GetLength(1);
			for (int z = 0; z < splatDepth; z++)
			{
				for (int x = 0; x < splatWidth; x++)
				{
					MixInt(ref cliffHash, terrain.CliffSplatMap[x, z].GetDominantIndex());
				}
			}
		}

		foreach (Unit3D unit in _host.AllUnits)
		{
			if (GodotObject.IsInstanceValid(unit)) MixTransform(ref objectHash, unit.GlobalPosition, unit.Rotation, unit.Scale);
			else MixInt(ref objectHash, -1);
		}

		foreach (Prop3D prop in _host.AllProps)
		{
			if (GodotObject.IsInstanceValid(prop)) MixTransform(ref objectHash, prop.GlobalPosition, prop.Rotation, prop.Scale);
			else MixInt(ref objectHash, -2);
		}

		foreach (Decal decal in _host.AllDecals)
		{
			if (GodotObject.IsInstanceValid(decal)) MixTransform(ref objectHash, decal.GlobalPosition, decal.Rotation, decal.Scale);
			else MixInt(ref objectHash, -3);
		}

		foreach (ProceduralVfxInstance3D vfx in _host.AllVfx)
		{
			if (GodotObject.IsInstanceValid(vfx)) MixTransform(ref objectHash, vfx.GlobalPosition, vfx.Rotation, vfx.Scale);
			else MixInt(ref objectHash, -4);
		}

		foreach (LootItem3D item in _host.AllLootItems)
		{
			if (GodotObject.IsInstanceValid(item)) MixTransform(ref objectHash, item.GlobalPosition, item.Rotation, item.Scale);
			else MixInt(ref objectHash, -5);
		}

		var interaction = GameContext.EditorService.Interaction;
		string selection = interaction.SelectionStart.HasValue && interaction.SelectionEnd.HasValue
			? $"{interaction.SelectionStart.Value.X},{interaction.SelectionStart.Value.Y}-{interaction.SelectionEnd.Value.X},{interaction.SelectionEnd.Value.Y}"
			: "none";
		var clipboard = GameContext.EditorService.Clipboard;
		DigestSnapshot snapshot = new()
		{
			HeightHash = heightHash.ToString("X16"),
			MinHeight = minHeight == float.MaxValue ? 0f : minHeight,
			MaxHeight = maxHeight == float.MinValue ? 0f : maxHeight,
			WaterCells = waterCells,
			WaterHash = waterHash.ToString("X16"),
			NonZeroPathingCells = nonzeroPathing,
			PathingHash = pathingHash.ToString("X16"),
			GroundHash = groundHash.ToString("X16"),
			CliffHash = cliffHash.ToString("X16"),
			Units = _host.AllUnits.Count,
			Props = _host.AllProps.Count,
			Decals = _host.AllDecals.Count,
			Vfx = _host.AllVfx.Count,
			LootItems = _host.AllLootItems.Count,
			ObjectTransformHash = objectHash.ToString("X16"),
			Coordinates = GameContext.EditorService.EditorCoordinates.Count,
			Selection = selection,
			ClipboardHasArea = clipboard.HasCopiedArea,
			ClipboardWidth = clipboard.CopiedAreaWidth,
			ClipboardDepth = clipboard.CopiedAreaDepth
		};
		return snapshot;
	}

	private static void MixFloat(ref ulong hash, float value)
	{
		uint bits = BitConverter.SingleToUInt32Bits(value);
		MixUInt(ref hash, bits);
	}

	private static void MixInt(ref ulong hash, int value)
	{
		MixUInt(ref hash, unchecked((uint)value));
	}

	private static void MixUInt(ref ulong hash, uint value)
	{
		hash ^= value;
		hash *= 1099511628211UL;
	}

	private static void MixTransform(ref ulong hash, Vector3 position, Vector3 rotation, Vector3 scale)
	{
		MixFloat(ref hash, position.X);
		MixFloat(ref hash, position.Y);
		MixFloat(ref hash, position.Z);
		MixFloat(ref hash, rotation.Y);
		MixFloat(ref hash, scale.X);
	}

	private async Task TerrainClickAsync(Vector2 viewportPoint, int holdFrames)
	{
		Vector2 windowPoint = GetViewport().GetFinalTransform() * viewportPoint;
		Input.WarpMouse(windowPoint);
		await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
		Input.ParseInputEvent(new InputEventMouseMotion { Position = windowPoint, GlobalPosition = windowPoint, Relative = windowPoint - _lastMouseWindow });
		_lastMouseWindow = windowPoint;
		await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
		Input.ParseInputEvent(new InputEventMouseButton { Position = windowPoint, GlobalPosition = windowPoint, ButtonIndex = MouseButton.Left, ButtonMask = MouseButtonMask.Left, Pressed = true, Factor = 1f });
		for (int index = 0; index < holdFrames; index++)
		{
			await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
		}

		Input.ParseInputEvent(new InputEventMouseButton { Position = windowPoint, GlobalPosition = windowPoint, ButtonIndex = MouseButton.Left, ButtonMask = 0, Pressed = false, Factor = 1f });
		await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
		await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
	}

	private async Task TerrainDragAsync(Vector2 fromViewport, Vector2 toViewport, int holdFramesAfterMove)
	{
		await MoveToViewportAsync(fromViewport);
		Vector2 fromWindow = GetViewport().GetFinalTransform() * fromViewport;
		Vector2 toWindow = GetViewport().GetFinalTransform() * toViewport;
		Input.ParseInputEvent(new InputEventMouseButton { Position = fromWindow, GlobalPosition = fromWindow, ButtonIndex = MouseButton.Left, ButtonMask = MouseButtonMask.Left, Pressed = true, Factor = 1f });
		await WaitFramesAsync(2);
		Input.WarpMouse(toWindow);
		await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
		Input.ParseInputEvent(new InputEventMouseMotion { Position = toWindow, GlobalPosition = toWindow, Relative = toWindow - _lastMouseWindow, ButtonMask = MouseButtonMask.Left });
		_lastMouseWindow = toWindow;
		for (int index = 0; index < holdFramesAfterMove; index++)
		{
			await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
		}

		Input.ParseInputEvent(new InputEventMouseButton { Position = toWindow, GlobalPosition = toWindow, ButtonIndex = MouseButton.Left, ButtonMask = 0, Pressed = false, Factor = 1f });
		await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
		await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
	}

	private async Task MoveToViewportAsync(Vector2 viewportPoint)
	{
		Vector2 windowPoint = GetViewport().GetFinalTransform() * viewportPoint;
		Input.WarpMouse(windowPoint);
		await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
		Input.ParseInputEvent(new InputEventMouseMotion { Position = windowPoint, GlobalPosition = windowPoint, Relative = windowPoint - _lastMouseWindow });
		_lastMouseWindow = windowPoint;
		await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
	}

	private async Task ClickControlAsync(Control control)
	{
		if (!await EnsureVisibleAsync(control))
		{
			AddLine($"  CLICK FAIL control {control.Name} not visible");
			_initialMissingControlIssues++;
			return;
		}

		await ClickAtViewportAsync(control.GetGlobalRect().GetCenter());
	}

	private async Task ClickAtViewportAsync(Vector2 viewportPoint)
	{
		await MoveToViewportAsync(viewportPoint);
		Vector2 windowPoint = GetViewport().GetFinalTransform() * viewportPoint;
		Input.ParseInputEvent(new InputEventMouseButton { Position = windowPoint, GlobalPosition = windowPoint, ButtonIndex = MouseButton.Left, ButtonMask = MouseButtonMask.Left, Pressed = true, Factor = 1f });
		await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
		Input.ParseInputEvent(new InputEventMouseButton { Position = windowPoint, GlobalPosition = windowPoint, ButtonIndex = MouseButton.Left, ButtonMask = 0, Pressed = false, Factor = 1f });
		await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
		await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
	}

	private async Task TapKeyAsync(Key key, long unicode = 0)
	{
		Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, KeyLabel = key, Unicode = unicode, Pressed = true });
		await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
		Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, KeyLabel = key, Unicode = unicode, Pressed = false });
		await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
	}

	private async Task TypeTextAsync(string text)
	{
		foreach (char character in text)
		{
			Key key;
			long unicode = character;
			if (character >= 'a' && character <= 'z')
			{
				key = (Key)((int)Key.A + (character - 'a'));
			}
			else if (character >= '0' && character <= '9')
			{
				key = (Key)((int)Key.Key0 + (character - '0'));
			}
			else
			{
				key = Key.None;
			}

			await TapKeyAsync(key, unicode);
		}
	}

	private async Task<bool> EnsureVisibleAsync(Control control)
	{
		if (!GodotObject.IsInstanceValid(control) || !control.IsVisibleInTree()) return false;
		ScrollContainer? scroller = null;
		Node? parent = control.GetParent();
		while (parent != null)
		{
			if (parent == _rightScroll) scroller = _rightScroll;
			if (parent == _leftScroll) scroller = _leftScroll;
			if (scroller != null) break;
			parent = parent.GetParent();
		}

		if (scroller == null) return true;
		for (int attempt = 0; attempt < 5; attempt++)
		{
			Rect2 scrollRect = scroller.GetGlobalRect();
			Rect2 controlRect = control.GetGlobalRect();
			Vector2 center = controlRect.GetCenter();
			float top = scrollRect.Position.Y + 6f;
			float bottom = scrollRect.Position.Y + scrollRect.Size.Y - 10f;
			bool inside = center.Y >= top && center.Y <= bottom && center.X >= scrollRect.Position.X && center.X <= scrollRect.Position.X + scrollRect.Size.X;
			if (inside) return true;
			int delta = (int)(center.Y - (top + bottom) * 0.5f);
			int next = Mathf.Clamp(scroller.ScrollVertical + delta, 0, 100000);
			if (next == scroller.ScrollVertical) break;
			scroller.ScrollVertical = next;
			await WaitFramesAsync(2);
		}

		Rect2 finalRect = scroller.GetGlobalRect();
		Vector2 finalCenter = control.GetGlobalRect().GetCenter();
		return finalCenter.Y >= finalRect.Position.Y + 4f && finalCenter.Y <= finalRect.Position.Y + finalRect.Size.Y - 4f;
	}

	private bool VisibleNode(string name)
	{
		Control? control = FindNamedDescendant<Control>(_hud, name);
		return control != null && control.IsVisibleInTree();
	}

	private TerrainPoint PickRandomTerrainPoint(bool preferFeature = false)
	{
		RuntimeTerrain terrain = _host.GroundTerrain!;
		Camera3D camera = _host.GetViewport().GetCamera3D()!;
		float halfWidth = terrain.Width * terrain.QuadSize * 0.5f;
		float halfDepth = terrain.Depth * terrain.QuadSize * 0.5f;
		for (int attempt = 0; attempt < 500; attempt++)
		{
			Vector2 viewport;
			if (preferFeature && _featurePoints.Count > 0 && _random.NextDouble() < 0.85)
			{
				TerrainPoint basis = _featurePoints[_random.Next(_featurePoints.Count)];
				float offsetX = (float)(_random.NextDouble() * 2.0 - 1.0) * 8f;
				float offsetZ = (float)(_random.NextDouble() * 2.0 - 1.0) * 8f;
				Vector3 world = new(basis.World.X + offsetX, 0f, basis.World.Z + offsetZ);
				terrain.TrySampleHeight(world.X, world.Z, out float offsetHeight);
				world.Y = offsetHeight;
				viewport = camera.UnprojectPosition(world);
				if (viewport.X < 370f || viewport.X > 1530f || viewport.Y < 110f || viewport.Y > 980f) continue;
				return new TerrainPoint { Viewport = viewport, World = world };
			}

			viewport = new Vector2(
				380f + (float)_random.NextDouble() * (1480f - 380f),
				120f + (float)_random.NextDouble() * (970f - 120f));
			if (IsViewportPointOverStaticEditorUi(viewport)) continue;
			Vector3 origin = camera.ProjectRayOrigin(viewport);
			Vector3 direction = camera.ProjectRayNormal(viewport);
			if (Mathf.Abs(direction.Y) < 0.0001f) continue;
			float t = -origin.Y / direction.Y;
			Vector3 worldPoint = origin + direction * t;
			for (int iteration = 0; iteration < 4; iteration++)
			{
				if (!terrain.TrySampleHeight(worldPoint.X, worldPoint.Z, out float height)) break;
				t = (height - origin.Y) / direction.Y;
				worldPoint = origin + direction * t;
			}

			if (Mathf.Abs(worldPoint.X) > halfWidth - 1f || Mathf.Abs(worldPoint.Z) > halfDepth - 1f) continue;
			if (!terrain.TrySampleHeight(worldPoint.X, worldPoint.Z, out float finalHeight)) continue;
			worldPoint.Y = finalHeight;
			if (_hud.IsMouseOverUI(viewport)) continue;
			return new TerrainPoint { Viewport = viewport, World = worldPoint };
		}

		throw new InvalidOperationException("Could not find a random terrain point.");
	}

	private bool IsViewportPointOverStaticEditorUi(Vector2 viewportPoint)
	{
		if (viewportPoint.X < 340f || viewportPoint.X > 1535f) return true;
		if (viewportPoint.Y < 70f || viewportPoint.Y > 985f) return true;
		return false;
	}

	private void AddFeaturePoint(TerrainPoint point)
	{
		_featurePoints.Add(point);
	}

	private string DescribeCameraState()
	{
		CameraControl? camera = _host.MainCamera;
		if (camera == null)
		{
			return "null";
		}

		Vector3 position = camera.Position;
		Vector3 rotation = camera.RotationDegrees;
		return $"pos=({position.X:F4},{position.Y:F4},{position.Z:F4}) rot=({rotation.X:F4},{rotation.Y:F4},{rotation.Z:F4}) targetHeight={camera.TargetHeight:F4} currentHeight={camera.CurrentHeight:F4} pointer={EditorPointer.Position} mouse={_host.GetViewport().GetMousePosition()}";
	}

	private string DescribeCurrentState()
	{
		TerrainTutorialToolConfig config = CaptureConfig(_host);
		return $"tool={config.Tool} radius={config.BrushRadius:F2} strength={config.BrushStrength:F2} block={config.BlockMode}:{config.BlockLevelHeight:F2} exact={config.ExactHeight:F2} heightFillRaises={config.HeightFillRaises} square={config.Square} swatchG={config.GroundSwatchIndex} swatchC={config.CliffSwatchIndex} water={config.WaterProfileIndex}:{config.WaterHeight:F2} channel={config.PaintChannel} prop={config.PropTemplate} rot={config.PropRotation:F1} scale={config.PropScale:F2} hash={config.ComputeHash()} | {CaptureExtendedState()}";
	}

	private static TerrainTutorialToolConfig CaptureConfig(GameHost host)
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

	private static string DescribeConfigValues(TerrainTutorialToolConfig config)
	{
		return $"tool={config.Tool};mirror={config.MirrorMode};radius={config.BrushRadius:F3};strength={config.BrushStrength:F3};block={config.BlockMode};blockLevel={config.BlockLevelHeight:F3};exact={config.ExactHeight:F3};heightFillRaises={config.HeightFillRaises};square={config.Square};g={config.GroundSwatchIndex};c={config.CliffSwatchIndex};waterP={config.WaterProfileIndex};waterH={config.WaterHeight:F3};waterRemove={config.WaterRemove};waterMode={config.WaterMode};channel={config.PaintChannel};prop={config.PropTemplate};rot={config.PropRotation:F2};scale={config.PropScale:F2};player={config.PlaceUnitPlayerIndex};clump={config.ClumpMode}:{config.ClumpCount:F2}:{config.ClumpScale:F2};randRot={config.RandomRotation};randScale={config.RandomScale};snap={config.SnapToGrid};eye={config.EyedropperMode};pathMask={config.PathingMask};pathAdd={config.PathingAdd};pasteH={config.PasteHeights};pasteW={config.PasteWater};pasteT={config.PasteTextures};pasteE={config.PasteEntities};pasteP={config.PastePathing};pasteRot={config.PasteRotation:F2};reflection={config.PasteReflection};anchor={config.PasteAnchorIndex}";
	}

	private static string CaptureExtendedState()
	{
		GameHost? host = GameContext.Host;
		if (host == null) return string.Empty;
		var tools = GameContext.EditorService.Tools;
		var hud = GameContext.MapEditorHud;
		var interaction = GameContext.EditorService.Interaction;
		var clipboard = GameContext.EditorService.Clipboard;
		return $"mirror={host.EditorMirrorMode};waterRemove={tools.IsWaterRemove};waterMode={host.EditorWaterMode};heightFillRaises={tools.HeightFillRaises};pathMask={hud?.GetSelectedPathingMask() ?? 0};pathMode={(hud?.IsPathingAddMode() == true ? "add" : "clear")};eye={hud?.GetEyedropperMode() ?? ""};pasteH={tools.PasteHeights};pasteW={tools.PasteWater};pasteT={tools.PasteTextures};pasteE={tools.PasteEntities};pasteP={tools.PastePathing};pasteR={tools.PasteRotation:F1};reflection={tools.PasteReflectionMode};anchor={clipboard.PasteAnchorIndex};snap={host.EditorSnapToGrid};randRot={tools.RandomRotation};randScale={tools.RandomScale};clump={host.EditorClumpMode}:{host.EditorClumpCount:F1}:{host.EditorClumpScale:F2};player={tools.PlaceUnitPlayerIndex};selStart={interaction.SelectionStart};selEnd={interaction.SelectionEnd};clip={clipboard.HasCopiedArea}:{clipboard.CopiedAreaWidth}x{clipboard.CopiedAreaDepth}";
	}

	private TerrainTutorialEditorState CaptureExpectedEditorState()
	{
		TerrainTutorialToolConfig config = CaptureConfig(_host);
		return new TerrainTutorialEditorState
		{
			ActiveTool = _host.ActiveEditorTool.ToString(),
			ActivePlaceId = _host.ActivePlaceId,
			BrushRadius = _host.EditorBrushRadius,
			BrushStrength = _host.EditorBrushStrength,
			BrushIsSquare = _host.EditorBrushIsSquare,
			BlockMode = _host.EditorBlockMode,
			BlockLevelHeight = _host.EditorBlockLevelHeight,
			ExactHeight = _host.EditorExactHeight,
			WaterProfileIndex = _host.ActiveWaterProfileIndex,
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

	private TerrainTutorialCameraState CaptureExpectedCameraState()
	{
		CameraControl? camera = _host.MainCamera;
		TerrainTutorialCameraState state = new()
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

	private async Task StopAndVerifyReplayAsync()
	{
		_observer.Observing = false;
		AddLine($"=== STOP RECORDING observerEvents={_observer.Events.Count} ===");
		string expectedPath = _replayPath;
		GameContext.MapEditorReplayService.StopRecording();
		DetachObservers();
		_originalFinalDigest = ComputeDigest();
		_originalFinalConfigState = DescribeCurrentState();
		AddLine($"FINAL_ORIGINAL_DIGEST {_originalFinalDigest.ToSummary()}");
		AddLine($"FINAL_ORIGINAL_CONFIG {_originalFinalConfigState}");
		if (!File.Exists(expectedPath))
		{
			throw new InvalidOperationException($"Replay file '{expectedPath}' was not written.");
		}

		File.Copy(expectedPath, _replayCopyPath, overwrite: true);
		_replay = TerrainTutorialReplayStore.Load(expectedPath);
		if (_replay == null) throw new InvalidOperationException("Loaded replay is null.");
		AddLine($"VERIFY replay loaded events={_replay.Events.Count} observer={_observer.Events.Count} kind={_replay.ReplayKind} version={_replay.Version}");
		_snapshotDirectory = GameContext.ReplayStorageService.ResolveSnapshotDirectory(expectedPath, _replay.StartMapFolder);
		AddLine($"VERIFY snapshotDir={_snapshotDirectory} exists={Directory.Exists(_snapshotDirectory)} startMapFolder={_replay.StartMapFolder}");
		if (Directory.Exists(_snapshotDirectory))
		{
			_snapshotMapDigest = ComputeDirectoryDigest(_snapshotDirectory);
		}

		CheckReplayHeader(expectedPath);
		CheckEditorAndCameraState();
		CheckEventsAgainstObserver();
		AnalyzeHistoryCoverage();
		await WaitFramesAsync(2);
	}

	private void CheckReplayHeader(string path)
	{
		if (_replay == null) return;
		Check("replay.kind", _replay.ReplayKind == "map_editor", $"got '{_replay.ReplayKind}'");
		Check("replay.version", _replay.Version == 1, $"got {_replay.Version}");
		Check("replay.width", _replay.Width == _host.GroundTerrain!.Width, $"replay={_replay.Width} terrain={_host.GroundTerrain!.Width}");
		Check("replay.depth", _replay.Depth == _host.GroundTerrain!.Depth, $"replay={_replay.Depth} terrain={_host.GroundTerrain!.Depth}");
		Check("replay.quadSize", Math.Abs(_replay.QuadSize - _host.GroundTerrain!.QuadSize) < 0.0001f, $"replay={_replay.QuadSize} terrain={_host.GroundTerrain!.QuadSize}");
		Check("replay.startMapFolder.nonempty", !string.IsNullOrWhiteSpace(_replay.StartMapFolder), _replay.StartMapFolder);
		Check("replay.snapshotDirectory.exists", Directory.Exists(_snapshotDirectory), _snapshotDirectory);
		Check("replay.snapshotMatchesWorkMap", _initialMapDigest == _snapshotMapDigest, $"work={_initialMapDigest} snapshot={_snapshotMapDigest}");
		Check("replay.timestamp", _replay.Timestamp > 0, _replay.Timestamp.ToString(CultureInfo.InvariantCulture));
		Check("replay.mapName.nonempty", !string.IsNullOrWhiteSpace(_replay.MapName), _replay.MapName);
		Check("replay.apm", _replay.Apm == 240, $"got {_replay.Apm}");
		string fileName = Path.GetFileName(path);
		Check("replay.filename", fileName.StartsWith("editor_", StringComparison.Ordinal) && fileName.EndsWith(".json", StringComparison.Ordinal), fileName);
		Check("replay.snapshotBesideFile", File.Exists(Path.Combine(Path.GetDirectoryName(path)!, Path.GetFileNameWithoutExtension(path) + ".map", "terrain.json")) || File.Exists(Path.Combine(_snapshotDirectory, "metadata.json")), _snapshotDirectory);
	}

	private void CheckEditorAndCameraState()
	{
		if (_replay == null || _expectedEditorState == null || _expectedCameraState == null) return;
		TerrainTutorialEditorState? actual = _replay.EditorState;
		Check("editorState.present", actual != null, actual != null ? "present" : "null");
		if (actual != null)
		{
			TerrainTutorialEditorState expected = _expectedEditorState;
			Check("editorState.activeTool", actual.ActiveTool == expected.ActiveTool, $"{actual.ActiveTool} vs {expected.ActiveTool}");
			Check("editorState.activePlaceId", actual.ActivePlaceId == expected.ActivePlaceId, $"'{actual.ActivePlaceId}' vs '{expected.ActivePlaceId}'");
			Check("editorState.brushRadius", Near(actual.BrushRadius, expected.BrushRadius), $"{actual.BrushRadius} vs {expected.BrushRadius}");
			Check("editorState.brushStrength", Near(actual.BrushStrength, expected.BrushStrength), $"{actual.BrushStrength} vs {expected.BrushStrength}");
			Check("editorState.brushIsSquare", actual.BrushIsSquare == expected.BrushIsSquare, $"{actual.BrushIsSquare} vs {expected.BrushIsSquare}");
			Check("editorState.blockMode", actual.BlockMode == expected.BlockMode, $"{actual.BlockMode} vs {expected.BlockMode}");
			Check("editorState.blockLevelHeight", Near(actual.BlockLevelHeight, expected.BlockLevelHeight), $"{actual.BlockLevelHeight} vs {expected.BlockLevelHeight}");
			Check("editorState.exactHeight", Near(actual.ExactHeight, expected.ExactHeight), $"{actual.ExactHeight} vs {expected.ExactHeight}");
			Check("editorState.waterProfileIndex", actual.WaterProfileIndex == expected.WaterProfileIndex, $"{actual.WaterProfileIndex} vs {expected.WaterProfileIndex}");
			Check("editorState.waterHeight", Near(actual.WaterHeight, expected.WaterHeight), $"{actual.WaterHeight} vs {expected.WaterHeight}");
			Check("editorState.groundSwatch", actual.GroundSwatchIndex == expected.GroundSwatchIndex, $"{actual.GroundSwatchIndex} vs {expected.GroundSwatchIndex}");
			Check("editorState.cliffSwatch", actual.CliffSwatchIndex == expected.CliffSwatchIndex, $"{actual.CliffSwatchIndex} vs {expected.CliffSwatchIndex}");
			Check("editorState.paintChannel", actual.PaintChannel == expected.PaintChannel, $"{actual.PaintChannel} vs {expected.PaintChannel}");
			Check("editorState.propRotation", Near(actual.PropRotation, expected.PropRotation), $"{actual.PropRotation} vs {expected.PropRotation}");
			Check("editorState.propScale", Near(actual.PropScale, expected.PropScale), $"{actual.PropScale} vs {expected.PropScale}");
			Check("editorState.mouseMode", actual.MouseMode == expected.MouseMode, $"{actual.MouseMode} vs {expected.MouseMode}");
			Check("editorState.toolConfigHash", actual.ToolConfigHash == expected.ToolConfigHash, $"{actual.ToolConfigHash} vs {expected.ToolConfigHash}");
			Check("editorState.config.values", DescribeConfigValues(actual.Config) == DescribeConfigValues(expected.Config), $"{DescribeConfigValues(actual.Config)} vs {DescribeConfigValues(expected.Config)}");
			Check("editorState.config.hashMatchesValues", actual.Config.ComputeHash() == actual.ToolConfigHash, $"{actual.Config.ComputeHash()} vs {actual.ToolConfigHash}");
		}

		TerrainTutorialCameraState? actualCamera = _replay.Camera;
		Check("camera.present", actualCamera != null, actualCamera != null ? "present" : "null");
		if (actualCamera != null)
		{
			TerrainTutorialCameraState expected = _expectedCameraState;
			Check("camera.position", Near(actualCamera.PositionX, expected.PositionX) && Near(actualCamera.PositionY, expected.PositionY) && Near(actualCamera.PositionZ, expected.PositionZ), $"({actualCamera.PositionX},{actualCamera.PositionY},{actualCamera.PositionZ}) vs ({expected.PositionX},{expected.PositionY},{expected.PositionZ})");
			Check("camera.free", actualCamera.IsFreeCamera == expected.IsFreeCamera, $"{actualCamera.IsFreeCamera} vs {expected.IsFreeCamera}");
			Check("camera.height", Near(actualCamera.TargetHeight, expected.TargetHeight) && Near(actualCamera.CurrentHeight, expected.CurrentHeight), $"{actualCamera.TargetHeight}/{actualCamera.CurrentHeight} vs {expected.TargetHeight}/{expected.CurrentHeight}");
			Check("camera.yaw", Near(actualCamera.TargetYaw, expected.TargetYaw) && Near(actualCamera.CurrentYaw, expected.CurrentYaw), $"{actualCamera.TargetYaw}/{actualCamera.CurrentYaw} vs {expected.TargetYaw}/{expected.CurrentYaw}");
			Check("camera.pitch", Near(actualCamera.TargetPitch, expected.TargetPitch) && Near(actualCamera.CurrentPitch, expected.CurrentPitch), $"{actualCamera.TargetPitch}/{actualCamera.CurrentPitch} vs {expected.TargetPitch}/{expected.CurrentPitch}");
			Check("camera.topDown", actualCamera.IsTopDown == expected.IsTopDown, $"{actualCamera.IsTopDown} vs {expected.IsTopDown}");
			Check("camera.swings", Near(actualCamera.YawSwing, expected.YawSwing) && Near(actualCamera.PitchSwing, expected.PitchSwing), $"{actualCamera.YawSwing}/{actualCamera.PitchSwing} vs {expected.YawSwing}/{expected.PitchSwing}");
		}
	}

	private void CheckEventsAgainstObserver()
	{
		if (_replay == null) return;
		Check("events.count", _replay.Events.Count == _observer.Events.Count, $"replay={_replay.Events.Count} observer={_observer.Events.Count}");
		int count = Math.Min(_replay.Events.Count, _observer.Events.Count);
		int mismatches = 0;
		int fieldMismatches = 0;
		int toolMismatches = 0;
		int hashMismatches = 0;
		int timingIssues = 0;
		double previousTime = 0.0;
		double expectedReplayTime = 0.0;
		double maxTimingDelta = 0.0;
		double previousWall = _recordingStartWall;
		bool firstEvent = true;
		for (int index = 0; index < count; index++)
		{
			TerrainTutorialEvent replayEvent = _replay.Events[index];
			ObservedEvent observed = _observer.Events[index];
			List<string> issues = new();
			if (replayEvent.Kind != "input") issues.Add($"kind={replayEvent.Kind}");
			if (replayEvent.Tool != observed.Tool)
			{
				toolMismatches++;
				issues.Add($"tool '{replayEvent.Tool}' != '{observed.Tool}'");
			}

			if (replayEvent.ToolConfigHash != observed.Hash)
			{
				hashMismatches++;
				issues.Add($"hash '{replayEvent.ToolConfigHash}' != '{observed.Hash}'");
			}

			string replayConfigValues = DescribeConfigValues(replayEvent.Config);
			if (replayConfigValues != observed.FullConfig)
			{
				hashMismatches++;
				issues.Add($"eventConfig '{replayConfigValues}' != '{observed.FullConfig}'");
			}

			if (replayEvent.Config.ComputeHash() != replayEvent.ToolConfigHash)
			{
				hashMismatches++;
				issues.Add($"eventStoredHash '{replayEvent.ToolConfigHash}' != '{replayEvent.Config.ComputeHash()}'");
			}

			List<string> historyConfigIssues = CompareEventHistoryFields(replayEvent, observed.Config);
			if (historyConfigIssues.Count > 0)
			{
				fieldMismatches++;
				issues.AddRange(historyConfigIssues);
			}

			if (replayEvent.Input == null)
			{
				issues.Add("input=null");
			}
			else
			{
				List<string> inputIssues = CompareInputFields(observed.Input, replayEvent.Input);
				if (inputIssues.Count > 0)
				{
					fieldMismatches++;
					issues.AddRange(inputIssues);
				}
			}

			if (replayEvent.Time < -0.0001)
			{
				timingIssues++;
				issues.Add($"negative time {replayEvent.Time}");
			}

			if (index > 0 && replayEvent.Time + 0.0001 < previousTime)
			{
				timingIssues++;
				issues.Add($"non-monotonic time {previousTime:F4}->{replayEvent.Time:F4}");
			}

			double gap = index == 0 ? observed.WallTime - previousWall : observed.WallTime - previousWall;
			expectedReplayTime += Math.Min(Math.Max(gap, 0.0), 1.0);
			double timingDelta = replayEvent.Time - expectedReplayTime;
			if (Math.Abs(timingDelta) > maxTimingDelta) maxTimingDelta = Math.Abs(timingDelta);
			if (Math.Abs(timingDelta) > 0.12)
			{
				timingIssues++;
				issues.Add($"time {replayEvent.Time:F3} expected~{expectedReplayTime:F3}");
			}

			if (index > 0 && replayEvent.Time - previousTime > 1.0002)
			{
				timingIssues++;
				issues.Add($"gap {(replayEvent.Time - previousTime):F3} > 1.0");
			}

			if (firstEvent)
			{
				if (replayEvent.Time > 1.0002)
				{
					timingIssues++;
					issues.Add($"first gap {replayEvent.Time:F3} > 1.0");
				}

				firstEvent = false;
			}

			previousTime = replayEvent.Time;
			previousWall = observed.WallTime;
			if (issues.Count > 0)
			{
				mismatches++;
				if (mismatches <= 25)
				{
					AddLine($"EVENT_MISMATCH index={index} issues={string.Join(" | ", issues)}");
				}
			}
		}

		AddLine($"VERIFY events signedFieldMismatches={mismatches} toolMismatches={toolMismatches} hashMismatches={hashMismatches} inputFieldMismatches={fieldMismatches} timingIssues={timingIssues} maxTimingDelta={maxTimingDelta:F4}s");
		Check("events.toolHistoryMatchesHostState", toolMismatches == 0, $"mismatches={toolMismatches}");
		Check("events.configHashMatchesHostState", hashMismatches == 0, $"mismatches={hashMismatches}");
		Check("events.inputFieldsMatchCapturedInput", fieldMismatches == 0, $"mismatches={fieldMismatches}");
		Check("events.timingMatchesExpectedGaps", timingIssues == 0, $"issues={timingIssues} maxDelta={maxTimingDelta:F4}s");
		int popupDownPresses = _replay.Events.Count(e => e.Input != null && e.Input.Kind == "key" && e.Input.Pressed && e.Input.Keycode == (long)Key.Down);
		int leftPresses = _replay.Events.Count(e => e.Input != null && e.Input.Kind == "mouse_button" && e.Input.ButtonIndex == (int)MouseButton.Left && e.Input.Pressed);
		int leftReleases = _replay.Events.Count(e => e.Input != null && e.Input.Kind == "mouse_button" && e.Input.ButtonIndex == (int)MouseButton.Left && !e.Input.Pressed);
		AddLine($"VERIFY popupControls popupDownPresses={popupDownPresses} leftPresses={leftPresses} leftReleases={leftReleases}");
		Check("events.popupKeyNavigationRecorded", popupDownPresses > 0, $"popupDownPresses={popupDownPresses}");
		Check("events.mousePressReleaseBalanced", leftPresses == leftReleases, $"leftPresses={leftPresses} leftReleases={leftReleases}");
		Check("events.noFieldMismatch", mismatches == 0, $"mismatches={mismatches}");
		if (mismatches > 0)
		{
			_observerMismatch = true;
			_observerMismatchCount = mismatches;
		}

		foreach (OperationRecord op in _operations)
		{
			if (op.ConfigPhaseIndex > 0 && op.ConfigPhaseIndex <= _phases.Count)
			{
				PhaseRecord phase = _phases[op.ConfigPhaseIndex - 1];
				if (phase.BoundaryIndex > 0 && phase.BoundaryIndex <= _replay.Events.Count)
				{
					phase.BoundaryTime = _replay.Events[phase.BoundaryIndex - 1].Time;
				}
			}

			if (op.EffectPhaseIndex > 0 && op.EffectPhaseIndex <= _phases.Count)
			{
				PhaseRecord phase = _phases[op.EffectPhaseIndex - 1];
				if (phase.BoundaryIndex > 0 && phase.BoundaryIndex <= _replay.Events.Count)
				{
					phase.BoundaryTime = _replay.Events[phase.BoundaryIndex - 1].Time;
				}
			}

			Check($"op.{op.Index:00}.{op.Name}.actionRecorded", op.ActionRecordedCorrectly, op.ActionRecordCheck);
		}

		foreach (PhaseRecord phase in _phases)
		{
			if (phase.BoundaryIndex > 0 && phase.BoundaryIndex <= _replay.Events.Count)
			{
				phase.BoundaryTime = _replay.Events[phase.BoundaryIndex - 1].Time;
			}
			else
			{
				phase.BoundaryTime = 0.0;
			}
		}
	}

	private static List<string> CompareEventHistoryFields(TerrainTutorialEvent replayEvent, TerrainTutorialToolConfig config)
	{
		List<string> issues = new();
		if (replayEvent.Tool != config.Tool) issues.Add($"history.Tool {replayEvent.Tool} != {config.Tool}");
		if (replayEvent.BrushRadius != config.BrushRadius) issues.Add($"history.BrushRadius {replayEvent.BrushRadius} != {config.BrushRadius}");
		if (replayEvent.BrushStrength != config.BrushStrength) issues.Add($"history.BrushStrength {replayEvent.BrushStrength} != {config.BrushStrength}");
		if (replayEvent.Square != config.Square) issues.Add($"history.Square {replayEvent.Square} != {config.Square}");
		if (replayEvent.BlockMode != config.BlockMode) issues.Add($"history.BlockMode {replayEvent.BlockMode} != {config.BlockMode}");
		if (replayEvent.HeightFillRaises != config.HeightFillRaises) issues.Add($"history.HeightFillRaises {replayEvent.HeightFillRaises} != {config.HeightFillRaises}");
		if (replayEvent.BlockLevelHeight != config.BlockLevelHeight) issues.Add($"history.BlockLevelHeight {replayEvent.BlockLevelHeight} != {config.BlockLevelHeight}");
		if (replayEvent.ExactHeight != config.ExactHeight) issues.Add($"history.ExactHeight {replayEvent.ExactHeight} != {config.ExactHeight}");
		if (replayEvent.GroundSwatchIndex != config.GroundSwatchIndex) issues.Add($"history.GroundSwatchIndex {replayEvent.GroundSwatchIndex} != {config.GroundSwatchIndex}");
		if (replayEvent.CliffSwatchIndex != config.CliffSwatchIndex) issues.Add($"history.CliffSwatchIndex {replayEvent.CliffSwatchIndex} != {config.CliffSwatchIndex}");
		if (replayEvent.WaterProfileIndex != config.WaterProfileIndex) issues.Add($"history.WaterProfileIndex {replayEvent.WaterProfileIndex} != {config.WaterProfileIndex}");
		if (replayEvent.WaterHeight != config.WaterHeight) issues.Add($"history.WaterHeight {replayEvent.WaterHeight} != {config.WaterHeight}");
		if (replayEvent.PaintChannel != config.PaintChannel) issues.Add($"history.PaintChannel {replayEvent.PaintChannel} != {config.PaintChannel}");
		if (replayEvent.PropTemplate != config.PropTemplate) issues.Add($"history.PropTemplate {replayEvent.PropTemplate} != {config.PropTemplate}");
		if (replayEvent.PropRotation != config.PropRotation) issues.Add($"history.PropRotation {replayEvent.PropRotation} != {config.PropRotation}");
		if (replayEvent.PropScale != config.PropScale) issues.Add($"history.PropScale {replayEvent.PropScale} != {config.PropScale}");
		if (replayEvent.PathingMask != config.PathingMask) issues.Add($"history.PathingMask {replayEvent.PathingMask} != {config.PathingMask}");
		if (replayEvent.PathingAdd != config.PathingAdd) issues.Add($"history.PathingAdd {replayEvent.PathingAdd} != {config.PathingAdd}");
		string layers = string.Join(",", new[]
		{
			config.PasteHeights ? "Heights" : null,
			config.PasteTextures ? "Textures" : null,
			config.PasteWater ? "Water" : null,
			config.PastePathing ? "Pathing" : null,
			config.PasteEntities ? "Entities" : null
		}.Where(value => value != null));
		if (replayEvent.PasteLayers != layers) issues.Add($"history.PasteLayers '{replayEvent.PasteLayers}' != '{layers}'");
		if (replayEvent.PasteRotation != config.PasteRotation) issues.Add($"history.PasteRotation {replayEvent.PasteRotation} != {config.PasteRotation}");
		if (replayEvent.PasteReflection != config.PasteReflection) issues.Add($"history.PasteReflection {replayEvent.PasteReflection} != {config.PasteReflection}");
		return issues;
	}

	private static List<string> CompareInputFields(TerrainTutorialInputEvent expected, TerrainTutorialInputEvent actual)
	{
		List<string> issues = new();
		if (expected.Kind != actual.Kind) issues.Add($"inputKind {actual.Kind} != {expected.Kind}");
		CompareFloat(issues, "PositionX", expected.PositionX, actual.PositionX);
		CompareFloat(issues, "PositionY", expected.PositionY, actual.PositionY);
		CompareFloat(issues, "GlobalPositionX", expected.GlobalPositionX, actual.GlobalPositionX);
		CompareFloat(issues, "GlobalPositionY", expected.GlobalPositionY, actual.GlobalPositionY);
		CompareFloat(issues, "RelativeX", expected.RelativeX, actual.RelativeX);
		CompareFloat(issues, "RelativeY", expected.RelativeY, actual.RelativeY);
		if (expected.ButtonIndex != actual.ButtonIndex) issues.Add($"ButtonIndex {actual.ButtonIndex} != {expected.ButtonIndex}");
		if (expected.ButtonMask != actual.ButtonMask) issues.Add($"ButtonMask {actual.ButtonMask} != {expected.ButtonMask}");
		if (expected.Pressed != actual.Pressed) issues.Add($"Pressed {actual.Pressed} != {expected.Pressed}");
		if (expected.Canceled != actual.Canceled) issues.Add($"Canceled {actual.Canceled} != {expected.Canceled}");
		if (expected.DoubleClick != actual.DoubleClick) issues.Add($"DoubleClick {actual.DoubleClick} != {expected.DoubleClick}");
		CompareFloat(issues, "Factor", expected.Factor, actual.Factor);
		CompareFloat(issues, "Pressure", expected.Pressure, actual.Pressure);
		if (expected.Keycode != actual.Keycode) issues.Add($"Keycode {actual.Keycode} != {expected.Keycode}");
		if (expected.PhysicalKeycode != actual.PhysicalKeycode) issues.Add($"PhysicalKeycode {actual.PhysicalKeycode} != {expected.PhysicalKeycode}");
		if (expected.KeyLabel != actual.KeyLabel) issues.Add($"KeyLabel {actual.KeyLabel} != {expected.KeyLabel}");
		if (expected.Unicode != actual.Unicode) issues.Add($"Unicode {actual.Unicode} != {expected.Unicode}");
		if (expected.Echo != actual.Echo) issues.Add($"Echo {actual.Echo} != {expected.Echo}");
		if (expected.ShiftPressed != actual.ShiftPressed) issues.Add($"Shift {actual.ShiftPressed} != {expected.ShiftPressed}");
		if (expected.CtrlPressed != actual.CtrlPressed) issues.Add($"Ctrl {actual.CtrlPressed} != {expected.CtrlPressed}");
		if (expected.AltPressed != actual.AltPressed) issues.Add($"Alt {actual.AltPressed} != {expected.AltPressed}");
		if (expected.MetaPressed != actual.MetaPressed) issues.Add($"Meta {actual.MetaPressed} != {expected.MetaPressed}");
		return issues;
	}

	private static void CompareFloat(List<string> issues, string label, float expected, float actual)
	{
		if (float.IsNaN(expected) && float.IsNaN(actual)) return;
		if (Math.Abs(expected - actual) > 0.001f) issues.Add($"{label} {actual} != {expected}");
	}

	private void AnalyzeHistoryCoverage()
	{
		if (_replay == null) return;
		Dictionary<string, int> toolCounts = new();
		Dictionary<string, HashSet<string>> toolHashes = new();
		Dictionary<string, HashSet<string>> hashFullConfigs = new();
		Dictionary<string, HashSet<string>> hashExtendedStates = new();
		int extendedChangesWithSameToolHash = 0;
		List<string> examples = new();
		string previousSignature = string.Empty;
		string previousExtended = string.Empty;
		for (int index = 0; index < _observer.Events.Count; index++)
		{
			ObservedEvent observed = _observer.Events[index];
			toolCounts[observed.Tool] = toolCounts.TryGetValue(observed.Tool, out int tc) ? tc + 1 : 1;
			if (!toolHashes.TryGetValue(observed.Tool, out HashSet<string>? hashes))
			{
				hashes = new HashSet<string>();
				toolHashes[observed.Tool] = hashes;
			}

			hashes.Add(observed.Hash);
			string hashKey = $"{observed.Tool}|{observed.Hash}";
			if (!hashFullConfigs.TryGetValue(hashKey, out HashSet<string>? configs))
			{
				configs = new HashSet<string>();
				hashFullConfigs[hashKey] = configs;
			}

			configs.Add(observed.FullConfig);
			if (!hashExtendedStates.TryGetValue(hashKey, out HashSet<string>? states))
			{
				states = new HashSet<string>();
				hashExtendedStates[hashKey] = states;
			}

			states.Add(observed.ExtendedState);
			string signature = $"{observed.Tool}|{observed.Hash}";
			if (index > 0 && signature == previousSignature && observed.ExtendedState != previousExtended)
			{
				extendedChangesWithSameToolHash++;
				if (examples.Count < 6)
				{
					examples.Add($"event#{index} tool={observed.Tool} hash={observed.Hash} state '{previousExtended}' -> '{observed.ExtendedState}'");
				}
			}

			previousSignature = signature;
			previousExtended = observed.ExtendedState;
		}

		AddLine("=== HISTORY TOOL COVERAGE ===");
		foreach (KeyValuePair<string, int> pair in toolCounts.OrderBy(pair => pair.Key))
		{
			int distinctHashes = toolHashes[pair.Key].Count;
			AddLine($"TOOL {pair.Key}: events={pair.Value} distinctToolConfigHashes={distinctHashes}");
		}

		List<string> expectedTools = new()
		{
			"Raise", "Lower", "Height", "Smooth", "Plateau", "Ramp", "Noise", "Water", "HeightFill",
			"PaintTexture", "FloodFill", "PaintPathing", "FloodFillPathing", "DrawCoordinate",
			"SelectMove", "PlaceUnit", "PlaceProp", "PlaceDecal", "PlaceVfx", "PlaceItem",
			"DeleteObject", "SelectArea", "PasteArea", "Eyedropper", "Measure"
		};
		foreach (string tool in expectedTools)
		{
			Check($"coverage.tool.{tool}", toolCounts.ContainsKey(tool), $"{toolCounts.GetValueOrDefault(tool)} events");
		}

		int maxDistinctConfigsPerHash = 0;
		string maxConfigHashKey = string.Empty;
		int maxDistinctStatesPerHash = 0;
		string maxStateHashKey = string.Empty;
		foreach (KeyValuePair<string, HashSet<string>> pair in hashFullConfigs)
		{
			if (pair.Value.Count > maxDistinctConfigsPerHash)
			{
				maxDistinctConfigsPerHash = pair.Value.Count;
				maxConfigHashKey = pair.Key;
			}
		}

		foreach (KeyValuePair<string, HashSet<string>> pair in hashExtendedStates)
		{
			if (pair.Value.Count > maxDistinctStatesPerHash)
			{
				maxDistinctStatesPerHash = pair.Value.Count;
				maxStateHashKey = pair.Key;
			}
		}

		AddLine($"HASH_COLLAPSE maxDistinctConfigValuesPerToolHash={maxDistinctConfigsPerHash} key={maxConfigHashKey}");
		AddLine($"UNHASHED_UX maxDistinctExtendedStatesPerToolHash={maxDistinctStatesPerHash} key={maxStateHashKey}");
		AddLine($"UNHASHED_UX transitionsWithSameToolAndHash={extendedChangesWithSameToolHash}");
		foreach (string example in examples) AddLine($"UNHASHED_EXAMPLE {example}");
		AddLine("=== UX EXERCISED ===");
		foreach (KeyValuePair<string, int> pair in _exerciseCounts.OrderBy(pair => pair.Key))
		{
			AddLine($"UX_CONTROL {pair.Key}: interactions={pair.Value}");
		}

		AddLine($"UX_CONTROLS_TOTAL distinct={_exerciseCounts.Count} issues={_initialMissingControlIssues}");
		Check("ux.controls.noFailures", _initialMissingControlIssues == 0, $"issues={_initialMissingControlIssues}");
	}

	private async Task RunPlaybackAsync()
	{
		if (_replay == null) return;
		AddLine("=== PLAYBACK START ===");
		GameContext.UserInterface!.TransitionTo(GameScreen.ReplayList);
		bool listReady = await WaitUntilAsync(() => FindNamedDescendant<Control>(GameContext.UserInterface, "ReplayListPanel") != null, 10.0);
		Check("playback.replayListOpened", listReady, $"ready={listReady}");
		await WaitForFadeClearAsync();
		await WaitFramesAsync(2);
		Control? replayPanel = FindNamedDescendant<Control>(GameContext.UserInterface, "ReplayListPanel");
		if (replayPanel == null) throw new InvalidOperationException("Replay list panel missing.");
		Button? playButton = null;
		foreach (Button candidate in FindAllNamedDescendants<Button>(replayPanel, "PlayBtn_Button"))
		{
			playButton = candidate;
			break;
		}

		if (playButton == null) throw new InvalidOperationException("No replay play button found.");
		await ClickControlAsync(playButton);
		MapEditorReplayPlayback? playback = null;
		for (int attempt = 0; attempt < 300 && playback == null; attempt++)
		{
			playback = GetTree().Root.GetNodeOrNull<MapEditorReplayPlayback>("MapEditorReplayPlayback");
			if (playback == null) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
		}

		Check("playback.nodeStarted", playback != null, playback != null ? playback.Name.ToString() : "null");
		if (playback == null) throw new InvalidOperationException("Playback node did not start.");
		_playback = playback;
		Check("playback.correctReplayLoaded", Path.GetFullPath(playback.ReplayPath) == Path.GetFullPath(_replayPath), $"playback={playback.ReplayPath} expected={_replayPath}");
		_playbackElapsedField = typeof(MapEditorReplayPlayback).GetField("_elapsed", BindingFlags.NonPublic | BindingFlags.Instance);
		_playbackEventIndexField = typeof(MapEditorReplayPlayback).GetField("_eventIndex", BindingFlags.NonPublic | BindingFlags.Instance);
		_playbackPlayingField = typeof(MapEditorReplayPlayback).GetField("_playing", BindingFlags.NonPublic | BindingFlags.Instance);
		_playbackFinishedField = typeof(MapEditorReplayPlayback).GetField("_finishedShown", BindingFlags.NonPublic | BindingFlags.Instance);
		_playbackWorkingDirectoryField = typeof(MapEditorReplayPlayback).GetField("_workingDirectory", BindingFlags.NonPublic | BindingFlags.Instance);
		bool overlayReady = await WaitUntilAsync(() => playback.GetNodeOrNull<CanvasLayer>("MapEditorReplayOverlayLayer") != null, 15.0);
		Check("playback.overlayCreated", overlayReady, $"ready={overlayReady}");
		await WaitForFadeClearAsync();
		bool playing = await WaitUntilAsync(() => GetPlaybackBool(_playbackPlayingField), 10.0);
		Check("playback.playing", playing, $"playing={playing}");
		_playbackWorkingDirectory = GetPlaybackString(_playbackWorkingDirectoryField);
		AddLine($"PLAYBACK workingDirectory={_playbackWorkingDirectory} exists={Directory.Exists(_playbackWorkingDirectory)}");
		Check("playback.workingDirectoryExists", Directory.Exists(_playbackWorkingDirectory), _playbackWorkingDirectory);
		Label? statusLabel = FindNamedDescendant<Label>(playback, "MapEditorReplayStatusLabel");
		Check("playback.statusLabel.text", statusLabel != null && statusLabel.Text.Contains("Watching", StringComparison.OrdinalIgnoreCase), statusLabel?.Text ?? "null");
		await WaitFramesAsync(2);
		foreach (PhaseRecord phase in _phases)
		{
			double targetTime = phase.BoundaryTime + 0.22;
			while (true)
			{
				double elapsed = GetPlaybackDouble(_playbackElapsedField);
				bool finishedShown = GetPlaybackBool(_playbackFinishedField);
				if (elapsed >= targetTime || finishedShown) break;
				if (!GetPlaybackBool(_playbackPlayingField) && !finishedShown) break;
				await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
			}

			bool finishedAtCapture = GetPlaybackBool(_playbackFinishedField);
			if (finishedAtCapture)
			{
				await WaitFramesAsync(2);
			}

			double capturedElapsed = GetPlaybackDouble(_playbackElapsedField);
			int capturedIndex = GetPlaybackInt(_playbackEventIndexField);
			phase.PlaybackElapsedAtCapture = capturedElapsed;
			phase.PlaybackEventIndexAtCapture = capturedIndex;
			phase.PlaybackFinishedOverlay = finishedAtCapture;
			phase.PlaybackToolAtCapture = _host.ActiveEditorTool.ToString();
			phase.PlaybackConfig = DescribeCurrentState();
			phase.PlaybackCamera = DescribeCameraState();
			phase.PlaybackDigest = ComputeDigest().ToSummary();
			phase.PlaybackPath = Path.Combine(_outputDirectory, "playback", phase.Name + ".png");
			SaveScreenshot(phase.PlaybackPath);
			phase.PlaybackCaptured = true;
			AddLine($"PLAYBACK_SHOT {phase.Name} boundaryIndex={phase.BoundaryIndex} boundaryTime={phase.BoundaryTime:F3} target={targetTime:F3} elapsed={capturedElapsed:F3} eventIndex={capturedIndex} finishedOverlay={finishedAtCapture} tool={phase.PlaybackToolAtCapture}");
			AddLine($"PLAYBACK_CAMERA {phase.Name} orig={phase.OriginalCamera} play={phase.PlaybackCamera}");
			if (phase.PlaybackDigest != phase.OriginalDigest)
			{
				AddLine($"PLAYBACK_DIGEST_DIFF {phase.Name} orig={phase.OriginalDigest} play={phase.PlaybackDigest}");
			}
			if (phase.PlaybackConfig != phase.OriginalConfig)
			{
				AddLine($"PLAYBACK_CONFIG_DIFF {phase.Name} orig={phase.OriginalConfig} play={phase.PlaybackConfig}");
			}
		}

		bool finished = await WaitUntilAsync(() => FindNamedDescendant<Control>(playback, "MapEditorReplayReturnPanel") != null, 20.0);
		Check("playback.finishedOverlay", finished, $"finished={finished}");
		Label? finishedLabel = FindNamedDescendant<Label>(playback, "MapEditorReplayFinishedLabel");
		Check("playback.finishedLabel.text", finishedLabel != null && finishedLabel.Text.Contains("finished", StringComparison.OrdinalIgnoreCase), finishedLabel?.Text ?? "null");
		Check("playback.eventIndexAtEnd", GetPlaybackInt(_playbackEventIndexField) == _replay.Events.Count, $"{GetPlaybackInt(_playbackEventIndexField)}/{_replay.Events.Count}");
		Check("playback.playingFalseAtEnd", !GetPlaybackBool(_playbackPlayingField), $"{GetPlaybackBool(_playbackPlayingField)}");
		DigestSnapshot playbackFinalDigest = ComputeDigest();
		string playbackFinalConfigState = DescribeCurrentState();
		AddLine($"FINAL_PLAYBACK_DIGEST {playbackFinalDigest.ToSummary()}");
		AddLine($"FINAL_PLAYBACK_CONFIG {playbackFinalConfigState}");
		Check("playback.finalMapDigestMatchesOriginal", playbackFinalDigest.ToSummary() == _originalFinalDigest?.ToSummary(), $"playback={playbackFinalDigest.ToSummary()} original={_originalFinalDigest?.ToSummary()}");
		Check("playback.finalConfigMatchesOriginal", playbackFinalConfigState == _originalFinalConfigState, $"playback={playbackFinalConfigState} original={_originalFinalConfigState}");
		SaveScreenshot(Path.Combine(_outputDirectory, "playback_finished_full.png"));
		Control? returnPanel = FindNamedDescendant<Control>(playback, "MapEditorReplayReturnPanel");
		if (returnPanel != null)
		{
			_finishedPanelRect = returnPanel.GetGlobalRect();
		}

		Button? returnButton = FindNamedDescendant<Button>(playback, "ReturnToReplaysButton");
		Check("playback.returnButton", returnButton != null, returnButton != null ? "present" : "null");
		if (returnButton != null)
		{
			await ClickControlAsync(returnButton);
			await WaitSecondsAsync(0.35);
			Check("playback.sessionFlagCleared", !GameContext.SessionState.IsPlayingMapEditorReplay, $"{GameContext.SessionState.IsPlayingMapEditorReplay}");
			bool cleaned = await WaitUntilAsync(() => string.IsNullOrEmpty(_playbackWorkingDirectory) || !Directory.Exists(_playbackWorkingDirectory), 5.0);
			Check("playback.workingDirectoryCleaned", cleaned, _playbackWorkingDirectory);
			bool nodeFreed = await WaitUntilAsync(() => !GodotObject.IsInstanceValid(playback) || playback.GetTree() == null, 5.0);
			Check("playback.nodeFreed", nodeFreed, "nodeFreed=" + nodeFreed);
			bool listReturned = await WaitUntilAsync(() => FindNamedDescendant<Control>(GameContext.UserInterface, "ReplayListPanel") != null, 5.0);
			Check("playback.returnedToList", listReturned, $"returned={listReturned}");
			Check("playback.originalReplayStillExists", File.Exists(_replayPath), _replayPath);
			Check("playback.snapshotStillExists", Directory.Exists(_snapshotDirectory), _snapshotDirectory);
			_afterReplayListing = ListReplayDirectory();
			AddLine($"REPLAY_DIR_AFTER_PLAYBACK={_afterReplayListing}");
		}
	}

	private async Task CleanupReplayFilesAsync()
	{
		AddLine("=== CLEANUP ===");
		if (!string.IsNullOrEmpty(_replayPath) && File.Exists(_replayPath))
		{
			GameContext.ReplayStorageService.DeleteReplay(_replayPath);
		}

		if (!string.IsNullOrEmpty(_snapshotDirectory) && Directory.Exists(_snapshotDirectory))
		{
			Directory.Delete(_snapshotDirectory, recursive: true);
		}

		if (!string.IsNullOrEmpty(_playbackWorkingDirectory) && Directory.Exists(_playbackWorkingDirectory))
		{
			Directory.Delete(_playbackWorkingDirectory, recursive: true);
		}

		string after = ListReplayDirectory();
		AddLine($"replay_path_exists_after_cleanup={File.Exists(_replayPath)}");
		AddLine($"snapshot_exists_after_cleanup={Directory.Exists(_snapshotDirectory)}");
		AddLine($"playback_dir_exists_after_cleanup={Directory.Exists(_playbackWorkingDirectory)}");
		AddLine($"REPLAY_DIR_AFTER_CLEANUP={after}");
		Check("cleanup.replayFileRemoved", !File.Exists(_replayPath), _replayPath);
		Check("cleanup.snapshotRemoved", !Directory.Exists(_snapshotDirectory), _snapshotDirectory);
		await Task.CompletedTask;
	}

	private void CompareAllScreenshots()
	{
		AddLine("=== SCREENSHOT COMPARISON ===");
		foreach (PhaseRecord phase in _phases)
		{
			if (!phase.PlaybackCaptured || !File.Exists(phase.OriginalPath) || !File.Exists(phase.PlaybackPath))
			{
				AddLine($"COMPARE {phase.Name}: missing screenshot orig={File.Exists(phase.OriginalPath)} play={File.Exists(phase.PlaybackPath)}");
				continue;
			}

			DiffResult result = CompareImages(phase.OriginalPath, phase.PlaybackPath);
			phase.Diff = result;
			bool exactish = result.DiffPixels == 0;
			bool nearMasked = result.MaskedDiffPercent < 0.05;
			string verdict = exactish ? "EXACT" : nearMasked ? "MATCH_OUTSIDE_OVERLAYS" : "MISMATCH";
			AddLine($"COMPARE {phase.Name} [{verdict}] fullDiffPx={result.DiffPixels} ({result.DiffPercent:F3}%) maskedDiffPx={result.MaskedDiffPixels} ({result.MaskedDiffPercent:F3}%) meanAbs={result.MeanAbsDiff:F3} maxDelta={result.MaxChannelDiff} bounds={result.DiffBounds} maskedBounds={result.MaskedDiffBounds} playFinishedOverlay={phase.PlaybackFinishedOverlay} origTool={phase.OriginalTool} playTool={phase.PlaybackToolAtCapture} elapsed={phase.PlaybackElapsedAtCapture:F3} expectedTime={phase.BoundaryTime:F3}");
			if (phase.PlaybackFinishedOverlay)
			{
				AddLine($"  NOTE {phase.Name}: playback finished overlay was already visible at capture (original screenshot had no finished overlay)");
			}
		}
	}

	private DiffResult CompareImages(string originalPath, string playbackPath)
	{
		Image original = Image.LoadFromFile(originalPath);
		Image playback = Image.LoadFromFile(playbackPath);
		if (original.GetFormat() != Image.Format.Rgba8)
		{
			original.Convert(Image.Format.Rgba8);
		}

		if (playback.GetFormat() != Image.Format.Rgba8)
		{
			playback.Convert(Image.Format.Rgba8);
		}

		byte[] originalData = original.GetData();
		byte[] playbackData = playback.GetData();
		int width = original.GetWidth();
		int height = original.GetHeight();
		DiffResult result = new()
		{
			Compared = true,
			Width = width,
			Height = height
		};
		if (width != playback.GetWidth() || height != playback.GetHeight())
		{
			result.DiffPixels = width * height;
			result.DiffPercent = 100.0;
			result.MaskedDiffPixels = width * height;
			result.MaskedDiffPercent = 100.0;
			result.MaxChannelDiff = 255;
			return result;
		}

		float scale = width / 1920f;
		Rect2[] masks =
		{
			new Rect2(0, 0, 1920, 68),
			new Rect2(_feedbackRect.Position.X - 24, _feedbackRect.Position.Y - 16, _feedbackRect.Size.X + 48, _feedbackRect.Size.Y + 32),
			new Rect2(_finishedPanelRect.Position.X - 12, _finishedPanelRect.Position.Y - 12, _finishedPanelRect.Size.X + 24, _finishedPanelRect.Size.Y + 24)
		};
		int diffPixels = 0;
		int maskedDiffPixels = 0;
		long sumAbs = 0;
		int maxDelta = 0;
		int minX = width;
		int minY = height;
		int maxX = -1;
		int maxY = -1;
		int maskedMinX = width;
		int maskedMinY = height;
		int maskedMaxX = -1;
		int maskedMaxY = -1;
		int threshold = 6;
		for (int y = 0; y < height; y++)
		{
			for (int x = 0; x < width; x++)
			{
				int offset = (y * width + x) * 4;
				int dr = Math.Abs(originalData[offset] - playbackData[offset]);
				int dg = Math.Abs(originalData[offset + 1] - playbackData[offset + 1]);
				int db = Math.Abs(originalData[offset + 2] - playbackData[offset + 2]);
				int delta = Math.Max(dr, Math.Max(dg, db));
				sumAbs += dr + dg + db;
				if (delta > maxDelta) maxDelta = delta;
				if (delta > threshold)
				{
					diffPixels++;
					if (x < minX) minX = x;
					if (y < minY) minY = y;
					if (x > maxX) maxX = x;
					if (y > maxY) maxY = y;
					if (!PointInMasks(x, y, scale, masks))
					{
						maskedDiffPixels++;
						if (x < maskedMinX) maskedMinX = x;
						if (y < maskedMinY) maskedMinY = y;
						if (x > maskedMaxX) maskedMaxX = x;
						if (y > maskedMaxY) maskedMaxY = y;
					}
				}
			}
		}

		double totalPixels = (double)width * height;
		result.DiffPixels = diffPixels;
		result.DiffPercent = diffPixels * 100.0 / totalPixels;
		result.MaskedDiffPixels = maskedDiffPixels;
		result.MaskedDiffPercent = maskedDiffPixels * 100.0 / totalPixels;
		result.MeanAbsDiff = sumAbs / (totalPixels * 3.0);
		result.MaxChannelDiff = maxDelta;
		result.DiffBounds = diffPixels == 0 ? "none" : $"{minX},{minY}-{maxX},{maxY}";
		result.MaskedDiffBounds = maskedDiffPixels == 0 ? "none" : $"{maskedMinX},{maskedMinY}-{maskedMaxX},{maskedMaxY}";
		return result;
	}

	private static bool PointInMasks(int physicalX, int physicalY, float scale, Rect2[] masks)
	{
		foreach (Rect2 mask in masks)
		{
			Rect2 scaled = new(mask.Position * scale, mask.Size * scale);
			if (scaled.HasPoint(new Vector2(physicalX, physicalY))) return true;
		}

		return false;
	}

	private void SaveScreenshot(string path)
	{
		Image image = GetViewport().GetTexture().GetImage();
		Directory.CreateDirectory(Path.GetDirectoryName(path)!);
		image.SavePng(path);
	}

	private double GetPlaybackDouble(FieldInfo? field)
	{
		if (_playback == null || field == null) return 0.0;
		object? value = field.GetValue(_playback);
		return value is double d ? d : 0.0;
	}

	private bool GetPlaybackBool(FieldInfo? field)
	{
		if (_playback == null || field == null) return false;
		object? value = field.GetValue(_playback);
		return value is bool b && b;
	}

	private int GetPlaybackInt(FieldInfo? field)
	{
		if (_playback == null || field == null) return 0;
		object? value = field.GetValue(_playback);
		return value is int i ? i : 0;
	}

	private string GetPlaybackString(FieldInfo? field)
	{
		if (_playback == null || field == null) return string.Empty;
		object? value = field.GetValue(_playback);
		return value as string ?? string.Empty;
	}

	private void Check(string name, bool passed, string detail)
	{
		string status = passed ? "PASS" : "FAIL";
		AddLine($"CHECK [{status}] {name}: {detail}");
	}

	private static bool Near(float left, float right)
	{
		return Math.Abs(left - right) < 0.002f;
	}

	private void AddLine(string line)
	{
		_lines.Add(line);
	}

	private void WriteReports(int exitCode)
	{
		try
		{
			Directory.CreateDirectory(_outputDirectory);
			File.WriteAllLines(Path.Combine(_outputDirectory, "full.log"), _lines);
			File.WriteAllLines(Path.Combine(_outputDirectory, "ux_randomizations.log"), _randomLog);
			StringBuilder summary = new();
			summary.AppendLine($"seed={_seed} exit_code={exitCode}");
			List<string> failures = _lines.Where(line => line.Contains("[FAIL]", StringComparison.Ordinal) || line.StartsWith("EXCEPTION", StringComparison.Ordinal)).ToList();
			summary.AppendLine($"failures={failures.Count}");
			foreach (string failure in failures) summary.AppendLine(failure);
			int passed = _lines.Count(line => line.Contains("[PASS]", StringComparison.Ordinal));
			summary.AppendLine($"passed_checks={passed}");
			summary.AppendLine($"operations={_operations.Count} phases={_phases.Count} recorded_events={(_replay?.Events.Count ?? 0)}");
			summary.AppendLine("--- SCREENSHOT VERDICTS ---");
			foreach (PhaseRecord phase in _phases)
			{
				string verdict = phase.Diff.DiffPixels == 0 ? "EXACT" : phase.Diff.MaskedDiffPercent < 0.05 ? "MATCH_OUTSIDE_OVERLAYS" : "MISMATCH";
				summary.AppendLine($"{phase.Name} {verdict} fullPx={phase.Diff.DiffPixels} maskedPx={phase.Diff.MaskedDiffPixels} maskedPct={phase.Diff.MaskedDiffPercent:F3} meanAbs={phase.Diff.MeanAbsDiff:F3}");
			}

			File.WriteAllText(Path.Combine(_outputDirectory, "summary.txt"), summary.ToString());
		}
		catch
		{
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
		if (!hostReady) throw new InvalidOperationException("The editor world and UI did not start.");
		GameContext.SessionState.SuppressStartupMapOnEditorOpen = true;
		GameContext.UserInterface!.TransitionTo(GameScreen.MapEditorHUD);
		bool hudReady = await WaitUntilAsync(() => GameContext.MapEditorHud != null, 10.0);
		if (!hudReady) throw new InvalidOperationException("The map editor HUD did not open.");
		MapEditorHUD hud = GameContext.MapEditorHud!;
		GameContext.SessionState.PendingNewMapOnEditorOpen = false;
		GameContext.SessionState.SuppressStartupMapOnEditorOpen = false;
		await AcceptCreatorAgreementAsync(hud);
		await WaitForFadeClearAsync();
		await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
		if (!hud.LoadMapFolder(_workMap)) throw new InvalidOperationException("The editor could not load the map.");
		await ToSignal(GetTree().CreateTimer(0.5), SceneTreeTimer.SignalName.Timeout);
	}

	private async Task AcceptCreatorAgreementAsync(MapEditorHUD hud)
	{
		Control? overlay = null;
		for (int attempt = 0; attempt < 60 && overlay == null; attempt++)
		{
			overlay = FindNamedDescendant<Control>(hud, "AgreementOverlay");
			if (overlay == null) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
		}

		if (overlay == null) return;
		Button? acceptButton = FindNamedDescendant<Button>(overlay, "BtnAccept_Button");
		if (acceptButton == null) return;
		await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
		acceptButton.EmitSignal(BaseButton.SignalName.Pressed);
		for (int attempt = 0; attempt < 60 && GodotObject.IsInstanceValid(overlay) && overlay.IsInsideTree(); attempt++)
		{
			await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
		}

		await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
	}

	private async Task WaitForFadeClearAsync()
	{
		for (int attempt = 0; attempt < 240; attempt++)
		{
			ColorRect? fade = FindNamedDescendant<ColorRect>(GameContext.UserInterface!, "FadeOverlay_ColorRect");
			if (fade == null || fade.Color.A < 0.02f) return;
			await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
		}
	}

	private async Task WaitFramesAsync(int frames)
	{
		for (int index = 0; index < frames; index++)
		{
			await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
		}
	}

	private async Task WaitSecondsAsync(double seconds)
	{
		await ToSignal(GetTree().CreateTimer(seconds), SceneTreeTimer.SignalName.Timeout);
	}

	private async Task<bool> WaitUntilAsync(Func<bool> condition, double timeoutSeconds)
	{
		double elapsed = 0.0;
		while (!condition())
		{
			if (elapsed >= timeoutSeconds) return false;
			await ToSignal(GetTree().CreateTimer(0.05), SceneTreeTimer.SignalName.Timeout);
			elapsed += 0.05;
		}

		return true;
	}

	private static string FormatWorld(Vector3 world)
	{
		return string.Create(CultureInfo.InvariantCulture, $"({world.X:F2},{world.Y:F2},{world.Z:F2})");
	}

	private static string ComputeDirectoryDigest(string directory)
	{
		if (!Directory.Exists(directory)) return "missing";
		List<string> entries = new();
		foreach (string file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
		{
			string relative = Path.GetRelativePath(directory, file).Replace('\\', '/');
			string[] segments = relative.Split('/');
			bool ignored = Path.GetFileName(file).EndsWith(".tmp", StringComparison.OrdinalIgnoreCase);
			if (segments.Length > 1)
			{
				foreach (string segment in segments[..^1])
				{
					if (segment is ".git" or ".godot" or ".vscode" or "obj" || segment.StartsWith(".build-", StringComparison.OrdinalIgnoreCase))
					{
						ignored = true;
						break;
					}
				}
			}

			if (ignored) continue;
			FileInfo info = new(file);
			entries.Add($"{relative}:{info.Length}:{File.GetLastWriteTimeUtc(file).Ticks}");
		}

		entries.Sort(StringComparer.Ordinal);
		ulong hash = 14695981039346656037UL;
		foreach (string entry in entries)
		{
			foreach (char character in entry)
			{
				hash ^= character;
				hash *= 1099511628211UL;
			}
		}

		return $"{hash:X16}:files={entries.Count}";
	}

	private string ListReplayDirectory()
	{
		string replayDirectory = GameContext.ReplayStorageService.ReplayDirectory;
		if (!Directory.Exists(replayDirectory)) return "missing";
		List<string> names = new();
		foreach (string entry in Directory.EnumerateFileSystemEntries(replayDirectory))
		{
			names.Add(Path.GetFileName(entry));
		}

		names.Sort(StringComparer.Ordinal);
		return string.Join("|", names);
	}

	private static T? FindNamedDescendant<T>(Node root, string name) where T : Node
	{
		if (root.Name == name && root is T typed) return typed;
		foreach (Node child in root.GetChildren())
		{
			T? found = FindNamedDescendant<T>(child, name);
			if (found != null) return found;
		}

		return null;
	}

	private static IEnumerable<T> FindAllNamedDescendants<T>(Node root, string name) where T : Node
	{
		if (root.Name == name && root is T typed) yield return typed;
		foreach (Node child in root.GetChildren())
		{
			foreach (T found in FindAllNamedDescendants<T>(child, name)) yield return found;
		}
	}

	private static void CopyDirectory(string sourceDirectory, string destinationDirectory)
	{
		if (Directory.Exists(destinationDirectory)) Directory.Delete(destinationDirectory, recursive: true);
		Directory.CreateDirectory(destinationDirectory);
		foreach (string file in Directory.EnumerateFiles(sourceDirectory))
		{
			File.Copy(file, Path.Combine(destinationDirectory, Path.GetFileName(file)), overwrite: true);
		}

		foreach (string child in Directory.EnumerateDirectories(sourceDirectory))
		{
			string name = Path.GetFileName(child);
			if (name is ".git" or ".godot" or "obj" || name.StartsWith(".build-", StringComparison.OrdinalIgnoreCase)) continue;
			CopyDirectory(child, Path.Combine(destinationDirectory, name));
		}
	}
}
