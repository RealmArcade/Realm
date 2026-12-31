using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Realm.Client.Core;
using Realm.Client.Animation;
using Realm.Client.Services;
using Realm.Client.Utils;
using Realm.Shared;
using Realm.Shared.Animation;
using Realm.Shared.Distribution;
using Realm.Shared.Generation;
using Realm.Shared.Generation.Workflows;
using Realm.Shared.ModelOptimization;

namespace Realm.Client.UI.MapEditor;

[GlobalClass]
public partial class AiAssetWorkflowDialog : FloatingPreview3DDialogBase
{
	public AiAssetWorkflowDialog() { }

	private const int ReferenceImageSize = 1024;
	private const string GenerateNoiseWorkflowKind = "noise";
	private const string NoStyleOption = "None";
	private const string DefaultMaskColorHex = "#FF00FF";
	private const float RailCompactWidthThreshold = 1100f;
	private const float RailFullWidth = 200f;
	private const float RailCompactWidth = 56f;
	private const float QueueMinWidth = 320f;
	private const float QueueMaxWidth = 520f;
	private const float QueueDefaultWidth = 400f;
	private const ulong ToastDurationMs = 4000;

	private string _selectedWorkflowKind = AssetWorkflowKinds.Reference3D;
	private string? _selectedQueueItemId;
	private string _selectedQueueMapFilter = string.Empty;
	private bool _updatingQueueMapFilter;
	private string _lastQueueListSignature = string.Empty;
	private string _lastQueueDetailSignature = string.Empty;
	private readonly List<string> _queueMapFilterValues = new();
	private string? _selectedReferenceVersionId;
	private string? _latestTexturedOutputPath;
	private string? _selectedTexturedOutputPath;
	private Node3D? _previewModelRoot;
	private string _previewedModelPath = string.Empty;
	private string? _selectedGenericVersionId;
	private string? _latestGenericOutputPath;
	private int _genericOutputCount;
	private string? _contextReferenceAssetPath;
	private string _contextReferenceAssetBlake3 = string.Empty;
	private Action<string>? _contextOnAssetGenerated;
	private string _contextAnalysisStatus = string.Empty;
	private string _contextDisplayName = string.Empty;
	private string _lastReferenceSignature = string.Empty;
	private string _lastFinalSignature = string.Empty;
	private string _lastGenericOutputSignature = string.Empty;
	private readonly HashSet<string> _knownFinalizedVersionIds = new(StringComparer.Ordinal);
	private bool _finalizedBaselineCaptured;
	private string _lastWorkspacePath = string.Empty;

	private ReferenceAssetKind _selectedAssetKind = ReferenceAssetKind.Prop;
	private int _inputMode;
	private string _sourceImagePath = string.Empty;
	private string _lastDetectedSourceImagePath = string.Empty;
	private string _detectedMaskKey = string.Empty;
	private string _maskColorHex = DefaultMaskColorHex;
	private bool _updatingMaskHex;
	private string _selectedStyleValue = NoStyleOption;
	private string _selectedGenderValue = string.Empty;
	private readonly List<string> _styleOptionValues = new();
	private int _resultsTab = 1;
	private int _vfxOrientation;
	private bool _railCompact;
	private int _modelListCount;
	private bool _queueAssetsExpanded = true;
	private bool _queueStepsExpanded = true;
	private bool _queueResizeDragging;
	private float _queueResizeStartMouseX;
	private float _queueResizeStartWidth;
	private double _pollAccumulator;
	private string _promptStatusMessage = string.Empty;
	private bool _promptStatusIsError;
	private string _genericPromptStatusMessage = string.Empty;
	private bool _genericPromptStatusIsError;
	private string _genericLiveStatusMessage = string.Empty;
	private bool _genericLiveStatusIsError;
	private string _statusMessage = string.Empty;
	private bool _statusMessageIsError;
	private string _lastStatusBarText = string.Empty;
	private string _toastText = string.Empty;
	private bool _toastIsError;
	private ulong _toastUntilMs;
	private Color _vramFillColor = new(0, 0, 0, 0);
	private Button? _activeCameraPresetButton;
	private HBoxContainer _previewPlayerColorRow = null!;
	private OptionButton _optPreviewPlayerColor = null!;
	private int _previewPlayerColorIndex = PlayerColorConfig.NEUTRAL_PLAYER_INDEX;
	private AudioStreamPlayer _audioPlayer = null!;
	private AudioStream? _genericAudioStream;
	private string _genericAudioPath = string.Empty;

	private Label _vramLabel = null!;
	private Control _vramBar = null!;
	private Panel _vramFill = null!;
	private ColorRect _vramMarker = null!;
	private Button _btnClose = null!;
	private Button _btnGenerateAiOnline = null!;
	private Button _btnBenchmark = null!;
	private DropdownSuggestionList? _generateAiOnlineMenu;
	private Label _lblEstimate3D = null!;
	private Label _lblEstimateGeneric = null!;
	private Label _lblAiFlops = null!;
	private string _lastEstimateSignature = string.Empty;

	private PanelContainer _workflowRail = null!;
	private Label _railTitleLabel = null!;
	private readonly List<WorkflowRailEntry> _workflowRailEntries = new();

	private PanelContainer _noMapBanner = null!;
	private Label _lblNoMapBanner = null!;
	private ScrollContainer _workAreaScroll = null!;
	private VBoxContainer _contentVBox = null!;
	private VBoxContainer _workflowPanel3D = null!;
	private VBoxContainer _workflowPanelGeneric = null!;
	private VBoxContainer _workflowPanelNoise = null!;

	private PanelContainer _contextStrip = null!;
	private TextureRect _contextStripThumb = null!;
	private Label _contextStripIcon = null!;
	private Label _lblContextFileName = null!;
	private Label _lblContextStatus = null!;
	private PanelContainer _contextTypeChip = null!;
	private Label _lblContextTypeChip = null!;

	private HBoxContainer _assetTypeRow = null!;
	private readonly List<AssetKindTile> _assetKindTiles = new();
	private Button _btnPromptMode = null!;
	private Button _btnSourceImageMode = null!;
	private VBoxContainer _promptInputPanel = null!;
	private TextEdit _txtSubject = null!;
	private VBoxContainer _sourceImagePanel = null!;
	private PanelContainer _sourceDropZone = null!;
	private VBoxContainer _sourceDropZoneHint = null!;
	private HBoxContainer _sourceDropZoneChosen = null!;
	private TextureRect _sourceThumb = null!;
	private Label _lblSourceFileName = null!;
	private Label _lblSourceFilePath = null!;
	private Label _lblSourceError = null!;
	private PanelContainer _optionsCard = null!;
	private HBoxContainer _styleRow = null!;
	private readonly List<OptionChip> _styleChipButtons = new();
	private HBoxContainer _genderRow = null!;
	private readonly List<OptionChip> _genderChipButtons = new();
	private VBoxContainer _teamColorContainer = null!;
	private CheckButton _chkTeamColorMask = null!;
	private HBoxContainer _colorPickerRow = null!;
	private ColorPickerButton _colorPicker = null!;
	private LineEdit _txtMaskColorHex = null!;
	private Label _lblMaskDetectedInfo = null!;
	private VBoxContainer _riggedColumn = null!;
	private CheckButton _chkRiggedHumanoid = null!;
	private OptionButton _optRigMode = null!;
	private LineEdit _txtFinalizeAssetName = null!;
	private Label _lblAssetNameHelper = null!;
	private Label _lblPipelinePreview = null!;
	private Button _btnAddToAssetLibrary = null!;
	private Label _lblPromptStatus = null!;

	private Button _btnTabReferences = null!;
	private Button _btnTabResults = null!;
	private Button _btnImportIntoMap = null!;
	private Button _btnOpenOutputFolder = null!;
	private VBoxContainer _referenceTabContent = null!;
	private Label _lblReferenceEmpty = null!;
	private HBoxContainer _referenceBodyRow = null!;
	private GridContainer _referenceGallery = null!;
	private TextureRect _selectedReferencePreview = null!;
	private Label _lblReferencePreviewLabel = null!;
	private HBoxContainer _modelsTabContent = null!;
	private VBoxContainer _finalOutputList = null!;
	private PanelContainer _modelPreviewPanel = null!;
	private Label _modelPreviewEmptyLabel = null!;
	private VBoxContainer _modelPreviewStage = null!;

	private TextEdit _txtGenericSubject = null!;
	private HBoxContainer _genericVfxOrientationRow = null!;
	private Button _btnVfxRadial = null!;
	private Button _btnVfxVertical = null!;
	private Button _btnGenericGenerate = null!;
	private Label _lblGenericPromptStatus = null!;
	private LineEdit _txtGenericAssetName = null!;
	private Label _lblGenericAssetNameHelper = null!;
	private Button _btnGenericTabResults = null!;
	private Button _btnGenericImportIntoMap = null!;
	private Button _btnGenericOpenFolder = null!;
	private HBoxContainer _genericResultsTabContent = null!;
	private VBoxContainer _genericOutputList = null!;
	private PanelContainer _genericPreviewPanel = null!;
	private Label _genericPreviewEmpty = null!;
	private TextureRect _genericPreview = null!;
	private HBoxContainer _genericAnimationMeshRow = null!;
	private PanelContainer _genericAnimationMeshPreviewPanel = null!;
	private TextureRect _genericAnimationMeshThumbnail = null!;
	private LineEdit _txtGenericAnimationMesh = null!;
	private Action<string> _setGenericAnimationMeshValue = null!;
	private Button _btnGenericAnimationMeshDropdown = null!;
	private Button _btnGenericAnimationPreview = null!;
	private HBoxContainer _voiceSetConfigRow = null!;
	private OptionButton _optVoiceSet = null!;
	private LineEdit _txtVoiceSetTags = null!;
	private LineEdit _txtVoiceSetReference = null!;
	private Button _btnVoiceSetReference = null!;
	private Button _btnVoiceSetCommit = null!;
	private readonly List<string> _voiceSetArchivePaths = new();
	private readonly List<string> _animationMeshPaths = new();
	private readonly List<string> _animationMeshRelativePaths = new();
	private string _selectedAnimationMeshPath = string.Empty;
	private VBoxContainer _genericAudioPanel = null!;
	private Label _lblGenericAudioName = null!;
	private Button _btnGenericAudioPlay = null!;
	private Label _lblGenericAudioTime = null!;
	private NoiseTexturePanel _noisePanel = null!;

	private Control _queueResizeHandle = null!;
	private PanelContainer _queuePanel = null!;
	private HBoxContainer _queueHeaderRow = null!;
	private OptionButton _optQueueMapFilter = null!;
	private Button _btnQueuePause = null!;
	private Button _btnQueueClearFinished = null!;
	private Button _btnQueueClearFailures = null!;
	private Panel _queueSummaryDot = null!;
	private Label _lblQueueSummary = null!;
	private Label _lblQueuePendingRemaining = null!;
	private ScrollContainer _queueListScroll = null!;
	private VBoxContainer _queueList = null!;
	private ScrollContainer _queueDetailScroll = null!;
	private Label _queueDetailPlaceholder = null!;
	private VBoxContainer _queueDetailVBox = null!;
	private Label _lblQueueDetailTitle = null!;
	private PanelContainer _queueDetailWorkflowChip = null!;
	private Label _lblQueueDetailWorkflowChip = null!;
	private Label _lblQueueDetailMap = null!;
	private Label _lblQueueDetailProgress = null!;
	private Label _queueDetailAssetsChevron = null!;
	private VBoxContainer _queueDetailAssetsBody = null!;
	private VBoxContainer _queueDetailAssets = null!;
	private Label _queueDetailStepsChevron = null!;
	private VBoxContainer _queueDetailStepsBody = null!;
	private VBoxContainer _queueDetailSteps = null!;

	private PanelContainer _statusBarPanel = null!;
	private Label _statusBarIcon = null!;
	private Label _statusBarLabel = null!;

	private class WorkflowRailEntry
	{
		public string Kind = string.Empty;
		public Button Button = null!;
		public Label IconLabel = null!;
		public Label TextLabel = null!;
		public MarginContainer RowMargin = null!;
		public HBoxContainer Row = null!;
	}

	private class AssetKindTile
	{
		public ReferenceAssetKind Kind;
		public Button Button = null!;
		public Label IconLabel = null!;
		public Label TextLabel = null!;
		public Control CheckLabel = null!;
	}

	private class OptionChip
	{
		public string Value = string.Empty;
		public Button Button = null!;
	}

	public AiAssetWorkflowDialog(MapEditorHUD hud)
		: base(hud, TranslationServer.Translate("Asset Generator"), new Vector2(1024, 640))
	{
		CustomMinimumSize = new Vector2(1024, 640);
		Size = new Vector2(1280, 800);
		_audioPlayer = new AudioStreamPlayer { Name = "GenericPreviewAudio_AudioStreamPlayer", Bus = AudioService.PreviewBusName };
		AddChild(_audioPlayer);
		_audioPlayer.Finished += OnGenericAudioFinished;
		BuildDialogUi();
		AssetThumbnailProvider.ThumbnailGenerated += OnThumbnailGenerated;
		SetProcess(true);
	}

	public override bool IsLocalAiGenerationDialog => true;

	public override void OpenDialog()
	{
		OpenWithWorkflow(_selectedWorkflowKind);
	}

	public override void CloseDialog()
	{
		ResetGenderSelection();
		StopGenericAudioPlayback();
		_generateAiOnlineMenu?.Hide();
		base.CloseDialog();
	}

	public override void _ExitTree()
	{
		AssetThumbnailProvider.ThumbnailGenerated -= OnThumbnailGenerated;
		_generateAiOnlineMenu?.Free();
		base._ExitTree();
	}

	public void OpenWithWorkflow(string workflowKind)
	{
		AssetWorkflowQueue.UnreadAlerts = false;
		ComfyUiRuntime.StartServerInBackground(GameLog.LogToConsole);
		GpuFlopsBenchmarkService.EnsureCachedInBackground(GameLog.LogToConsole);
		bool isNoiseWorkflow = string.Equals(workflowKind, GenerateNoiseWorkflowKind, StringComparison.Ordinal);
		if (!isNoiseWorkflow && !AssetWorkflowDefinitions.TryGet(workflowKind, out _))
		{
			workflowKind = AssetWorkflowKinds.Reference3D;
		}
		_contextReferenceAssetPath = null;
		_contextReferenceAssetBlake3 = string.Empty;
		_contextOnAssetGenerated = null;
		_contextAnalysisStatus = string.Empty;
		_contextDisplayName = string.Empty;
		_statusMessage = string.Empty;
		_toastText = string.Empty;
		UpdateContextStrip();
		ResetWorkflowInputDefaults();
		CaptureFinalizedBaseline();
		SetInitialDialogSize();
		base.OpenDialog();
		if (!string.Equals(_selectedWorkflowKind, workflowKind, StringComparison.Ordinal))
		{
			SwitchWorkflow(workflowKind);
		}
		else
		{
			ResetItemViewState();
			if (isNoiseWorkflow)
			{
				ApplyWorkflowPanelVisibility(workflowKind);
				UpdateRailSelection();
				_noisePanel.PrepareForOpen();
			}
			else
			{
				AssetWorkflowItem? latestItem = AssetWorkflowQueueStore.ListItems().LastOrDefault(item => string.Equals(item.WorkflowKind, workflowKind, StringComparison.Ordinal));
				_selectedQueueItemId = latestItem?.ItemId;
				_selectedReferenceVersionId = latestItem?.Versions.LastOrDefault(version => version.Stage == AssetWorkflowService.ReferenceImageStage)?.VersionId;
				_lastQueueListSignature = string.Empty;
				_lastQueueDetailSignature = string.Empty;
			}
			RefreshRuntimeState();
		}
		UpdateStatusBar();
	}

	public void OpenWithContext(string workflowKind, string referenceAssetPath, Action<string>? onAssetGenerated = null, string regenerateReferenceAssetBlake3 = "", string referenceAssetKind = "")
	{
		if (string.Equals(workflowKind, GenerateNoiseWorkflowKind, StringComparison.Ordinal))
		{
			workflowKind = AssetWorkflowKinds.Reference3D;
		}
		OpenWithWorkflow(workflowKind);
		_contextReferenceAssetPath = referenceAssetPath;
		_contextOnAssetGenerated = onAssetGenerated;
		string normalizedReferenceBlake3 = string.IsNullOrWhiteSpace(regenerateReferenceAssetBlake3) ? string.Empty : ContentAddressableStorage.NormalizeBlake3Hash(regenerateReferenceAssetBlake3.Trim());
		_contextReferenceAssetBlake3 = normalizedReferenceBlake3.Length == 64 ? normalizedReferenceBlake3 : string.Empty;
		if (string.Equals(_selectedWorkflowKind, AssetWorkflowKinds.Reference3D, StringComparison.Ordinal)
			&& !string.IsNullOrWhiteSpace(referenceAssetKind)
			&& Enum.TryParse(referenceAssetKind, true, out ReferenceAssetKind parsedKind))
		{
			_selectedAssetKind = parsedKind;
			ApplyAssetKindTileSelection();
			ApplyAssetKindOptions(parsedKind, resetRiggedHumanoid: true);
		}
		_contextDisplayName = string.IsNullOrWhiteSpace(referenceAssetPath) ? string.Empty : Path.GetFileName(referenceAssetPath);
		UpdateContextStrip();
		BeginContextAnalysis();
	}

	private void SetInitialDialogSize()
	{
		Vector2 viewportSize = Hud != null ? Hud.GetViewportRect().Size : GetViewportRect().Size;
		float width = Mathf.Min(1280f, Mathf.Max(1024f, viewportSize.X - 40f));
		float height = Mathf.Min(800f, Mathf.Max(640f, viewportSize.Y - 40f));
		Size = new Vector2(width, height);
	}

	private void BeginContextAnalysis()
	{
		if (string.IsNullOrWhiteSpace(_contextReferenceAssetPath) || !File.Exists(_contextReferenceAssetPath))
		{
			SetContextStatus(TranslationServer.Translate("The reference asset file was not found."), isError: true);
			return;
		}
		SetContextStatus(TranslationServer.Translate("Analyzing reference asset..."));
		RunContextAnalysisAsync(_selectedWorkflowKind, _contextReferenceAssetPath);
	}

	private async void RunContextAnalysisAsync(string workflowKind, string referenceAssetPath)
	{
		string? prompt = await AssetAlternateGenerationService.AnalyzeReferenceAssetToPromptAsync(workflowKind, referenceAssetPath);
		if (!GodotObject.IsInstanceValid(this)) return;
		Callable.From(() => CompleteContextReferenceAnalysis(workflowKind, prompt)).CallDeferred();
	}

	private void CompleteContextReferenceAnalysis(string workflowKind, string? prompt)
	{
		if (!GodotObject.IsInstanceValid(this)) return;
		if (!string.Equals(_selectedWorkflowKind, workflowKind, StringComparison.Ordinal)) return;
		if (string.IsNullOrWhiteSpace(prompt))
		{
			SetContextStatus(TranslationServer.Translate("Could not analyze the reference asset."), isError: true);
			return;
		}
		if (workflowKind == AssetWorkflowKinds.Reference3D)
		{
			_txtSubject.Text = prompt;
			UpdateFinalizeAssetNameHelper();
		}
		else
		{
			_txtGenericSubject.Text = prompt;
			UpdateGenericAssetNameHelper();
		}
		UpdatePrimaryButtonStates();
		SetContextStatus(TranslationServer.Translate("Reference prompt ready. Adjust it or generate the asset below."));
	}

	private void SetContextStatus(string status, bool isError = false)
	{
		_contextAnalysisStatus = status;
		UpdateContextStrip();
		SetStatusMessage(status, isError);
	}

	private void UpdateContextStrip()
	{
		if (_contextStrip == null) return;
		string contextPath = _contextReferenceAssetPath ?? string.Empty;
		bool hasContext = !string.IsNullOrWhiteSpace(contextPath);
		_contextStrip.Visible = hasContext;
		if (!hasContext) return;
		string fileName = string.IsNullOrWhiteSpace(_contextDisplayName) ? Path.GetFileName(contextPath) : _contextDisplayName;
		_lblContextFileName.Text = fileName;
		_lblContextFileName.TooltipText = contextPath;
		_lblContextTypeChip.Text = GetWorkflowDisplayName(_selectedWorkflowKind);
		_lblContextStatus.Text = _contextAnalysisStatus;
		_lblContextStatus.Visible = _contextAnalysisStatus.Length > 0;
		string extension = Path.GetExtension(contextPath).ToLowerInvariant();
		Texture2D? thumb = extension is ".png" or ".jpg" or ".jpeg" or ".webp" or ".bmp" or ".tga" or ".rtex" ? LoadTexture(contextPath) : null;
		_contextStripThumb.Texture = thumb;
		_contextStripThumb.Visible = thumb != null;
		_contextStripIcon.Visible = thumb == null;
		_contextStripIcon.Text = GetWorkflowIcon(_selectedWorkflowKind);
	}

	public override void _Process(double delta)
	{
		if (!Visible) return;
		if (_toastText.Length > 0 && Time.GetTicksMsec() >= _toastUntilMs)
		{
			_toastText = string.Empty;
			UpdateStatusBar();
		}
		ApplyResponsiveLayout();
		UpdateGenericAudioTimeLabel();
		_pollAccumulator += delta;
		if (_pollAccumulator < 0.3) return;
		_pollAccumulator = 0.0;
		RefreshRuntimeState();
	}

	public override void _Input(InputEvent @event)
	{
		base._Input(@event);
		if (!IsOpen) return;
		if (@event is InputEventKey keyEvent && keyEvent.Pressed && !keyEvent.Echo && keyEvent.CtrlPressed && keyEvent.Keycode is Key.Enter or Key.KpEnter)
		{
			if (TriggerPrimaryAction())
			{
				GetViewport().SetInputAsHandled();
			}
		}
	}

	private bool TriggerPrimaryAction()
	{
		if (string.Equals(_selectedWorkflowKind, GenerateNoiseWorkflowKind, StringComparison.Ordinal)) return false;
		if (string.Equals(_selectedWorkflowKind, AssetWorkflowKinds.Reference3D, StringComparison.Ordinal))
		{
			if (_btnAddToAssetLibrary.Disabled) return false;
			OnAddToAssetLibraryPressed();
			return true;
		}
		if (_genericOutputCount == 0)
		{
			OnGenericGeneratePressed();
			return true;
		}
		return false;
	}

	public override bool _CanDropData(Vector2 atPosition, Variant data)
	{
		if (!IsOpen || _inputMode != 1 || _sourceDropZone == null) return false;
		if (!_sourceDropZone.GetGlobalRect().HasPoint(GetGlobalMousePosition())) return false;
		return TryExtractDroppedImagePath(data, out _);
	}

	public override void _DropData(Vector2 atPosition, Variant data)
	{
		if (!TryExtractDroppedImagePath(data, out string path)) return;
		SetSourceImagePath(path);
	}

	private static bool TryExtractDroppedImagePath(Variant data, out string path)
	{
		path = string.Empty;
		try
		{
			if (data.VariantType == Variant.Type.String)
			{
				path = data.AsString();
			}
			else if (data.VariantType == Variant.Type.PackedStringArray)
			{
				string[] paths = data.AsStringArray();
				if (paths.Length > 0) path = paths[0];
			}
			else if (data.VariantType == Variant.Type.Array)
			{
				Godot.Collections.Array array = data.AsGodotArray();
				if (array.Count > 0 && array[0].VariantType == Variant.Type.String) path = array[0].AsString();
			}
		}
		catch
		{
			path = string.Empty;
		}
		return !string.IsNullOrWhiteSpace(path);
	}

	private void OnHeaderClosePressed()
	{
		CloseDialog();
	}

	private static readonly string[] GenerateAiAssetUrls = new[]
	{
		AiAssetGenerationUrls.Image,
		AiAssetGenerationUrls.Audio,
		AiAssetGenerationUrls.Mesh
	};

	private void ShowGenerateAiOnlineMenu()
	{
		_generateAiOnlineMenu?.ShowItems(new[]
		{
			TranslationServer.Translate("Image").ToString(),
			TranslationServer.Translate("Audio").ToString(),
			TranslationServer.Translate("3D Mesh").ToString()
		});
	}

	private void OnGenerateAiOnlineSelected(int index)
	{
		if (index < 0 || index >= GenerateAiAssetUrls.Length) return;

		OS.ShellOpen(GenerateAiAssetUrls[index]);
	}

	private void SwitchWorkflow(string workflowKind, bool preserveQueueSelection = false)
	{
		bool isNoise = string.Equals(workflowKind, GenerateNoiseWorkflowKind, StringComparison.Ordinal);
		if (!isNoise && !AssetWorkflowDefinitions.TryGet(workflowKind, out _)) return;
		_contextReferenceAssetBlake3 = string.Empty;
		_selectedWorkflowKind = workflowKind;
		_statusMessage = string.Empty;
		StopGenericAudioPlayback();
		ApplyWorkflowPanelVisibility(workflowKind);
		UpdateRailSelection();
		if (_workAreaScroll != null) _workAreaScroll.ScrollVertical = 0;
		_resultsTab = 1;
		ApplyResultsTabSelection();
		ApplyGenericTabSelection();
		if (!preserveQueueSelection)
		{
			_selectedQueueItemId = isNoise
				? null
				: AssetWorkflowQueueStore.ListItems().LastOrDefault(item => string.Equals(item.WorkflowKind, workflowKind, StringComparison.Ordinal))?.ItemId;
		}
		ResetItemViewState();
		if (!isNoise && !string.IsNullOrEmpty(_selectedQueueItemId))
		{
			AssetWorkflowItem? selectedItem = AssetWorkflowQueueStore.GetItem(_selectedQueueItemId);
			_selectedReferenceVersionId = selectedItem?.Versions.LastOrDefault(version => version.Stage == AssetWorkflowService.ReferenceImageStage)?.VersionId;
		}
		_lastQueueListSignature = string.Empty;
		_lastQueueDetailSignature = string.Empty;
		if (isNoise)
		{
			_noisePanel.PrepareForOpen();
			RefreshRuntimeState();
			return;
		}
		if (!string.Equals(workflowKind, AssetWorkflowKinds.Reference3D, StringComparison.Ordinal))
		{
			ApplyGenericTextsForWorkflow();
		}
		UpdateContextStrip();
		RefreshRuntimeState();
	}

	private void ApplyWorkflowPanelVisibility(string workflowKind)
	{
		bool isNoise = string.Equals(workflowKind, GenerateNoiseWorkflowKind, StringComparison.Ordinal);
		bool is3D = string.Equals(workflowKind, AssetWorkflowKinds.Reference3D, StringComparison.Ordinal);
		_workflowPanelNoise.Visible = isNoise;
		_workflowPanel3D.Visible = !isNoise && is3D;
		_workflowPanelGeneric.Visible = !isNoise && !is3D;
		if (!isNoise && !is3D && AssetWorkflowDefinitions.TryGet(workflowKind, out AssetWorkflowDescriptor descriptor))
		{
			_genericVfxOrientationRow.Visible = descriptor.SupportsVfxOrientation;
			if (_btnGenericAnimationPreview != null) _btnGenericAnimationPreview.Visible = descriptor.IsAnimationWorkflow;
			bool isVoiceSet = string.Equals(descriptor.Kind, AssetWorkflowKinds.VoiceSet, StringComparison.Ordinal);
			if (_voiceSetConfigRow != null) _voiceSetConfigRow.Visible = isVoiceSet;
			if (_btnVoiceSetCommit != null) _btnVoiceSetCommit.Visible = isVoiceSet;
			if (_btnGenericImportIntoMap != null) _btnGenericImportIntoMap.Visible = !isVoiceSet;
		}
	}

	private static string GetWorkflowDisplayName(string workflowKind)
	{
		return workflowKind switch
		{
			AssetWorkflowKinds.Reference3D => TranslationServer.Translate("3D Mesh"),
			AssetWorkflowKinds.Animation => TranslationServer.Translate("Animation"),
			GenerateNoiseWorkflowKind => TranslationServer.Translate("Generate Noise"),
			AssetWorkflowKinds.Decals => TranslationServer.Translate("Decals"),
			AssetWorkflowKinds.Tilesheets => TranslationServer.Translate("Tilesheets"),
			AssetWorkflowKinds.Icons => TranslationServer.Translate("Icons"),
			AssetWorkflowKinds.SoundEffects => TranslationServer.Translate("Sound Effects"),
			AssetWorkflowKinds.Music => TranslationServer.Translate("Music"),
			AssetWorkflowKinds.VoiceLines => TranslationServer.Translate("Voice Lines"),
			AssetWorkflowKinds.VoiceSet => TranslationServer.Translate("Voice Sets"),
			AssetWorkflowKinds.SpellSpritesheets => TranslationServer.Translate("Spell Spritesheets"),
			AssetWorkflowKinds.Skyboxes => TranslationServer.Translate("Skyboxes"),
			AssetWorkflowKinds.Ribbons => TranslationServer.Translate("Ribbons"),
			AssetWorkflowKinds.Vfx => TranslationServer.Translate("VFX"),
			_ => workflowKind
		};
	}

	private void ResetWorkflowInputDefaults()
	{
		ResetGenderSelection();
		_lastDetectedSourceImagePath = string.Empty;
		_detectedMaskKey = string.Empty;
		_maskColorHex = DefaultMaskColorHex;
		_updatingMaskHex = true;
		if (_colorPicker != null) _colorPicker.Color = Color.FromHtml(DefaultMaskColorHex);
		if (_txtMaskColorHex != null) _txtMaskColorHex.Text = DefaultMaskColorHex;
		_updatingMaskHex = false;
		ApplyAssetKindOptions(_selectedAssetKind, resetRiggedHumanoid: true);
		UpdateMaskDetectedInfo();
	}

	private void ApplyResponsiveLayout()
	{
		if (_workflowRail == null) return;
		bool compact = Size.X < RailCompactWidthThreshold;
		if (compact == _railCompact) return;
		_railCompact = compact;
		_workflowRail.AddThemeStyleboxOverride("panel", CreateRailStyle(compact));
		_workflowRail.CustomMinimumSize = new Vector2(compact ? RailCompactWidth : RailFullWidth, 0);
		if (_railTitleLabel != null)
		{
			_railTitleLabel.Visible = !compact;
			_railTitleLabel.HorizontalAlignment = compact ? HorizontalAlignment.Center : HorizontalAlignment.Left;
		}
		foreach (WorkflowRailEntry entry in _workflowRailEntries)
		{
			if (entry.TextLabel != null) entry.TextLabel.Visible = !compact;
			if (entry.RowMargin != null)
			{
				entry.RowMargin.AddThemeConstantOverride("margin_left", compact ? 4 : 10);
				entry.RowMargin.AddThemeConstantOverride("margin_right", compact ? 4 : 8);
			}
			if (entry.Row != null)
			{
				entry.Row.Alignment = compact ? BoxContainer.AlignmentMode.Center : BoxContainer.AlignmentMode.Begin;
				entry.Row.AddThemeConstantOverride("separation", compact ? 0 : 10);
			}
		}
	}

	private void UpdateRailSelection()
	{
		foreach (WorkflowRailEntry entry in _workflowRailEntries)
		{
			bool active = string.Equals(entry.Kind, _selectedWorkflowKind, StringComparison.Ordinal);
			StyleBoxFlat activeStyle = CreatePlate(ColorAccentTinted, ColorAccent, 1, 6, 0, 0);
			entry.Button.AddThemeStyleboxOverride("normal", active ? activeStyle : new StyleBoxEmpty());
			entry.Button.AddThemeStyleboxOverride("hover", active ? activeStyle : CreatePlate(ColorQueueItemBackground, ColorQueueItemBackground, 0, 6, 0, 0));
			entry.Button.AddThemeStyleboxOverride("pressed", active ? activeStyle : CreatePlate(ColorOptionsBackground, ColorOptionsBackground, 0, 6, 0, 0));
			entry.Button.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
			entry.TextLabel.AddThemeColorOverride("font_color", active ? Colors.White : ColorChipText);
			entry.IconLabel.AddThemeColorOverride("font_color", active ? ColorAccentText : ColorTextMuted);
		}
	}

	private void UpdateMapContext()
	{
		string workspacePath = MapWorkspaceService.GetActiveWorkspacePath();
		bool hasWorkspace = !string.IsNullOrWhiteSpace(workspacePath);
		_noMapBanner.Visible = !hasWorkspace;
		if (!string.Equals(_lastWorkspacePath, workspacePath ?? string.Empty, StringComparison.Ordinal))
		{
			_lastWorkspacePath = workspacePath ?? string.Empty;
			UpdatePrimaryButtonStates();
		}
	}

	private void UpdateStatusBar()
	{
		if (_statusBarLabel == null) return;
		string text;
		Color textColor;
		string? iconGlyph = null;
		Color iconColor = ColorSuccess;
		if (_toastText.Length > 0)
		{
			text = _toastText;
			textColor = ColorText;
			iconGlyph = _toastIsError ? UnicodeIcons.CIRCLE_EXCLAMATION : UnicodeIcons.CHECK_CIRCLE;
			iconColor = _toastIsError ? ColorError : ColorSuccess;
		}
		else if (_statusMessage.Length > 0)
		{
			text = _statusMessage;
			textColor = _statusMessageIsError ? ColorError : ColorTextSecondary;
		}
		else
		{
			text = string.Empty;
			textColor = ColorTextSecondary;
		}
		_statusBarPanel.Visible = text.Length > 0;
		_statusBarIcon.Visible = iconGlyph != null;
		if (iconGlyph != null)
		{
			_statusBarIcon.Text = iconGlyph;
			_statusBarIcon.AddThemeColorOverride("font_color", iconColor);
		}
		_statusBarLabel.AddThemeColorOverride("font_color", textColor);
		if (string.Equals(_lastStatusBarText, text, StringComparison.Ordinal) && _statusBarLabel.Text == text) return;
		_lastStatusBarText = text;
		_statusBarLabel.Text = text;
	}

	private void SetStatusMessage(string text, bool isError = false)
	{
		_statusMessage = text ?? string.Empty;
		_statusMessageIsError = isError;
		UpdateStatusBar();
	}

	private void ShowToast(string text, bool isError = false)
	{
		_toastText = text ?? string.Empty;
		_toastIsError = isError;
		_toastUntilMs = Time.GetTicksMsec() + ToastDurationMs;
		UpdateStatusBar();
	}

	private void CaptureFinalizedBaseline()
	{
		_knownFinalizedVersionIds.Clear();
		foreach (AssetWorkflowItem item in AssetWorkflowQueueStore.ListItems())
		{
			foreach (WorkflowVersion version in item.Versions)
			{
				if (string.Equals(version.Stage, AssetWorkflowService.FinalizeStage, StringComparison.Ordinal))
				{
					_knownFinalizedVersionIds.Add(version.VersionId);
				}
			}
		}
		_finalizedBaselineCaptured = true;
	}

	private void DetectNewFinalizedOutputs(IReadOnlyList<AssetWorkflowItem> allItems)
	{
		if (!_finalizedBaselineCaptured) return;
		foreach (AssetWorkflowItem item in allItems)
		{
			foreach (WorkflowVersion version in item.Versions)
			{
				if (!string.Equals(version.Stage, AssetWorkflowService.FinalizeStage, StringComparison.Ordinal)) continue;
				if (!_knownFinalizedVersionIds.Add(version.VersionId)) continue;
				string mapLabel = string.IsNullOrWhiteSpace(item.MapName) ? TranslationServer.Translate("Unknown map") : item.MapName;
				ShowToast(string.Format(TranslationServer.Translate("Saved to {0}: {1}"), mapLabel, Path.GetFileName(version.OutputPath)));
			}
		}
	}

	private void RefreshRuntimeState()
	{
		ApplyResponsiveLayout();
		UpdateMapContext();
		UpdateVramUi();
		UpdateEstimateLabels();
		IReadOnlyList<AssetWorkflowItem> allItems = AssetWorkflowQueueStore.ListItems();
		DetectNewFinalizedOutputs(allItems);
		AssetWorkflowItem? selectedItem = _selectedQueueItemId != null
			? allItems.FirstOrDefault(item => string.Equals(item.ItemId, _selectedQueueItemId, StringComparison.Ordinal))
			: null;
		if (_selectedQueueItemId != null && selectedItem == null)
		{
			_selectedQueueItemId = null;
			ResetItemViewState();
		}
		RefreshQueuePanel(allItems, selectedItem);
		if (!string.Equals(_selectedWorkflowKind, GenerateNoiseWorkflowKind, StringComparison.Ordinal))
		{
			AssetWorkflowItem? viewItem = selectedItem != null && string.Equals(selectedItem.WorkflowKind, _selectedWorkflowKind, StringComparison.Ordinal) ? selectedItem : null;
			if (string.Equals(_selectedWorkflowKind, AssetWorkflowKinds.Reference3D, StringComparison.Ordinal))
			{
				Refresh3DState(viewItem);
			}
			else
			{
				RefreshGenericState(viewItem);
			}
		}
		UpdateStatusBar();
	}

	private void UpdateVramUi()
	{
		int? maxVramMegabytes = GpuMemoryDetector.TryGetTotalVramMegabytes();
		GpuMemoryUsage? memoryUsage = GpuMemoryDetector.TryGetCurrentMemoryUsage();
		WorkflowVramReport report = AssetWorkflowVramRequirements.GetReport(_selectedWorkflowKind);
		if (maxVramMegabytes.HasValue && maxVramMegabytes.Value > 0 && memoryUsage.HasValue)
		{
			int currentMegabytes = memoryUsage.Value.TotalMegabytes;
			int maxMegabytes = maxVramMegabytes.Value;
			double ratio = Math.Clamp((double)currentMegabytes / maxMegabytes, 0.0, 1.0);
			Color meterColor = ratio >= 0.9 ? ColorError : ratio >= 0.75 ? ColorWarning : ColorSuccess;
			string usageText = string.Format(TranslationServer.Translate("VRAM {0} / {1} MB"), currentMegabytes, maxMegabytes);
			if (!string.Equals(_vramLabel.Text, usageText, StringComparison.Ordinal)) _vramLabel.Text = usageText;
			_vramLabel.AddThemeColorOverride("font_color", ratio >= 0.75 ? meterColor : ColorTextSecondary);
			if (_vramFillColor != meterColor)
			{
				_vramFillColor = meterColor;
				_vramFill.AddThemeStyleboxOverride("panel", CreatePlate(meterColor, meterColor, 0, 4));
			}
			float barWidth = _vramBar.Size.X;
			float barHeight = _vramBar.Size.Y;
			float fillWidth = Mathf.Max(ratio > 0.0 ? 2f : 0f, (float)(barWidth * ratio));
			_vramFill.Position = new Vector2(0, 3);
			_vramFill.Size = new Vector2(Mathf.Min(fillWidth, barWidth), Mathf.Max(0f, barHeight - 6f));
			int recommendedMegabytes = report.MaximumRecommendedVramMegabytes;
			bool showMarker = recommendedMegabytes > 0;
			_vramMarker.Visible = showMarker;
			if (showMarker)
			{
				float markerX = Mathf.Clamp((float)(barWidth * Math.Clamp((double)recommendedMegabytes / maxMegabytes, 0.0, 1.0)) - 1f, 0f, Mathf.Max(0f, barWidth - 2f));
				_vramMarker.Position = new Vector2(markerX, 0);
				_vramMarker.Size = new Vector2(2, Mathf.Max(2f, barHeight));
			}
		}
		else
		{
			if (!string.Equals(_vramLabel.Text, TranslationServer.Translate("VRAM --"), StringComparison.Ordinal)) _vramLabel.Text = TranslationServer.Translate("VRAM --");
			_vramLabel.AddThemeColorOverride("font_color", ColorTextMuted);
			_vramFill.Size = Vector2.Zero;
			_vramMarker.Visible = false;
		}
		string tooltip = BuildVramTooltip(report);
		_vramBar.TooltipText = tooltip;
		_vramLabel.TooltipText = tooltip;
	}

	private static string BuildVramTooltip(WorkflowVramReport report)
	{
		if (report.MaximumRecommendedVramMegabytes <= 0) return TranslationServer.Translate("No VRAM recommendation for this workflow.");
		var lines = new List<string> { string.Format(TranslationServer.Translate("Recommended VRAM: {0} MB"), report.MaximumRecommendedVramMegabytes) };
		foreach (WorkflowVramModel model in report.Models)
		{
			lines.Add($"{model.DisplayName}: {model.RecommendedVramMegabytes} MB");
		}
		return string.Join("\n", lines);
	}

	private void OnBenchmarkPressed()
	{
		if (GpuFlopsBenchmarkService.IsRunning) return;
		SetStatusMessage(TranslationServer.Translate("Running GPU benchmark..."));
		GpuFlopsBenchmarkService.RunInBackground(
			result => Callable.From(() => OnBenchmarkCompleted(result)).CallDeferred(),
			GameLog.LogToConsole);
		UpdateEstimateLabels(force: true);
	}

	private void OnBenchmarkCompleted(GpuFlopsBenchmarkResult? result)
	{
		if (!GodotObject.IsInstanceValid(this)) return;
		if (result == null)
		{
			SetStatusMessage(TranslationServer.Translate("GPU benchmark failed."), isError: true);
			UpdateEstimateLabels(force: true);
			return;
		}
		string message = string.Format(TranslationServer.Translate("GPU benchmark finished: {0:F1} TFLOPS."), result.Teraflops);
		SetStatusMessage(message);
		UpdateEstimateLabels(force: true);
	}

	private void UpdateEstimateLabels(bool force = false)
	{
		if (_lblEstimate3D == null || _lblEstimateGeneric == null) return;
		GpuFlopsBenchmarkResult? benchmark = GpuFlopsBenchmarkService.GetCachedResult();
		string rigMode = GetSelectedRigMode();
		string signature = string.Format(
			CultureInfo.InvariantCulture,
			"{0}|{1}|{2}|{3}|{4:F3}|{5}|{6}|{7}",
			_selectedWorkflowKind,
			_inputMode,
			_selectedAssetKind,
			rigMode,
			benchmark?.Teraflops ?? 0.0,
			benchmark?.VramMegabytes ?? 0,
			GpuFlopsBenchmarkService.IsRunning,
			AssetWorkflowStepTimings.Revision);
		if (force || !string.Equals(signature, _lastEstimateSignature, StringComparison.Ordinal))
		{
			_lastEstimateSignature = signature;
			LocalizedText.Bind(_lblEstimate3D, Render3DEstimateText);
			LocalizedText.Bind(_lblEstimateGeneric, RenderGenericEstimateText);
			if (_lblAiFlops != null) LocalizedText.Bind(_lblAiFlops, RenderAiFlopsText);
		}
		ApplyEstimateTextColor(_lblEstimate3D, Render3DEstimateMinutes());
		ApplyEstimateTextColor(_lblEstimateGeneric, RenderGenericEstimateMinutes());
		if (_btnBenchmark != null) _btnBenchmark.Disabled = GpuFlopsBenchmarkService.IsRunning;
	}

	private static string RenderAiFlopsText()
	{
		GpuFlopsBenchmarkResult? benchmark = GpuFlopsBenchmarkService.GetCachedResult();
		if (benchmark == null || benchmark.Teraflops <= 0.0) return TranslationServer.Translate("AI Flops --");
		return string.Format(
			CultureInfo.InvariantCulture,
			TranslationServer.Translate("AI Flops {0}"),
			benchmark.Teraflops.ToString("0", CultureInfo.InvariantCulture));
	}

	private string Render3DEstimateText()
	{
		if (!string.Equals(_selectedWorkflowKind, AssetWorkflowKinds.Reference3D, StringComparison.Ordinal)) return string.Empty;
		return FormatEstimateText(AssetWorkflowKinds.Reference3D, GetReference3DEstimateSteps());
	}

	private string RenderGenericEstimateText()
	{
		if (!AssetWorkflowDefinitions.TryGet(_selectedWorkflowKind, out _)) return string.Empty;
		return FormatEstimateText(_selectedWorkflowKind, AssetWorkflowEstimates.GetSteps(_selectedWorkflowKind));
	}

	private double? Render3DEstimateMinutes()
	{
		if (!string.Equals(_selectedWorkflowKind, AssetWorkflowKinds.Reference3D, StringComparison.Ordinal)) return null;
		return EstimateMinutes(AssetWorkflowKinds.Reference3D, GetReference3DEstimateSteps());
	}

	private double? RenderGenericEstimateMinutes()
	{
		if (!AssetWorkflowDefinitions.TryGet(_selectedWorkflowKind, out _)) return null;
		return EstimateMinutes(_selectedWorkflowKind, AssetWorkflowEstimates.GetSteps(_selectedWorkflowKind));
	}

	private IReadOnlyList<WorkflowEstimateStep> GetReference3DEstimateSteps()
	{
		return AssetWorkflowEstimates.GetSteps(AssetWorkflowKinds.Reference3D, _inputMode == 1, GetSelectedRigKind());
	}

	private RealmAnimationRigKind? GetSelectedRigKind()
	{
		string rigMode = GetSelectedRigMode();
		if (rigMode == "Generic") return RealmAnimationRigKind.Generic;
		if (rigMode == "Humanoid") return RealmAnimationRigKind.Humanoid;
		return null;
	}

	private static string FormatEstimateText(string workflowKind, IReadOnlyList<WorkflowEstimateStep> steps)
	{
		int maximumVramMegabytes = AssetWorkflowEstimates.GetMaximumVramMegabytes(steps);
		string vramText = FormatVramGigabytes(maximumVramMegabytes);
		double? estimatedMinutes = EstimateMinutes(workflowKind, steps);
		if (!estimatedMinutes.HasValue)
		{
			return string.Format(TranslationServer.Translate("* Estimate: ~ {0} VRAM.  {1} min"), vramText, "--:--");
		}
		string timeText = FormatEstimateTime(estimatedMinutes.Value);
		return estimatedMinutes.Value < 1.0
			? string.Format(TranslationServer.Translate("* Estimate: ~ {0} VRAM.  {1} seconds"), vramText, timeText)
			: string.Format(TranslationServer.Translate("* Estimate: ~ {0} VRAM.  {1} min"), vramText, timeText);
	}

	private static string FormatVramGigabytes(int vramMegabytes)
	{
		if (vramMegabytes <= 0) return "0 GB";
		double gigabytes = vramMegabytes / 1024.0;
		return Math.Abs(gigabytes - Math.Round(gigabytes)) < 0.05
			? string.Format(CultureInfo.InvariantCulture, "{0:0} GB", gigabytes)
			: string.Format(CultureInfo.InvariantCulture, "{0:0.0} GB", gigabytes);
	}

	private static string FormatEstimateTime(double minutes)
	{
		int totalSeconds = Math.Max(0, (int)Math.Round(minutes * 60.0));
		return string.Format(CultureInfo.InvariantCulture, "{0}:{1:00}", totalSeconds / 60, totalSeconds % 60);
	}

	private static double? EstimateMinutes(string workflowKind, IReadOnlyList<WorkflowEstimateStep> steps)
	{
		if (steps.Count == 0) return null;
		GpuFlopsBenchmarkResult? benchmark = GpuFlopsBenchmarkService.GetCachedResult();
		double benchmarkTeraflops = benchmark != null && benchmark.Teraflops > 0.0 ? benchmark.Teraflops : 0.0;
		int gpuVramMegabytes = benchmark != null && benchmark.VramMegabytes > 0
			? benchmark.VramMegabytes
			: GpuMemoryDetector.TryGetTotalVramMegabytes() ?? 0;
		return AssetWorkflowEstimates.EstimateSessionMinutes(workflowKind, steps, benchmarkTeraflops, gpuVramMegabytes);
	}

	private static void ApplyEstimateTextColor(Label label, double? estimatedMinutes)
	{
		if (label == null) return;
		Color color = estimatedMinutes.HasValue ? EstimateTimeColor(estimatedMinutes.Value) : ColorTextMuted;
		label.AddThemeColorOverride("font_color", color);
	}

	private static Color EstimateTimeColor(double minutes)
	{
		if (minutes <= 5.0) return ColorSuccess;
		if (minutes >= 20.0) return ColorError;
		if (minutes <= 10.0) return ColorSuccess.Lerp(ColorWarning, (float)((minutes - 5.0) / 5.0));
		if (minutes <= 15.0) return ColorWarning.Lerp(ColorEstimateOrange, (float)((minutes - 10.0) / 5.0));
		return ColorEstimateOrange.Lerp(ColorError, (float)((minutes - 15.0) / 5.0));
	}

	private static string FormatCreatedTime(string? createdUtc)
	{
		if (DateTime.TryParse(createdUtc, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTime created))
		{
			return created.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
		}
		return createdUtc ?? string.Empty;
	}

	private static string FormatAudioTime(double seconds)
	{
		int totalSeconds = Math.Max(0, (int)Math.Floor(seconds));
		return $"{totalSeconds / 60}:{totalSeconds % 60:00}";
	}

	private static Texture2D? LoadTexture(string path)
	{
		if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
		Image? image;
		if (string.Equals(Path.GetExtension(path), ".rtex", StringComparison.OrdinalIgnoreCase))
		{
			byte[]? layerBytes = Realm.Shared.Textures.RtexFile.GetLayerFromFile(path, 0);
			if (layerBytes == null || layerBytes.Length == 0) return null;
			image = new Image();
			if (image.LoadWebpFromBuffer(layerBytes) != Error.Ok) return null;
		}
		else
		{
			image = Image.LoadFromFile(path);
		}
		return image != null && !image.IsEmpty() ? ImageTexture.CreateFromImage(image) : null;
	}

	private static void ClearChildren(Node parent)
	{
		foreach (Node child in parent.GetChildren())
		{
			parent.RemoveChild(child);
			child.QueueFree();
		}
	}
}
