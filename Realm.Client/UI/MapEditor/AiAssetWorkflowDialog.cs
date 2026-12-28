using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Realm.Client.Core;
using Realm.Client.Services;
using Realm.Client.Utils;
using Realm.Shared;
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
	private const string NoStyleOption = "None";
	private const string RandomGenderOption = "Random";

	private readonly List<string> _workflowKinds = new();
	private readonly List<string> _styleOptionValues = new();
	private readonly List<string> _queueMapFilterValues = new();
	private string _selectedWorkflowKind = AssetWorkflowKinds.Reference3D;
	private string? _selectedQueueItemId;
	private string _selectedQueueMapFilter = string.Empty;
	private bool _updatingQueueMapFilter;
	private string _lastQueueListSignature = string.Empty;
	private string _lastQueueDetailSignature = string.Empty;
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
	private VBoxContainer _queuePanel = null!;
	private HBoxContainer _queueHeaderRow = null!;
	private OptionButton _optQueueMapFilter = null!;
	private Button _btnQueuePause = null!;
	private Label _lblQueueSummary = null!;
	private VBoxContainer _queueList = null!;
	private VBoxContainer _queueDetailVBox = null!;
	private Label _lblQueueDetailTitle = null!;
	private Label _lblQueueDetailProgress = null!;
	private VBoxContainer _queueDetailAssets = null!;
	private VBoxContainer _queueDetailSteps = null!;
	private Label _lblVramUsage = null!;
	private VBoxContainer _contentVBox = null!;
	private VBoxContainer _workflowPanel3D = null!;
	private VBoxContainer _workflowPanelGeneric = null!;
	private VBoxContainer _workflowPanelNoise = null!;
	private NoiseTexturePanel _noisePanel = null!;
	private OptionButton _optAssetKind = null!;
	private TabBar _inputModeTabs = null!;
	private VBoxContainer _promptInputPanel = null!;
	private VBoxContainer _sourceImagePanel = null!;
	private LineEdit _txtSubject = null!;
	private LineEdit _txtSourceImagePath = null!;
	private HBoxContainer _styleRow = null!;
	private OptionButton _optStyle = null!;
	private HBoxContainer _genderRow = null!;
	private OptionButton _optGender = null!;
	private VBoxContainer _teamColorContainer = null!;
	private HBoxContainer _colorPickerRow = null!;
	private ColorPickerButton _colorPicker = null!;
	private CheckBox _chkTeamColorMask = null!;
	private CheckBox _chkRiggedHumanoid = null!;
	private Label _lblPromptStatus = null!;
	private Button _btnAddToAssetLibrary = null!;

	private HFlowContainer _referenceGallery = null!;
	private TextureRect _selectedReferencePreview = null!;
	private Label _lblModelStatus = null!;
	private Label _lblFinalOutput = null!;
	private Button _btnOpenOutputFolder = null!;
	private VBoxContainer _finalOutputList = null!;
	private LineEdit _txtFinalizeAssetName = null!;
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

	private double _pollAccumulator;
	private string _lastDetectedSourceImagePath = string.Empty;
	private string? _pendingReferenceBaselineVersionId;
	private string _lastReferenceSignature = string.Empty;
	private string _lastFinalSignature = string.Empty;
	private string _lastFinalizeSignature = string.Empty;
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

	public override void CloseDialog()
	{
		ResetGenderSelection();
		base.CloseDialog();
	}

	public void OpenWithWorkflow(string workflowKind)
	{
		AssetWorkflowQueue.UnreadAlerts = false;
		ComfyUiRuntime.StartServerInBackground(GameLog.LogToConsole);
		bool isNoiseWorkflow = string.Equals(workflowKind, GenerateNoiseWorkflowKind, StringComparison.Ordinal);
		if (!isNoiseWorkflow && !AssetWorkflowDefinitions.TryGet(workflowKind, out _))
		{
			workflowKind = AssetWorkflowKinds.Reference3D;
		}
		_contextReferenceAssetPath = null;
		_contextOnAssetGenerated = null;
		ResetWorkflowInputDefaults();
		base.OpenDialog();
		if (!string.Equals(_selectedWorkflowKind, workflowKind, StringComparison.Ordinal))
		{
			SwitchWorkflow(workflowKind);
		}
		else if (isNoiseWorkflow)
		{
			ApplyWorkflowPanelVisibility(workflowKind);
			_noisePanel.PrepareForOpen();
			RefreshRuntimeState();
		}
		else
		{
			AssetWorkflowItem? latestItem = AssetWorkflowQueueStore.ListItems().LastOrDefault(item => string.Equals(item.WorkflowKind, workflowKind, StringComparison.Ordinal));
			_selectedQueueItemId = latestItem?.ItemId;
			ResetItemViewState();
			_selectedReferenceVersionId = latestItem?.Versions.LastOrDefault(version => version.Stage == AssetWorkflowService.ReferenceImageStage)?.VersionId;
			_lastReferenceSignature = string.Empty;
			_lastFinalSignature = string.Empty;
			_lastFinalizeSignature = string.Empty;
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
		SetContextStatus(TranslationServer.Translate("Analyzing reference asset..."));
		RunContextAnalysisAsync(_selectedWorkflowKind, _contextReferenceAssetPath);
	}

	private async void RunContextAnalysisAsync(string workflowKind, string referenceAssetPath)
	{
		string referenceFileName = Path.GetFileName(referenceAssetPath);
		string? imagePath = await PrepareReferenceImageForAnalysisAsync(referenceAssetPath);
		Callable.From(() => QueueContextReferenceAnalysis(workflowKind, referenceFileName, imagePath)).CallDeferred();
	}

	private static async Task<string?> PrepareReferenceImageForAnalysisAsync(string referenceAssetPath)
	{
		string extension = Path.GetExtension(referenceAssetPath).ToLowerInvariant();
		if (extension is ".png" or ".jpg" or ".jpeg" or ".webp" or ".bmp")
		{
			return referenceAssetPath;
		}
		if (extension is ".glb" or ".rmesh")
		{
			string outputPngPath = Path.Combine(Path.GetTempPath(), $"realm_ref_analysis_{Guid.NewGuid():N}.png");
			return await GlbThumbnailRenderer.RenderGlbToPngAsync(referenceAssetPath, outputPngPath);
		}
		if (extension == ".rtex")
		{
			string outputPngPath = Path.Combine(Path.GetTempPath(), $"realm_ref_analysis_{Guid.NewGuid():N}.png");
			Realm.Shared.Textures.TextureConversionResult conversionResult = Realm.Shared.Textures.TextureConverter.ConvertTextureFile(referenceAssetPath, outputPngPath);
			return conversionResult.Success && File.Exists(outputPngPath) ? outputPngPath : null;
		}
		return null;
	}

	private void QueueContextReferenceAnalysis(string workflowKind, string referenceFileName, string? imagePath)
	{
		if (!GodotObject.IsInstanceValid(this)) return;
		if (!string.Equals(_selectedWorkflowKind, workflowKind, StringComparison.Ordinal)) return;
		string analysisItemId = AssetWorkflowService.QueueReferenceAssetAnalysis(workflowKind, imagePath, referenceFileName, prompt =>
		{
			Callable.From(() => CompleteContextReferenceAnalysis(workflowKind, prompt)).CallDeferred();
		});
		if (string.IsNullOrEmpty(analysisItemId))
		{
			SetContextStatus(TranslationServer.Translate("Could not analyze the reference asset."));
		}
	}

	private void CompleteContextReferenceAnalysis(string workflowKind, string? prompt)
	{
		if (!GodotObject.IsInstanceValid(this)) return;
		if (!string.Equals(_selectedWorkflowKind, workflowKind, StringComparison.Ordinal)) return;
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

		BuildQueuePanel();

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

		_lblVramUsage = AddLabel(BodyContainer, string.Empty, 11, UIStyle.ColorGoldDull);
		_lblVramUsage.Name = "LblVramUsage_Label";
		_lblVramUsage.AutowrapMode = TextServer.AutowrapMode.WordSmart;
		_lblVramUsage.CustomMinimumSize = new Vector2(900, 0);
		_lblVramUsage.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		_lblVramUsage.Visible = false;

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

		AddSectionHeader(_workflowPanel3D, TranslationServer.Translate("STEP 1: REFERENCE IMAGE"));

		var assetTypeRow = new HBoxContainer();
		assetTypeRow.Name = "ReferenceInputsRow_HBoxContainer";
		assetTypeRow.AddThemeConstantOverride("separation", 8);
		_workflowPanel3D.AddChild(assetTypeRow);

		AddLabel(assetTypeRow, TranslationServer.Translate("Asset Type:"), 11, UIStyle.ColorGoldDull);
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
		assetTypeRow.AddChild(_optAssetKind);

		_inputModeTabs = new TabBar();
		_inputModeTabs.Name = "InputModeTabs_TabBar";
		_inputModeTabs.FocusMode = FocusModeEnum.None;
		_inputModeTabs.AddTab(TranslationServer.Translate("Prompt"));
		_inputModeTabs.AddTab(TranslationServer.Translate("Source image"));
		_inputModeTabs.CurrentTab = 0;
		_inputModeTabs.TabChanged += OnInputModeTabChanged;
		_workflowPanel3D.AddChild(_inputModeTabs);

		_promptInputPanel = new VBoxContainer();
		_promptInputPanel.Name = "PromptInputPanel_VBoxContainer";
		_promptInputPanel.AddThemeConstantOverride("separation", 4);
		_promptInputPanel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		_workflowPanel3D.AddChild(_promptInputPanel);

		var subjectRow = new HBoxContainer();
		subjectRow.Name = "SubjectRow_HBoxContainer";
		subjectRow.AddThemeConstantOverride("separation", 8);
		_promptInputPanel.AddChild(subjectRow);

		AddLabel(subjectRow, TranslationServer.Translate("Subject:"), 11, UIStyle.ColorGoldDull);
		_txtSubject = new LineEdit();
		_txtSubject.Name = "TxtSubject_LineEdit";
		_txtSubject.PlaceholderText = TranslationServer.Translate("e.g. round wooden shield, armored dwarf warrior");
		_txtSubject.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		_txtSubject.AddThemeFontSizeOverride("font_size", 11);
		subjectRow.AddChild(_txtSubject);

		_sourceImagePanel = new VBoxContainer();
		_sourceImagePanel.Name = "SourceImagePanel_VBoxContainer";
		_sourceImagePanel.AddThemeConstantOverride("separation", 4);
		_sourceImagePanel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		_sourceImagePanel.Visible = false;
		_workflowPanel3D.AddChild(_sourceImagePanel);

		var sourceImageRow = new HBoxContainer();
		sourceImageRow.Name = "SourceImageRow_HBoxContainer";
		sourceImageRow.AddThemeConstantOverride("separation", 8);
		_sourceImagePanel.AddChild(sourceImageRow);

		AddLabel(sourceImageRow, TranslationServer.Translate("Source Image:"), 11, UIStyle.ColorGoldDull);
		_txtSourceImagePath = new LineEdit();
		_txtSourceImagePath.Name = "TxtSourceImagePath_LineEdit";
		_txtSourceImagePath.PlaceholderText = TranslationServer.Translate("Select a .png, .webp, .jpg, .bmp, .tga or .rtex image...");
		_txtSourceImagePath.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		_txtSourceImagePath.AddThemeFontSizeOverride("font_size", 11);
		_txtSourceImagePath.TextChanged += OnSourceImagePathChanged;
		_txtSourceImagePath.TextSubmitted += OnSourceImagePathSubmitted;
		sourceImageRow.AddChild(_txtSourceImagePath);

		Button btnBrowseSourceImage = AddButton(sourceImageRow, UnicodeIcons.FOLDER_OPEN + " " + TranslationServer.Translate("Browse..."), OnBrowseSourceImagePressed, "Select a source image", 11, new Vector2(90, 24));
		btnBrowseSourceImage.Name = "BtnBrowseSourceImage_Button";

		AddDescription(_sourceImagePanel, TranslationServer.Translate("Generate the 3D asset from a source image instead of a text prompt."));

		BuildReferenceOptionRows();

		_teamColorContainer = new VBoxContainer();
		_teamColorContainer.Name = "TeamColorContainer_VBoxContainer";
		_teamColorContainer.AddThemeConstantOverride("separation", 4);
		_workflowPanel3D.AddChild(_teamColorContainer);

		_chkTeamColorMask = new CheckBox();
		_chkTeamColorMask.Name = "ChkTeamColorMask_CheckBox";
		_chkTeamColorMask.Text = TranslationServer.Translate("Team Color Mask");
		_chkTeamColorMask.ButtonPressed = true;
		_chkTeamColorMask.AddThemeFontSizeOverride("font_size", 10);
		_chkTeamColorMask.FocusMode = FocusModeEnum.None;
		_chkTeamColorMask.Toggled += OnTeamColorMaskToggled;
		_teamColorContainer.AddChild(_chkTeamColorMask);

		_colorPickerRow = new HBoxContainer();
		_colorPickerRow.Name = "MaskColorRow_HBoxContainer";
		_colorPickerRow.AddThemeConstantOverride("separation", 8);
		_teamColorContainer.AddChild(_colorPickerRow);

		AddLabel(_colorPickerRow, TranslationServer.Translate("Mask Color:"), 11, UIStyle.ColorGoldDull);
		_colorPicker = new ColorPickerButton();
		_colorPicker.Name = "MaskColorPicker_ColorPickerButton";
		_colorPicker.CustomMinimumSize = new Vector2(40, 24);
		_colorPicker.EditAlpha = false;
		_colorPicker.Color = new Color(1.0f, 0.0f, 1.0f);
		_colorPicker.FocusMode = FocusModeEnum.None;
		_colorPickerRow.AddChild(_colorPicker);

		var lblDefaultMaskColor = new Label();
		lblDefaultMaskColor.Name = "LblDefaultMaskColor_Label";
		lblDefaultMaskColor.Text = TranslationServer.Translate("(Default: Hot Pink #FF00FF)");
		lblDefaultMaskColor.AddThemeColorOverride("font_color", UIStyle.ColorGoldDull);
		lblDefaultMaskColor.AddThemeFontSizeOverride("font_size", 10);
		_colorPickerRow.AddChild(lblDefaultMaskColor);

		_chkRiggedHumanoid = new CheckBox();
		_chkRiggedHumanoid.Name = "ChkRiggedHumanoid_CheckBox";
		_chkRiggedHumanoid.Text = TranslationServer.Translate("Rigged Humanoid");
		_chkRiggedHumanoid.ButtonPressed = true;
		_chkRiggedHumanoid.AddThemeFontSizeOverride("font_size", 10);
		_chkRiggedHumanoid.FocusMode = FocusModeEnum.None;
		_workflowPanel3D.AddChild(_chkRiggedHumanoid);

		var finalizeNameRow = new HBoxContainer();
		finalizeNameRow.Name = "AssetNameRow_HBoxContainer";
		finalizeNameRow.AddThemeConstantOverride("separation", 8);
		_workflowPanel3D.AddChild(finalizeNameRow);

		AddLabel(finalizeNameRow, TranslationServer.Translate("Asset Name:"), 11, UIStyle.ColorGoldDull);
		_txtFinalizeAssetName = new LineEdit();
		_txtFinalizeAssetName.Name = "TxtFinalizeAssetName_LineEdit";
		_txtFinalizeAssetName.PlaceholderText = TranslationServer.Translate("e.g. orc_warrior");
		_txtFinalizeAssetName.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		_txtFinalizeAssetName.AddThemeFontSizeOverride("font_size", 11);
		finalizeNameRow.AddChild(_txtFinalizeAssetName);

		var promptActionsRow = new HBoxContainer();
		promptActionsRow.Name = "PromptActionsRow_HBoxContainer";
		promptActionsRow.AddThemeConstantOverride("separation", 8);
		_workflowPanel3D.AddChild(promptActionsRow);

		_btnAddToAssetLibrary = AddButton(promptActionsRow, TranslationServer.Translate("Add to Asset Library"), OnAddToAssetLibraryPressed, "Generate the reference image, build the 3D model, rig it when requested, and add the result to the asset library", 11, new Vector2(200, 28));
		_btnAddToAssetLibrary.Name = "BtnAddToAssetLibrary_Button";

		_lblPromptStatus = AddLabel(promptActionsRow, string.Empty, 10, UIStyle.ColorCyanGlowDim);
		_lblPromptStatus.Name = "LblPromptStatus_Label";
		_lblPromptStatus.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		_lblPromptStatus.AutowrapMode = TextServer.AutowrapMode.WordSmart;
		_lblPromptStatus.CustomMinimumSize = new Vector2(200, 0);

		AddSectionHeader(_workflowPanel3D, TranslationServer.Translate("REFERENCE IMAGE RESULTS"));
		AddDescription(_workflowPanel3D, TranslationServer.Translate("Generated reference images."));

		_referenceGallery = new HFlowContainer();
		_referenceGallery.Name = "ReferenceGallery_HFlowContainer";
		_referenceGallery.CustomMinimumSize = new Vector2(0, 150);
		_referenceGallery.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		_referenceGallery.AddThemeConstantOverride("h_separation", 8);
		_referenceGallery.AddThemeConstantOverride("v_separation", 8);
		_workflowPanel3D.AddChild(_referenceGallery);

		AddSectionHeader(_workflowPanel3D, TranslationServer.Translate("3D MODEL"));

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

		AddSectionHeader(_workflowPanel3D, TranslationServer.Translate("FINALIZED ASSETS"));
		AddDescription(_workflowPanel3D, TranslationServer.Translate("Assets added to the open map workspace from this session."));

		_lblFinalizeStatus = AddLabel(_workflowPanel3D, string.Empty, 10, UIStyle.ColorCyanGlowDim);
		_lblFinalizeStatus.Name = "LblFinalizeStatus_Label";
		_lblFinalizeStatus.AutowrapMode = TextServer.AutowrapMode.WordSmart;
		_lblFinalizeStatus.CustomMinimumSize = new Vector2(500, 0);
		_lblFinalizeStatus.SizeFlagsHorizontal = SizeFlags.ExpandFill;

		_finalizedOutputList = new VBoxContainer();
		_finalizedOutputList.Name = "FinalizedOutputList_VBoxContainer";
		_finalizedOutputList.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		_finalizedOutputList.AddThemeConstantOverride("separation", 4);
		_workflowPanel3D.AddChild(_finalizedOutputList);

		BuildGenericWorkflowPanel();
		BuildNoiseWorkflowPanel();
		ApplyWorkflowPanelVisibility(AssetWorkflowKinds.Reference3D);
		ApplyAssetKindOptions(SelectedAssetKind, resetRiggedHumanoid: true);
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

	private void BuildQueuePanel()
	{
		_queuePanel = new VBoxContainer();
		_queuePanel.Name = "QueuePanel_VBoxContainer";
		_queuePanel.AddThemeConstantOverride("separation", 4);
		_queuePanel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		BodyContainer.AddChild(_queuePanel);

		_queueHeaderRow = new HBoxContainer();
		_queueHeaderRow.Name = "QueueHeaderRow_HBoxContainer";
		_queueHeaderRow.AddThemeConstantOverride("separation", 8);
		_queuePanel.AddChild(_queueHeaderRow);

		AddLabel(_queueHeaderRow, TranslationServer.Translate("Queue:"), 11, UIStyle.ColorGoldDull);

		_optQueueMapFilter = new OptionButton();
		_optQueueMapFilter.Name = "OptQueueMapFilter_OptionButton";
		_optQueueMapFilter.CustomMinimumSize = new Vector2(180, 26);
		_optQueueMapFilter.AddThemeFontSizeOverride("font_size", 10);
		_optQueueMapFilter.FocusMode = FocusModeEnum.None;
		_optQueueMapFilter.ItemSelected += OnQueueMapFilterSelected;
		_queueHeaderRow.AddChild(_optQueueMapFilter);

		_btnQueuePause = AddButton(_queueHeaderRow, TranslationServer.Translate("Pause"), OnQueuePausePressed, TranslationServer.Translate("Pause or resume the workflow queue"), 10, new Vector2(80, 26));
		_btnQueuePause.Name = "BtnQueuePause_Button";

		_lblQueueSummary = AddLabel(_queueHeaderRow, string.Empty, 10, UIStyle.ColorCyanGlowDim);
		_lblQueueSummary.Name = "LblQueueSummary_Label";
		_lblQueueSummary.SizeFlagsHorizontal = SizeFlags.ExpandFill;

		var queueScroll = new ScrollContainer();
		queueScroll.Name = "QueueScroll_ScrollContainer";
		queueScroll.CustomMinimumSize = new Vector2(0, 110);
		queueScroll.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		queueScroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
		_queuePanel.AddChild(queueScroll);

		_queueList = new VBoxContainer();
		_queueList.Name = "QueueList_VBoxContainer";
		_queueList.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		_queueList.AddThemeConstantOverride("separation", 2);
		queueScroll.AddChild(_queueList);

		_queueDetailVBox = new VBoxContainer();
		_queueDetailVBox.Name = "QueueDetailVBox_VBoxContainer";
		_queueDetailVBox.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		_queueDetailVBox.AddThemeConstantOverride("separation", 3);
		_queueDetailVBox.Visible = false;
		_queuePanel.AddChild(_queueDetailVBox);

		_lblQueueDetailTitle = AddLabel(_queueDetailVBox, string.Empty, 11, UIStyle.ColorGoldDull);
		_lblQueueDetailTitle.Name = "LblQueueDetailTitle_Label";
		_lblQueueDetailTitle.AutowrapMode = TextServer.AutowrapMode.WordSmart;
		_lblQueueDetailTitle.CustomMinimumSize = new Vector2(900, 0);
		_lblQueueDetailTitle.SizeFlagsHorizontal = SizeFlags.ExpandFill;

		_lblQueueDetailProgress = AddLabel(_queueDetailVBox, string.Empty, 10, UIStyle.ColorCyanGlowDim);
		_lblQueueDetailProgress.Name = "LblQueueDetailProgress_Label";
		_lblQueueDetailProgress.AutowrapMode = TextServer.AutowrapMode.WordSmart;
		_lblQueueDetailProgress.CustomMinimumSize = new Vector2(900, 0);
		_lblQueueDetailProgress.SizeFlagsHorizontal = SizeFlags.ExpandFill;

		AddSectionHeader(_queueDetailVBox, TranslationServer.Translate("ASSETS GENERATED SO FAR"));
		_queueDetailAssets = new VBoxContainer();
		_queueDetailAssets.Name = "QueueDetailAssets_VBoxContainer";
		_queueDetailAssets.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		_queueDetailAssets.AddThemeConstantOverride("separation", 2);
		_queueDetailVBox.AddChild(_queueDetailAssets);

		AddSectionHeader(_queueDetailVBox, TranslationServer.Translate("UNFINISHED STEPS REMAINING"));
		_queueDetailSteps = new VBoxContainer();
		_queueDetailSteps.Name = "QueueDetailSteps_VBoxContainer";
		_queueDetailSteps.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		_queueDetailSteps.AddThemeConstantOverride("separation", 2);
		_queueDetailVBox.AddChild(_queueDetailSteps);
	}

	private void ApplyWorkflowPanelVisibility(string workflowKind)
	{
		bool isNoise = string.Equals(workflowKind, GenerateNoiseWorkflowKind, StringComparison.Ordinal);
		bool is3D = string.Equals(workflowKind, AssetWorkflowKinds.Reference3D, StringComparison.Ordinal);
		_workflowPanelNoise.Visible = isNoise;
		_workflowPanel3D.Visible = !isNoise && is3D;
		_workflowPanelGeneric.Visible = !isNoise && !is3D;
		_queuePanel.Visible = true;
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

		_btnGenericFinalize = AddButton(finalizeActionsRow, TranslationServer.Translate("Add to Asset Library"), OnGenericFinalizePressed, "Convert to the canonical Realm format and import into the open map workspace", 11, new Vector2(240, 28));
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

	private void SwitchWorkflow(string workflowKind, bool preserveQueueSelection = false)
	{
		bool isNoise = string.Equals(workflowKind, GenerateNoiseWorkflowKind, StringComparison.Ordinal);
		if (!isNoise && !AssetWorkflowDefinitions.TryGet(workflowKind, out _)) return;
		_selectedWorkflowKind = workflowKind;
		int workflowIndex = _workflowKinds.IndexOf(workflowKind);
		if (workflowIndex >= 0 && _optWorkflow.Selected != workflowIndex) _optWorkflow.Selected = workflowIndex;
		ApplyWorkflowPanelVisibility(workflowKind);
		if (!preserveQueueSelection)
		{
			_selectedQueueItemId = isNoise
				? null
				: AssetWorkflowQueueStore.ListItems().LastOrDefault(item => string.Equals(item.WorkflowKind, workflowKind, StringComparison.Ordinal))?.ItemId;
		}
		ResetItemViewState();
		if (!isNoise && _selectedQueueItemId != null)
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
		RefreshRuntimeState();
	}

	private void BuildReferenceOptionRows()
	{
		PromptOptionGroup styleGroup = ReferencePromptBuilder.Groups.First(group => group.Key == "style");
		_styleRow = new HBoxContainer();
		_styleRow.Name = "StyleRow_HBoxContainer";
		_styleRow.AddThemeConstantOverride("separation", 8);
		_workflowPanel3D.AddChild(_styleRow);

		AddLabel(_styleRow, TranslationServer.Translate("Style Options"), 11, UIStyle.ColorGoldDull);
		_optStyle = new OptionButton();
		_optStyle.Name = "OptStyle_OptionButton";
		_optStyle.CustomMinimumSize = new Vector2(220, 26);
		_optStyle.AddThemeFontSizeOverride("font_size", 11);
		_optStyle.FocusMode = FocusModeEnum.None;
		_styleOptionValues.Clear();
		foreach (PromptOption option in styleGroup.Options)
		{
			_styleOptionValues.Add(option.Value);
			_optStyle.AddItem(TranslateOptionValue(option.Value), _styleOptionValues.Count - 1);
		}
		_optStyle.Selected = ResolveInitialStyleIndex();
		_optStyle.ItemSelected += OnStyleSelected;
		_styleRow.AddChild(_optStyle);

		_genderRow = new HBoxContainer();
		_genderRow.Name = "GenderRow_HBoxContainer";
		_genderRow.AddThemeConstantOverride("separation", 8);
		_workflowPanel3D.AddChild(_genderRow);

		AddLabel(_genderRow, TranslationServer.Translate("Gender"), 11, UIStyle.ColorGoldDull);
		_optGender = new OptionButton();
		_optGender.Name = "OptGender_OptionButton";
		_optGender.CustomMinimumSize = new Vector2(160, 26);
		_optGender.AddThemeFontSizeOverride("font_size", 11);
		_optGender.FocusMode = FocusModeEnum.None;
		_optGender.AddItem(TranslationServer.Translate("Male").ToString(), 0);
		_optGender.AddItem(TranslationServer.Translate("Female").ToString(), 1);
		_optGender.AddItem(TranslationServer.Translate("Random").ToString(), 2);
		_optGender.Selected = 2;
		_genderRow.AddChild(_optGender);
	}

	private int ResolveInitialStyleIndex()
	{
		string selectedValue = NoStyleOption;
		if (GameSettings.ReferenceStyleSelections.Count == 1)
		{
			string savedValue = GameSettings.ReferenceStyleSelections[0];
			string? matchingValue = _styleOptionValues.FirstOrDefault(value => string.Equals(value, savedValue, StringComparison.OrdinalIgnoreCase));
			if (!string.IsNullOrEmpty(matchingValue)) selectedValue = matchingValue;
		}
		int selectedIndex = _styleOptionValues.FindIndex(value => string.Equals(value, selectedValue, StringComparison.Ordinal));
		return selectedIndex >= 0 ? selectedIndex : 0;
	}

	private void OnStyleSelected(long index)
	{
		if (index < 0 || index >= _styleOptionValues.Count) return;
		string selectedValue = _styleOptionValues[(int)index];
		GameSettings.ReferenceStyleSelections = string.Equals(selectedValue, NoStyleOption, StringComparison.Ordinal)
			? new List<string>()
			: new List<string> { selectedValue };
		GameSettings.Save();
	}

	private void ResetGenderSelection()
	{
		if (_optGender != null) _optGender.Selected = 2;
	}

	private void ResetWorkflowInputDefaults()
	{
		ResetGenderSelection();
		_lastDetectedSourceImagePath = string.Empty;
		if (_colorPicker != null) _colorPicker.Color = new Color(1.0f, 0.0f, 1.0f);
		ApplyAssetKindOptions(SelectedAssetKind, resetRiggedHumanoid: true);
	}

	private void OnInputModeTabChanged(long tab)
	{
		bool isSourceImageMode = tab == 1;
		if (_promptInputPanel != null) _promptInputPanel.Visible = !isSourceImageMode;
		if (_sourceImagePanel != null) _sourceImagePanel.Visible = isSourceImageMode;
		if (isSourceImageMode && _txtSourceImagePath != null)
		{
			string sourcePath = _txtSourceImagePath.Text.Trim();
			if (sourcePath.Length > 0 && File.Exists(sourcePath)) AutoDetectMaskColorFromSourceImage(sourcePath);
		}
	}

	private void OnSourceImagePathChanged(string newText)
	{
		if (string.IsNullOrWhiteSpace(newText)) return;
		string trimmedPath = newText.Trim();
		if (!File.Exists(trimmedPath)) return;
		AutoDetectMaskColorFromSourceImage(trimmedPath);
	}

	private void OnSourceImagePathSubmitted(string newText)
	{
		OnSourceImagePathChanged(newText);
	}

	private void OnBrowseSourceImagePressed()
	{
		Error dialogError = DisplayServer.FileDialogShow(
			TranslationServer.Translate("Select Source Image"),
			PathUtils.GetProjectRoot(),
			"",
			false,
			DisplayServer.FileDialogMode.OpenFile,
			new[] { "*.png,*.webp,*.jpg,*.jpeg,*.bmp,*.tga,*.rtex ; Image Files (*.png, *.webp, *.jpg, *.jpeg, *.bmp, *.tga, *.rtex)" },
			Callable.From((bool status, string[] selectedPaths, int selectedFilterIndex) =>
			{
				if (status && selectedPaths.Length > 0)
				{
					string selectedPath = selectedPaths[0];
					_txtSourceImagePath.Text = selectedPath;
					AutoDetectMaskColorFromSourceImage(selectedPath);
				}
			})
		);

		if (dialogError != Error.Ok)
		{
			Hud?.ShowFeedback(TranslationServer.Translate("Failed to show file dialog"));
		}
	}

	private void AutoDetectMaskColorFromSourceImage(string sourcePath)
	{
		if (string.Equals(_lastDetectedSourceImagePath, sourcePath, StringComparison.OrdinalIgnoreCase)) return;
		_lastDetectedSourceImagePath = sourcePath;
		string? detectedKey = GlbChromaKeyDetector.AutoDetectChromaKeyFromImage(sourcePath);
		if (string.IsNullOrEmpty(detectedKey)) return;
		if (_colorPicker != null) _colorPicker.Color = Color.FromHtml(detectedKey);
		if (_teamColorContainer != null && _teamColorContainer.Visible && _chkTeamColorMask != null && !_chkTeamColorMask.ButtonPressed)
		{
			_chkTeamColorMask.ButtonPressed = true;
		}
		if (_lblPromptStatus != null)
		{
			_lblPromptStatus.Text = string.Format(TranslationServer.Translate("Detected mask color: {0}"), detectedKey);
		}
	}

	private void OnTeamColorMaskToggled(bool pressed)
	{
		if (_colorPickerRow != null) _colorPickerRow.Visible = pressed;
	}

	private static string TranslateOptionValue(string value)
	{
		return value switch
		{
			"None" => TranslationServer.Translate("None"),
			"Sci-Fi" => TranslationServer.Translate("Sci-Fi"),
			"Medieval_Fantasy" => TranslationServer.Translate("Medieval_Fantasy"),
			"Anime" => TranslationServer.Translate("Anime"),
			"Gothic" => TranslationServer.Translate("Gothic"),
			"Male" => TranslationServer.Translate("Male"),
			"Female" => TranslationServer.Translate("Female"),
			"Random" => TranslationServer.Translate("Random"),
			_ => value
		};
	}

	private void ResetItemViewState()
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
		_lastGenericOutputSignature = string.Empty;
		_lastGenericFinalizeSignature = string.Empty;
		_pendingReferenceBaselineVersionId = null;
		if (_genericPreview != null) _genericPreview.Texture = null;
		if (_btnGenericFinalize != null) _btnGenericFinalize.Disabled = true;
		_lblPromptStatus.Text = string.Empty;
		_lblModelStatus.Text = string.Empty;
		_lblFinalOutput.Text = string.Empty;
		_lblFinalizeStatus.Text = string.Empty;
		_lblGenericPromptStatus.Text = string.Empty;
		_lblGenericStageStatus.Text = string.Empty;
		_lblGenericFinalizeStatus.Text = string.Empty;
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
		ApplyAssetKindOptions(SelectedAssetKind, resetRiggedHumanoid: true);
	}

	private void ApplyAssetKindOptions(ReferenceAssetKind assetKind, bool resetRiggedHumanoid)
	{
		bool isCharacter = assetKind == ReferenceAssetKind.Character;
		bool usesStyle = assetKind is ReferenceAssetKind.Character or ReferenceAssetKind.Building;
		bool usesTeamColorMask = assetKind is ReferenceAssetKind.Character or ReferenceAssetKind.Building;
		if (_styleRow != null) _styleRow.Visible = usesStyle;
		if (_genderRow != null) _genderRow.Visible = isCharacter;
		if (_teamColorContainer != null) _teamColorContainer.Visible = usesTeamColorMask;
		if (_chkTeamColorMask != null) _chkTeamColorMask.ButtonPressed = usesTeamColorMask;
		if (_colorPickerRow != null) _colorPickerRow.Visible = usesTeamColorMask && _chkTeamColorMask != null && _chkTeamColorMask.ButtonPressed;
		if (_chkRiggedHumanoid != null)
		{
			_chkRiggedHumanoid.Visible = isCharacter;
			if (resetRiggedHumanoid) _chkRiggedHumanoid.ButtonPressed = isCharacter;
		}
	}

	private Dictionary<string, IReadOnlyList<string>> CollectSelectedOptionValues()
	{
		var selections = new Dictionary<string, IReadOnlyList<string>>();
		bool usesStyle = SelectedAssetKind is ReferenceAssetKind.Character or ReferenceAssetKind.Building;
		if (usesStyle && _optStyle != null && _optStyle.Selected >= 0 && _optStyle.Selected < _styleOptionValues.Count)
		{
			string styleValue = _styleOptionValues[_optStyle.Selected];
			if (!string.Equals(styleValue, NoStyleOption, StringComparison.Ordinal))
			{
				selections["style"] = [styleValue];
			}
		}
		if (SelectedAssetKind == ReferenceAssetKind.Character && _optGender != null)
		{
			string genderValue = _optGender.Selected switch
			{
				0 => "Male",
				1 => "Female",
				_ => RandomGenderOption
			};
			if (!string.Equals(genderValue, RandomGenderOption, StringComparison.Ordinal))
			{
				selections["gender"] = [genderValue];
			}
		}
		return selections;
	}

	private string GetSelectedMaskColorHex()
	{
		string htmlColor = _colorPicker != null ? _colorPicker.Color.ToHtml(false) : "ff00ff";
		return "#" + htmlColor.ToUpperInvariant();
	}

	private IReadOnlyList<string> BuildExpandedPrompts(string maskColor)
	{
		return ReferencePromptBuilder.Expand(SelectedAssetKind, _txtSubject.Text, CollectSelectedOptionValues(), randomizeOrder: false, teamColorMask: _chkTeamColorMask.ButtonPressed, teamColorHex: maskColor);
	}

	private void UpdateVramUsageLabel()
	{
		int? maxVramMegabytes = GpuMemoryDetector.GetTotalVramMegabytes();
		GpuMemoryUsage? memoryUsage = GpuMemoryDetector.GetCurrentMemoryUsage();
		if (!maxVramMegabytes.HasValue || maxVramMegabytes.Value <= 0 || !memoryUsage.HasValue)
		{
			_lblVramUsage.Visible = false;
			_lblVramUsage.Text = string.Empty;
			return;
		}

		int currentMegabytes = memoryUsage.Value.TotalMegabytes;
		int maxMegabytes = maxVramMegabytes.Value;
		Color labelColor = (long)currentMegabytes * 2 >= (long)maxMegabytes * 3
			? new Color(1.0f, 0.25f, 0.22f, 1.0f)
			: (long)currentMegabytes * 4 >= (long)maxMegabytes * 5
				? new Color(1.0f, 0.58f, 0.15f, 1.0f)
				: UIStyle.ColorGoldDull;
		_lblVramUsage.AddThemeColorOverride("font_color", labelColor);
		_lblVramUsage.Text = string.Format(TranslationServer.Translate("VRAM {0} / {1} MB"), currentMegabytes, maxMegabytes);
		WorkflowVramReport report = AssetWorkflowVramRequirements.GetReport(_selectedWorkflowKind);
		_lblVramUsage.TooltipText = string.Join("\n", report.Models.Select(model => $"{model.DisplayName}: {model.RecommendedVramMegabytes} MB"));
		_lblVramUsage.Visible = true;
	}

	private void OnAddToAssetLibraryPressed()
	{
		string workspacePath = MapWorkspaceService.GetActiveWorkspacePath();
		if (string.IsNullOrWhiteSpace(workspacePath))
		{
			_lblPromptStatus.Text = TranslationServer.Translate("No map workspace is open.");
			return;
		}

		ReferenceAssetKind assetKind = SelectedAssetKind;
		bool isCharacter = assetKind == ReferenceAssetKind.Character;
		bool usesTeamColorMask = assetKind is ReferenceAssetKind.Character or ReferenceAssetKind.Building;
		bool sourceImageMode = _inputModeTabs.CurrentTab == 1;
		string sourcePath = string.Empty;
		if (sourceImageMode)
		{
			sourcePath = _txtSourceImagePath.Text.Trim();
			if (sourcePath.Length == 0 || !File.Exists(sourcePath))
			{
				_lblPromptStatus.Text = TranslationServer.Translate("Select a source image first.");
				return;
			}
			AutoDetectMaskColorFromSourceImage(sourcePath);
		}
		bool riggedHumanoid = isCharacter && _chkRiggedHumanoid.ButtonPressed;
		bool applyPlayerColor = usesTeamColorMask && _chkTeamColorMask.ButtonPressed;
		string maskColor = GetSelectedMaskColorHex();
		string requestedName = _txtFinalizeAssetName.Text.Trim();
		if (requestedName.Length == 0)
		{
			requestedName = sourceImageMode
				? Path.GetFileNameWithoutExtension(_txtSourceImagePath.Text.Trim())
				: _txtSubject.Text.Trim();
		}
		string cleanName = AssetFinalizeService.NormalizeAssetName(requestedName, Guid.NewGuid().ToString("N"));
		if (cleanName.Length == 0)
		{
			_lblPromptStatus.Text = TranslationServer.Translate("Enter an asset name.");
			return;
		}
		_txtFinalizeAssetName.Text = cleanName;

		string fallbackPrompt = string.Empty;
		if (!sourceImageMode)
		{
			fallbackPrompt = BuildExpandedPrompts(maskColor)
				.Select(prompt => prompt.Trim())
				.FirstOrDefault(prompt => prompt.Length > 0) ?? string.Empty;
			if (fallbackPrompt.Length == 0)
			{
				_lblPromptStatus.Text = TranslationServer.Translate("No prompts to generate.");
				return;
			}
		}

		Action<string>? onImported = _contextOnAssetGenerated == null
			? null
			: fileName => Callable.From(() => _contextOnAssetGenerated(fileName)).CallDeferred();
		string mapName = AssetWorkflowService.ResolveMapName(workspacePath);
		string itemId = AssetWorkflowService.QueueReference3DWorkflow(
			workspacePath,
			mapName,
			assetKind,
			sourceImageMode ? sourcePath : null,
			fallbackPrompt,
			riggedHumanoid,
			applyPlayerColor,
			maskColor,
			cleanName,
			onImported,
			ReferenceImageSize,
			ReferenceImageSize,
			WorkflowJobPriority.Foreground);
		if (string.IsNullOrEmpty(itemId))
		{
			_lblPromptStatus.Text = TranslationServer.Translate("Could not queue the workflow.");
			return;
		}
		_selectedQueueItemId = itemId;
		ResetItemViewState();
		_pendingReferenceBaselineVersionId = string.Empty;
		_lastQueueListSignature = string.Empty;
		_lastQueueDetailSignature = string.Empty;
		_lblPromptStatus.Text = TranslationServer.Translate("Queued workflow.");
		RefreshRuntimeState();
	}

	private void OnReferenceSelected(string versionId)
	{
		_selectedReferenceVersionId = versionId;
		_pendingReferenceBaselineVersionId = null;
		AssetWorkflowItem? selectedItem = _selectedQueueItemId != null ? AssetWorkflowQueueStore.GetItem(_selectedQueueItemId) : null;
		WorkflowVersion? referenceVersion = selectedItem?.Versions.FirstOrDefault(version => string.Equals(version.VersionId, versionId, StringComparison.Ordinal));
		if (referenceVersion != null
			&& referenceVersion.Metadata.TryGetValue("AssetKind", out string? storedKind)
			&& Enum.TryParse(storedKind, true, out ReferenceAssetKind assetKind))
		{
			ReferenceAssetKind previousAssetKind = SelectedAssetKind;
			_optAssetKind.Selected = assetKind switch
			{
				ReferenceAssetKind.Character => 1,
				ReferenceAssetKind.Building => 2,
				ReferenceAssetKind.Weapon => 3,
				ReferenceAssetKind.Projectile => 4,
				_ => 0
			};
			ApplyAssetKindOptions(assetKind, resetRiggedHumanoid: previousAssetKind != assetKind);
		}
		_lastReferenceSignature = string.Empty;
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
		UpdateVramUsageLabel();
		IReadOnlyList<AssetWorkflowItem> allItems = AssetWorkflowQueueStore.ListItems();
		AssetWorkflowItem? selectedItem = _selectedQueueItemId != null
			? allItems.FirstOrDefault(item => string.Equals(item.ItemId, _selectedQueueItemId, StringComparison.Ordinal))
			: null;
		if (_selectedQueueItemId != null && selectedItem == null)
		{
			_selectedQueueItemId = null;
			ResetItemViewState();
		}
		RefreshQueuePanel(allItems, selectedItem);
		if (string.Equals(_selectedWorkflowKind, GenerateNoiseWorkflowKind, StringComparison.Ordinal)) return;
		AssetWorkflowItem? viewItem = selectedItem != null && string.Equals(selectedItem.WorkflowKind, _selectedWorkflowKind, StringComparison.Ordinal)
			? selectedItem
			: null;
		if (!string.Equals(_selectedWorkflowKind, AssetWorkflowKinds.Reference3D, StringComparison.Ordinal))
		{
			RefreshGenericRuntimeState(viewItem);
			UpdateItemStageStatus(viewItem);
			UpdateModelControls();
			return;
		}

		List<WorkflowVersion> referenceVersions = viewItem?.Versions.Where(version => version.Stage == AssetWorkflowService.ReferenceImageStage).ToList() ?? new List<WorkflowVersion>();
		WorkflowVersion? latestReference = referenceVersions.LastOrDefault();
		if (_pendingReferenceBaselineVersionId != null
			&& latestReference != null
			&& !string.Equals(latestReference.VersionId, _pendingReferenceBaselineVersionId, StringComparison.Ordinal))
		{
			_selectedReferenceVersionId = latestReference.VersionId;
			_pendingReferenceBaselineVersionId = null;
			_lastReferenceSignature = string.Empty;
		}
		string referenceSignature = string.Join("|", referenceVersions.Select(version => $"{version.VersionId}:{version.Tags}:{version.OutputPath}"));
		if (!string.Equals(referenceSignature, _lastReferenceSignature, StringComparison.Ordinal))
		{
			_lastReferenceSignature = referenceSignature;
			RebuildReferenceGallery(referenceVersions);
			UpdateSelectedReferenceDisplay(referenceVersions);
		}

		List<WorkflowVersion> texturedVersions = viewItem?.Versions.Where(version => version.Stage == AssetWorkflowService.TexturedMeshStage).ToList() ?? new List<WorkflowVersion>();
		string finalSignature = string.Join("|", texturedVersions.Select(version => $"{version.VersionId}:{version.OutputPath}"));
		if (!string.Equals(finalSignature, _lastFinalSignature, StringComparison.Ordinal))
		{
			_lastFinalSignature = finalSignature;
			RebuildFinalOutputList(texturedVersions);
		}

		List<WorkflowVersion> finalizedVersions = viewItem?.Versions.Where(version => version.Stage == AssetWorkflowService.FinalizeStage).ToList() ?? new List<WorkflowVersion>();
		string finalizeSignature = string.Join("|", finalizedVersions.Select(version => $"{version.VersionId}:{version.OutputPath}"));
		if (!string.Equals(finalizeSignature, _lastFinalizeSignature, StringComparison.Ordinal))
		{
			_lastFinalizeSignature = finalizeSignature;
			RebuildFinalizedOutputList(finalizedVersions);
		}

		UpdateItemStageStatus(viewItem);
		UpdateModelControls();
		LoadFinalOutputPreview(_latestTexturedOutputPath);
	}

	private void RefreshGenericRuntimeState(AssetWorkflowItem? item)
	{
		if (!AssetWorkflowDefinitions.TryGet(_selectedWorkflowKind, out AssetWorkflowDescriptor descriptor)) return;

		List<WorkflowVersion> generatedVersions = item?.Versions
			.Where(version => string.Equals(version.Stage, descriptor.OutputStage, StringComparison.Ordinal))
			.ToList() ?? new List<WorkflowVersion>();
		string outputSignature = string.Join("|", generatedVersions.Select(version => $"{version.VersionId}:{version.OutputPath}"));
		if (!string.Equals(outputSignature, _lastGenericOutputSignature, StringComparison.Ordinal))
		{
			_lastGenericOutputSignature = outputSignature;
			RebuildGenericOutputList(generatedVersions, descriptor);
		}

		List<WorkflowVersion> finalizedVersions = item?.Versions
			.Where(version => string.Equals(version.Stage, AssetWorkflowService.FinalizeStage, StringComparison.Ordinal))
			.ToList() ?? new List<WorkflowVersion>();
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
		AssetWorkflowItem? item = _selectedQueueItemId != null ? AssetWorkflowQueueStore.GetItem(_selectedQueueItemId) : null;
		WorkflowVersion? version = item?.Versions.FirstOrDefault(candidate => string.Equals(candidate.VersionId, versionId, StringComparison.Ordinal));
		_latestGenericOutputPath = version?.OutputPath;
		if (AssetWorkflowDefinitions.TryGet(_selectedWorkflowKind, out AssetWorkflowDescriptor descriptor))
		{
			List<WorkflowVersion> generatedVersions = item?.Versions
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
		string workspacePath = MapWorkspaceService.GetActiveWorkspacePath();
		if (string.IsNullOrWhiteSpace(workspacePath))
		{
			_lblGenericPromptStatus.Text = TranslationServer.Translate("No map workspace is open.");
			return;
		}
		string variant = descriptor.SupportsVfxOrientation
			? (_optGenericVfxOrientation.Selected == 1 ? AssetWorkflowDefinitions.VerticalVariant : AssetWorkflowDefinitions.RadialVariant)
			: string.Empty;
		string mapName = AssetWorkflowService.ResolveMapName(workspacePath);
		string itemId = AssetWorkflowService.QueueGenericWorkflow(descriptor.Kind, subject, variant, workspacePath, mapName, WorkflowJobPriority.Foreground);
		if (string.IsNullOrEmpty(itemId))
		{
			_lblGenericPromptStatus.Text = TranslationServer.Translate("Could not queue the workflow.");
			return;
		}
		_selectedQueueItemId = itemId;
		ResetItemViewState();
		_lastQueueListSignature = string.Empty;
		_lastQueueDetailSignature = string.Empty;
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
		AssetWorkflowItem? item = _selectedQueueItemId != null ? AssetWorkflowQueueStore.GetItem(_selectedQueueItemId) : null;
		string workspacePath = MapWorkspaceService.GetActiveWorkspacePath();
		if (string.IsNullOrWhiteSpace(workspacePath))
		{
			_lblGenericFinalizeStatus.Text = TranslationServer.Translate("No map workspace is open.");
			return;
		}
		if (item == null)
		{
			_lblGenericFinalizeStatus.Text = TranslationServer.Translate("Select a queued item first.");
			return;
		}
		WorkflowVersion? sourceVersion = item.Versions
			.Where(version => string.Equals(version.Stage, descriptor.OutputStage, StringComparison.Ordinal))
			.LastOrDefault(version => string.Equals(version.VersionId, _selectedGenericVersionId, StringComparison.Ordinal))
			?? item.Versions.LastOrDefault(version => string.Equals(version.Stage, descriptor.OutputStage, StringComparison.Ordinal) && File.Exists(version.OutputPath));
		if (sourceVersion == null || !File.Exists(sourceVersion.OutputPath))
		{
			_lblGenericFinalizeStatus.Text = TranslationServer.Translate("Select a generated asset first.");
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
		Action<string>? onImported = _contextOnAssetGenerated == null
			? null
			: fileName => Callable.From(() => _contextOnAssetGenerated(fileName)).CallDeferred();
		bool queued = AssetFinalizeService.QueueWorkflowFinalization(
			item.ItemId,
			sourceVersion.VersionId,
			workspacePath,
			cleanName,
			WorkflowJobPriority.Foreground,
			onImported,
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
		if (_selectedQueueItemId == null) return;
		if (!AssetWorkflowService.DeleteReferenceImage(_selectedQueueItemId, versionId)) return;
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

	private void RefreshQueuePanel(IReadOnlyList<AssetWorkflowItem> allItems, AssetWorkflowItem? selectedItem)
	{
		List<string> mapNames = allItems
			.Select(item => item.MapName ?? string.Empty)
			.Where(name => name.Length > 0)
			.Distinct(StringComparer.Ordinal)
			.OrderBy(name => name, StringComparer.Ordinal)
			.ToList();
		bool filterOptionsChanged = _queueMapFilterValues.Count != mapNames.Count + 1;
		if (!filterOptionsChanged)
		{
			for (int index = 0; index < mapNames.Count; index++)
			{
				if (!string.Equals(_queueMapFilterValues[index + 1], mapNames[index], StringComparison.Ordinal))
				{
					filterOptionsChanged = true;
					break;
				}
			}
		}
		if (filterOptionsChanged)
		{
			_updatingQueueMapFilter = true;
			_optQueueMapFilter.Clear();
			_queueMapFilterValues.Clear();
			_queueMapFilterValues.Add(string.Empty);
			_optQueueMapFilter.AddItem(TranslationServer.Translate("All maps"), 0);
			for (int index = 0; index < mapNames.Count; index++)
			{
				_queueMapFilterValues.Add(mapNames[index]);
				_optQueueMapFilter.AddItem(mapNames[index], index + 1);
			}
			int selectedFilterIndex = _queueMapFilterValues.FindIndex(value => string.Equals(value, _selectedQueueMapFilter, StringComparison.Ordinal));
			if (selectedFilterIndex < 0)
			{
				_selectedQueueMapFilter = string.Empty;
				selectedFilterIndex = 0;
			}
			_optQueueMapFilter.Selected = selectedFilterIndex;
			_updatingQueueMapFilter = false;
		}

		_btnQueuePause.Text = AssetWorkflowQueue.IsPaused
			? TranslationServer.Translate("Resume")
			: TranslationServer.Translate("Pause");
		int activeCount = allItems.Count(item => !item.IsCancelled && item.HasActiveOrPendingSteps());
		int waitingCount = allItems.Count(item => !item.IsCancelled && item.GetNextPendingStep() != null);
		AssetWorkflowItem? runningItem = allItems.FirstOrDefault(item => item.Steps.Any(step => step.State == AssetWorkflowStepState.Running));
		if (AssetWorkflowQueue.IsPaused)
		{
			_lblQueueSummary.Text = string.Format(TranslationServer.Translate("Paused · active: {0}"), activeCount);
		}
		else if (runningItem != null)
		{
			_lblQueueSummary.Text = string.Format(TranslationServer.Translate("Running: {0} · active: {1}"), runningItem.DisplayName, activeCount);
		}
		else if (waitingCount > 0)
		{
			_lblQueueSummary.Text = string.Format(TranslationServer.Translate("Waiting: {0}"), waitingCount);
		}
		else
		{
			_lblQueueSummary.Text = TranslationServer.Translate("Idle");
		}

		List<AssetWorkflowItem> filteredItems = string.IsNullOrEmpty(_selectedQueueMapFilter)
			? allItems.ToList()
			: allItems.Where(item => string.Equals(item.MapName, _selectedQueueMapFilter, StringComparison.OrdinalIgnoreCase)).ToList();
		string listSignature = string.Join("||", filteredItems.Select(item =>
		{
			string stepSignature = string.Join(",", item.Steps.Select(step => $"{step.StepId}:{step.State}:{step.Error}"));
			return $"{item.ItemId}:{item.DisplayName}:{item.WorkflowKind}:{item.MapName}:{item.IsCancelled}:{stepSignature}";
		}))
			+ $"##{_selectedQueueMapFilter}##{_selectedQueueItemId}##{AssetWorkflowQueue.IsPaused}";
		if (!string.Equals(listSignature, _lastQueueListSignature, StringComparison.Ordinal))
		{
			_lastQueueListSignature = listSignature;
			RebuildQueueList(filteredItems, selectedItem);
		}
		RefreshQueueDetail(selectedItem);
	}

	private void RebuildQueueList(List<AssetWorkflowItem> filteredItems, AssetWorkflowItem? selectedItem)
	{
		ClearChildren(_queueList);
		if (filteredItems.Count == 0)
		{
			Label emptyLabel = AddLabel(_queueList, TranslationServer.Translate("No queued workflows."), 10, UIStyle.ColorGoldDull);
			emptyLabel.Name = "QueueEmpty_Label";
			return;
		}
		foreach (AssetWorkflowItem item in filteredItems)
		{
			bool isSelected = selectedItem != null && string.Equals(item.ItemId, selectedItem.ItemId, StringComparison.Ordinal);
			var row = new HBoxContainer();
			row.Name = $"QueueRow_{item.ItemId}_HBoxContainer";
			row.AddThemeConstantOverride("separation", 4);
			_queueList.AddChild(row);

			string itemId = item.ItemId;
			Button selectButton = CreateDialogButton();
			selectButton.Name = $"QueueItem_{item.ItemId}_Button";
			selectButton.Text = FormatQueueItemLabel(item, isSelected);
			selectButton.TooltipText = BuildQueueItemTooltip(item);
			selectButton.AddThemeFontSizeOverride("font_size", 10);
			selectButton.FocusMode = FocusModeEnum.None;
			selectButton.SizeFlagsHorizontal = SizeFlags.ExpandFill;
			selectButton.Alignment = HorizontalAlignment.Left;
			selectButton.AutowrapMode = TextServer.AutowrapMode.WordSmart;
			selectButton.Pressed += () => OnQueueItemSelected(itemId);
			row.AddChild(selectButton);

			bool canCancel = !item.IsCancelled && item.Steps.Any(step => step.State is AssetWorkflowStepState.Pending or AssetWorkflowStepState.Queued or AssetWorkflowStepState.Running);
			Button cancelButton = AddButton(row, TranslationServer.Translate("Cancel"), () => OnQueueCancelPressed(itemId), TranslationServer.Translate("Cancel this queued item"), 9, new Vector2(64, 24));
			cancelButton.Name = $"QueueCancel_{item.ItemId}_Button";
			cancelButton.Disabled = !canCancel;

			Button removeButton = AddButton(row, TranslationServer.Translate("Remove"), () => OnQueueRemovePressed(itemId), TranslationServer.Translate("Remove this item from the queue and delete its files"), 9, new Vector2(70, 24));
			removeButton.Name = $"QueueRemove_{item.ItemId}_Button";
		}
	}

	private static string FormatQueueItemLabel(AssetWorkflowItem item, bool isSelected)
	{
		string selectionPrefix = isSelected ? "▶ " : string.Empty;
		int completedSteps = item.Steps.Count(step => step.State == AssetWorkflowStepState.Succeeded);
		string mapLabel = string.IsNullOrWhiteSpace(item.MapName) ? TranslationServer.Translate("Unknown map") : item.MapName;
		string statusText = GetItemStatusText(item);
		return string.Format(
			TranslationServer.Translate("{0}{1} — {2} — Map: {3} — {4}/{5} steps — {6}"),
			selectionPrefix,
			item.DisplayName,
			GetWorkflowDisplayName(item.WorkflowKind),
			mapLabel,
			completedSteps,
			item.Steps.Count,
			statusText);
	}

	private static string BuildQueueItemTooltip(AssetWorkflowItem item)
	{
		return string.Join("\n", item.Steps.Select(step => $"{step.DisplayName}: {GetStepStateText(step.State)}"));
	}

	private static string GetItemStatusText(AssetWorkflowItem item)
	{
		AssetWorkflowStep? runningStep = item.Steps.FirstOrDefault(step => step.State == AssetWorkflowStepState.Running);
		if (runningStep != null) return string.Format(TranslationServer.Translate("Running: {0}"), runningStep.DisplayName);
		AssetWorkflowStep? queuedStep = item.Steps.FirstOrDefault(step => step.State == AssetWorkflowStepState.Queued);
		if (queuedStep != null) return string.Format(TranslationServer.Translate("Queued: {0}"), queuedStep.DisplayName);
		AssetWorkflowStep? failedStep = item.Steps.FirstOrDefault(step => step.State == AssetWorkflowStepState.Failed);
		if (failedStep != null) return string.Format(TranslationServer.Translate("Failed: {0}"), failedStep.DisplayName);
		if (item.IsCancelled) return TranslationServer.Translate("Cancelled");
		if (item.Steps.Any(step => step.State == AssetWorkflowStepState.Pending)) return TranslationServer.Translate("Waiting");
		return TranslationServer.Translate("Complete");
	}

	private static string GetStepStateText(AssetWorkflowStepState state)
	{
		return state switch
		{
			AssetWorkflowStepState.Pending => TranslationServer.Translate("Waiting"),
			AssetWorkflowStepState.Queued => TranslationServer.Translate("Queued"),
			AssetWorkflowStepState.Running => TranslationServer.Translate("Running"),
			AssetWorkflowStepState.Succeeded => TranslationServer.Translate("Done"),
			AssetWorkflowStepState.Failed => TranslationServer.Translate("Failed"),
			AssetWorkflowStepState.Cancelled => TranslationServer.Translate("Cancelled"),
			_ => state.ToString()
		};
	}

	private void RefreshQueueDetail(AssetWorkflowItem? item)
	{
		if (item == null)
		{
			_queueDetailVBox.Visible = false;
			_lastQueueDetailSignature = string.Empty;
			return;
		}
		_queueDetailVBox.Visible = true;
		string mapLabel = string.IsNullOrWhiteSpace(item.MapName) ? TranslationServer.Translate("Unknown map") : item.MapName;
		_lblQueueDetailTitle.Text = string.Format(
			TranslationServer.Translate("Selected: {0} — {1} — Map: {2}"),
			item.DisplayName,
			GetWorkflowDisplayName(item.WorkflowKind),
			mapLabel);
		_lblQueueDetailProgress.Text = BuildQueueItemProgressText(item);

		string assetSignature = string.Join("|", item.Versions.Select(version => $"{version.VersionId}:{version.Stage}:{version.OutputPath}"));
		string stepSignature = string.Join("|", item.Steps.Where(step => step.State != AssetWorkflowStepState.Succeeded).Select(step => $"{step.StepId}:{step.DisplayName}:{step.State}:{step.Error}"));
		string detailSignature = $"{item.ItemId}##{item.IsCancelled}##{assetSignature}##{stepSignature}";
		if (string.Equals(detailSignature, _lastQueueDetailSignature, StringComparison.Ordinal)) return;
		_lastQueueDetailSignature = detailSignature;

		ClearChildren(_queueDetailAssets);
		if (item.Versions.Count == 0)
		{
			Label noneLabel = AddLabel(_queueDetailAssets, TranslationServer.Translate("No assets generated yet."), 10, UIStyle.ColorGoldDull);
			noneLabel.Name = "QueueDetailAssetsEmpty_Label";
		}
		else
		{
			foreach (WorkflowVersion version in item.Versions)
			{
				string versionPath = version.OutputPath;
				string stageLabel = GetVersionStageDisplayName(version.Stage);
				string label = string.Format(TranslationServer.Translate("{0}: {1}"), stageLabel, Path.GetFileName(versionPath));
				Button assetButton = CreateDialogButton();
				assetButton.Name = $"QueueAsset_{version.VersionId}_Button";
				assetButton.Text = label;
				assetButton.TooltipText = versionPath;
				assetButton.AddThemeFontSizeOverride("font_size", 10);
				assetButton.FocusMode = FocusModeEnum.None;
				assetButton.SizeFlagsHorizontal = SizeFlags.ExpandFill;
				assetButton.Alignment = HorizontalAlignment.Left;
				assetButton.Pressed += () =>
				{
					string? directory = Path.GetDirectoryName(versionPath);
					if (!string.IsNullOrEmpty(directory) && Directory.Exists(directory)) OS.ShellOpen(directory);
				};
				_queueDetailAssets.AddChild(assetButton);
			}
		}

		ClearChildren(_queueDetailSteps);
		List<AssetWorkflowStep> remainingSteps = item.Steps.Where(step => step.State != AssetWorkflowStepState.Succeeded).ToList();
		if (remainingSteps.Count == 0)
		{
			Label completeLabel = AddLabel(_queueDetailSteps, TranslationServer.Translate("No unfinished steps remaining."), 10, UIStyle.ColorCyanGlowDim);
			completeLabel.Name = "QueueDetailStepsComplete_Label";
			return;
		}
		foreach (AssetWorkflowStep step in remainingSteps)
		{
			string line = $"{step.DisplayName} — {GetStepStateText(step.State)}";
			if (step.State == AssetWorkflowStepState.Failed && !string.IsNullOrWhiteSpace(step.Error))
			{
				line += $" — {step.Error}";
			}
			Color lineColor = step.State switch
			{
				AssetWorkflowStepState.Failed => new Color(1.0f, 0.45f, 0.35f, 1.0f),
				AssetWorkflowStepState.Running => UIStyle.ColorCyanGlowDim,
				AssetWorkflowStepState.Cancelled => UIStyle.ColorGoldDull,
				_ => new Color(0.82f, 0.80f, 0.72f, 1.0f)
			};
			Label stepLabel = AddLabel(_queueDetailSteps, line, 10, lineColor);
			stepLabel.Name = $"QueueDetailStep_{step.StepId}_Label";
			stepLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
			stepLabel.CustomMinimumSize = new Vector2(900, 0);
			stepLabel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		}
	}

	private static string BuildQueueItemProgressText(AssetWorkflowItem item)
	{
		AssetWorkflowStep? runningStep = item.Steps.FirstOrDefault(step => step.State == AssetWorkflowStepState.Running);
		if (runningStep != null)
		{
			return string.IsNullOrWhiteSpace(runningStep.StatusText)
				? string.Format(TranslationServer.Translate("Running: {0}"), runningStep.DisplayName)
				: string.Format(TranslationServer.Translate("Running: {0} — {1}"), runningStep.DisplayName, runningStep.StatusText);
		}
		AssetWorkflowStep? failedStep = item.Steps.FirstOrDefault(step => step.State == AssetWorkflowStepState.Failed);
		if (failedStep != null)
		{
			return string.IsNullOrWhiteSpace(failedStep.Error)
				? string.Format(TranslationServer.Translate("Failed: {0}"), failedStep.DisplayName)
				: string.Format(TranslationServer.Translate("Failed: {0} — {1}"), failedStep.DisplayName, failedStep.Error);
		}
		if (item.IsCancelled) return TranslationServer.Translate("Cancelled");
		AssetWorkflowStep? pendingStep = item.Steps.FirstOrDefault(step => step.State == AssetWorkflowStepState.Pending);
		if (pendingStep != null) return string.Format(TranslationServer.Translate("Waiting: {0}"), pendingStep.DisplayName);
		if (item.Steps.All(step => step.State == AssetWorkflowStepState.Succeeded)) return TranslationServer.Translate("All steps complete.");
		return TranslationServer.Translate("Idle");
	}

	private static string GetVersionStageDisplayName(string stage)
	{
		return stage switch
		{
			AssetWorkflowService.ReferenceSourceStage => TranslationServer.Translate("Source Image"),
			AssetWorkflowService.ReferenceRawStage => TranslationServer.Translate("Raw Image"),
			AssetWorkflowService.ReferenceReposedStage => TranslationServer.Translate("Re-posed Image"),
			AssetWorkflowService.ReferenceImageStage => TranslationServer.Translate("Reference Image"),
			AssetWorkflowService.RemoveTextStage => TranslationServer.Translate("Text-Removed Image"),
			AssetWorkflowService.DelightRawStage => TranslationServer.Translate("Relit Image"),
			AssetWorkflowService.DelightStage => TranslationServer.Translate("Delight Image"),
			AssetWorkflowService.MeshStage => TranslationServer.Translate("Mesh"),
			AssetWorkflowService.TexturedMeshStage => TranslationServer.Translate("Textured Mesh"),
			AssetWorkflowService.FinalizeStage => TranslationServer.Translate("Finalized Asset"),
			_ => stage
		};
	}

	private void UpdateItemStageStatus(AssetWorkflowItem? item)
	{
		if (item == null)
		{
			if (_selectedWorkflowKind == AssetWorkflowKinds.Reference3D) _lblModelStatus.Text = string.Empty;
			else _lblGenericStageStatus.Text = string.Empty;
			return;
		}
		string status = BuildItemStageStatusText(item);
		if (_selectedWorkflowKind == AssetWorkflowKinds.Reference3D) _lblModelStatus.Text = status;
		else _lblGenericStageStatus.Text = status;
	}

	private static string BuildItemStageStatusText(AssetWorkflowItem item)
	{
		var lines = new List<string>();
		foreach (AssetWorkflowStep step in item.Steps)
		{
			string line = $"{step.DisplayName}: {GetStepStateText(step.State)}";
			if (step.State == AssetWorkflowStepState.Failed && !string.IsNullOrWhiteSpace(step.Error))
			{
				string errorText = step.Error.Length > 140 ? step.Error[..140] + "..." : step.Error;
				line += $" — {errorText}";
			}
			else if (step.State == AssetWorkflowStepState.Running && !string.IsNullOrWhiteSpace(step.StatusText))
			{
				line += $" — {step.StatusText}";
			}
			lines.Add(line);
		}
		return string.Join("\n", lines);
	}

	private void OnQueueItemSelected(string itemId)
	{
		AssetWorkflowItem? item = AssetWorkflowQueueStore.GetItem(itemId);
		if (item == null) return;
		_selectedQueueItemId = itemId;
		ResetItemViewState();
		_selectedReferenceVersionId = item.Versions.LastOrDefault(version => version.Stage == AssetWorkflowService.ReferenceImageStage)?.VersionId;
		_lastQueueDetailSignature = string.Empty;
		if (!string.Equals(_selectedWorkflowKind, item.WorkflowKind, StringComparison.Ordinal)
			&& AssetWorkflowDefinitions.TryGet(item.WorkflowKind, out _))
		{
			SwitchWorkflow(item.WorkflowKind, preserveQueueSelection: true);
			return;
		}
		_lastQueueListSignature = string.Empty;
		RefreshRuntimeState();
	}

	private void OnQueueMapFilterSelected(long index)
	{
		if (_updatingQueueMapFilter) return;
		if (index < 0 || index >= _queueMapFilterValues.Count) return;
		_selectedQueueMapFilter = _queueMapFilterValues[(int)index];
		_lastQueueListSignature = string.Empty;
		RefreshRuntimeState();
	}

	private void OnQueuePausePressed()
	{
		AssetWorkflowQueue.SetPaused(!AssetWorkflowQueue.IsPaused);
		RefreshRuntimeState();
	}

	private void OnQueueCancelPressed(string itemId)
	{
		AssetWorkflowQueue.CancelItem(itemId);
		_lastQueueListSignature = string.Empty;
		_lastQueueDetailSignature = string.Empty;
		RefreshRuntimeState();
	}

	private void OnQueueRemovePressed(string itemId)
	{
		string capturedItemId = itemId;
		Hud?.ShowConfirmationDialog(
			TranslationServer.Translate("Remove this item from the queue and delete all of its generated files?"),
			() => RemoveQueueItem(capturedItemId),
			confirmText: TranslationServer.Translate("REMOVE"),
			cancelText: TranslationServer.Translate("CANCEL"));
	}

	private void RemoveQueueItem(string itemId)
	{
		AssetWorkflowQueue.RemoveItem(itemId);
		if (string.Equals(_selectedQueueItemId, itemId, StringComparison.Ordinal))
		{
			_selectedQueueItemId = null;
			ResetItemViewState();
		}
		_lastQueueListSignature = string.Empty;
		_lastQueueDetailSignature = string.Empty;
		RefreshRuntimeState();
	}

	private void UpdateModelControls()
	{
		if (_btnAddToAssetLibrary != null) _btnAddToAssetLibrary.Disabled = false;
		bool hasTexturedOutput = !string.IsNullOrWhiteSpace(_latestTexturedOutputPath) && File.Exists(_latestTexturedOutputPath);
		bool hasOutput = hasTexturedOutput || (!string.IsNullOrWhiteSpace(_selectedFinalizedOutputPath) && File.Exists(_selectedFinalizedOutputPath));
		if (_btnOpenOutputFolder != null) _btnOpenOutputFolder.Disabled = !hasOutput;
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
