using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using Realm.Client.Animation;
using Realm.Client.Services;
using Realm.Client.Utils;
using Realm.Shared;
using Realm.Shared.Generation;
using Realm.Shared.Animation;
using Realm.Shared.Generation.Workflows;
using Realm.Shared.ModelOptimization;

namespace Realm.Client.UI.MapEditor;

public partial class AiAssetWorkflowDialog
{
	private ReferenceAssetKind SelectedAssetKind => _selectedAssetKind;

	private void ResetItemViewState()
	{
		_selectedReferenceVersionId = null;
		_latestTexturedOutputPath = null;
		_selectedTexturedOutputPath = null;
		_selectedGenericVersionId = null;
		_latestGenericOutputPath = null;
		_genericOutputCount = 0;
		_previewedModelPath = string.Empty;
		_previewModelRoot = null;
		ClearPreviewModel();
		if (_referenceGallery == null) return;
		ClearChildren(_referenceGallery);
		ClearChildren(_finalOutputList);
		ClearChildren(_genericOutputList);
		_lastReferenceSignature = string.Empty;
		_lastFinalSignature = string.Empty;
		_lastGenericOutputSignature = string.Empty;
		_modelListCount = 0;
		_promptStatusMessage = string.Empty;
		_promptStatusIsError = false;
		_genericPromptStatusMessage = string.Empty;
		_genericPromptStatusIsError = false;
		_genericLiveStatusMessage = string.Empty;
		_genericLiveStatusIsError = false;
		ResetGenericAudio();
		if (_genericPreview != null)
		{
			_genericPreview.Texture = null;
			_genericPreview.Visible = false;
		}
		if (_genericAudioPanel != null) _genericAudioPanel.Visible = false;
		if (_modelPreviewStage != null) _modelPreviewStage.Visible = false;
		if (_modelPreviewEmptyLabel != null)
		{
			_modelPreviewEmptyLabel.Visible = true;
			_modelPreviewEmptyLabel.Text = TranslationServer.Translate("No 3D model yet. Queue a 3D Mesh asset.");
		}
		if (_selectedReferencePreview != null) _selectedReferencePreview.Texture = null;
		if (_lblReferencePreviewLabel != null) _lblReferencePreviewLabel.Text = string.Empty;
		if (_lblReferenceEmpty != null)
		{
			_lblReferenceEmpty.Visible = true;
			_lblReferenceEmpty.Text = TranslationServer.Translate("No reference images yet. Queue a 3D Mesh asset to create one.");
		}
		if (_referenceBodyRow != null) _referenceBodyRow.Visible = false;
		if (_genericPreviewEmpty != null)
		{
			_genericPreviewEmpty.Visible = true;
			_genericPreviewEmpty.Text = TranslationServer.Translate("No results yet. Generate an asset to see it here.");
		}
		ClearActiveCameraPreset();
		_resultsTab = 1;
		ApplyResultsTabSelection();
		ApplyGenericTabSelection();
		UpdateResultsTabButtons(0, 0);
		UpdateGenericTabButtons(0);
		UpdateFinalizeAssetNameHelper();
		UpdateGenericAssetNameHelper();
		UpdatePipelinePreview();
		UpdatePrimaryButtonStates();
	}

	private void OnSubjectTextChanged()
	{
		UpdateFinalizeAssetNameHelper();
		UpdatePipelinePreview();
		UpdatePrimaryButtonStates();
	}

	private void OnGenericSubjectTextChanged()
	{
		UpdateGenericAssetNameHelper();
		UpdatePrimaryButtonStates();
	}

	private void OnAssetKindTilePressed(ReferenceAssetKind kind)
	{
		if (_selectedAssetKind == kind) return;
		_selectedAssetKind = kind;
		ApplyAssetKindTileSelection();
		ApplyAssetKindOptions(kind, resetRiggedHumanoid: true);
		UpdateFinalizeAssetNameHelper();
		UpdatePipelinePreview();
		UpdatePrimaryButtonStates();
	}

	private void ApplyAssetKindTileSelection()
	{
		foreach (AssetKindTile tile in _assetKindTiles)
		{
			bool active = tile.Kind == _selectedAssetKind;
			tile.Button.AddThemeStyleboxOverride("normal", CreatePlate(active ? ColorAccentTinted : ColorFieldBackground, active ? ColorAccent : ColorBorder, active ? 2 : 1, 6, 0, 0));
			tile.Button.AddThemeStyleboxOverride("hover", CreatePlate(active ? ColorAccentTinted : ColorQueueItemHover, active ? ColorAccent : ColorDropZoneBorder, active ? 2 : 1, 6, 0, 0));
			tile.Button.AddThemeStyleboxOverride("pressed", CreatePlate(ColorAccentTinted, ColorAccent, 2, 6, 0, 0));
			tile.Button.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
			tile.TextLabel.AddThemeColorOverride("font_color", active ? Colors.White : ColorChipText);
			tile.IconLabel.AddThemeColorOverride("font_color", active ? ColorAccentText : ColorTextSecondary);
			tile.CheckLabel.Visible = active;
		}
	}

	private void ApplyAssetKindOptions(ReferenceAssetKind assetKind, bool resetRiggedHumanoid)
	{
		bool isCharacter = assetKind == ReferenceAssetKind.Character;
		bool usesTeamColorMask = assetKind is ReferenceAssetKind.Character or ReferenceAssetKind.Building;
		if (_chkTeamColorMask != null) _chkTeamColorMask.ButtonPressed = usesTeamColorMask;
		if (_chkRiggedHumanoid != null && resetRiggedHumanoid) _chkRiggedHumanoid.ButtonPressed = isCharacter;
		UpdateOptionVisibility();
		UpdateMaskDetectedInfo();
	}

	private void UpdateOptionVisibility()
	{
		bool isCharacter = _selectedAssetKind == ReferenceAssetKind.Character;
		bool usesStyle = _selectedAssetKind is ReferenceAssetKind.Character or ReferenceAssetKind.Building;
		bool usesTeamColorMask = _selectedAssetKind is ReferenceAssetKind.Character or ReferenceAssetKind.Building;
		bool promptMode = _inputMode == 0;
		if (_styleRow != null) _styleRow.Visible = promptMode && usesStyle;
		if (_genderRow != null) _genderRow.Visible = promptMode && isCharacter;
		if (_teamColorContainer != null) _teamColorContainer.Visible = usesTeamColorMask;
		if (_colorPickerRow != null) _colorPickerRow.Visible = usesTeamColorMask && _chkTeamColorMask != null && _chkTeamColorMask.ButtonPressed;
		if (_chkRiggedHumanoid != null) _chkRiggedHumanoid.Visible = isCharacter;
		if (_optRigMode != null) _optRigMode.Visible = isCharacter && _chkRiggedHumanoid != null && _chkRiggedHumanoid.ButtonPressed;
		if (_riggedColumn != null) _riggedColumn.Visible = isCharacter;
		if (_optionsCard != null) _optionsCard.Visible = promptMode || usesStyle || usesTeamColorMask || isCharacter;
	}

	private Dictionary<string, IReadOnlyList<string>> CollectSelectedOptionValues()
	{
		var selections = new Dictionary<string, IReadOnlyList<string>>();
		bool usesStyle = _selectedAssetKind is ReferenceAssetKind.Character or ReferenceAssetKind.Building;
		if (usesStyle && !string.Equals(_selectedStyleValue, NoStyleOption, StringComparison.Ordinal))
		{
			selections["style"] = [_selectedStyleValue];
		}
		if (_selectedAssetKind == ReferenceAssetKind.Character && !string.IsNullOrEmpty(_selectedGenderValue))
		{
			selections["gender"] = [_selectedGenderValue];
		}
		return selections;
	}

	private string GetSelectedMaskColorHex()
	{
		return _maskColorHex;
	}

	private string ResolveInitialStyleValue(PromptOptionGroup styleGroup)
	{
		string selectedValue = NoStyleOption;
		if (GameSettings.ReferenceStyleSelections.Count == 1)
		{
			string savedValue = GameSettings.ReferenceStyleSelections[0];
			string? matchingValue = styleGroup.Options.Select(option => option.Value).FirstOrDefault(value => string.Equals(value, savedValue, StringComparison.OrdinalIgnoreCase));
			if (!string.IsNullOrEmpty(matchingValue)) selectedValue = matchingValue;
		}
		if (styleGroup.Options.All(option => !string.Equals(option.Value, selectedValue, StringComparison.Ordinal)))
		{
			selectedValue = NoStyleOption;
		}
		return selectedValue;
	}

	private static string GetStyleOptionDisplayLabel(string value)
	{
		return value switch
		{
			"None" => TranslationServer.Translate("None"),
			"Sci-Fi" => TranslationServer.Translate("Sci-Fi"),
			"Medieval_Fantasy" => TranslationServer.Translate("Medieval Fantasy"),
			"Anime" => TranslationServer.Translate("Anime"),
			"Gothic" => TranslationServer.Translate("Gothic"),
			"Male" => TranslationServer.Translate("Male"),
			"Female" => TranslationServer.Translate("Female"),
			_ => value
		};
	}

	private void OnStyleChipPressed(string value)
	{
		_selectedStyleValue = value;
		ApplyStyleChipSelection();
		GameSettings.ReferenceStyleSelections = string.Equals(value, NoStyleOption, StringComparison.Ordinal)
			? new List<string>()
			: new List<string> { value };
		GameSettings.Save();
		UpdatePipelinePreview();
	}

	private void ApplyStyleChipSelection()
	{
		foreach (OptionChip chip in _styleChipButtons)
		{
			bool active = string.Equals(chip.Value, _selectedStyleValue, StringComparison.Ordinal);
			ApplyChipButtonStyle(chip.Button, active);
		}
	}

	private void OnGenderChipPressed(string value)
	{
		_selectedGenderValue = string.Equals(_selectedGenderValue, value, StringComparison.Ordinal) ? string.Empty : value;
		ApplyGenderChipSelection();
	}

	private void ApplyGenderChipSelection()
	{
		foreach (OptionChip chip in _genderChipButtons)
		{
			bool active = string.Equals(chip.Value, _selectedGenderValue, StringComparison.Ordinal);
			ApplyChipButtonStyle(chip.Button, active);
		}
	}

	private void ResetGenderSelection()
	{
		_selectedGenderValue = string.Empty;
		if (_genderChipButtons.Count > 0) ApplyGenderChipSelection();
	}

	private void OnTeamColorMaskToggled(bool pressed)
	{
		UpdateOptionVisibility();
		UpdateMaskDetectedInfo();
		UpdatePipelinePreview();
	}

	private void OnRiggedHumanoidToggled(bool pressed)
	{
		if (_optRigMode != null) _optRigMode.Visible = pressed;
		UpdatePipelinePreview();
		UpdateEstimateLabels();
	}

	private void OnRigModeSelected(long index)
	{
		UpdatePipelinePreview();
		UpdateEstimateLabels();
	}

	private string GetSelectedRigMode()
	{
		if (_selectedAssetKind != ReferenceAssetKind.Character || _chkRiggedHumanoid == null || !_chkRiggedHumanoid.ButtonPressed) return "None";
		return _optRigMode != null && _optRigMode.Selected == 1 ? "Generic" : "Humanoid";
	}

	private void OnMaskColorPickerChanged(Color color)
	{
		if (_updatingMaskHex) return;
		_maskColorHex = "#" + color.ToHtml(false).ToUpperInvariant();
		_updatingMaskHex = true;
		_txtMaskColorHex.Text = _maskColorHex;
		_updatingMaskHex = false;
		UpdateMaskDetectedInfo();
	}

	private void OnMaskHexSubmitted(string newText)
	{
		ApplyMaskHexText(newText);
	}

	private void OnMaskHexFocusExited()
	{
		ApplyMaskHexText(_txtMaskColorHex.Text);
	}

	private void ApplyMaskHexText(string text)
	{
		if (_updatingMaskHex) return;
		string trimmed = (text ?? string.Empty).Trim();
		if (trimmed.Length == 0) trimmed = DefaultMaskColorHex;
		if (!trimmed.StartsWith('#')) trimmed = "#" + trimmed;
		if (!Color.HtmlIsValid(trimmed))
		{
			_updatingMaskHex = true;
			_txtMaskColorHex.Text = _maskColorHex;
			_updatingMaskHex = false;
			return;
		}
		Color color = Color.FromHtml(trimmed);
		_maskColorHex = "#" + color.ToHtml(false).ToUpperInvariant();
		if (_colorPicker.Color != color)
		{
			_updatingMaskHex = true;
			_colorPicker.Color = color;
			_updatingMaskHex = false;
		}
		_updatingMaskHex = true;
		_txtMaskColorHex.Text = _maskColorHex;
		_updatingMaskHex = false;
		UpdateMaskDetectedInfo();
	}

	private void UpdateMaskDetectedInfo()
	{
		if (_lblMaskDetectedInfo == null) return;
		bool sourceImageUploaded = _inputMode == 1
			&& !string.IsNullOrWhiteSpace(_sourceImagePath)
			&& File.Exists(_sourceImagePath)
			&& IsSupportedSourceImage(_sourceImagePath);
		bool show = sourceImageUploaded && !string.IsNullOrEmpty(_detectedMaskKey);
		_lblMaskDetectedInfo.Visible = show;
		_lblMaskDetectedInfo.Text = show ? string.Format(TranslationServer.Translate("Detected mask color: {0}"), _detectedMaskKey) : string.Empty;
	}

	private void SelectInputMode(int mode)
	{
		if (_inputMode == mode) return;
		_inputMode = mode;
		ApplyInputModeUi();
		UpdateFinalizeAssetNameHelper();
		UpdatePrimaryButtonStates();
	}

	private void ApplyInputModeUi()
	{
		bool promptMode = _inputMode == 0;
		_promptInputPanel.Visible = promptMode;
		_sourceImagePanel.Visible = !promptMode;
		ApplyChipButtonStyle(_btnPromptMode, promptMode);
		ApplyChipButtonStyle(_btnSourceImageMode, !promptMode);
		ApplyTextEditStyle(_txtSubject, 12, accentBorder: promptMode);
		if (!promptMode && !string.IsNullOrWhiteSpace(_sourceImagePath) && File.Exists(_sourceImagePath))
		{
			AutoDetectMaskColorFromSourceImage(_sourceImagePath);
		}
		UpdateOptionVisibility();
		UpdateMaskDetectedInfo();
		UpdatePipelinePreview();
	}

	private void OnSourceDropZoneGuiInput(InputEvent @event)
	{
		if (@event is InputEventMouseButton mouseButton && mouseButton.Pressed && mouseButton.ButtonIndex == MouseButton.Left)
		{
			OnBrowseSourceImagePressed();
		}
	}

	private void OnBrowseSourceImagePressed()
	{
		Error dialogError = DisplayServer.FileDialogShow(
			TranslationServer.Translate("Select Source Image"),
			PathUtils.GetProjectRoot(),
			string.Empty,
			false,
			DisplayServer.FileDialogMode.OpenFile,
			["*.png,*.webp,*.jpg,*.jpeg,*.bmp,*.tga,*.rtex ; Image Files (*.png, *.webp, *.jpg, *.jpeg, *.bmp, *.tga, *.rtex)"],
			Callable.From((bool status, string[] selectedPaths, int selectedFilterIndex) =>
			{
				if (status && selectedPaths.Length > 0)
				{
					SetSourceImagePath(selectedPaths[0]);
				}
			}));
		if (dialogError != Error.Ok)
		{
			Hud?.ShowFeedback(TranslationServer.Translate("Failed to show file dialog"));
		}
	}

	private static bool IsSupportedSourceImage(string path)
	{
		return Path.GetExtension(path).ToLowerInvariant() is ".png" or ".webp" or ".jpg" or ".jpeg" or ".bmp" or ".tga" or ".rtex";
	}

	private void SetSourceImagePath(string path)
	{
		_sourceImagePath = path ?? string.Empty;
		UpdateSourceImageUi();
		if (!string.IsNullOrWhiteSpace(_sourceImagePath) && File.Exists(_sourceImagePath) && IsSupportedSourceImage(_sourceImagePath))
		{
			AutoDetectMaskColorFromSourceImage(_sourceImagePath);
		}
		UpdateFinalizeAssetNameHelper();
		UpdatePrimaryButtonStates();
	}

	private void UpdateSourceImageUi()
	{
		bool hasPath = !string.IsNullOrWhiteSpace(_sourceImagePath);
		bool valid = hasPath && File.Exists(_sourceImagePath) && IsSupportedSourceImage(_sourceImagePath);
		bool showError = hasPath && !valid;
		_sourceDropZone.AddThemeStyleboxOverride("panel", CreateDropZoneStyle(showError));
		_sourceDropZoneHint.Visible = !valid;
		_sourceDropZoneChosen.Visible = valid;
		_lblSourceError.Visible = showError;
		if (valid)
		{
			_lblSourceFileName.Text = Path.GetFileName(_sourceImagePath);
			_lblSourceFilePath.Text = _sourceImagePath;
			_sourceThumb.Texture = LoadTexture(_sourceImagePath);
		}
		else
		{
			_lblSourceFileName.Text = string.Empty;
			_lblSourceFilePath.Text = string.Empty;
			_sourceThumb.Texture = null;
		}
		UpdateMaskDetectedInfo();
	}

	private void AutoDetectMaskColorFromSourceImage(string sourcePath)
	{
		if (string.Equals(_lastDetectedSourceImagePath, sourcePath, StringComparison.OrdinalIgnoreCase)) return;
		_lastDetectedSourceImagePath = sourcePath;
		_detectedMaskKey = string.Empty;
		string? detectedKey = GlbChromaKeyDetector.AutoDetectChromaKeyFromImage(sourcePath);
		if (string.IsNullOrEmpty(detectedKey))
		{
			UpdateMaskDetectedInfo();
			return;
		}
		string normalized = detectedKey.StartsWith('#') ? detectedKey.ToUpperInvariant() : "#" + detectedKey.ToUpperInvariant();
		if (!Color.HtmlIsValid(normalized))
		{
			UpdateMaskDetectedInfo();
			return;
		}
		Color color = Color.FromHtml(normalized);
		_maskColorHex = "#" + color.ToHtml(false).ToUpperInvariant();
		_updatingMaskHex = true;
		_colorPicker.Color = color;
		_txtMaskColorHex.Text = _maskColorHex;
		_updatingMaskHex = false;
		_detectedMaskKey = _maskColorHex;
		UpdateMaskDetectedInfo();
	}

	private void UpdatePipelinePreview()
	{
		if (_lblPipelinePreview == null) return;
		var parts = new List<string>
		{
			_inputMode == 1 ? TranslationServer.Translate("Source image") : TranslationServer.Translate("Reference image"),
			TranslationServer.Translate("3D model")
		};
		string rigMode = GetSelectedRigMode();
		if (rigMode == "Humanoid")
		{
			parts.Add(TranslationServer.Translate("Rigged humanoid"));
		}
		else if (rigMode == "Generic")
		{
			parts.Add(TranslationServer.Translate("Rigged generic"));
		}
		if (_selectedAssetKind is ReferenceAssetKind.Character or ReferenceAssetKind.Building && _chkTeamColorMask != null && _chkTeamColorMask.ButtonPressed)
		{
			parts.Add(TranslationServer.Translate("Team color mask"));
		}
		_lblPipelinePreview.Text = string.Format(TranslationServer.Translate("Pipeline: {0}"), string.Join(" → ", parts));
	}

	private void UpdateFinalizeAssetNameHelper()
	{
		if (_txtFinalizeAssetName == null || _lblAssetNameHelper == null) return;
		string raw = _txtFinalizeAssetName.Text.Trim();
		if (raw.Length == 0)
		{
			raw = _inputMode == 1
				? (_sourceImagePath.Length > 0 ? Path.GetFileNameWithoutExtension(_sourceImagePath) : string.Empty)
				: _txtSubject.Text.Trim();
		}
		if (raw.Length == 0)
		{
			_txtFinalizeAssetName.PlaceholderText = TranslationServer.Translate("e.g. orc_warrior");
			_lblAssetNameHelper.Visible = false;
			_lblAssetNameHelper.Text = string.Empty;
			return;
		}
		string cleanName = AssetFinalizeService.NormalizeAssetName(raw, "asset");
		_txtFinalizeAssetName.PlaceholderText = cleanName;
		_lblAssetNameHelper.Text = string.Format(TranslationServer.Translate("Saved as: {0}"), cleanName);
		_lblAssetNameHelper.Visible = true;
	}

	private void UpdateGenericAssetNameHelper()
	{
		if (_txtGenericAssetName == null || _lblGenericAssetNameHelper == null) return;
		string raw = _txtGenericAssetName.Text.Trim();
		if (raw.Length == 0) raw = _txtGenericSubject.Text.Trim();
		if (raw.Length == 0)
		{
			_txtGenericAssetName.PlaceholderText = TranslationServer.Translate("e.g. orc_warrior");
			_lblGenericAssetNameHelper.Visible = false;
			_lblGenericAssetNameHelper.Text = string.Empty;
			return;
		}
		string cleanName = AssetFinalizeService.NormalizeAssetName(raw, "asset");
		_txtGenericAssetName.PlaceholderText = cleanName;
		_lblGenericAssetNameHelper.Text = string.Format(TranslationServer.Translate("Saved as: {0}"), cleanName);
		_lblGenericAssetNameHelper.Visible = true;
	}

	private string Get3DPrimaryDisabledReason(bool hasWorkspace)
	{
		if (!hasWorkspace) return TranslationServer.Translate("No map workspace is open.");
		if (_inputMode == 1)
		{
			return string.IsNullOrWhiteSpace(_sourceImagePath) || !File.Exists(_sourceImagePath) || !IsSupportedSourceImage(_sourceImagePath)
				? TranslationServer.Translate("Select a source image first.")
				: string.Empty;
		}
		return _txtSubject.Text.Trim().Length == 0 ? TranslationServer.Translate("Enter a description first.") : string.Empty;
	}

	private void UpdatePrimaryButtonStates()
	{
		if (_btnAddToAssetLibrary == null) return;
		string workspacePath = MapWorkspaceService.GetActiveWorkspacePath();
		bool hasWorkspace = !string.IsNullOrWhiteSpace(workspacePath);
		string reason3D = Get3DPrimaryDisabledReason(hasWorkspace);
		_btnAddToAssetLibrary.Disabled = reason3D.Length > 0;
		_btnAddToAssetLibrary.TooltipText = reason3D.Length > 0
			? reason3D
			: TranslationServer.Translate("Generate the reference image, build the 3D model, rig it when requested, and add the result to the asset library");
		UpdateEstimateLabels();
		if (_lblPromptStatus != null)
		{
			bool showMessage = _promptStatusMessage.Length > 0 && reason3D.Length == 0;
			_lblPromptStatus.Text = showMessage ? _promptStatusMessage : reason3D;
			_lblPromptStatus.AddThemeColorOverride("font_color", showMessage ? (_promptStatusIsError ? ColorError : ColorAccentText) : ColorTextMuted);
		}
		if (_lblGenericPromptStatus != null)
		{
			bool showPromptMessage = _genericPromptStatusMessage.Length > 0 && (_genericPromptStatusIsError || _genericLiveStatusMessage.Length == 0);
			_lblGenericPromptStatus.Text = showPromptMessage ? _genericPromptStatusMessage : _genericLiveStatusMessage;
			bool isErrorStatus = showPromptMessage ? _genericPromptStatusIsError : _genericLiveStatusIsError;
			_lblGenericPromptStatus.AddThemeColorOverride("font_color", isErrorStatus ? ColorError : ColorAccentText);
		}
		bool hasModel = !string.IsNullOrWhiteSpace(_selectedTexturedOutputPath) && File.Exists(_selectedTexturedOutputPath);
		bool hasTextured = !string.IsNullOrWhiteSpace(_latestTexturedOutputPath) && File.Exists(_latestTexturedOutputPath);
		_btnImportIntoMap.Disabled = !hasModel;
		_btnImportIntoMap.TooltipText = _btnImportIntoMap.Disabled
			? TranslationServer.Translate("No generated result yet.")
			: TranslationServer.Translate("Import the selected result into the map");
		_btnOpenOutputFolder.Disabled = !(hasModel || hasTextured);
		_btnOpenOutputFolder.TooltipText = _btnOpenOutputFolder.Disabled
			? TranslationServer.Translate("No generated result yet.")
			: TranslationServer.Translate("Open the folder of the generated asset");
		bool hasGenericOutput = !string.IsNullOrWhiteSpace(_latestGenericOutputPath) && File.Exists(_latestGenericOutputPath);
		_btnGenericImportIntoMap.Disabled = !hasGenericOutput;
		_btnGenericImportIntoMap.TooltipText = _btnGenericImportIntoMap.Disabled
			? TranslationServer.Translate("No generated result yet.")
			: TranslationServer.Translate("Import the selected result into the map");
		_btnGenericOpenFolder.Disabled = !hasGenericOutput;
		_btnGenericOpenFolder.TooltipText = _btnGenericOpenFolder.Disabled
			? TranslationServer.Translate("No generated result yet.")
			: TranslationServer.Translate("Open the folder of the generated asset");
	}

	private void SetPromptStatus(string text, bool isError = false)
	{
		_promptStatusMessage = text ?? string.Empty;
		_promptStatusIsError = isError;
		UpdatePrimaryButtonStates();
	}

	private void SetGenericPromptStatus(string text, bool isError = false)
	{
		_genericPromptStatusMessage = text ?? string.Empty;
		_genericPromptStatusIsError = isError;
		UpdatePrimaryButtonStates();
	}

	private void OnAddToAssetLibraryPressed()
	{
		string workspacePath = MapWorkspaceService.GetActiveWorkspacePath();
		if (string.IsNullOrWhiteSpace(workspacePath))
		{
			SetPromptStatus(TranslationServer.Translate("No map workspace is open."), isError: true);
			return;
		}
		ReferenceAssetKind assetKind = SelectedAssetKind;
		bool isCharacter = assetKind == ReferenceAssetKind.Character;
		bool usesTeamColorMask = assetKind is ReferenceAssetKind.Character or ReferenceAssetKind.Building;
		bool sourceImageMode = _inputMode == 1;
		string sourcePath = string.Empty;
		if (sourceImageMode)
		{
			sourcePath = _sourceImagePath;
			if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath) || !IsSupportedSourceImage(sourcePath))
			{
				SetPromptStatus(TranslationServer.Translate("Select a source image first."), isError: true);
				return;
			}
			AutoDetectMaskColorFromSourceImage(sourcePath);
		}
		string rigMode = GetSelectedRigMode();
		bool riggedHumanoid = rigMode == "Humanoid";
		bool applyPlayerColor = usesTeamColorMask && _chkTeamColorMask.ButtonPressed;
		string maskColor = GetSelectedMaskColorHex();
		string requestedName = _txtFinalizeAssetName.Text.Trim();
		if (requestedName.Length == 0)
		{
			requestedName = sourceImageMode ? Path.GetFileNameWithoutExtension(sourcePath) : _txtSubject.Text.Trim();
		}
		string cleanName = AssetFinalizeService.NormalizeAssetName(requestedName, Guid.NewGuid().ToString("N"));
		if (cleanName.Length == 0)
		{
			SetPromptStatus(TranslationServer.Translate("Enter an asset name."), isError: true);
			return;
		}
		_txtFinalizeAssetName.Text = cleanName;
		string initialPrompt = string.Empty;
		if (!sourceImageMode)
		{
			initialPrompt = _txtSubject.Text.Trim();
			if (initialPrompt.Length == 0)
			{
				SetPromptStatus(TranslationServer.Translate("Enter a description first."), isError: true);
				return;
			}
		}
		Dictionary<string, IReadOnlyList<string>> promptOptionSelections = CollectSelectedOptionValues();
		Action<string>? onImported = _contextOnAssetGenerated == null
			? null
			: fileName => Callable.From(() => _contextOnAssetGenerated(fileName)).CallDeferred();
		string mapName = AssetWorkflowService.ResolveMapName(workspacePath);
		string itemId = AssetWorkflowService.QueueReference3DWorkflow(
			workspacePath,
			mapName,
			assetKind,
			sourceImageMode ? sourcePath : null,
			initialPrompt,
			riggedHumanoid,
			applyPlayerColor,
			maskColor,
			cleanName,
			onImported,
			ReferenceImageSize,
			ReferenceImageSize,
			WorkflowJobPriority.Foreground,
			promptOptionSelections: promptOptionSelections,
			rigMode: rigMode,
			regenerateReferenceAssetBlake3: _contextReferenceAssetBlake3);
		if (string.IsNullOrEmpty(itemId))
		{
			SetPromptStatus(TranslationServer.Translate("Could not queue the workflow."), isError: true);
			return;
		}
		_selectedQueueItemId = itemId;
		_txtFinalizeAssetName.Text = string.Empty;
		_txtSubject.Text = string.Empty;
		OnSubjectTextChanged();
		ResetItemViewState();
		_lastQueueListSignature = string.Empty;
		_lastQueueDetailSignature = string.Empty;
		SetPromptStatus(TranslationServer.Translate("Queued workflow."));
		ShowToast(TranslationServer.Translate("Queued workflow."));
		RefreshRuntimeState();
	}

	private void ApplyGenericTextsForWorkflow()
	{
		if (!AssetWorkflowDefinitions.TryGet(_selectedWorkflowKind, out AssetWorkflowDescriptor descriptor)) return;
		_txtGenericSubject.PlaceholderText = GetGenericHelperText(_selectedWorkflowKind);
		_genericVfxOrientationRow.Visible = descriptor.SupportsVfxOrientation;
		_genericAnimationMeshRow.Visible = descriptor.IsAnimationWorkflow;
		if (descriptor.IsAnimationWorkflow)
		{
			RefreshAnimationMeshOptions();
		}
		else
		{
			_genericAnimationMeshPreviewPanel.Visible = false;
		}
		if (string.Equals(_selectedWorkflowKind, AssetWorkflowKinds.VoiceSet, StringComparison.Ordinal))
		{
			RefreshVoiceSetOptions();
		}
		UpdateVramUi();
	}

	private void RefreshAnimationMeshOptions()
	{
		if (_txtGenericAnimationMesh == null) return;
		_animationMeshPaths.Clear();
		_animationMeshRelativePaths.Clear();
		string workspacePath = MapWorkspaceService.GetActiveWorkspacePath();
		if (!string.IsNullOrWhiteSpace(workspacePath))
		{
			string assetsDirectory = Path.Combine(workspacePath, "Assets");
			if (Directory.Exists(assetsDirectory))
			{
				try
				{
					foreach (string filePath in Directory.EnumerateFiles(assetsDirectory, "*.rmesh", SearchOption.AllDirectories).OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
					{
						_animationMeshPaths.Add(filePath);
						_animationMeshRelativePaths.Add(Path.GetRelativePath(assetsDirectory, filePath).Replace('\\', '/'));
					}
				}
				catch (Exception ex)
				{
					GameLog.LogError($"[AiAssetWorkflowDialog] Could not scan rigged meshes: {ex.Message}");
				}
			}
		}
		if (_animationMeshPaths.Count == 0)
		{
			_selectedAnimationMeshPath = string.Empty;
			_txtGenericAnimationMesh.Editable = false;
			_btnGenericAnimationMeshDropdown.Disabled = true;
			_txtGenericAnimationMesh.PlaceholderText = TranslationServer.Translate("No .rmesh models found in this map");
			_setGenericAnimationMeshValue(string.Empty);
			UpdateAnimationMeshThumbnail();
			return;
		}
		_txtGenericAnimationMesh.Editable = true;
		_btnGenericAnimationMeshDropdown.Disabled = false;
		int selectedIndex = 0;
		if (!string.IsNullOrEmpty(_selectedAnimationMeshPath))
		{
			int existingIndex = _animationMeshPaths.FindIndex(path => string.Equals(path, _selectedAnimationMeshPath, StringComparison.OrdinalIgnoreCase));
			if (existingIndex >= 0) selectedIndex = existingIndex;
		}
		_selectedAnimationMeshPath = _animationMeshPaths[selectedIndex];
		_txtGenericAnimationMesh.PlaceholderText = TranslationServer.Translate("Select .rmesh asset...");
		_setGenericAnimationMeshValue(_animationMeshRelativePaths[selectedIndex]);
		UpdateAnimationMeshThumbnail();
	}

	private void OnAnimationMeshSelected(string relativePath)
	{
		if (string.IsNullOrEmpty(relativePath)) return;
		int index = _animationMeshRelativePaths.FindIndex(path => string.Equals(path, relativePath, StringComparison.OrdinalIgnoreCase));
		if (index < 0) return;
		_selectedAnimationMeshPath = _animationMeshPaths[index];
		UpdateAnimationMeshThumbnail();
	}

	private void UpdateAnimationMeshThumbnail()
	{
		if (_genericAnimationMeshThumbnail == null) return;
		if (string.IsNullOrWhiteSpace(_selectedAnimationMeshPath) || !File.Exists(_selectedAnimationMeshPath))
		{
			_genericAnimationMeshThumbnail.Texture = null;
			_genericAnimationMeshPreviewPanel.Visible = false;
			return;
		}

		var asset = new IndexedAsset
		{
			FilePath = _selectedAnimationMeshPath,
			FileName = Path.GetFileName(_selectedAnimationMeshPath),
			Extension = Path.GetExtension(_selectedAnimationMeshPath).ToLowerInvariant(),
			LastModifiedUtc = File.GetLastWriteTimeUtc(_selectedAnimationMeshPath)
		};
		_genericAnimationMeshThumbnail.Texture = AssetThumbnailProvider.GetThumbnail(asset, isHighPriority: true);
		_genericAnimationMeshPreviewPanel.Visible = _genericAnimationMeshRow.Visible;
	}

	private void OnThumbnailGenerated(string filePath, Texture2D texture)
	{
		if (string.IsNullOrWhiteSpace(_selectedAnimationMeshPath)) return;
		if (!string.Equals(AssetThumbnailProvider.NormalizePath(_selectedAnimationMeshPath), AssetThumbnailProvider.NormalizePath(filePath), StringComparison.OrdinalIgnoreCase)) return;
		_genericAnimationMeshThumbnail.Texture = texture;
		_genericAnimationMeshPreviewPanel.Visible = _genericAnimationMeshRow.Visible;
	}

	private void OnGenericAnimationPreviewPressed()
	{
		if (!AssetWorkflowDefinitions.TryGet(_selectedWorkflowKind, out AssetWorkflowDescriptor descriptor) || !descriptor.IsAnimationWorkflow) return;
		if (string.IsNullOrWhiteSpace(_selectedAnimationMeshPath) || !File.Exists(_selectedAnimationMeshPath))
		{
			SetGenericPromptStatus(TranslationServer.Translate("Select a reference .rmesh first."), isError: true);
			return;
		}
		string? ranimPath = ResolvePreviewRanimPath();
		if (string.IsNullOrWhiteSpace(ranimPath) || !File.Exists(ranimPath))
		{
			SetGenericPromptStatus(TranslationServer.Translate("No animation result is ready to preview."), isError: true);
			return;
		}
		Hud?.OpenAnimationPreviewDialogForModelPathAndRanim(_selectedAnimationMeshPath, ranimPath);
	}

	private string? ResolvePreviewRanimPath()
	{
		AssetWorkflowItem? item = _selectedQueueItemId != null ? AssetWorkflowQueueStore.GetItem(_selectedQueueItemId) : null;
		WorkflowVersion? finalized = item?.Versions.LastOrDefault(version => string.Equals(version.Stage, AssetWorkflowService.FinalizeStage, StringComparison.Ordinal)
			&& version.OutputPath.EndsWith(".ranim", StringComparison.OrdinalIgnoreCase)
			&& File.Exists(version.OutputPath));
		if (finalized != null) return finalized.OutputPath;
		if (string.IsNullOrWhiteSpace(_latestGenericOutputPath) || !File.Exists(_latestGenericOutputPath)) return null;
		if (_latestGenericOutputPath.EndsWith(".ranim", StringComparison.OrdinalIgnoreCase)) return _latestGenericOutputPath;
		var extracted = MixamoAnimationImporter.ExtractAnimationsFromGlb(_latestGenericOutputPath);
		if (extracted.Count == 0) return null;
		string clipName = item?.Versions.LastOrDefault(version => string.Equals(version.Stage, AssetWorkflowService.AnimationMotionStage, StringComparison.Ordinal))?.Metadata.TryGetValue("ClipName", out string? storedClip) == true ? storedClip! : string.Empty;
		bool found = false;
		(string AnimationName, RealmAnimationData Data) chosen = default;
		if (!string.IsNullOrWhiteSpace(clipName))
		{
			foreach (var candidate in extracted)
			{
				if (candidate.AnimationName.Equals(clipName, StringComparison.OrdinalIgnoreCase))
				{
					chosen = candidate;
					found = true;
					break;
				}
			}
		}
		if (!found) chosen = extracted[0];
		string tempPath = Path.Combine(Path.GetTempPath(), $"realm_anim_preview_{Guid.NewGuid():N}.ranim");
		RealmAnimationSerializer.SaveToFile(tempPath, chosen.Data);
		return tempPath;
	}

	private static string GetGenericHelperText(string workflowKind)
	{
		return workflowKind switch
		{
			AssetWorkflowKinds.Decals => TranslationServer.Translate("Describe the decal you want, such as a cracked stone floor rune. A flat top-down image is generated, then finalized as a decal."),
			AssetWorkflowKinds.Tilesheets => TranslationServer.Translate("Describe the ground or surface texture, such as mossy cobblestone. A square seamless texture is generated, then finalized for terrain painting."),
			AssetWorkflowKinds.Icons => TranslationServer.Translate("Describe the icon subject, such as a roaring lion head. A clean command icon is generated, then finalized as an icon."),
			AssetWorkflowKinds.SpellSpritesheets => TranslationServer.Translate("Describe the spell effect, such as a fiery meteor burst. A 4x4 animation spritesheet is generated, then finalized for spell effects."),
			AssetWorkflowKinds.Skyboxes => TranslationServer.Translate("Describe the sky and mood, such as a stormy dusk over distant peaks. A wide panoramic sky is generated, then finalized as a skybox."),
			AssetWorkflowKinds.Ribbons => TranslationServer.Translate("Describe the particle trail, such as a golden ember stream. A horizontal ribbon texture is generated, then finalized."),
			AssetWorkflowKinds.Vfx => TranslationServer.Translate("Describe the visual effect, such as a swirling blue frost nova. Choose Radial for rings and bursts or Vertical for rising fins. The image is generated, then finalized."),
			AssetWorkflowKinds.SoundEffects => TranslationServer.Translate("Describe the sound effect, such as a heavy sword clang. A short audio clip is generated and you can play it here before adding it to the library."),
			AssetWorkflowKinds.Music => TranslationServer.Translate("Describe the music track, such as a slow heroic battle theme with drums. The track is generated and you can play it here before adding it to the library."),
			AssetWorkflowKinds.VoiceLines => TranslationServer.Translate("Describe the character and the line to speak, such as an old wizard greeting the player. Voice lines are generated and you can play them here before adding them to the library."),
			AssetWorkflowKinds.VoiceSet => TranslationServer.Translate("Describe the character's voice and the lines to speak, one line per line of text. Choose New voice set to create a reusable voice profile, or pick an existing set to generate with its saved voice. Preview results, tag event names, then add the selected clip to the set."),
			AssetWorkflowKinds.Animation => TranslationServer.Translate("Pick the reference .rmesh whose skeleton should act, then describe the motion, such as flap wings twice or wag the tail."),
			_ => TranslationServer.Translate("Describe the asset to generate, then add it to the asset library.")
		};
	}

	private void SelectVfxOrientation(int orientation)
	{
		_vfxOrientation = orientation;
		ApplyVfxOrientationSelection();
	}

	private void ApplyVfxOrientationSelection()
	{
		bool radial = _vfxOrientation == 0;
		ApplyChipButtonStyle(_btnVfxRadial, radial);
		ApplyChipButtonStyle(_btnVfxVertical, !radial);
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
			SetGenericPromptStatus(TranslationServer.Translate("Enter a description first."), isError: true);
			return;
		}
		string workspacePath = MapWorkspaceService.GetActiveWorkspacePath();
		if (string.IsNullOrWhiteSpace(workspacePath))
		{
			SetGenericPromptStatus(TranslationServer.Translate("No map workspace is open."), isError: true);
			return;
		}
		if (string.Equals(descriptor.Kind, AssetWorkflowKinds.VoiceSet, StringComparison.Ordinal))
		{
			OnVoiceSetGeneratePressed(subject, workspacePath);
			return;
		}
		string variant = descriptor.SupportsVfxOrientation
			? (_vfxOrientation == 1 ? AssetWorkflowDefinitions.VerticalVariant : AssetWorkflowDefinitions.RadialVariant)
			: string.Empty;
		string mapName = AssetWorkflowService.ResolveMapName(workspacePath);
		string requestedName = _txtGenericAssetName.Text.Trim();
		if (requestedName.Length == 0) requestedName = subject;
		string cleanAssetName = AssetFinalizeService.NormalizeAssetName(requestedName, Guid.NewGuid().ToString("N"));
		string itemId;
		if (descriptor.IsAnimationWorkflow)
		{
			string meshPath = _selectedAnimationMeshPath;
			if (string.IsNullOrWhiteSpace(meshPath) || !File.Exists(meshPath))
			{
				SetGenericPromptStatus(TranslationServer.Translate("Select a reference .rmesh first."), isError: true);
				return;
			}
			string previewMeshPath = meshPath;
			Action<string> onAnimationImported = fileName => Callable.From(() => OnAnimationFinalized(fileName, previewMeshPath)).CallDeferred();
			itemId = AssetWorkflowService.QueueAnimationWorkflow(workspacePath, mapName, meshPath, subject, cleanAssetName, onAnimationImported, WorkflowJobPriority.Foreground, regenerateReferenceAssetBlake3: _contextReferenceAssetBlake3);
		}
		else
		{
			itemId = AssetWorkflowService.QueueGenericWorkflow(descriptor.Kind, subject, variant, workspacePath, mapName, WorkflowJobPriority.Foreground, assetName: cleanAssetName, regenerateReferenceAssetBlake3: _contextReferenceAssetBlake3);
		}
		if (string.IsNullOrEmpty(itemId))
		{
			SetGenericPromptStatus(TranslationServer.Translate("Could not queue the workflow."), isError: true);
			return;
		}
		_selectedQueueItemId = itemId;
		_txtGenericSubject.Text = string.Empty;
		OnGenericSubjectTextChanged();
		ResetItemViewState();
		_lastQueueListSignature = string.Empty;
		_lastQueueDetailSignature = string.Empty;
		SetGenericPromptStatus(TranslationServer.Translate("Queued generation."));
		ShowToast(TranslationServer.Translate("Queued generation."));
		RefreshRuntimeState();
	}

	private void OnAnimationFinalized(string fileName, string meshPath)
	{
		string message = string.Format(TranslationServer.Translate("Animation ready: {0}"), fileName);
		SetGenericPromptStatus(message);
		ShowToast(message);
		string workspacePath = MapWorkspaceService.GetActiveWorkspacePath();
		if (string.IsNullOrWhiteSpace(workspacePath) || !File.Exists(meshPath)) return;
		string animPath = Path.Combine(workspacePath, "Assets", "animations", fileName);
		if (File.Exists(animPath))
		{
			Hud?.OpenAnimationPreviewDialogForModelPathAndRanim(meshPath, animPath);
		}
	}

	private void OnNoiseTextureSaved(string savedPath)
	{
		string workspacePath = MapWorkspaceService.GetActiveWorkspacePath();
		string mapName = string.IsNullOrWhiteSpace(workspacePath) ? string.Empty : AssetWorkflowService.ResolveMapName(workspacePath);
		if (!string.IsNullOrWhiteSpace(mapName))
		{
			ShowToast(string.Format(TranslationServer.Translate("Saved to {0}: {1}"), mapName, Path.GetFileName(savedPath)));
			return;
		}
		ShowToast(string.Format(TranslationServer.Translate("Saved: {0}"), Path.GetFileName(savedPath)));
	}
}
