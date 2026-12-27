using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Realm.Client.Core;
using Realm.Client.Services;
using Realm.Client.Utils;
using Realm.Shared.Generation;
using Realm.Shared.Generation.Workflows;
using Realm.Shared.ModelOptimization;

namespace Realm.Client.UI.MapEditor;

[GlobalClass]
public partial class AiAssetWorkflowDialog : FloatingPreview3DDialogBase
{
	public AiAssetWorkflowDialog() { }

	public override bool IsLocalAiGenerationDialog => true;

	private const int ReferenceImageSize = 1024;
	private const string GenerateNoiseWorkflowKind = "noise";
	private static bool _genderMaleSelected = true;
	private static bool _genderFemaleSelected = true;

	private readonly List<string> _workflowKinds = new();
	private string _selectedWorkflowKind = AssetWorkflowKinds.Reference3D;
	private AssetWorkflowSession? _session;
	private string? _selectedReferenceVersionId;
	private string? _latestTexturedOutputPath;
	private string? _selectedFinalizedOutputPath;
	private Node3D? _previewModelRoot;
	private string _previewedModelPath = string.Empty;
	private string? _selectedGenericVersionId;
	private string? _latestGenericOutputPath;
	private string? _selectedGenericFinalizedPath;
	private string? _contextReferenceAssetPath;
	private Action<string>? _contextOnAssetGenerated;
	private string _contextAnalysisStatus = string.Empty;

	private OptionButton _optWorkflow = null!;
	private HBoxContainer _sessionRow = null!;
	private Label _lblSession = null!;
	private OptionButton _sessionDropdown = null!;
	private Button _btnDeleteSession = null!;
	private readonly List<string> _sessionDropdownSessionIds = new();
	private Label _lblVramWarning = null!;
	private VBoxContainer _contentVBox = null!;
	private VBoxContainer _workflowPanel3D = null!;
	private VBoxContainer _workflowPanelGeneric = null!;
	private VBoxContainer _workflowPanelNoise = null!;
	private NoiseTexturePanel _noisePanel = null!;
	private OptionButton _optAssetKind = null!;
	private LineEdit _txtSubject = null!;
	private VBoxContainer _optionGroupsContainer = null!;
	private CheckBox _chkTeamColorMask = null!;
	private Label _lblPromptStatus = null!;
	private Button _btnGenerateImages = null!;

	private HFlowContainer _referenceGallery = null!;
	private TextureRect _selectedReferencePreview = null!;
	private Label _lblQueueStatus = null!;
	private Label _lblModelStatus = null!;
	private Label _lblFinalOutput = null!;
	private Button _btnGenerate3DModel = null!;
	private Button _btnRegenerate3DModel = null!;
	private Button _btnOpenOutputFolder = null!;
	private VBoxContainer _finalOutputList = null!;
	private LineEdit _txtFinalizeAssetName = null!;
	private CheckBox _chkAutoRig = null!;
	private CheckBox _chkApplyPlayerColor = null!;
	private Button _btnFinalizeAsset = null!;
	private Label _lblFinalizeStatus = null!;
	private VBoxContainer _finalizedOutputList = null!;

	private LineEdit _txtGenericSubject = null!;
	private HBoxContainer _genericVfxOrientationRow = null!;
	private OptionButton _optGenericVfxOrientation = null!;
	private Button _btnGenericGenerate = null!;
	private Label _lblGenericPromptStatus = null!;
	private TextureRect _genericPreview = null!;
	private VBoxContainer _genericOutputList = null!;
	private Label _lblGenericStageStatus = null!;
	private LineEdit _txtGenericAssetName = null!;
	private Button _btnGenericFinalize = null!;
	private Label _lblGenericFinalizeStatus = null!;
	private VBoxContainer _genericFinalizedOutputList = null!;

	private readonly List<(string GroupKey, PromptOption Option, CheckBox Box)> _optionSelections = new();
	private bool _generatingImages;
	private double _pollAccumulator;
	private string _lastReferenceSignature = string.Empty;
	private string _lastFinalSignature = string.Empty;
	private string _lastFinalizeSignature = string.Empty;
	private string _lastJobSignature = string.Empty;
	private string _lastGenericOutputSignature = string.Empty;
	private string _lastGenericFinalizeSignature = string.Empty;

	public AiAssetWorkflowDialog(MapEditorHUD hud)
		: base(hud, TranslationServer.Translate("AI Asset Workflow"), new Vector2(1040, 800))
	{
		BuildDialogUi();
		SetFooterCloseOnly("CLOSE");
		SetProcess(true);
	}

	public override void OpenDialog()
	{
		OpenWithWorkflow(_selectedWorkflowKind);
	}

	public void OpenWithWorkflow(string workflowKind)
	{
		AssetWorkflowQueue.UnreadAlerts = false;
		bool isNoiseWorkflow = string.Equals(workflowKind, GenerateNoiseWorkflowKind, StringComparison.Ordinal);
		if (!isNoiseWorkflow && !AssetWorkflowDefinitions.TryGet(workflowKind, out _))
		{
			workflowKind = AssetWorkflowKinds.Reference3D;
		}
		_contextReferenceAssetPath = null;
		_contextOnAssetGenerated = null;
		base.OpenDialog();
		if (!string.Equals(_selectedWorkflowKind, workflowKind, StringComparison.Ordinal))
		{
			SwitchWorkflow(workflowKind);
		}
		else if (isNoiseWorkflow)
		{
			ApplyWorkflowPanelVisibility(workflowKind);
			_noisePanel.PrepareForOpen();
			UpdateVramWarning();
			RefreshRuntimeState();
		}
		else
		{
			EnsureSession();
			RefreshSessionDropdown();
			UpdateVramWarning();
			_lastReferenceSignature = string.Empty;
			_lastFinalSignature = string.Empty;
			_lastFinalizeSignature = string.Empty;
			_lastJobSignature = string.Empty;
			_lastGenericOutputSignature = string.Empty;
			_lastGenericFinalizeSignature = string.Empty;
			RefreshRuntimeState();
		}
	}

	public void OpenWithContext(string workflowKind, string referenceAssetPath, Action<string>? onAssetGenerated = null)
	{
		if (string.Equals(workflowKind, GenerateNoiseWorkflowKind, StringComparison.Ordinal))
		{
			workflowKind = AssetWorkflowKinds.Reference3D;
		}
		OpenWithWorkflow(workflowKind);
		_contextReferenceAssetPath = referenceAssetPath;
		_contextOnAssetGenerated = onAssetGenerated;
		BeginContextAnalysis();
	}

	private void BeginContextAnalysis()
	{
		if (string.IsNullOrWhiteSpace(_contextReferenceAssetPath) || !File.Exists(_contextReferenceAssetPath))
		{
			SetContextStatus(TranslationServer.Translate("The reference asset file was not found."));
			return;
		}
		EnsureSession();
		if (_session == null) return;
		SetContextStatus(TranslationServer.Translate("Analyzing reference asset..."));
		RunContextAnalysisAsync(_session.SessionId, _selectedWorkflowKind, _contextReferenceAssetPath);
	}

	private async void RunContextAnalysisAsync(string sessionId, string workflowKind, string referenceAssetPath)
	{
		string referenceFileName = Path.GetFileName(referenceAssetPath);
		string? imagePath = await PrepareReferenceImageForAnalysisAsync(sessionId, referenceAssetPath);
		Callable.From(() => QueueContextReferenceAnalysis(sessionId, workflowKind, referenceFileName, imagePath)).CallDeferred();
	}

	private static async Task<string?> PrepareReferenceImageForAnalysisAsync(string sessionId, string referenceAssetPath)
	{
		string extension = Path.GetExtension(referenceAssetPath).ToLowerInvariant();
		if (extension is ".png" or ".jpg" or ".jpeg" or ".webp" or ".bmp")
		{
			return referenceAssetPath;
		}
		if (extension is ".glb" or ".rmesh")
		{
			string outputPngPath = AssetWorkflowSessionStore.CreateStageOutputPath(sessionId, "reference_analysis_input", ".png");
			return await GlbThumbnailRenderer.RenderGlbToPngAsync(referenceAssetPath, outputPngPath);
		}
		if (extension == ".rtex")
		{
			string outputPngPath = AssetWorkflowSessionStore.CreateStageOutputPath(sessionId, "reference_analysis_input", ".png");
			Realm.Shared.Textures.TextureConversionResult conversionResult = Realm.Shared.Textures.TextureConverter.ConvertTextureFile(referenceAssetPath, outputPngPath);
			return conversionResult.Success && File.Exists(outputPngPath) ? outputPngPath : null;
		}
		return null;
	}

	private void QueueContextReferenceAnalysis(string sessionId, string workflowKind, string referenceFileName, string? imagePath)
	{
		if (!GodotObject.IsInstanceValid(this)) return;
		if (AssetWorkflowSessionStore.IsDeleted(sessionId)
			|| _session == null
			|| !string.Equals(_session.SessionId, sessionId, StringComparison.Ordinal)
			|| !string.Equals(_selectedWorkflowKind, workflowKind, StringComparison.Ordinal))
		{
			return;
		}
		string jobId = AssetWorkflowService.QueueReferenceAssetAnalysis(sessionId, workflowKind, imagePath, referenceFileName, prompt =>
		{
			Callable.From(() => CompleteContextReferenceAnalysis(sessionId, workflowKind, prompt)).CallDeferred();
		});
		if (string.IsNullOrEmpty(jobId))
		{
			SetContextStatus(TranslationServer.Translate("Could not analyze the reference asset."));
		}
	}

	private void CompleteContextReferenceAnalysis(string sessionId, string workflowKind, string? prompt)
	{
		if (!GodotObject.IsInstanceValid(this)) return;
		if (AssetWorkflowSessionStore.IsDeleted(sessionId)
			|| _session == null
			|| !string.Equals(_session.SessionId, sessionId, StringComparison.Ordinal)
			|| !string.Equals(_selectedWorkflowKind, workflowKind, StringComparison.Ordinal))
		{
			return;
		}
		if (string.IsNullOrWhiteSpace(prompt))
		{
			SetContextStatus(TranslationServer.Translate("Could not analyze the reference asset."));
			return;
		}
		if (workflowKind == AssetWorkflowKinds.Reference3D)
		{
			_txtSubject.Text = prompt;
		}
		else
		{
			_txtGenericSubject.Text = prompt;
		}
		SetContextStatus(TranslationServer.Translate("Reference prompt ready. Adjust it or generate the asset below."));
	}

	private void SetContextStatus(string status)
	{
		_contextAnalysisStatus = status;
		if (_selectedWorkflowKind == AssetWorkflowKinds.Reference3D)
		{
			_lblPromptStatus.Text = status;
		}
		else
		{
			_lblGenericPromptStatus.Text = status;
		}
	}

	public override void _Process(double delta)
	{
		if (!Visible) return;
		_pollAccumulator += delta;
		if (_pollAccumulator < 0.3) return;
		_pollAccumulator = 0.0;
		RefreshRuntimeState();
	}

	private void BuildDialogUi()
	{
		BodyContainer.AddThemeConstantOverride("separation", 6);

		_sessionRow = new HBoxContainer();
		_sessionRow.Name = "SessionRow_HBoxContainer";
		_sessionRow.AddThemeConstantOverride("separation", 8);
		BodyContainer.AddChild(_sessionRow);

		_lblSession = AddLabel(_sessionRow, TranslationServer.Translate("Session: "), 11, UIStyle.ColorGoldDull);
		_lblSession.Name = "LblSession_Label";

		_sessionDropdown = new OptionButton();
		_sessionDropdown.Name = "OptSession_OptionButton";
		_sessionDropdown.CustomMinimumSize = new Vector2(260, 26);
		_sessionDropdown.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		_sessionDropdown.AddThemeFontSizeOverride("font_size", 10);
		_sessionDropdown.FocusMode = FocusModeEnum.None;
		_sessionDropdown.ItemSelected += OnSessionSelected;
		_sessionRow.AddChild(_sessionDropdown);

		Button btnAddSession = AddButton(_sessionRow, UnicodeIcons.PLUS, OnStartNewSessionPressed, "Start New Session", 11, new Vector2(32, 26));
		btnAddSession.Name = "BtnAddSession_Button";
		btnAddSession.Set("icon_max_width", 0);

		_btnDeleteSession = AddButton(_sessionRow, UnicodeIcons.TRASH, OnDeleteSessionPressed, "Delete", 11, new Vector2(32, 26));
		_btnDeleteSession.Name = "BtnDeleteSession_Button";
		_btnDeleteSession.Set("icon_max_width", 0);

		var workflowRow = new HBoxContainer();
		workflowRow.Name = "WorkflowRow_HBoxContainer";
		workflowRow.AddThemeConstantOverride("separation", 8);
		BodyContainer.AddChild(workflowRow);

		AddLabel(workflowRow, TranslationServer.Translate("Workflow:"), 11, UIStyle.ColorGoldDull);
		_optWorkflow = new OptionButton();
		_optWorkflow.Name = "OptWorkflow_OptionButton";
		_optWorkflow.CustomMinimumSize = new Vector2(240, 26);
		_optWorkflow.AddThemeFontSizeOverride("font_size", 10);
		_optWorkflow.FocusMode = FocusModeEnum.None;
		_optWorkflow.ItemSelected += OnWorkflowSelected;
		workflowRow.AddChild(_optWorkflow);
		PopulateWorkflowOptions();

		_lblVramWarning = AddLabel(BodyContainer, string.Empty, 11, new Color(1.0f, 0.45f, 0.35f, 1.0f));
		_lblVramWarning.Name = "LblVramWarning_Label";
		_lblVramWarning.AutowrapMode = TextServer.AutowrapMode.WordSmart;
		_lblVramWarning.CustomMinimumSize = new Vector2(900, 0);
		_lblVramWarning.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		_lblVramWarning.Visible = false;

		var bodyScroll = new ScrollContainer();
		bodyScroll.Name = "BodyScroll_ScrollContainer";
		bodyScroll.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		bodyScroll.SizeFlagsVertical = SizeFlags.ExpandFill;
		bodyScroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
		BodyContainer.AddChild(bodyScroll);

		_contentVBox = new VBoxContainer();
		_contentVBox.Name = "ContentVBox_VBoxContainer";
		_contentVBox.AddThemeConstantOverride("separation", 8);
		_contentVBox.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		bodyScroll.AddChild(_contentVBox);

		_workflowPanel3D = new VBoxContainer();
		_workflowPanel3D.Name = "WorkflowPanel3D_VBoxContainer";
		_workflowPanel3D.AddThemeConstantOverride("separation", 8);
		_workflowPanel3D.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		_contentVBox.AddChild(_workflowPanel3D);

		_workflowPanelGeneric = new VBoxContainer();
		_workflowPanelGeneric.Name = "WorkflowPanelGeneric_VBoxContainer";
		_workflowPanelGeneric.AddThemeConstantOverride("separation", 8);
		_workflowPanelGeneric.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		_contentVBox.AddChild(_workflowPanelGeneric);

		AddSectionHeader(_workflowPanel3D, TranslationServer.Translate("STEP 1: REFERENCE IMAGES"));

		var inputsRow = new HBoxContainer();
		inputsRow.Name = "ReferenceInputsRow_HBoxContainer";
		inputsRow.AddThemeConstantOverride("separation", 8);
		_workflowPanel3D.AddChild(inputsRow);

		AddLabel(inputsRow, TranslationServer.Translate("Asset Type:"), 11, UIStyle.ColorGoldDull);
		_optAssetKind = new OptionButton();
		_optAssetKind.Name = "OptAssetKind_OptionButton";
		_optAssetKind.CustomMinimumSize = new Vector2(130, 26);
		_optAssetKind.AddThemeFontSizeOverride("font_size", 11);
		_optAssetKind.FocusMode = FocusModeEnum.None;
		_optAssetKind.AddItem(TranslationServer.Translate("Prop").ToString(), 0);
		_optAssetKind.AddItem(TranslationServer.Translate("Character").ToString(), 1);
		_optAssetKind.AddItem(TranslationServer.Translate("Building").ToString(), 2);
		_optAssetKind.AddItem(TranslationServer.Translate("Weapon").ToString(), 3);
		_optAssetKind.AddItem(TranslationServer.Translate("Projectile").ToString(), 4);
		_optAssetKind.Selected = 0;
		_optAssetKind.ItemSelected += OnAssetKindSelected;
		inputsRow.AddChild(_optAssetKind);

		AddLabel(inputsRow, TranslationServer.Translate("Subject:"), 11, UIStyle.ColorGoldDull);
		_txtSubject = new LineEdit();
		_txtSubject.Name = "TxtSubject_LineEdit";
		_txtSubject.PlaceholderText = TranslationServer.Translate("e.g. round wooden shield, armored dwarf warrior");
		_txtSubject.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		_txtSubject.AddThemeFontSizeOverride("font_size", 11);
		inputsRow.AddChild(_txtSubject);

		_optionGroupsContainer = new VBoxContainer();
		_optionGroupsContainer.Name = "OptionGroups_VBoxContainer";
		_optionGroupsContainer.AddThemeConstantOverride("separation", 4);
		_workflowPanel3D.AddChild(_optionGroupsContainer);
		BuildOptionGroups();

		_chkTeamColorMask = new CheckBox();
		_chkTeamColorMask.Name = "ChkTeamColorMask_CheckBox";
		_chkTeamColorMask.Text = TranslationServer.Translate("Team Color Mask");
		_chkTeamColorMask.ButtonPressed = true;
		_chkTeamColorMask.AddThemeFontSizeOverride("font_size", 10);
		_chkTeamColorMask.FocusMode = FocusModeEnum.None;
		_workflowPanel3D.AddChild(_chkTeamColorMask);

		var promptActionsRow = new HBoxContainer();
		promptActionsRow.Name = "PromptActionsRow_HBoxContainer";
		promptActionsRow.AddThemeConstantOverride("separation", 8);
		_workflowPanel3D.AddChild(promptActionsRow);

		_btnGenerateImages = AddButton(promptActionsRow, TranslationServer.Translate("Generate Images"), OnGenerateImagesPressed, "Queue every listed prompt: FLUX.2 image, then BEN3 background removal, then Gemma auto-tags", 11, new Vector2(140, 26));
		_lblPromptStatus = AddLabel(promptActionsRow, string.Empty, 10, UIStyle.ColorCyanGlowDim);
		_lblPromptStatus.Name = "LblPromptStatus_Label";
		_lblPromptStatus.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		_lblPromptStatus.AutowrapMode = TextServer.AutowrapMode.WordSmart;
		_lblPromptStatus.CustomMinimumSize = new Vector2(200, 0);

		AddSectionHeader(_workflowPanel3D, TranslationServer.Translate("REFERENCE IMAGE RESULTS"));
		AddDescription(_workflowPanel3D, TranslationServer.Translate("Pick the favorite image to continue."));

		_referenceGallery = new HFlowContainer();
		_referenceGallery.Name = "ReferenceGallery_HFlowContainer";
		_referenceGallery.CustomMinimumSize = new Vector2(0, 150);
		_referenceGallery.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		_referenceGallery.AddThemeConstantOverride("h_separation", 8);
		_referenceGallery.AddThemeConstantOverride("v_separation", 8);
		_workflowPanel3D.AddChild(_referenceGallery);

		AddSectionHeader(_workflowPanel3D, TranslationServer.Translate("STEP 2: 3D MODEL"));

		var selectedRow = new HBoxContainer();
		selectedRow.Name = "SelectedReferenceRow_HBoxContainer";
		selectedRow.AddThemeConstantOverride("separation", 10);
		_workflowPanel3D.AddChild(selectedRow);

		_selectedReferencePreview = new TextureRect();
		_selectedReferencePreview.Name = "SelectedReferencePreview_TextureRect";
		_selectedReferencePreview.CustomMinimumSize = new Vector2(96, 96);
		_selectedReferencePreview.ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize;
		_selectedReferencePreview.StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered;
		selectedRow.AddChild(_selectedReferencePreview);

		var selectedInfoVBox = new VBoxContainer();
		selectedInfoVBox.Name = "SelectedInfo_VBoxContainer";
		selectedInfoVBox.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		selectedInfoVBox.AddThemeConstantOverride("separation", 4);
		selectedRow.AddChild(selectedInfoVBox);

		var modelActionsRow = new HBoxContainer();
		modelActionsRow.Name = "ModelActionsRow_HBoxContainer";
		modelActionsRow.AddThemeConstantOverride("separation", 8);
		selectedInfoVBox.AddChild(modelActionsRow);

		_btnGenerate3DModel = AddButton(modelActionsRow, TranslationServer.Translate("Generate 3D Model"), OnGenerate3DModelPressed, "Run Qwen-Image-2.1 relight, Hunyuan3D-2mini Turbo mesh and UltraTex texturing in the queue", 11, new Vector2(150, 28));
		_btnGenerate3DModel.Name = "BtnGenerate3DModel_Button";
		_btnRegenerate3DModel = AddButton(modelActionsRow, TranslationServer.Translate("Regenerate 3D Model"), OnRegenerate3DModelPressed, "Run Hunyuan3D-2mini Turbo mesh and UltraTex texturing again for the same reference image, reusing the existing relight", 11, new Vector2(170, 28));
		_btnRegenerate3DModel.Name = "BtnRegenerate3DModel_Button";

		_btnOpenOutputFolder = AddButton(modelActionsRow, TranslationServer.Translate("Open Output Folder"), OnOpenOutputFolderPressed, "Open the folder of the latest textured model", 11, new Vector2(150, 28));
		_btnOpenOutputFolder.Name = "BtnOpenOutputFolder_Button";
		_btnOpenOutputFolder.Disabled = true;

		_lblModelStatus = AddLabel(selectedInfoVBox, string.Empty, 10, UIStyle.ColorCyanGlowDim);
		_lblModelStatus.Name = "LblModelStatus_Label";
		_lblModelStatus.AutowrapMode = TextServer.AutowrapMode.WordSmart;
		_lblModelStatus.CustomMinimumSize = new Vector2(500, 0);
		_lblModelStatus.SizeFlagsHorizontal = SizeFlags.ExpandFill;

		_lblFinalOutput = AddLabel(selectedInfoVBox, string.Empty, 10, UIStyle.ColorGoldDull);
		_lblFinalOutput.Name = "LblFinalOutput_Label";
		_lblFinalOutput.AutowrapMode = TextServer.AutowrapMode.WordSmart;
		_lblFinalOutput.CustomMinimumSize = new Vector2(500, 0);
		_lblFinalOutput.SizeFlagsHorizontal = SizeFlags.ExpandFill;

		AddSectionHeader(_workflowPanel3D, TranslationServer.Translate("Preview"));
		SubViewportContainer modelPreviewViewport = Add3DPreviewViewport(_workflowPanel3D, new Vector2(900, 220));
		modelPreviewViewport.Name = "FinalOutputPreviewViewport_SubViewportContainer";
		AddCameraPresetToolbar(_workflowPanel3D, includeBack: true, includeLightingToggle: true);

		_finalOutputList = new VBoxContainer();
		_finalOutputList.Name = "FinalOutputList_VBoxContainer";
		_finalOutputList.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		_finalOutputList.AddThemeConstantOverride("separation", 4);
		_workflowPanel3D.AddChild(_finalOutputList);

		AddSectionHeader(_workflowPanel3D, TranslationServer.Translate("STEP 3: FINALIZE ASSET"));
		AddDescription(_workflowPanel3D, TranslationServer.Translate("Convert the selected textured model to .rmesh and register it in the open map workspace. The session GLB stays as the editable intermediate."));

		var finalizeNameRow = new HBoxContainer();
		finalizeNameRow.Name = "FinalizeNameRow_HBoxContainer";
		finalizeNameRow.AddThemeConstantOverride("separation", 8);
		_workflowPanel3D.AddChild(finalizeNameRow);

		AddLabel(finalizeNameRow, TranslationServer.Translate("Asset Name:"), 11, UIStyle.ColorGoldDull);
		_txtFinalizeAssetName = new LineEdit();
		_txtFinalizeAssetName.Name = "TxtFinalizeAssetName_LineEdit";
		_txtFinalizeAssetName.PlaceholderText = TranslationServer.Translate("e.g. orc_warrior");
		_txtFinalizeAssetName.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		_txtFinalizeAssetName.AddThemeFontSizeOverride("font_size", 11);
		finalizeNameRow.AddChild(_txtFinalizeAssetName);

		var finalizeOptionsRow = new HBoxContainer();
		finalizeOptionsRow.Name = "FinalizeOptionsRow_HBoxContainer";
		finalizeOptionsRow.AddThemeConstantOverride("separation", 16);
		_workflowPanel3D.AddChild(finalizeOptionsRow);

		_chkAutoRig = new CheckBox();
		_chkAutoRig.Name = "ChkFinalizeAutoRig_CheckBox";
		_chkAutoRig.Text = TranslationServer.Translate("Auto-Rig Humanoid");
		_chkAutoRig.ButtonPressed = false;
		_chkAutoRig.Disabled = true;
		_chkAutoRig.AddThemeFontSizeOverride("font_size", 10);
		_chkAutoRig.FocusMode = FocusModeEnum.None;
		finalizeOptionsRow.AddChild(_chkAutoRig);

		_chkApplyPlayerColor = new CheckBox();
		_chkApplyPlayerColor.Name = "ChkFinalizePlayerColor_CheckBox";
		_chkApplyPlayerColor.Text = TranslationServer.Translate("Apply team color mask");
		_chkApplyPlayerColor.ButtonPressed = false;
		_chkApplyPlayerColor.Disabled = true;
		_chkApplyPlayerColor.AddThemeFontSizeOverride("font_size", 10);
		_chkApplyPlayerColor.FocusMode = FocusModeEnum.None;
		finalizeOptionsRow.AddChild(_chkApplyPlayerColor);

		var finalizeActionsRow = new HBoxContainer();
		finalizeActionsRow.Name = "FinalizeActionsRow_HBoxContainer";
		finalizeActionsRow.AddThemeConstantOverride("separation", 8);
		_workflowPanel3D.AddChild(finalizeActionsRow);

		_btnFinalizeAsset = AddButton(finalizeActionsRow, TranslationServer.Translate("Finalize / Add to Asset Library"), OnFinalizeAssetPressed, "Rig Characters, mask player color on Characters and Buildings, convert to .rmesh, and import into the open map workspace", 11, new Vector2(240, 28));
		_btnFinalizeAsset.Name = "BtnFinalizeAsset_Button";
		_btnFinalizeAsset.Disabled = true;

		_lblFinalizeStatus = AddLabel(finalizeActionsRow, string.Empty, 10, UIStyle.ColorCyanGlowDim);
		_lblFinalizeStatus.Name = "LblFinalizeStatus_Label";
		_lblFinalizeStatus.AutowrapMode = TextServer.AutowrapMode.WordSmart;
		_lblFinalizeStatus.CustomMinimumSize = new Vector2(300, 0);
		_lblFinalizeStatus.SizeFlagsHorizontal = SizeFlags.ExpandFill;

		_finalizedOutputList = new VBoxContainer();
		_finalizedOutputList.Name = "FinalizedOutputList_VBoxContainer";
		_finalizedOutputList.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		_finalizedOutputList.AddThemeConstantOverride("separation", 4);
		_workflowPanel3D.AddChild(_finalizedOutputList);

		_lblQueueStatus = AddLabel(_contentVBox, string.Empty, 10, UIStyle.ColorGoldDull);
		_lblQueueStatus.Name = "LblQueueStatus_Label";
		_lblQueueStatus.AutowrapMode = TextServer.AutowrapMode.WordSmart;
		_lblQueueStatus.CustomMinimumSize = new Vector2(900, 0);
		_lblQueueStatus.SizeFlagsHorizontal = SizeFlags.ExpandFill;

		BuildGenericWorkflowPanel();
		BuildNoiseWorkflowPanel();
		ApplyWorkflowPanelVisibility(AssetWorkflowKinds.Reference3D);
		UpdateModelControls();
	}

	private void BuildNoiseWorkflowPanel()
	{
		_workflowPanelNoise = new VBoxContainer();
		_workflowPanelNoise.Name = "WorkflowPanelNoise_VBoxContainer";
		_workflowPanelNoise.AddThemeConstantOverride("separation", 8);
		_workflowPanelNoise.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		_workflowPanelNoise.Visible = false;
		_contentVBox.AddChild(_workflowPanelNoise);

		_noisePanel = new NoiseTexturePanel();
		_noisePanel.Initialize(Hud);
		_workflowPanelNoise.AddChild(_noisePanel);
	}

	private void ApplyWorkflowPanelVisibility(string workflowKind)
	{
		bool isNoise = string.Equals(workflowKind, GenerateNoiseWorkflowKind, StringComparison.Ordinal);
		bool is3D = string.Equals(workflowKind, AssetWorkflowKinds.Reference3D, StringComparison.Ordinal);
		_workflowPanelNoise.Visible = isNoise;
		_workflowPanel3D.Visible = !isNoise && is3D;
		_workflowPanelGeneric.Visible = !isNoise && !is3D;
		_sessionRow.Visible = !isNoise;
		_lblQueueStatus.Visible = !isNoise;
		if (!isNoise && !is3D && AssetWorkflowDefinitions.TryGet(workflowKind, out AssetWorkflowDescriptor descriptor))
		{
			_genericVfxOrientationRow.Visible = descriptor.SupportsVfxOrientation;
		}
	}

	private void BuildGenericWorkflowPanel()
	{
		AddDescription(_workflowPanelGeneric, TranslationServer.Translate("Describe the asset to generate, queue it, then finalize it into the open map workspace."));

		var subjectRow = new HBoxContainer();
		subjectRow.Name = "GenericSubjectRow_HBoxContainer";
		subjectRow.AddThemeConstantOverride("separation", 8);
		_workflowPanelGeneric.AddChild(subjectRow);

		AddLabel(subjectRow, TranslationServer.Translate("Subject:"), 11, UIStyle.ColorGoldDull);
		_txtGenericSubject = new LineEdit();
		_txtGenericSubject.Name = "TxtGenericSubject_LineEdit";
		_txtGenericSubject.PlaceholderText = TranslationServer.Translate("Describe the asset to generate");
		_txtGenericSubject.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		_txtGenericSubject.AddThemeFontSizeOverride("font_size", 11);
		subjectRow.AddChild(_txtGenericSubject);

		_genericVfxOrientationRow = new HBoxContainer();
		_genericVfxOrientationRow.Name = "GenericVfxOrientationRow_HBoxContainer";
		_genericVfxOrientationRow.AddThemeConstantOverride("separation", 8);
		_workflowPanelGeneric.AddChild(_genericVfxOrientationRow);

		AddLabel(_genericVfxOrientationRow, TranslationServer.Translate("Orientation:"), 11, UIStyle.ColorGoldDull);
		_optGenericVfxOrientation = new OptionButton();
		_optGenericVfxOrientation.Name = "OptGenericVfxOrientation_OptionButton";
		_optGenericVfxOrientation.CustomMinimumSize = new Vector2(130, 26);
		_optGenericVfxOrientation.AddThemeFontSizeOverride("font_size", 11);
		_optGenericVfxOrientation.FocusMode = FocusModeEnum.None;
		_optGenericVfxOrientation.AddItem(TranslationServer.Translate("Radial").ToString(), 0);
		_optGenericVfxOrientation.AddItem(TranslationServer.Translate("Vertical").ToString(), 1);
		_optGenericVfxOrientation.Selected = 0;
		_genericVfxOrientationRow.AddChild(_optGenericVfxOrientation);

		var actionsRow = new HBoxContainer();
		actionsRow.Name = "GenericActionsRow_HBoxContainer";
		actionsRow.AddThemeConstantOverride("separation", 8);
		_workflowPanelGeneric.AddChild(actionsRow);

		_btnGenericGenerate = AddButton(actionsRow, TranslationServer.Translate("Generate"), OnGenericGeneratePressed, "Enhance the prompt with Gemma and generate the asset locally", 11, new Vector2(140, 26));
		_btnGenericGenerate.Name = "BtnGenericGenerate_Button";

		_lblGenericPromptStatus = AddLabel(actionsRow, string.Empty, 10, UIStyle.ColorCyanGlowDim);
		_lblGenericPromptStatus.Name = "LblGenericPromptStatus_Label";
		_lblGenericPromptStatus.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		_lblGenericPromptStatus.AutowrapMode = TextServer.AutowrapMode.WordSmart;
		_lblGenericPromptStatus.CustomMinimumSize = new Vector2(200, 0);

		AddSectionHeader(_workflowPanelGeneric, TranslationServer.Translate("GENERATED RESULTS"));
		_genericPreview = new TextureRect();
		_genericPreview.Name = "GenericPreview_TextureRect";
		_genericPreview.CustomMinimumSize = new Vector2(900, 200);
		_genericPreview.ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize;
		_genericPreview.StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered;
		_workflowPanelGeneric.AddChild(_genericPreview);

		_genericOutputList = new VBoxContainer();
		_genericOutputList.Name = "GenericOutputList_VBoxContainer";
		_genericOutputList.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		_genericOutputList.AddThemeConstantOverride("separation", 4);
		_workflowPanelGeneric.AddChild(_genericOutputList);

		_lblGenericStageStatus = AddLabel(_workflowPanelGeneric, string.Empty, 10, UIStyle.ColorCyanGlowDim);
		_lblGenericStageStatus.Name = "LblGenericStageStatus_Label";
		_lblGenericStageStatus.AutowrapMode = TextServer.AutowrapMode.WordSmart;
		_lblGenericStageStatus.CustomMinimumSize = new Vector2(500, 0);
		_lblGenericStageStatus.SizeFlagsHorizontal = SizeFlags.ExpandFill;

		AddSectionHeader(_workflowPanelGeneric, TranslationServer.Translate("STEP 3: FINALIZE ASSET"));
		var finalizeNameRow = new HBoxContainer();
		finalizeNameRow.Name = "GenericFinalizeNameRow_HBoxContainer";
		finalizeNameRow.AddThemeConstantOverride("separation", 8);
		_workflowPanelGeneric.AddChild(finalizeNameRow);

		AddLabel(finalizeNameRow, TranslationServer.Translate("Asset Name:"), 11, UIStyle.ColorGoldDull);
		_txtGenericAssetName = new LineEdit();
		_txtGenericAssetName.Name = "TxtGenericAssetName_LineEdit";
		_txtGenericAssetName.PlaceholderText = TranslationServer.Translate("e.g. orc_warrior");
		_txtGenericAssetName.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		_txtGenericAssetName.AddThemeFontSizeOverride("font_size", 11);
		finalizeNameRow.AddChild(_txtGenericAssetName);

		var finalizeActionsRow = new HBoxContainer();
		finalizeActionsRow.Name = "GenericFinalizeActionsRow_HBoxContainer";
		finalizeActionsRow.AddThemeConstantOverride("separation", 8);
		_workflowPanelGeneric.AddChild(finalizeActionsRow);

		_btnGenericFinalize = AddButton(finalizeActionsRow, TranslationServer.Translate("Finalize / Add to Asset Library"), OnGenericFinalizePressed, "Convert to the canonical Realm format and import into the open map workspace", 11, new Vector2(240, 28));
		_btnGenericFinalize.Name = "BtnGenericFinalize_Button";
		_btnGenericFinalize.Disabled = true;

		_lblGenericFinalizeStatus = AddLabel(finalizeActionsRow, string.Empty, 10, UIStyle.ColorCyanGlowDim);
		_lblGenericFinalizeStatus.Name = "LblGenericFinalizeStatus_Label";
		_lblGenericFinalizeStatus.AutowrapMode = TextServer.AutowrapMode.WordSmart;
		_lblGenericFinalizeStatus.CustomMinimumSize = new Vector2(300, 0);
		_lblGenericFinalizeStatus.SizeFlagsHorizontal = SizeFlags.ExpandFill;

		_genericFinalizedOutputList = new VBoxContainer();
		_genericFinalizedOutputList.Name = "GenericFinalizedOutputList_VBoxContainer";
		_genericFinalizedOutputList.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		_genericFinalizedOutputList.AddThemeConstantOverride("separation", 4);
		_workflowPanelGeneric.AddChild(_genericFinalizedOutputList);
	}

	private void PopulateWorkflowOptions()
	{
		_workflowKinds.Clear();
		_optWorkflow.Clear();
		foreach (AssetWorkflowDescriptor descriptor in AssetWorkflowDefinitions.All)
		{
			_workflowKinds.Add(descriptor.Kind);
			if (string.Equals(descriptor.Kind, AssetWorkflowKinds.Reference3D, StringComparison.Ordinal))
			{
				_workflowKinds.Add(GenerateNoiseWorkflowKind);
			}
		}
		for (int index = 0; index < _workflowKinds.Count; index++)
		{
			_optWorkflow.AddItem(GetWorkflowDisplayName(_workflowKinds[index]), index);
		}
		_optWorkflow.Selected = 0;
	}

	private static string GetWorkflowDisplayName(string workflowKind)
	{
		return workflowKind switch
		{
			AssetWorkflowKinds.Reference3D => TranslationServer.Translate("3D Mesh"),
			GenerateNoiseWorkflowKind => TranslationServer.Translate("Generate Noise"),
			AssetWorkflowKinds.Decals => TranslationServer.Translate("Decals"),
			AssetWorkflowKinds.Tilesheets => TranslationServer.Translate("Tilesheets"),
			AssetWorkflowKinds.Icons => TranslationServer.Translate("Icons"),
			AssetWorkflowKinds.SoundEffects => TranslationServer.Translate("Sound Effects"),
			AssetWorkflowKinds.Music => TranslationServer.Translate("Music"),
			AssetWorkflowKinds.VoiceLines => TranslationServer.Translate("Voice Lines"),
			AssetWorkflowKinds.SpellSpritesheets => TranslationServer.Translate("Spell Spritesheets"),
			AssetWorkflowKinds.Skyboxes => TranslationServer.Translate("Skyboxes"),
			AssetWorkflowKinds.Ribbons => TranslationServer.Translate("Ribbons"),
			AssetWorkflowKinds.Vfx => TranslationServer.Translate("VFX"),
			_ => workflowKind
		};
	}

	private void OnWorkflowSelected(long index)
	{
		if (index < 0 || index >= _workflowKinds.Count) return;
		SwitchWorkflow(_workflowKinds[(int)index]);
	}

	private void SwitchWorkflow(string workflowKind)
	{
		bool isNoise = string.Equals(workflowKind, GenerateNoiseWorkflowKind, StringComparison.Ordinal);
		if (!isNoise && !AssetWorkflowDefinitions.TryGet(workflowKind, out _)) return;
		_selectedWorkflowKind = workflowKind;
		int workflowIndex = _workflowKinds.IndexOf(workflowKind);
		if (workflowIndex >= 0 && _optWorkflow.Selected != workflowIndex) _optWorkflow.Selected = workflowIndex;
		ApplyWorkflowPanelVisibility(workflowKind);
		ResetSessionViewState();
		if (isNoise)
		{
			_noisePanel.PrepareForOpen();
			UpdateVramWarning();
			RefreshRuntimeState();
			return;
		}
		_session = AssetWorkflowService.StartOrResume(workflowKind);
		RefreshSessionDropdown();
		UpdateVramWarning();
		RefreshRuntimeState();
	}

	private void BuildOptionGroups()
	{
		foreach (PromptOptionGroup group in ReferencePromptBuilder.Groups)
		{
			var groupVBox = new VBoxContainer();
			groupVBox.Name = $"OptionGroup_{group.Key}_VBoxContainer";
			groupVBox.AddThemeConstantOverride("separation", 2);
			_optionGroupsContainer.AddChild(groupVBox);

			string groupLabel = group.Key switch
			{
				"style" => TranslationServer.Translate("Style Options"),
				"gender" => TranslationServer.Translate("Gender"),
				_ => group.Key
			};
			if (!string.IsNullOrEmpty(groupLabel)) AddLabel(groupVBox, groupLabel, 11, UIStyle.ColorGoldDull);

			var flow = new HFlowContainer();
			flow.Name = $"OptionFlow_{group.Key}_HFlowContainer";
			flow.SizeFlagsHorizontal = SizeFlags.ExpandFill;
			flow.AddThemeConstantOverride("h_separation", 12);
			groupVBox.AddChild(flow);

			foreach (PromptOption option in group.Options)
			{
				var checkBox = new CheckBox();
				checkBox.Name = $"Chk_{group.Key}_{option.Value}_CheckBox";
				checkBox.Text = TranslateOptionValue(option.Value);
				checkBox.ButtonPressed = group.Key == "gender"
					? IsGenderSelectedInMemory(option.Value)
					: GameSettings.ReferenceStyleSelections.Contains(option.Value);
				checkBox.AddThemeFontSizeOverride("font_size", 10);
				checkBox.FocusMode = FocusModeEnum.None;
				checkBox.Toggled += pressed => OnOptionToggled(group.Key, option.Value, pressed);
				flow.AddChild(checkBox);
				_optionSelections.Add((group.Key, option, checkBox));
			}
		}
	}

	private static string TranslateOptionValue(string value)
	{
		return value switch
		{
			"Sci-Fi" => TranslationServer.Translate("Sci-Fi"),
			"Medieval_Fantasy" => TranslationServer.Translate("Medieval_Fantasy"),
			"Anime" => TranslationServer.Translate("Anime"),
			"Gothic" => TranslationServer.Translate("Gothic"),
			"Male" => TranslationServer.Translate("Male"),
			"Female" => TranslationServer.Translate("Female"),
			_ => value
		};
	}

	private static bool IsGenderSelectedInMemory(string value)
	{
		return value switch
		{
			"Male" => _genderMaleSelected,
			"Female" => _genderFemaleSelected,
			_ => false
		};
	}

	private void OnOptionToggled(string groupKey, string optionValue, bool pressed)
	{
		if (groupKey == "gender")
		{
			if (optionValue == "Male") _genderMaleSelected = pressed;
			else if (optionValue == "Female") _genderFemaleSelected = pressed;
			return;
		}

		SaveReferenceStyleSelections();
	}

	private void EnsureSession()
	{
		if (_session == null || !string.Equals(_session.WorkflowKind, _selectedWorkflowKind, StringComparison.Ordinal))
		{
			_session = AssetWorkflowService.StartOrResume(_selectedWorkflowKind);
		}
	}

	private void RefreshSessionDropdown()
	{
		if (_sessionDropdown == null) return;
		_sessionDropdown.Clear();
		_sessionDropdownSessionIds.Clear();

		List<AssetWorkflowSession> sessions = AssetWorkflowSessionStore.List(_selectedWorkflowKind)
			.OrderByDescending(session => session.CreatedUtc, StringComparer.Ordinal)
			.ToList();
		int selectedIndex = -1;
		for (int index = 0; index < sessions.Count; index++)
		{
			AssetWorkflowSession listedSession = sessions[index];
			_sessionDropdown.AddItem(FormatSessionCreatedLabel(listedSession), index);
			_sessionDropdownSessionIds.Add(listedSession.SessionId);
			if (_session != null && string.Equals(listedSession.SessionId, _session.SessionId, StringComparison.Ordinal))
			{
				selectedIndex = index;
			}
		}

		if (selectedIndex >= 0) _sessionDropdown.Selected = selectedIndex;
		if (_btnDeleteSession != null)
		{
			_btnDeleteSession.Disabled = _session == null || sessions.Count == 0;
		}
	}

	private static string FormatSessionCreatedLabel(AssetWorkflowSession session)
	{
		return DateTime.TryParse(session.CreatedUtc, out DateTime createdUtc)
			? createdUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss")
			: session.CreatedUtc;
	}

	private void OnSessionSelected(long index)
	{
		if (index < 0 || index >= _sessionDropdownSessionIds.Count) return;
		string sessionId = _sessionDropdownSessionIds[(int)index];
		if (string.Equals(_session?.SessionId, sessionId, StringComparison.Ordinal)) return;
		AssetWorkflowSession? loadedSession = AssetWorkflowSessionStore.Load(sessionId);
		if (loadedSession == null)
		{
			RefreshSessionDropdown();
			return;
		}

		ResetSessionViewState();
		_session = loadedSession;
		RefreshRuntimeState();
	}

	private void OnDeleteSessionPressed()
	{
		if (_session == null) return;
		string sessionId = _session.SessionId;
		Hud?.ShowConfirmationDialog(
			TranslationServer.Translate("Are you sure you want to delete the selected session and all of its generated files?"),
			() => DeleteSession(sessionId),
			confirmText: TranslationServer.Translate("DELETE"),
			cancelText: TranslationServer.Translate("CANCEL"));
	}

	private void DeleteSession(string sessionId)
	{
		AssetWorkflowQueue.CancelSession(sessionId);
		if (!AssetWorkflowSessionStore.Delete(sessionId)) return;

		ResetSessionViewState();
		_session = AssetWorkflowService.StartNew(_selectedWorkflowKind);
		RefreshSessionDropdown();
		RefreshRuntimeState();
	}

	private void ResetSessionViewState()
	{
		_selectedReferenceVersionId = null;
		_latestTexturedOutputPath = null;
		_selectedFinalizedOutputPath = null;
		_selectedGenericVersionId = null;
		_latestGenericOutputPath = null;
		_selectedGenericFinalizedPath = null;
		_previewedModelPath = string.Empty;
		ClearPreviewModel();
		ClearChildren(_referenceGallery);
		ClearChildren(_finalOutputList);
		ClearChildren(_finalizedOutputList);
		ClearChildren(_genericOutputList);
		ClearChildren(_genericFinalizedOutputList);
		_lastReferenceSignature = string.Empty;
		_lastFinalSignature = string.Empty;
		_lastFinalizeSignature = string.Empty;
		_lastJobSignature = string.Empty;
		_lastGenericOutputSignature = string.Empty;
		_lastGenericFinalizeSignature = string.Empty;
		_generatingImages = false;
		if (_btnGenerateImages != null) _btnGenerateImages.Disabled = false;
		if (_genericPreview != null) _genericPreview.Texture = null;
		if (_btnGenericFinalize != null) _btnGenericFinalize.Disabled = true;
		_lblPromptStatus.Text = string.Empty;
		_lblModelStatus.Text = string.Empty;
		_lblFinalOutput.Text = string.Empty;
		_lblFinalizeStatus.Text = string.Empty;
		_lblQueueStatus.Text = string.Empty;
		_lblGenericPromptStatus.Text = string.Empty;
		_lblGenericStageStatus.Text = string.Empty;
		_lblGenericFinalizeStatus.Text = string.Empty;
	}

	private void SaveReferenceStyleSelections()
	{
		var selectedValues = new List<string>();
		foreach ((string groupKey, PromptOption option, CheckBox box) in _optionSelections)
		{
			if (groupKey != "style") continue;
			if (box.ButtonPressed)
			{
				selectedValues.Add(option.Value);
			}
		}

		GameSettings.ReferenceStyleSelections = selectedValues;
		GameSettings.Save();
	}

	private ReferenceAssetKind SelectedAssetKind => _optAssetKind.Selected switch
	{
		1 => ReferenceAssetKind.Character,
		2 => ReferenceAssetKind.Building,
		3 => ReferenceAssetKind.Weapon,
		4 => ReferenceAssetKind.Projectile,
		_ => ReferenceAssetKind.Prop
	};

	private void OnAssetKindSelected(long index)
	{
		ApplyDefaultFinalizeOptions(SelectedAssetKind);
	}

	private void ApplyDefaultFinalizeOptions(ReferenceAssetKind assetKind)
	{
		bool isCharacter = assetKind == ReferenceAssetKind.Character;
		bool usesPlayerColor = assetKind is ReferenceAssetKind.Character or ReferenceAssetKind.Building;
		_chkAutoRig.Disabled = !isCharacter;
		_chkAutoRig.ButtonPressed = isCharacter;
		_chkApplyPlayerColor.Disabled = !usesPlayerColor;
		_chkApplyPlayerColor.ButtonPressed = usesPlayerColor;
	}

	private Dictionary<string, IReadOnlyList<string>> CollectSelectedOptionValues()
	{
		var selected = new Dictionary<string, List<string>>();
		foreach ((string groupKey, PromptOption option, CheckBox box) in _optionSelections)
		{
			if (!box.ButtonPressed) continue;
			if (!selected.TryGetValue(groupKey, out List<string>? values))
			{
				values = new List<string>();
				selected[groupKey] = values;
			}
			values.Add(option.Value);
		}

		var result = new Dictionary<string, IReadOnlyList<string>>();
		foreach (KeyValuePair<string, List<string>> pair in selected)
		{
			result[pair.Key] = pair.Value;
		}

		return result;
	}

	private IReadOnlyList<string> BuildExpandedPrompts()
	{
		return ReferencePromptBuilder.Expand(SelectedAssetKind, _txtSubject.Text, CollectSelectedOptionValues(), randomizeOrder: true, teamColorMask: _chkTeamColorMask.ButtonPressed);
	}

	private void OnStartNewSessionPressed()
	{
		ResetSessionViewState();
		_session = AssetWorkflowService.StartNew(_selectedWorkflowKind);
		RefreshSessionDropdown();
		RefreshRuntimeState();
	}

	private void UpdateVramWarning()
	{
		WorkflowVramReport report = AssetWorkflowVramRequirements.GetReport(_selectedWorkflowKind);
		int? gpuVramMegabytes = GpuMemoryDetector.GetTotalVramMegabytes();
		if (!gpuVramMegabytes.HasValue || report.MaximumRecommendedVramMegabytes <= 0 || gpuVramMegabytes.Value >= report.MaximumRecommendedVramMegabytes)
		{
			_lblVramWarning.Visible = false;
			_lblVramWarning.Text = string.Empty;
			return;
		}

		_lblVramWarning.Text = string.Format(
			TranslationServer.Translate("Warning: your GPU has {0} MB VRAM, but this workflow needs up to {1} MB VRAM ({2}). Generation can be slow or fail."),
			gpuVramMegabytes.Value,
			report.MaximumRecommendedVramMegabytes,
			report.HighestRequirement.DisplayName);
		_lblVramWarning.TooltipText = string.Join("\n", report.Models.Select(model => $"{model.DisplayName}: {model.RecommendedVramMegabytes} MB"));
		_lblVramWarning.Visible = true;
	}

	private void OnGenerateImagesPressed()
	{
		if (_generatingImages) return;
		List<string> prompts = BuildExpandedPrompts()
			.Select(prompt => prompt.Trim())
			.Where(prompt => prompt.Length > 0)
			.ToList();
		if (prompts.Count == 0)
		{
			_lblPromptStatus.Text = TranslationServer.Translate("No prompts to generate.");
			return;
		}

		EnsureSession();
		_generatingImages = true;
		_btnGenerateImages.Disabled = true;
		_lblPromptStatus.Text = TranslationServer.Translate("Enhancing prompts with Gemma...");
		string assetKind = SelectedAssetKind.ToString();
		string sessionId = _session!.SessionId;
		string jobId = AssetWorkflowService.QueuePromptEnhancement(sessionId, prompts, WorkflowJobPriority.Foreground, enhancedPrompts =>
		{
			Callable.From(() => CompleteImageGeneration(sessionId, prompts, assetKind, enhancedPrompts)).CallDeferred();
		}, SelectedAssetKind);
		if (string.IsNullOrEmpty(jobId))
		{
			_generatingImages = false;
			_btnGenerateImages.Disabled = false;
			_lblPromptStatus.Text = TranslationServer.Translate("The generation session was deleted.");
			return;
		}
		RefreshRuntimeState();
	}

	private void CompleteImageGeneration(string sessionId, List<string> fallbackPrompts, string assetKind, IReadOnlyList<string>? enhancedPrompts)
	{
		if (!GodotObject.IsInstanceValid(this)) return;
		if (AssetWorkflowSessionStore.IsDeleted(sessionId)
			|| _session == null
			|| !string.Equals(_session.SessionId, sessionId, StringComparison.Ordinal))
		{
			return;
		}

		_generatingImages = false;
		List<string> prompts = enhancedPrompts != null && enhancedPrompts.Count > 0
			? enhancedPrompts.Select(prompt => prompt.Trim()).Where(prompt => prompt.Length > 0).ToList()
			: fallbackPrompts;
		AssetWorkflowService.QueueReferenceImageBatch(sessionId, prompts, WorkflowJobPriority.Foreground, ReferenceImageSize, ReferenceImageSize, assetKind);

		_btnGenerateImages.Disabled = false;
		_lblPromptStatus.Text = string.Format(TranslationServer.Translate("Queued reference images: {0}"), prompts.Count);
		RefreshRuntimeState();
	}

	private void OnReferenceSelected(string versionId)
	{
		_selectedReferenceVersionId = versionId;
		WorkflowVersion? referenceVersion = _session?.Versions.FirstOrDefault(version => string.Equals(version.VersionId, versionId, StringComparison.Ordinal));
		if (referenceVersion != null
			&& referenceVersion.Metadata.TryGetValue("AssetKind", out string? storedKind)
			&& Enum.TryParse(storedKind, true, out ReferenceAssetKind assetKind))
		{
			_optAssetKind.Selected = assetKind switch
			{
				ReferenceAssetKind.Character => 1,
				ReferenceAssetKind.Building => 2,
				ReferenceAssetKind.Weapon => 3,
				ReferenceAssetKind.Projectile => 4,
				_ => 0
			};
			ApplyDefaultFinalizeOptions(assetKind);
		}
		_lastReferenceSignature = string.Empty;
		RefreshRuntimeState();
	}

	private void OnGenerate3DModelPressed()
	{
		QueueMeshGeneration(skipDelight: false);
	}

	private void OnRegenerate3DModelPressed()
	{
		QueueMeshGeneration(skipDelight: true);
	}

	private void QueueMeshGeneration(bool skipDelight)
	{
		EnsureSession();
		if (string.IsNullOrEmpty(_selectedReferenceVersionId))
		{
			_lblModelStatus.Text = TranslationServer.Translate("Select a favorite reference image first.");
			return;
		}

		bool queued = AssetWorkflowService.QueueMeshPipeline(_session!.SessionId, _selectedReferenceVersionId, WorkflowJobPriority.Foreground, SelectedAssetKind, skipDelight);
		_lblModelStatus.Text = queued
			? skipDelight
				? TranslationServer.Translate("Queued 3D generation: mesh and texture.")
				: TranslationServer.Translate("Queued 3D generation: relight, mesh and texture.")
			: TranslationServer.Translate("The selected reference image file is missing.");
		RefreshRuntimeState();
	}

	private void OnFinalizeAssetPressed()
	{
		EnsureSession();
		if (_session == null) return;
		if (string.IsNullOrWhiteSpace(_latestTexturedOutputPath) || !File.Exists(_latestTexturedOutputPath))
		{
			_lblFinalizeStatus.Text = TranslationServer.Translate("Select a textured model first.");
			return;
		}

		string workspacePath = MapWorkspaceService.GetActiveWorkspacePath();
		if (string.IsNullOrWhiteSpace(workspacePath))
		{
			_lblFinalizeStatus.Text = TranslationServer.Translate("No map workspace is open.");
			return;
		}

		WorkflowVersion? texturedVersion = _session.Versions.LastOrDefault(version =>
			version.Stage == AssetWorkflowService.TexturedMeshStage
			&& string.Equals(version.OutputPath, _latestTexturedOutputPath, StringComparison.OrdinalIgnoreCase));
		if (texturedVersion == null)
		{
			_lblFinalizeStatus.Text = TranslationServer.Translate("Select a textured model first.");
			return;
		}

		string requestedName = _txtFinalizeAssetName.Text.Trim();
		if (requestedName.Length == 0) requestedName = _txtSubject.Text.Trim();
		string cleanName = AssetFinalizeService.NormalizeAssetName(requestedName, texturedVersion.VersionId);
		if (cleanName.Length == 0)
		{
			_lblFinalizeStatus.Text = TranslationServer.Translate("Enter an asset name.");
			return;
		}
		_txtFinalizeAssetName.Text = cleanName;

		bool queued = AssetFinalizeService.QueueFinalization(
			_session.SessionId,
			texturedVersion.VersionId,
			workspacePath,
			cleanName,
			SelectedAssetKind,
			_chkAutoRig.ButtonPressed,
			_chkApplyPlayerColor.ButtonPressed,
			"#FF00FF",
			WorkflowJobPriority.Foreground,
			out string error,
			onImported: _contextOnAssetGenerated);
		_lblFinalizeStatus.Text = queued
			? string.Format(TranslationServer.Translate("Queued finalization: {0}"), cleanName + ".rmesh")
			: error;
		RefreshRuntimeState();
	}

	private void OnOpenOutputFolderPressed()
	{
		string? outputPath = !string.IsNullOrWhiteSpace(_selectedFinalizedOutputPath) && File.Exists(_selectedFinalizedOutputPath)
			? _selectedFinalizedOutputPath
			: _latestTexturedOutputPath;
		if (string.IsNullOrWhiteSpace(outputPath)) return;
		string? directory = Path.GetDirectoryName(outputPath);
		if (!string.IsNullOrEmpty(directory)) OS.ShellOpen(directory);
	}

	private void RefreshRuntimeState()
	{
		if (string.Equals(_selectedWorkflowKind, GenerateNoiseWorkflowKind, StringComparison.Ordinal)) return;
		if (_session == null) return;
		AssetWorkflowSession? loadedSession = AssetWorkflowSessionStore.Load(_session.SessionId);
		if (loadedSession != null) _session = loadedSession;

		if (!string.Equals(_selectedWorkflowKind, AssetWorkflowKinds.Reference3D, StringComparison.Ordinal))
		{
			RefreshGenericRuntimeState();
			UpdateQueueLabels(AssetWorkflowQueue.GetJobs(_session.SessionId));
			return;
		}

		List<WorkflowVersion> referenceVersions = _session.Versions.Where(version => version.Stage == AssetWorkflowService.ReferenceImageStage).ToList();
		string referenceSignature = string.Join("|", referenceVersions.Select(version => $"{version.VersionId}:{version.Tags}:{version.OutputPath}"));
		if (!string.Equals(referenceSignature, _lastReferenceSignature, StringComparison.Ordinal))
		{
			_lastReferenceSignature = referenceSignature;
			RebuildReferenceGallery(referenceVersions);
			UpdateSelectedReferenceDisplay(referenceVersions);
		}

		List<WorkflowVersion> texturedVersions = _session.Versions.Where(version => version.Stage == AssetWorkflowService.TexturedMeshStage).ToList();
		string finalSignature = string.Join("|", texturedVersions.Select(version => $"{version.VersionId}:{version.OutputPath}"));
		if (!string.Equals(finalSignature, _lastFinalSignature, StringComparison.Ordinal))
		{
			_lastFinalSignature = finalSignature;
			RebuildFinalOutputList(texturedVersions);
		}

		List<WorkflowVersion> finalizedVersions = _session.Versions.Where(version => version.Stage == AssetWorkflowService.FinalizeStage).ToList();
		string finalizeSignature = string.Join("|", finalizedVersions.Select(version => $"{version.VersionId}:{version.OutputPath}"));
		if (!string.Equals(finalizeSignature, _lastFinalizeSignature, StringComparison.Ordinal))
		{
			_lastFinalizeSignature = finalizeSignature;
			RebuildFinalizedOutputList(finalizedVersions);
		}

		IReadOnlyList<WorkflowJobSnapshot> jobs = AssetWorkflowQueue.GetJobs(_session.SessionId);
		string jobSignature = string.Join("|", jobs.Select(job => $"{job.JobId}:{job.State}:{job.StatusText}:{job.Error}"));
		if (!string.Equals(jobSignature, _lastJobSignature, StringComparison.Ordinal))
		{
			_lastJobSignature = jobSignature;
			UpdateQueueLabels(jobs);
		}

		UpdateModelControls();
		LoadFinalOutputPreview(_latestTexturedOutputPath);
	}

	private void RefreshGenericRuntimeState()
	{
		if (_session == null) return;
		if (!AssetWorkflowDefinitions.TryGet(_selectedWorkflowKind, out AssetWorkflowDescriptor descriptor)) return;

		List<WorkflowVersion> generatedVersions = _session.Versions
			.Where(version => string.Equals(version.Stage, descriptor.OutputStage, StringComparison.Ordinal))
			.ToList();
		string outputSignature = string.Join("|", generatedVersions.Select(version => $"{version.VersionId}:{version.OutputPath}"));
		if (!string.Equals(outputSignature, _lastGenericOutputSignature, StringComparison.Ordinal))
		{
			_lastGenericOutputSignature = outputSignature;
			RebuildGenericOutputList(generatedVersions, descriptor);
		}

		List<WorkflowVersion> finalizedVersions = _session.Versions
			.Where(version => string.Equals(version.Stage, AssetWorkflowService.FinalizeStage, StringComparison.Ordinal))
			.ToList();
		string finalizedSignature = string.Join("|", finalizedVersions.Select(version => $"{version.VersionId}:{version.OutputPath}"));
		if (!string.Equals(finalizedSignature, _lastGenericFinalizeSignature, StringComparison.Ordinal))
		{
			_lastGenericFinalizeSignature = finalizedSignature;
			RebuildGenericFinalizedOutputList(finalizedVersions);
		}
		UpdateGenericControls(descriptor);
	}

	private void RebuildGenericOutputList(List<WorkflowVersion> generatedVersions, AssetWorkflowDescriptor descriptor)
	{
		ClearChildren(_genericOutputList);
		WorkflowVersion? latest = generatedVersions.LastOrDefault(version => File.Exists(version.OutputPath));
		if (_selectedGenericVersionId == null || generatedVersions.All(version => !string.Equals(version.VersionId, _selectedGenericVersionId, StringComparison.Ordinal)))
		{
			_selectedGenericVersionId = latest?.VersionId;
		}
		_latestGenericOutputPath = generatedVersions
			.FirstOrDefault(version => string.Equals(version.VersionId, _selectedGenericVersionId, StringComparison.Ordinal) && File.Exists(version.OutputPath))
			?.OutputPath ?? latest?.OutputPath;
		foreach (WorkflowVersion version in generatedVersions)
		{
			string path = version.OutputPath;
			string createdText = DateTime.TryParse(version.CreatedUtc, out DateTime created) ? created.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss") : version.CreatedUtc;
			string label = string.Format(TranslationServer.Translate("Generated asset {0} — {1}"), createdText, Path.GetFileName(path));
			var button = CreateDialogButton();
			button.Name = $"GenericOutput_{version.VersionId}_Button";
			button.Text = string.Equals(version.VersionId, _selectedGenericVersionId, StringComparison.Ordinal) ? "★ " + label : label;
			button.TooltipText = path;
			button.AddThemeFontSizeOverride("font_size", 10);
			button.FocusMode = FocusModeEnum.None;
			button.SizeFlagsHorizontal = SizeFlags.ExpandFill;
			string versionId = version.VersionId;
			button.Pressed += () => OnGenericOutputSelected(versionId);
			_genericOutputList.AddChild(button);
		}
		UpdateGenericPreview(descriptor);
	}

	private void OnGenericOutputSelected(string versionId)
	{
		_selectedGenericVersionId = versionId;
		WorkflowVersion? version = _session?.Versions.FirstOrDefault(candidate => string.Equals(candidate.VersionId, versionId, StringComparison.Ordinal));
		_latestGenericOutputPath = version?.OutputPath;
		if (AssetWorkflowDefinitions.TryGet(_selectedWorkflowKind, out AssetWorkflowDescriptor descriptor))
		{
			List<WorkflowVersion> generatedVersions = _session?.Versions
				.Where(candidate => string.Equals(candidate.Stage, descriptor.OutputStage, StringComparison.Ordinal))
				.ToList() ?? new List<WorkflowVersion>();
			RebuildGenericOutputList(generatedVersions, descriptor);
		}
	}

	private void UpdateGenericPreview(AssetWorkflowDescriptor descriptor)
	{
		_genericPreview.Visible = descriptor.IsImageWorkflow;
		if (!descriptor.IsImageWorkflow || string.IsNullOrWhiteSpace(_latestGenericOutputPath) || !File.Exists(_latestGenericOutputPath))
		{
			_genericPreview.Texture = null;
			return;
		}
		_genericPreview.Texture = LoadTexture(_latestGenericOutputPath);
	}

	private void RebuildGenericFinalizedOutputList(List<WorkflowVersion> finalizedVersions)
	{
		ClearChildren(_genericFinalizedOutputList);
		if (finalizedVersions.Count == 0)
		{
			_lblGenericFinalizeStatus.Text = TranslationServer.Translate("No finalized asset yet.");
			return;
		}
		WorkflowVersion latestFinalized = finalizedVersions[^1];
		_selectedGenericFinalizedPath = latestFinalized.OutputPath;
		_lblGenericFinalizeStatus.Text = string.Format(TranslationServer.Translate("Finalized: {0}"), latestFinalized.OutputPath);
		foreach (WorkflowVersion version in finalizedVersions)
		{
			string path = version.OutputPath;
			string createdText = DateTime.TryParse(version.CreatedUtc, out DateTime created) ? created.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss") : version.CreatedUtc;
			string label = string.Format(TranslationServer.Translate("Finalized asset {0} — {1}"), createdText, Path.GetFileName(path));
			var button = CreateDialogButton();
			button.Name = $"GenericFinalizedOutput_{version.VersionId}_Button";
			button.Text = label;
			button.TooltipText = path;
			button.AddThemeFontSizeOverride("font_size", 10);
			button.FocusMode = FocusModeEnum.None;
			button.SizeFlagsHorizontal = SizeFlags.ExpandFill;
			button.Pressed += () => _selectedGenericFinalizedPath = path;
			_genericFinalizedOutputList.AddChild(button);
		}
	}

	private void OnGenericGeneratePressed()
	{
		if (!AssetWorkflowDefinitions.TryGet(_selectedWorkflowKind, out AssetWorkflowDescriptor descriptor)
			|| descriptor.OutputKind == AssetWorkflowOutputKind.Reference3D)
		{
			return;
		}
		string subject = _txtGenericSubject.Text.Trim();
		if (subject.Length == 0)
		{
			_lblGenericPromptStatus.Text = TranslationServer.Translate("Enter a description first.");
			return;
		}
		EnsureSession();
		if (_session == null) return;
		string variant = descriptor.SupportsVfxOrientation
			? (_optGenericVfxOrientation.Selected == 1 ? AssetWorkflowDefinitions.VerticalVariant : AssetWorkflowDefinitions.RadialVariant)
			: string.Empty;
		string sessionId = _session.SessionId;
		string jobId = AssetWorkflowService.QueueWorkflowGeneration(sessionId, descriptor.Kind, subject, variant, WorkflowJobPriority.Foreground, () =>
		{
			Callable.From(() => RefreshRuntimeState()).CallDeferred();
		});
		if (string.IsNullOrEmpty(jobId))
		{
			_lblGenericPromptStatus.Text = TranslationServer.Translate("The generation session was deleted.");
			return;
		}
		_lblGenericPromptStatus.Text = TranslationServer.Translate("Queued generation.");
		RefreshRuntimeState();
	}

	private void OnGenericFinalizePressed()
	{
		if (!AssetWorkflowDefinitions.TryGet(_selectedWorkflowKind, out AssetWorkflowDescriptor descriptor)
			|| descriptor.OutputKind == AssetWorkflowOutputKind.Reference3D)
		{
			return;
		}
		EnsureSession();
		if (_session == null) return;
		WorkflowVersion? sourceVersion = _session.Versions
			.Where(version => string.Equals(version.Stage, descriptor.OutputStage, StringComparison.Ordinal))
			.LastOrDefault(version => string.Equals(version.VersionId, _selectedGenericVersionId, StringComparison.Ordinal))
			?? _session.Versions.LastOrDefault(version => string.Equals(version.Stage, descriptor.OutputStage, StringComparison.Ordinal) && File.Exists(version.OutputPath));
		if (sourceVersion == null || !File.Exists(sourceVersion.OutputPath))
		{
			_lblGenericFinalizeStatus.Text = TranslationServer.Translate("Select a generated asset first.");
			return;
		}
		string workspacePath = MapWorkspaceService.GetActiveWorkspacePath();
		if (string.IsNullOrWhiteSpace(workspacePath))
		{
			_lblGenericFinalizeStatus.Text = TranslationServer.Translate("No map workspace is open.");
			return;
		}
		string requestedName = _txtGenericAssetName.Text.Trim();
		if (requestedName.Length == 0) requestedName = _txtGenericSubject.Text.Trim();
		string cleanName = AssetFinalizeService.NormalizeAssetName(requestedName, sourceVersion.VersionId);
		if (cleanName.Length == 0)
		{
			_lblGenericFinalizeStatus.Text = TranslationServer.Translate("Enter an asset name.");
			return;
		}
		_txtGenericAssetName.Text = cleanName;
		bool queued = AssetFinalizeService.QueueWorkflowFinalization(
			_session.SessionId,
			sourceVersion.VersionId,
			workspacePath,
			cleanName,
			WorkflowJobPriority.Foreground,
			_contextOnAssetGenerated,
			out string error);
		_lblGenericFinalizeStatus.Text = queued
			? string.Format(TranslationServer.Translate("Queued finalization: {0}"), cleanName + descriptor.FinalizedExtension)
			: error;
		RefreshRuntimeState();
	}

	private void RebuildReferenceGallery(List<WorkflowVersion> referenceVersions)
	{
		AiAssetWorkflowDialog.ClearChildren(_referenceGallery);
		foreach (WorkflowVersion version in referenceVersions)
		{
			if (!File.Exists(version.OutputPath)) continue;
			bool isSelected = string.Equals(version.VersionId, _selectedReferenceVersionId, StringComparison.Ordinal);
			var cardColumn = new VBoxContainer();
			cardColumn.Name = $"ReferenceCard_{version.VersionId}_VBoxContainer";
			cardColumn.CustomMinimumSize = new Vector2(170, 0);
			cardColumn.AddThemeConstantOverride("separation", 2);
			_referenceGallery.AddChild(cardColumn);

			var card = CreateDialogButton();
			card.Name = $"ReferenceCard_{version.VersionId}_Button";
			card.CustomMinimumSize = new Vector2(170, 190);
			card.SizeFlagsHorizontal = SizeFlags.ExpandFill;
			card.FocusMode = FocusModeEnum.None;
			card.AddThemeFontSizeOverride("font_size", 9);
			card.AddThemeConstantOverride("icon_max_width", 128);
			card.IconAlignment = HorizontalAlignment.Center;
			card.VerticalIconAlignment = VerticalAlignment.Top;
			card.AutowrapMode = TextServer.AutowrapMode.WordSmart;
			card.Text = BuildReferenceCardLabel(version);
			card.TooltipText = BuildReferenceTooltip(version);
			ApplyReferenceCardStyle(card, isSelected);
			Texture2D? texture = LoadTexture(version.OutputPath);
			if (texture != null) card.Icon = texture;
			string versionId = version.VersionId;
			card.Pressed += () => OnReferenceSelected(versionId);
			cardColumn.AddChild(card);

			var deleteButton = CreateDialogButton();
			deleteButton.Name = $"ReferenceCardDelete_{version.VersionId}_Button";
			deleteButton.Text = UnicodeIcons.TRASH;
			var deleteButtonFont = Hud?.GetFontAwesomeFont();
			if (deleteButtonFont != null)
			{
				deleteButton.AddThemeFontOverride("font", deleteButtonFont);
			}
			deleteButton.TooltipText = TranslationServer.Translate("Delete reference image");
			deleteButton.CustomMinimumSize = new Vector2(170, 24);
			deleteButton.SizeFlagsHorizontal = SizeFlags.ExpandFill;
			deleteButton.FocusMode = FocusModeEnum.None;
			deleteButton.AddThemeFontSizeOverride("font_size", 11);
			deleteButton.AddThemeConstantOverride("icon_max_width", 0);
			ApplyReferenceDeleteButtonStyle(deleteButton);
			deleteButton.Pressed += () => OnDeleteReferencePressed(versionId);
			cardColumn.AddChild(deleteButton);
		}
	}

	private static void ApplyReferenceCardStyle(Button card, bool isSelected)
	{
		Color normalBackground = isSelected ? new Color(0.18f, 0.17f, 0.14f, 0.98f) : new Color(0.13f, 0.12f, 0.10f, 0.94f);
		Color normalBorder = isSelected ? UIStyle.ColorGold : new Color(0.38f, 0.32f, 0.22f, 0.85f);
		int normalBorderWidth = isSelected ? 3 : 1;
		card.AddThemeStyleboxOverride("normal", UIStyle.CreateCardPlate(normalBackground, normalBorder, normalBorderWidth, 4, 6, 6, 6, 6));
		card.AddThemeStyleboxOverride("hover", UIStyle.CreateCardPlate(new Color(0.20f, 0.19f, 0.16f, 0.98f), UIStyle.ColorGold, isSelected ? 3 : 2, 4, 6, 6, 6, 6));
		card.AddThemeStyleboxOverride("pressed", UIStyle.CreateCardPlate(new Color(0.18f, 0.17f, 0.14f, 0.98f), UIStyle.ColorCyanGlow, isSelected ? 3 : 2, 4, 6, 6, 6, 6));
		card.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
	}

	private static void ApplyReferenceDeleteButtonStyle(Button deleteButton)
	{
		deleteButton.AddThemeStyleboxOverride("normal", UIStyle.CreateCardPlate(new Color(0.16f, 0.12f, 0.10f, 0.90f), new Color(0.42f, 0.28f, 0.22f, 0.80f), 1, 4, 4, 4, 2, 2));
		deleteButton.AddThemeStyleboxOverride("hover", UIStyle.CreateCardPlate(new Color(0.28f, 0.16f, 0.13f, 0.98f), new Color(0.95f, 0.40f, 0.40f, 1.0f), 1, 4, 4, 4, 2, 2));
		deleteButton.AddThemeStyleboxOverride("pressed", UIStyle.CreateCardPlate(new Color(0.20f, 0.12f, 0.10f, 0.98f), UIStyle.ColorGold, 1, 4, 4, 4, 2, 2));
		deleteButton.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
		deleteButton.AddThemeColorOverride("font_color", new Color(0.90f, 0.55f, 0.48f));
		deleteButton.AddThemeColorOverride("font_hover_color", new Color(1.0f, 0.45f, 0.35f));
		deleteButton.AddThemeColorOverride("font_pressed_color", UIStyle.ColorGold);
	}

	private void OnDeleteReferencePressed(string versionId)
	{
		if (_session == null) return;
		if (!AssetWorkflowService.DeleteReferenceImage(_session.SessionId, versionId)) return;
		if (string.Equals(_selectedReferenceVersionId, versionId, StringComparison.Ordinal))
		{
			_selectedReferenceVersionId = null;
		}
		_lastReferenceSignature = string.Empty;
		RefreshRuntimeState();
	}

	private static string BuildReferenceCardLabel(WorkflowVersion version)
	{
		string label = version.Tags ?? string.Empty;
		if (label.Length > 42) label = label[..42] + "...";
		return label;
	}

	private static string BuildReferenceTooltip(WorkflowVersion version)
	{
		return version.Tags ?? string.Empty;
	}

	private void UpdateSelectedReferenceDisplay(List<WorkflowVersion> referenceVersions)
	{
		WorkflowVersion? selected = referenceVersions.FirstOrDefault(version => string.Equals(version.VersionId, _selectedReferenceVersionId, StringComparison.Ordinal));
		if (selected == null)
		{
			_selectedReferencePreview.Texture = null;
			return;
		}

		_selectedReferencePreview.Texture = LoadTexture(selected.OutputPath);
	}

	private void RebuildFinalOutputList(List<WorkflowVersion> texturedVersions)
	{
		AiAssetWorkflowDialog.ClearChildren(_finalOutputList);
		_latestTexturedOutputPath = texturedVersions.LastOrDefault()?.OutputPath;
		if (_latestTexturedOutputPath != null && File.Exists(_latestTexturedOutputPath))
		{
			_lblFinalOutput.Text = string.Format(TranslationServer.Translate("Latest textured model: {0}"), _latestTexturedOutputPath);
		}
		else
		{
			_lblFinalOutput.Text = TranslationServer.Translate("No textured model yet.");
		}

		foreach (WorkflowVersion version in texturedVersions)
		{
			string path = version.OutputPath;
			string createdText = DateTime.TryParse(version.CreatedUtc, out DateTime created) ? created.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss") : version.CreatedUtc;
			string label = string.Format(TranslationServer.Translate("Textured model {0} — {1}"), createdText, Path.GetFileName(path));
			var button = CreateDialogButton();
			button.Name = $"FinalOutput_{version.VersionId}_Button";
			button.Text = label;
			button.TooltipText = path;
			button.AddThemeFontSizeOverride("font_size", 10);
			button.FocusMode = FocusModeEnum.None;
			button.SizeFlagsHorizontal = SizeFlags.ExpandFill;
			button.Pressed += () => OnFinalOutputSelected(path);
			_finalOutputList.AddChild(button);
		}

		UpdateModelControls();
	}

	private void RebuildFinalizedOutputList(List<WorkflowVersion> finalizedVersions)
	{
		ClearChildren(_finalizedOutputList);
		if (finalizedVersions.Count == 0)
		{
			_lblFinalizeStatus.Text = TranslationServer.Translate("No finalized asset yet.");
			return;
		}

		WorkflowVersion latestFinalized = finalizedVersions[^1];
		_lblFinalizeStatus.Text = string.Format(TranslationServer.Translate("Finalized: {0}"), latestFinalized.OutputPath);
		foreach (WorkflowVersion version in finalizedVersions)
		{
			string path = version.OutputPath;
			string createdText = DateTime.TryParse(version.CreatedUtc, out DateTime created) ? created.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss") : version.CreatedUtc;
			string label = string.Format(TranslationServer.Translate("Finalized asset {0} — {1}"), createdText, Path.GetFileName(path));
			var button = CreateDialogButton();
			button.Name = $"FinalizedOutput_{version.VersionId}_Button";
			button.Text = label;
			button.TooltipText = path;
			button.AddThemeFontSizeOverride("font_size", 10);
			button.FocusMode = FocusModeEnum.None;
			button.SizeFlagsHorizontal = SizeFlags.ExpandFill;
			button.Pressed += () => OnFinalizedOutputSelected(path);
			_finalizedOutputList.AddChild(button);
		}
	}

	private void OnFinalizedOutputSelected(string path)
	{
		_selectedFinalizedOutputPath = path;
		UpdateModelControls();
		LoadFinalOutputPreview(path);
	}

	private void OnFinalOutputSelected(string path)
	{
		_selectedFinalizedOutputPath = null;
		_latestTexturedOutputPath = path;
		_lblFinalOutput.Text = string.Format(TranslationServer.Translate("Latest textured model: {0}"), path);
		UpdateModelControls();
		LoadFinalOutputPreview(path);
	}

	private void LoadFinalOutputPreview(string? path)
	{
		if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
		{
			if (_previewedModelPath.Length != 0 || _previewModelRoot != null)
			{
				_previewedModelPath = string.Empty;
				ClearPreviewModel();
			}
			return;
		}

		if (string.Equals(path, _previewedModelPath, StringComparison.OrdinalIgnoreCase)
			&& _previewModelRoot != null
			&& GodotObject.IsInstanceValid(_previewModelRoot))
		{
			return;
		}

		_previewedModelPath = path;
		ClearPreviewModel();
		try
		{
			var document = new GltfDocument();
			var state = new GltfState();
			byte[] sourceBytes = File.ReadAllBytes(path);
			byte[] glbBytes = string.Equals(Path.GetExtension(path), ".rmesh", StringComparison.OrdinalIgnoreCase)
				? RmeshFile.GetGlbBytes(sourceBytes) ?? Array.Empty<byte>()
				: sourceBytes;
			if (glbBytes.Length == 0 || document.AppendFromBuffer(glbBytes, string.Empty, state) != Error.Ok)
			{
				GameLog.LogError($"[AiAssetWorkflowDialog] Failed to parse model: {path}");
				_previewedModelPath = string.Empty;
				return;
			}

			Node? generatedScene = document.GenerateScene(state);
			if (generatedScene is not Node3D modelRoot)
			{
				generatedScene?.QueueFree();
				GameLog.LogError($"[AiAssetWorkflowDialog] Model did not produce a 3D scene: {path}");
				_previewedModelPath = string.Empty;
				return;
			}

			_previewModelRoot = modelRoot;
			PreviewSceneRoot.AddChild(modelRoot);
			FrameCameraOnNode(modelRoot);
		}
		catch (Exception ex)
		{
			_previewedModelPath = string.Empty;
			GameLog.LogError($"[AiAssetWorkflowDialog] Failed to preview model '{path}': {ex.Message}");
		}
	}

	private void ClearPreviewModel()
	{
		if (PreviewSceneRoot == null) return;
		foreach (Node child in PreviewSceneRoot.GetChildren())
		{
			PreviewSceneRoot.RemoveChild(child);
			child.QueueFree();
		}
		_previewModelRoot = null;
	}

	private void UpdateQueueLabels(IReadOnlyList<WorkflowJobSnapshot> jobs)
	{
		WorkflowJobSnapshot? runningJob = jobs.FirstOrDefault(job => job.State == WorkflowJobState.Running);
		int queuedCount = jobs.Count(job => job.State == WorkflowJobState.Queued);
		if (runningJob == null && queuedCount == 0)
		{
			_lblQueueStatus.Text = TranslationServer.Translate("Queue: idle");
		}
		else if (runningJob == null)
		{
			_lblQueueStatus.Text = string.Format(TranslationServer.Translate("Queue: {0} waiting"), queuedCount);
		}
		else
		{
			string statusText = string.IsNullOrWhiteSpace(runningJob.StatusText) ? string.Empty : " — " + runningJob.StatusText;
			_lblQueueStatus.Text = string.Format(TranslationServer.Translate("Queue: running {0}{1} · waiting: {2}"), runningJob.Title, statusText, queuedCount);
		}

		if (_selectedWorkflowKind == AssetWorkflowKinds.Reference3D)
		{
			var lines = new List<string>();
			AddStageStatusLine(lines, jobs, AssetWorkflowService.PoseStage, TranslationServer.Translate("Pose"));
			AddStageStatusLine(lines, jobs, AssetWorkflowService.DelightStage, TranslationServer.Translate("Relight"));
			AddStageStatusLine(lines, jobs, AssetWorkflowService.MeshStage, TranslationServer.Translate("Mesh"));
			AddStageStatusLine(lines, jobs, AssetWorkflowService.TexturedMeshStage, TranslationServer.Translate("Texture"));
			AddStageStatusLine(lines, jobs, AssetWorkflowService.FinalizeStage, TranslationServer.Translate("Finalize"));
			_lblModelStatus.Text = string.Join("\n", lines);
			return;
		}
		if (AssetWorkflowDefinitions.TryGet(_selectedWorkflowKind, out AssetWorkflowDescriptor descriptor))
		{
			var lines = new List<string>();
			AddStageStatusLine(lines, jobs, descriptor.OutputStage, TranslationServer.Translate("Generate"));
			AddStageStatusLine(lines, jobs, descriptor.FinalizeStage, TranslationServer.Translate("Finalize"));
			_lblGenericStageStatus.Text = string.Join("\n", lines);
		}
	}

	private static void AddStageStatusLine(List<string> lines, IReadOnlyList<WorkflowJobSnapshot> jobs, string stage, string stageName)
	{
		WorkflowJobSnapshot? latest = jobs.LastOrDefault(job => string.Equals(job.Stage, stage, StringComparison.Ordinal));
		if (latest == null) return;

		string stateText = latest.State switch
		{
			WorkflowJobState.Queued => TranslationServer.Translate("queued"),
			WorkflowJobState.Running => TranslationServer.Translate("running"),
			WorkflowJobState.Succeeded => TranslationServer.Translate("done"),
			WorkflowJobState.Failed => TranslationServer.Translate("failed"),
			WorkflowJobState.Cancelled => TranslationServer.Translate("cancelled"),
			_ => string.Empty
		};

		string line = $"{stageName}: {stateText}";
		if (latest.State == WorkflowJobState.Failed && !string.IsNullOrWhiteSpace(latest.Error))
		{
			string errorText = latest.Error!.Length > 140 ? latest.Error[..140] + "..." : latest.Error;
			line += $" — {errorText}";
		}
		else if (latest.State == WorkflowJobState.Running && !string.IsNullOrWhiteSpace(latest.StatusText))
		{
			line += $" — {latest.StatusText}";
		}

		lines.Add(line);
	}

	private void UpdateModelControls()
	{
		bool hasReference = !string.IsNullOrEmpty(_selectedReferenceVersionId);
		_btnGenerate3DModel.Disabled = !hasReference;
		_btnRegenerate3DModel.Disabled = !hasReference;
		bool hasTexturedOutput = !string.IsNullOrWhiteSpace(_latestTexturedOutputPath) && File.Exists(_latestTexturedOutputPath);
		_btnFinalizeAsset.Disabled = !hasTexturedOutput;
		bool hasOutput = hasTexturedOutput || (!string.IsNullOrWhiteSpace(_selectedFinalizedOutputPath) && File.Exists(_selectedFinalizedOutputPath));
		_btnOpenOutputFolder.Disabled = !hasOutput;
	}

	private void UpdateGenericControls(AssetWorkflowDescriptor descriptor)
	{
		bool hasOutput = !string.IsNullOrWhiteSpace(_latestGenericOutputPath) && File.Exists(_latestGenericOutputPath);
		_btnGenericFinalize.Disabled = !hasOutput;
		_genericPreview.Visible = descriptor.IsImageWorkflow && hasOutput;
	}

	private static Texture2D? LoadTexture(string path)
	{
		if (!File.Exists(path)) return null;
		Image? image = Image.LoadFromFile(path);
		return image != null ? ImageTexture.CreateFromImage(image) : null;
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
