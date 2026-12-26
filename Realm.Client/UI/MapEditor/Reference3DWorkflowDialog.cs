using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using Realm.Client.Core;
using Realm.Client.Services;
using Realm.Client.Utils;
using Realm.Shared.Generation;
using Realm.Shared.Generation.Workflows;

namespace Realm.Client.UI.MapEditor;

[GlobalClass]
public partial class Reference3DWorkflowDialog : FloatingPreview3DDialogBase
{
	public Reference3DWorkflowDialog() { }

	public override bool IsLocalAiGenerationDialog => true;

	private const int ReferenceImageSize = 1024;

	private AssetWorkflowSession? _session;
	private string? _selectedReferenceVersionId;
	private string? _latestTexturedOutputPath;
	private Node3D? _previewModelRoot;
	private string _previewedModelPath = string.Empty;

	private Label _lblSession = null!;
	private OptionButton _sessionDropdown = null!;
	private Button _btnDeleteSession = null!;
	private readonly List<string> _sessionDropdownSessionIds = new();
	private Label _lblVramWarning = null!;
	private OptionButton _optAssetKind = null!;
	private LineEdit _txtSubject = null!;
	private VBoxContainer _optionGroupsContainer = null!;
	private Label _lblPromptStatus = null!;
	private Button _btnGenerateImages = null!;

	private HFlowContainer _referenceGallery = null!;
	private TextureRect _selectedReferencePreview = null!;
	private Label _lblQueueStatus = null!;
	private Label _lblModelStatus = null!;
	private Label _lblFinalOutput = null!;
	private Button _btnGenerate3DModel = null!;
	private Button _btnOpenOutputFolder = null!;
	private VBoxContainer _finalOutputList = null!;

	private readonly List<(string GroupKey, PromptOption Option, CheckBox Box)> _optionSelections = new();
	private bool _generatingImages;
	private double _pollAccumulator;
	private string _lastReferenceSignature = string.Empty;
	private string _lastFinalSignature = string.Empty;
	private string _lastJobSignature = string.Empty;

	public Reference3DWorkflowDialog(MapEditorHUD hud)
		: base(hud, TranslationServer.Translate("AI 3D Asset Workflow"), new Vector2(1040, 800))
	{
		BuildDialogUi();
		SetFooterCloseOnly("CLOSE");
		SetProcess(true);
	}

	public override void OpenDialog()
	{
		base.OpenDialog();
		EnsureSession();
		RefreshSessionDropdown();
		UpdateVramWarning();
		_lastReferenceSignature = string.Empty;
		_lastFinalSignature = string.Empty;
		_lastJobSignature = string.Empty;
		RefreshRuntimeState();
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

		var sessionRow = new HBoxContainer();
		sessionRow.Name = "SessionRow_HBoxContainer";
		sessionRow.AddThemeConstantOverride("separation", 8);
		BodyContainer.AddChild(sessionRow);

		_lblSession = AddLabel(sessionRow, string.Empty, 11, UIStyle.ColorGoldDull);
		_lblSession.Name = "LblSession_Label";
		_lblSession.SizeFlagsHorizontal = SizeFlags.ExpandFill;

		_sessionDropdown = new OptionButton();
		_sessionDropdown.Name = "OptSession_OptionButton";
		_sessionDropdown.CustomMinimumSize = new Vector2(260, 26);
		_sessionDropdown.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		_sessionDropdown.AddThemeFontSizeOverride("font_size", 10);
		_sessionDropdown.FocusMode = FocusModeEnum.None;
		_sessionDropdown.ItemSelected += OnSessionSelected;
		sessionRow.AddChild(_sessionDropdown);

		Button btnAddSession = AddButton(sessionRow, UnicodeIcons.PLUS, OnStartNewSessionPressed, "Start New Session", 11, new Vector2(32, 26));
		btnAddSession.Name = "BtnAddSession_Button";
		btnAddSession.Set("icon_max_width", 0);

		_btnDeleteSession = AddButton(sessionRow, UnicodeIcons.TRASH, OnDeleteSessionPressed, "Delete", 11, new Vector2(32, 26));
		_btnDeleteSession.Name = "BtnDeleteSession_Button";
		_btnDeleteSession.Set("icon_max_width", 0);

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

		var contentVBox = new VBoxContainer();
		contentVBox.Name = "ContentVBox_VBoxContainer";
		contentVBox.AddThemeConstantOverride("separation", 8);
		contentVBox.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		bodyScroll.AddChild(contentVBox);

		AddSectionHeader(contentVBox, TranslationServer.Translate("STEP 1: REFERENCE IMAGES"));

		var inputsRow = new HBoxContainer();
		inputsRow.Name = "ReferenceInputsRow_HBoxContainer";
		inputsRow.AddThemeConstantOverride("separation", 8);
		contentVBox.AddChild(inputsRow);

		AddLabel(inputsRow, TranslationServer.Translate("Asset Type:"), 11, UIStyle.ColorGoldDull);
		_optAssetKind = new OptionButton();
		_optAssetKind.Name = "OptAssetKind_OptionButton";
		_optAssetKind.CustomMinimumSize = new Vector2(130, 26);
		_optAssetKind.AddThemeFontSizeOverride("font_size", 11);
		_optAssetKind.FocusMode = FocusModeEnum.None;
		_optAssetKind.AddItem(TranslationServer.Translate("Prop").ToString(), 0);
		_optAssetKind.AddItem(TranslationServer.Translate("Character").ToString(), 1);
		_optAssetKind.Selected = 0;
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
		contentVBox.AddChild(_optionGroupsContainer);
		BuildOptionGroups();

		var promptActionsRow = new HBoxContainer();
		promptActionsRow.Name = "PromptActionsRow_HBoxContainer";
		promptActionsRow.AddThemeConstantOverride("separation", 8);
		contentVBox.AddChild(promptActionsRow);

		_btnGenerateImages = AddButton(promptActionsRow, TranslationServer.Translate("Generate Images"), OnGenerateImagesPressed, "Queue every listed prompt: FLUX.2 image, then BEN3 background removal, then Gemma auto-tags", 11, new Vector2(140, 26));
		_lblPromptStatus = AddLabel(promptActionsRow, string.Empty, 10, UIStyle.ColorCyanGlowDim);
		_lblPromptStatus.Name = "LblPromptStatus_Label";
		_lblPromptStatus.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		_lblPromptStatus.AutowrapMode = TextServer.AutowrapMode.WordSmart;
		_lblPromptStatus.CustomMinimumSize = new Vector2(200, 0);

		AddSectionHeader(contentVBox, TranslationServer.Translate("REFERENCE IMAGE RESULTS"));
		AddDescription(contentVBox, TranslationServer.Translate("Pick the favorite image to continue."));

		_referenceGallery = new HFlowContainer();
		_referenceGallery.Name = "ReferenceGallery_HFlowContainer";
		_referenceGallery.CustomMinimumSize = new Vector2(0, 150);
		_referenceGallery.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		_referenceGallery.AddThemeConstantOverride("h_separation", 8);
		_referenceGallery.AddThemeConstantOverride("v_separation", 8);
		contentVBox.AddChild(_referenceGallery);

		AddSectionHeader(contentVBox, TranslationServer.Translate("STEP 2: 3D MODEL"));

		var selectedRow = new HBoxContainer();
		selectedRow.Name = "SelectedReferenceRow_HBoxContainer";
		selectedRow.AddThemeConstantOverride("separation", 10);
		contentVBox.AddChild(selectedRow);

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
		AddButton(modelActionsRow, TranslationServer.Translate("Regenerate 3D Model"), OnGenerate3DModelPressed, "Run the 3D pipeline again for the same reference image to fix holes or floaters", 11, new Vector2(170, 28));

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

		AddSectionHeader(contentVBox, TranslationServer.Translate("Preview"));
		SubViewportContainer modelPreviewViewport = Add3DPreviewViewport(contentVBox, new Vector2(900, 220));
		modelPreviewViewport.Name = "FinalOutputPreviewViewport_SubViewportContainer";
		AddCameraPresetToolbar(contentVBox, includeBack: true, includeLightingToggle: true);

		_finalOutputList = new VBoxContainer();
		_finalOutputList.Name = "FinalOutputList_VBoxContainer";
		_finalOutputList.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		_finalOutputList.AddThemeConstantOverride("separation", 4);
		contentVBox.AddChild(_finalOutputList);

		_lblQueueStatus = AddLabel(contentVBox, string.Empty, 10, UIStyle.ColorGoldDull);
		_lblQueueStatus.Name = "LblQueueStatus_Label";
		_lblQueueStatus.AutowrapMode = TextServer.AutowrapMode.WordSmart;
		_lblQueueStatus.CustomMinimumSize = new Vector2(900, 0);
		_lblQueueStatus.SizeFlagsHorizontal = SizeFlags.ExpandFill;

		UpdateModelControls();
	}

	private void BuildOptionGroups()
	{
		foreach (PromptOptionGroup group in ReferencePromptBuilder.Groups)
		{
			var groupVBox = new VBoxContainer();
			groupVBox.Name = $"OptionGroup_{group.Key}_VBoxContainer";
			groupVBox.AddThemeConstantOverride("separation", 2);
			_optionGroupsContainer.AddChild(groupVBox);

			string groupLabel = group.Key == "style" ? TranslationServer.Translate("Style Options") : group.Key;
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
				checkBox.ButtonPressed = GameSettings.ReferenceStyleSelections.Contains(option.Value);
				checkBox.AddThemeFontSizeOverride("font_size", 10);
				checkBox.FocusMode = FocusModeEnum.None;
				checkBox.Toggled += _ => SaveReferenceStyleSelections();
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
			_ => value
		};
	}

	private void EnsureSession()
	{
		_session ??= AssetWorkflowService.StartOrResume(AssetWorkflowService.Reference3DWorkflowKind);
	}

	private void RefreshSessionDropdown()
	{
		if (_sessionDropdown == null) return;
		_sessionDropdown.Clear();
		_sessionDropdownSessionIds.Clear();

		List<AssetWorkflowSession> sessions = AssetWorkflowSessionStore.List(AssetWorkflowService.Reference3DWorkflowKind)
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
		if (!AssetWorkflowSessionStore.Delete(sessionId)) return;
		List<AssetWorkflowSession> sessions = AssetWorkflowSessionStore.List(AssetWorkflowService.Reference3DWorkflowKind)
			.OrderByDescending(session => session.CreatedUtc, StringComparer.Ordinal)
			.ToList();
		AssetWorkflowSession? nextSession = sessions.FirstOrDefault();
		if (nextSession == null)
		{
			nextSession = AssetWorkflowService.StartNew(AssetWorkflowService.Reference3DWorkflowKind);
		}

		ResetSessionViewState();
		_session = nextSession;
		RefreshSessionDropdown();
		RefreshRuntimeState();
	}

	private void ResetSessionViewState()
	{
		_selectedReferenceVersionId = null;
		_latestTexturedOutputPath = null;
		_previewedModelPath = string.Empty;
		ClearPreviewModel();
		ClearChildren(_referenceGallery);
		ClearChildren(_finalOutputList);
		_lastReferenceSignature = string.Empty;
		_lastFinalSignature = string.Empty;
		_lastJobSignature = string.Empty;
		_lblPromptStatus.Text = string.Empty;
		_lblModelStatus.Text = string.Empty;
		_lblFinalOutput.Text = string.Empty;
		_lblQueueStatus.Text = string.Empty;
	}

	private void SaveReferenceStyleSelections()
	{
		var selectedValues = new List<string>();
		foreach ((_, PromptOption option, CheckBox box) in _optionSelections)
		{
			if (box.ButtonPressed)
			{
				selectedValues.Add(option.Value);
			}
		}

		GameSettings.ReferenceStyleSelections = selectedValues;
		GameSettings.Save();
	}

	private ReferenceAssetKind SelectedAssetKind => _optAssetKind.Selected == 1 ? ReferenceAssetKind.Character : ReferenceAssetKind.Prop;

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
		return ReferencePromptBuilder.Expand(SelectedAssetKind, _txtSubject.Text, CollectSelectedOptionValues(), randomizeOrder: true);
	}

	private void OnStartNewSessionPressed()
	{
		ResetSessionViewState();
		_session = AssetWorkflowService.StartNew(AssetWorkflowService.Reference3DWorkflowKind);
		RefreshSessionDropdown();
		RefreshRuntimeState();
	}

	private void UpdateVramWarning()
	{
		WorkflowVramReport report = AssetWorkflowVramRequirements.GetReport(AssetWorkflowService.Reference3DWorkflowKind);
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
		AssetWorkflowService.QueuePromptEnhancement(_session!.SessionId, prompts, WorkflowJobPriority.Foreground, enhancedPrompts =>
		{
			Callable.From(() => CompleteImageGeneration(prompts, enhancedPrompts)).CallDeferred();
		});
		RefreshRuntimeState();
	}

	private void CompleteImageGeneration(List<string> fallbackPrompts, IReadOnlyList<string>? enhancedPrompts)
	{
		_generatingImages = false;
		List<string> prompts = enhancedPrompts != null && enhancedPrompts.Count > 0
			? enhancedPrompts.Select(prompt => prompt.Trim()).Where(prompt => prompt.Length > 0).ToList()
			: fallbackPrompts;

		if (_session != null)
		{
			AssetWorkflowService.QueueReferenceImageBatch(_session.SessionId, prompts, WorkflowJobPriority.Foreground, ReferenceImageSize, ReferenceImageSize);
		}

		if (!GodotObject.IsInstanceValid(this)) return;
		_btnGenerateImages.Disabled = false;
		_lblPromptStatus.Text = string.Format(TranslationServer.Translate("Queued reference images: {0}"), prompts.Count);
		RefreshRuntimeState();
	}

	private void OnReferenceSelected(string versionId)
	{
		_selectedReferenceVersionId = versionId;
		_lastReferenceSignature = string.Empty;
		RefreshRuntimeState();
	}

	private void OnGenerate3DModelPressed()
	{
		EnsureSession();
		if (string.IsNullOrEmpty(_selectedReferenceVersionId))
		{
			_lblModelStatus.Text = TranslationServer.Translate("Select a favorite reference image first.");
			return;
		}

		bool queued = AssetWorkflowService.QueueMeshPipeline(_session!.SessionId, _selectedReferenceVersionId, WorkflowJobPriority.Foreground);
		_lblModelStatus.Text = queued
			? TranslationServer.Translate("Queued 3D generation: relight, mesh and texture.")
			: TranslationServer.Translate("The selected reference image file is missing.");
		RefreshRuntimeState();
	}

	private void OnOpenOutputFolderPressed()
	{
		if (string.IsNullOrWhiteSpace(_latestTexturedOutputPath)) return;
		string? directory = Path.GetDirectoryName(_latestTexturedOutputPath);
		if (!string.IsNullOrEmpty(directory)) OS.ShellOpen(directory);
	}

	private void RefreshRuntimeState()
	{
		if (_session == null) return;
		AssetWorkflowSession? loadedSession = AssetWorkflowSessionStore.Load(_session.SessionId);
		if (loadedSession != null) _session = loadedSession;

		_lblSession.Text = string.Format(TranslationServer.Translate("Session {0} · versions: {1}"), _session.SessionId, _session.Versions.Count);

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

	private void RebuildReferenceGallery(List<WorkflowVersion> referenceVersions)
	{
		Reference3DWorkflowDialog.ClearChildren(_referenceGallery);
		foreach (WorkflowVersion version in referenceVersions)
		{
			if (!File.Exists(version.OutputPath)) continue;
			var card = CreateDialogButton();
			card.Name = $"ReferenceCard_{version.VersionId}_Button";
			card.CustomMinimumSize = new Vector2(170, 190);
			card.FocusMode = FocusModeEnum.None;
			card.AddThemeFontSizeOverride("font_size", 9);
			card.AddThemeConstantOverride("icon_max_width", 128);
			card.IconAlignment = HorizontalAlignment.Center;
			card.VerticalIconAlignment = VerticalAlignment.Top;
			card.AutowrapMode = TextServer.AutowrapMode.WordSmart;
			bool isSelected = string.Equals(version.VersionId, _selectedReferenceVersionId, StringComparison.Ordinal);
			card.Text = BuildReferenceCardLabel(version, isSelected);
			card.TooltipText = BuildReferenceTooltip(version);
			Texture2D? texture = LoadTexture(version.OutputPath);
			if (texture != null) card.Icon = texture;
			string versionId = version.VersionId;
			card.Pressed += () => OnReferenceSelected(versionId);
			_referenceGallery.AddChild(card);
		}
	}

	private static string BuildReferenceCardLabel(WorkflowVersion version, bool isSelected)
	{
		string label = version.Tags ?? string.Empty;
		if (label.Length > 42) label = label[..42] + "...";
		if (!isSelected) return label;
		return label.Length > 0 ? "★ " + label : "★";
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
		Reference3DWorkflowDialog.ClearChildren(_finalOutputList);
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

	private void OnFinalOutputSelected(string path)
	{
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
			byte[] glbBytes = File.ReadAllBytes(path);
			if (document.AppendFromBuffer(glbBytes, string.Empty, state) != Error.Ok)
			{
				GameLog.LogError($"[Reference3DWorkflowDialog] Failed to parse GLB model: {path}");
				_previewedModelPath = string.Empty;
				return;
			}

			Node? generatedScene = document.GenerateScene(state);
			if (generatedScene is not Node3D modelRoot)
			{
				generatedScene?.QueueFree();
				GameLog.LogError($"[Reference3DWorkflowDialog] GLB model did not produce a 3D scene: {path}");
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
			GameLog.LogError($"[Reference3DWorkflowDialog] Failed to preview GLB model '{path}': {ex.Message}");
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

		var lines = new List<string>();
		AddStageStatusLine(lines, jobs, AssetWorkflowService.DelightStage, TranslationServer.Translate("Relight"));
		AddStageStatusLine(lines, jobs, AssetWorkflowService.MeshStage, TranslationServer.Translate("Mesh"));
		AddStageStatusLine(lines, jobs, AssetWorkflowService.TexturedMeshStage, TranslationServer.Translate("Texture"));
		_lblModelStatus.Text = string.Join("\n", lines);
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
		bool hasOutput = !string.IsNullOrWhiteSpace(_latestTexturedOutputPath) && File.Exists(_latestTexturedOutputPath);
		_btnOpenOutputFolder.Disabled = !hasOutput;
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
