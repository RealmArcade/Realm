using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Godot;
using Realm.Client.Core;
using Realm.Client.Services;
using Realm.Client.Utils;
using Realm.Shared;
using Realm.Shared.Audio;
using Realm.Shared.Generation.Workflows;
using Realm.Shared.ModelOptimization;

namespace Realm.Client.UI.MapEditor;

public partial class AiAssetWorkflowDialog
{
	private readonly List<Button> _cameraPresetButtons = new();

	private void Refresh3DState(AssetWorkflowItem? viewItem)
	{
		List<WorkflowVersion> referenceVersions = viewItem?.Versions.Where(version => version.Stage == AssetWorkflowService.ReferenceImageStage).ToList() ?? new List<WorkflowVersion>();
		if (_selectedReferenceVersionId == null || referenceVersions.All(version => !string.Equals(version.VersionId, _selectedReferenceVersionId, StringComparison.Ordinal)))
		{
			_selectedReferenceVersionId = referenceVersions.LastOrDefault()?.VersionId;
		}
		string referenceSignature = (_selectedReferenceVersionId ?? string.Empty) + "##" + string.Join("|", referenceVersions.Select(version => $"{version.VersionId}:{version.Tags}:{version.OutputPath}"));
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
		bool hasTextured = texturedVersions.Any(version => File.Exists(version.OutputPath));
		if (hasTextured && !_autoSwitchedToModels)
		{
			_autoSwitchedToModels = true;
			if (_resultsTab == 0)
			{
				_resultsTab = 1;
				ApplyResultsTabSelection();
			}
		}
		List<WorkflowVersion> finalizedVersions = viewItem?.Versions.Where(version => version.Stage == AssetWorkflowService.FinalizeStage).ToList() ?? new List<WorkflowVersion>();
		string finalizeSignature = string.Join("|", finalizedVersions.Select(version => $"{version.VersionId}:{version.OutputPath}"));
		if (!string.Equals(finalizeSignature, _lastFinalizeSignature, StringComparison.Ordinal))
		{
			_lastFinalizeSignature = finalizeSignature;
			RebuildFinalizedOutputList(finalizedVersions, viewItem);
		}
		UpdateResultsTabButtons(referenceVersions.Count, texturedVersions.Count, finalizedVersions.Count);
		LoadFinalOutputPreview(_selectedTexturedOutputPath);
		UpdatePrimaryButtonStates();
	}

	private void RebuildReferenceGallery(List<WorkflowVersion> referenceVersions)
	{
		ClearChildren(_referenceGallery);
		_lblReferenceEmpty.Visible = referenceVersions.Count == 0;
		_referenceBodyRow.Visible = referenceVersions.Count > 0;
		for (int index = 0; index < referenceVersions.Count; index++)
		{
			WorkflowVersion version = referenceVersions[index];
			if (!File.Exists(version.OutputPath)) continue;
			string versionId = version.VersionId;
			bool isSelected = string.Equals(versionId, _selectedReferenceVersionId, StringComparison.Ordinal);
			var wrapper = new Control
			{
				Name = $"ReferenceCard_{versionId}_Control",
				CustomMinimumSize = new Vector2(0, 170),
				SizeFlagsHorizontal = SizeFlags.ExpandFill,
				MouseFilter = MouseFilterEnum.Stop,
				MouseDefaultCursorShape = CursorShape.PointingHand,
				ClipContents = true,
				TooltipText = BuildReferenceTooltip(version)
			};
			wrapper.GuiInput += @event =>
			{
				if (@event is InputEventMouseButton mouseButton && mouseButton.Pressed && mouseButton.ButtonIndex == MouseButton.Left)
				{
					OnReferenceSelected(versionId);
				}
			};
			_referenceGallery.AddChild(wrapper);
			StyleBoxFlat cardStyle = CreatePlate(isSelected ? ColorAccentTinted : ColorOptionsBackground, isSelected ? ColorAccent : ColorBorder, isSelected ? 2 : 1, 6, 0, 0);
			PanelContainer cardPanel = CreatePanel($"ReferenceCard_{versionId}_PanelContainer", cardStyle);
			cardPanel.SetAnchorsPreset(LayoutPreset.FullRect);
			cardPanel.MouseFilter = MouseFilterEnum.Ignore;
			wrapper.AddChild(cardPanel);
			var margin = new MarginContainer { Name = "ReferenceCardMargin_MarginContainer", MouseFilter = MouseFilterEnum.Ignore };
			margin.AddThemeConstantOverride("margin_left", 8);
			margin.AddThemeConstantOverride("margin_right", 8);
			margin.AddThemeConstantOverride("margin_top", 8);
			margin.AddThemeConstantOverride("margin_bottom", 6);
			cardPanel.AddChild(margin);
			var column = new VBoxContainer { Name = "ReferenceCardColumn_VBoxContainer", MouseFilter = MouseFilterEnum.Ignore };
			column.AddThemeConstantOverride("separation", 4);
			margin.AddChild(column);
			var thumb = new TextureRect
			{
				Name = $"ReferenceThumb_{versionId}_TextureRect",
				CustomMinimumSize = new Vector2(0, 118),
				SizeFlagsHorizontal = SizeFlags.ExpandFill,
				SizeFlagsVertical = SizeFlags.ExpandFill,
				ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
				StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
				MouseFilter = MouseFilterEnum.Ignore,
				Texture = LoadTexture(version.OutputPath)
			};
			column.AddChild(thumb);
			Label caption = MakeLabel(string.Format(TranslationServer.Translate("Reference {0} · {1}"), index + 1, FormatClockTime(version.CreatedUtc)), 10, isSelected ? Colors.White : ColorTextSecondary, $"ReferenceCaption_{versionId}_Label");
			caption.ClipText = true;
			caption.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
			caption.HorizontalAlignment = HorizontalAlignment.Center;
			column.AddChild(caption);
			Button deleteButton = CreateIconButton($"ReferenceCardDelete_{versionId}_Button", UnicodeIcons.TRASH, ColorError, TranslationServer.Translate("Delete reference image"));
			deleteButton.Visible = false;
			deleteButton.Pressed += () => OnDeleteReferencePressed(versionId);
			wrapper.AddChild(deleteButton);
			deleteButton.AnchorLeft = 1;
			deleteButton.AnchorRight = 1;
			deleteButton.AnchorTop = 0;
			deleteButton.AnchorBottom = 0;
			deleteButton.OffsetLeft = -32;
			deleteButton.OffsetRight = -6;
			deleteButton.OffsetTop = 6;
			deleteButton.OffsetBottom = 32;
			wrapper.MouseEntered += () =>
			{
				if (GodotObject.IsInstanceValid(deleteButton)) deleteButton.Visible = true;
			};
			wrapper.MouseExited += () =>
			{
				if (GodotObject.IsInstanceValid(deleteButton)) deleteButton.Visible = false;
			};
		}
	}

	private static string FormatClockTime(string? createdUtc)
	{
		if (DateTime.TryParse(createdUtc, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTime created))
		{
			return created.ToLocalTime().ToString("HH:mm");
		}
		return string.Empty;
	}

	private static string BuildReferenceTooltip(WorkflowVersion version)
	{
		return string.IsNullOrWhiteSpace(version.Tags) ? version.OutputPath : version.Tags;
	}

	private void OnReferenceSelected(string versionId)
	{
		if (string.Equals(_selectedReferenceVersionId, versionId, StringComparison.Ordinal)) return;
		_selectedReferenceVersionId = versionId;
		AssetWorkflowItem? selectedItem = _selectedQueueItemId != null ? AssetWorkflowQueueStore.GetItem(_selectedQueueItemId) : null;
		WorkflowVersion? referenceVersion = selectedItem?.Versions.FirstOrDefault(version => string.Equals(version.VersionId, versionId, StringComparison.Ordinal));
		if (referenceVersion != null
			&& referenceVersion.Metadata.TryGetValue("AssetKind", out string? storedKind)
			&& Enum.TryParse(storedKind, true, out ReferenceAssetKind assetKind))
		{
			ReferenceAssetKind previousAssetKind = _selectedAssetKind;
			_selectedAssetKind = assetKind;
			ApplyAssetKindTileSelection();
			ApplyAssetKindOptions(assetKind, resetRiggedHumanoid: previousAssetKind != assetKind);
			UpdatePipelinePreview();
		}
		_lastReferenceSignature = string.Empty;
		RefreshRuntimeState();
	}

	private void OnDeleteReferencePressed(string versionId)
	{
		if (_selectedQueueItemId == null) return;
		string itemId = _selectedQueueItemId;
		void ConfirmDelete()
		{
			if (!AssetWorkflowService.DeleteReferenceImage(itemId, versionId)) return;
			if (string.Equals(_selectedReferenceVersionId, versionId, StringComparison.Ordinal))
			{
				_selectedReferenceVersionId = null;
			}
			_lastReferenceSignature = string.Empty;
			RefreshRuntimeState();
		}
		if (Hud == null)
		{
			ConfirmDelete();
			return;
		}
		Hud.ShowConfirmationDialog(
			TranslationServer.Translate("Delete this reference image? The file is removed from disk."),
			ConfirmDelete,
			confirmText: TranslationServer.Translate("DELETE"),
			cancelText: TranslationServer.Translate("CANCEL"));
	}

	private void UpdateSelectedReferenceDisplay(List<WorkflowVersion> referenceVersions)
	{
		WorkflowVersion? selected = referenceVersions.FirstOrDefault(version => string.Equals(version.VersionId, _selectedReferenceVersionId, StringComparison.Ordinal));
		if (selected == null)
		{
			_selectedReferencePreview.Texture = null;
			_lblReferencePreviewLabel.Text = referenceVersions.Count == 0
				? string.Empty
				: TranslationServer.Translate("Select a reference image to preview it.");
			return;
		}
		_selectedReferencePreview.Texture = LoadTexture(selected.OutputPath);
		_lblReferencePreviewLabel.Text = string.IsNullOrWhiteSpace(selected.Tags) ? Path.GetFileName(selected.OutputPath) : selected.Tags;
	}

	private void RebuildFinalOutputList(List<WorkflowVersion> texturedVersions)
	{
		ClearChildren(_finalOutputList);
		string? previousLatest = _latestTexturedOutputPath;
		_latestTexturedOutputPath = texturedVersions.LastOrDefault(version => File.Exists(version.OutputPath))?.OutputPath;
		_modelListCount = texturedVersions.Count(version => File.Exists(version.OutputPath));
		bool followsLatest = _selectedTexturedOutputPath == null || string.Equals(_selectedTexturedOutputPath, previousLatest, StringComparison.OrdinalIgnoreCase);
		bool selectionExists = _selectedTexturedOutputPath != null && texturedVersions.Any(version => string.Equals(version.OutputPath, _selectedTexturedOutputPath, StringComparison.OrdinalIgnoreCase) && File.Exists(version.OutputPath));
		if (followsLatest || !selectionExists)
		{
			_selectedTexturedOutputPath = _latestTexturedOutputPath;
		}
		if (texturedVersions.Count == 0)
		{
			Label empty = MakeWrappedLabel(TranslationServer.Translate("No 3D models yet. A 3D Mesh workflow creates them."), 11, ColorTextMuted, 0);
			empty.Name = "ModelListEmpty_Label";
			empty.HorizontalAlignment = HorizontalAlignment.Center;
			empty.VerticalAlignment = VerticalAlignment.Center;
			empty.CustomMinimumSize = new Vector2(0, 140);
			_finalOutputList.AddChild(empty);
			return;
		}
		for (int index = texturedVersions.Count - 1; index >= 0; index--)
		{
			WorkflowVersion version = texturedVersions[index];
			string path = version.OutputPath;
			bool isSelected = string.Equals(path, _selectedTexturedOutputPath, StringComparison.OrdinalIgnoreCase);
			Control leading = CreateIconLeading($"ModelRow_{version.VersionId}", UnicodeIcons.CUBE, isSelected ? ColorAccentText : ColorTextSecondary, new Vector2(22, 22));
			PanelContainer row = CreateSelectableRow($"ModelRow_{version.VersionId}_PanelContainer", Path.GetFileName(path), FormatCreatedTime(version.CreatedUtc), isSelected, () => OnFinalOutputSelected(path), leading, null);
			row.TooltipText = path;
			_finalOutputList.AddChild(row);
		}
	}

	private void OnFinalOutputSelected(string path)
	{
		_selectedTexturedOutputPath = path;
		_lastFinalSignature = string.Empty;
		RefreshRuntimeState();
	}

	private void RebuildFinalizedOutputList(List<WorkflowVersion> finalizedVersions, AssetWorkflowItem? viewItem)
	{
		ClearChildren(_finalizedOutputList);
		if (finalizedVersions.Count == 0)
		{
			_selectedFinalizedOutputPath = null;
			AddEmptyListLabel(_finalizedOutputList, "FinalizedListEmpty_Label", TranslationServer.Translate("No finalized assets yet. Use Add to Asset Library to create one."));
			return;
		}
		_selectedFinalizedOutputPath = finalizedVersions[^1].OutputPath;
		string meta = BuildFinalizedMeta(viewItem);
		for (int index = finalizedVersions.Count - 1; index >= 0; index--)
		{
			_finalizedOutputList.AddChild(CreateFinalizedRow("FinalizedOutput", finalizedVersions[index], meta));
		}
	}

	private string BuildFinalizedMeta(AssetWorkflowItem? item)
	{
		string mapLabel = item == null || string.IsNullOrWhiteSpace(item.MapName) ? TranslationServer.Translate("Unknown map") : item.MapName;
		return $"{GetWorkflowDisplayName(_selectedWorkflowKind)} · {mapLabel}";
	}

	private PanelContainer CreateFinalizedRow(string namePrefix, WorkflowVersion version, string meta)
	{
		string path = version.OutputPath;
		Button revealButton = MakeFlatButton($"{namePrefix}Reveal_{version.VersionId}_Button", TranslationServer.Translate("Reveal"), 10, ColorAccentText, new Vector2(58, 24));
		ApplySecondaryButtonStyle(revealButton);
		revealButton.Pressed += () => RevealFileInFolder(path);
		Control leading = CreateIconLeading($"{namePrefix}Icon_{version.VersionId}", UnicodeIcons.CHECK_CIRCLE, ColorSuccess, new Vector2(22, 22));
		string subtitle = meta.Length > 0 ? $"{FormatCreatedTime(version.CreatedUtc)} · {meta}" : FormatCreatedTime(version.CreatedUtc);
		PanelContainer row = CreateSelectableRow($"{namePrefix}_{version.VersionId}_PanelContainer", Path.GetFileName(path), subtitle, false, () => { }, leading, revealButton);
		row.MouseDefaultCursorShape = CursorShape.Arrow;
		row.TooltipText = path;
		return row;
	}

	private static void AddEmptyListLabel(VBoxContainer parent, string name, string text)
	{
		var empty = new Label { Name = name, Text = text, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(0, 90), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Ignore };
		empty.AddThemeFontSizeOverride("font_size", 11);
		empty.AddThemeColorOverride("font_color", ColorTextMuted);
		parent.AddChild(empty);
	}

	private static void RevealFileInFolder(string path)
	{
		if (string.IsNullOrWhiteSpace(path)) return;
		string? directory = Path.GetDirectoryName(path);
		if (!string.IsNullOrEmpty(directory) && Directory.Exists(directory)) OS.ShellOpen(directory);
	}

	private void OnOpenOutputFolderPressed()
	{
		string? outputPath = null;
		if (_resultsTab == 2 && !string.IsNullOrWhiteSpace(_selectedFinalizedOutputPath) && File.Exists(_selectedFinalizedOutputPath))
		{
			outputPath = _selectedFinalizedOutputPath;
		}
		if (outputPath == null && !string.IsNullOrWhiteSpace(_selectedTexturedOutputPath) && File.Exists(_selectedTexturedOutputPath))
		{
			outputPath = _selectedTexturedOutputPath;
		}
		if (outputPath == null && !string.IsNullOrWhiteSpace(_selectedFinalizedOutputPath) && File.Exists(_selectedFinalizedOutputPath))
		{
			outputPath = _selectedFinalizedOutputPath;
		}
		outputPath ??= _latestTexturedOutputPath;
		RevealFileInFolder(outputPath ?? string.Empty);
	}

	private void OnGenericOpenFolderPressed()
	{
		string? outputPath = !string.IsNullOrWhiteSpace(_latestGenericOutputPath) && File.Exists(_latestGenericOutputPath)
			? _latestGenericOutputPath
			: _selectedGenericFinalizedPath;
		RevealFileInFolder(outputPath ?? string.Empty);
	}

	private void SelectCameraPreset(Button button, float yawDegrees, float pitchDegrees)
	{
		ClearActiveCameraPreset();
		_activeCameraPresetButton = button;
		ApplyChipButtonStyle(button, true);
		SetCameraPreset(yawDegrees, pitchDegrees);
	}

	private void ClearActiveCameraPreset()
	{
		if (_activeCameraPresetButton != null && GodotObject.IsInstanceValid(_activeCameraPresetButton))
		{
			ApplyChipButtonStyle(_activeCameraPresetButton, false);
		}
		_activeCameraPresetButton = null;
		foreach (Button button in _cameraPresetButtons)
		{
			if (GodotObject.IsInstanceValid(button)) ApplyChipButtonStyle(button, false);
		}
	}

	private void ShowModelPreviewEmpty(string text)
	{
		if (_modelPreviewStage != null) _modelPreviewStage.Visible = false;
		if (_modelPreviewEmptyLabel != null)
		{
			_modelPreviewEmptyLabel.Visible = true;
			_modelPreviewEmptyLabel.Text = text;
		}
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
			ShowModelPreviewEmpty(_modelListCount > 0
				? TranslationServer.Translate("Select a model to preview it.")
				: TranslationServer.Translate("No 3D model yet. Queue a 3D Mesh asset."));
			return;
		}
		if (string.Equals(path, _previewedModelPath, StringComparison.OrdinalIgnoreCase)
			&& _previewModelRoot != null
			&& GodotObject.IsInstanceValid(_previewModelRoot))
		{
			_modelPreviewStage.Visible = true;
			_modelPreviewEmptyLabel.Visible = false;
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
				ShowModelPreviewEmpty(TranslationServer.Translate("Could not preview this model."));
				return;
			}
			Node? generatedScene = document.GenerateScene(state);
			if (generatedScene is not Node3D modelRoot)
			{
				generatedScene?.QueueFree();
				GameLog.LogError($"[AiAssetWorkflowDialog] Model did not produce a 3D scene: {path}");
				_previewedModelPath = string.Empty;
				ShowModelPreviewEmpty(TranslationServer.Translate("Could not preview this model."));
				return;
			}
			_previewModelRoot = modelRoot;
			PreviewSceneRoot.AddChild(modelRoot);
			FrameCameraOnNode(modelRoot);
			ClearActiveCameraPreset();
			_modelPreviewStage.Visible = true;
			_modelPreviewEmptyLabel.Visible = false;
		}
		catch (Exception exception)
		{
			_previewedModelPath = string.Empty;
			GameLog.LogError($"[AiAssetWorkflowDialog] Failed to preview model '{path}': {exception.Message}");
			ShowModelPreviewEmpty(TranslationServer.Translate("Could not preview this model."));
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

	private void OnReferenceTabPressed()
	{
		_resultsTab = 0;
		ApplyResultsTabSelection();
	}

	private void OnModelsTabPressed()
	{
		_resultsTab = 1;
		ApplyResultsTabSelection();
	}

	private void OnFinalizedTabPressed()
	{
		_resultsTab = 2;
		ApplyResultsTabSelection();
	}

	private void ApplyResultsTabSelection()
	{
		_referenceTabContent.Visible = _resultsTab == 0;
		_modelsTabContent.Visible = _resultsTab == 1;
		_finalizedTabContent.Visible = _resultsTab == 2;
		ApplyTabButtonStyle(_btnTabReferences, _resultsTab == 0);
		ApplyTabButtonStyle(_btnTabModels, _resultsTab == 1);
		ApplyTabButtonStyle(_btnTabFinalized, _resultsTab == 2);
	}

	private void UpdateResultsTabButtons(int referenceCount, int modelCount, int finalizedCount)
	{
		_btnTabReferences.Text = string.Format(TranslationServer.Translate("References ({0})"), referenceCount);
		_btnTabModels.Text = string.Format(TranslationServer.Translate("3D models ({0})"), modelCount);
		_btnTabFinalized.Text = string.Format(TranslationServer.Translate("Finalized ({0})"), finalizedCount);
	}

	private void RefreshGenericState(AssetWorkflowItem? viewItem)
	{
		if (!AssetWorkflowDefinitions.TryGet(_selectedWorkflowKind, out AssetWorkflowDescriptor descriptor)) return;
		List<WorkflowVersion> generatedVersions = viewItem?.Versions.Where(version => string.Equals(version.Stage, descriptor.OutputStage, StringComparison.Ordinal)).ToList() ?? new List<WorkflowVersion>();
		_genericOutputCount = generatedVersions.Count;
		string outputSignature = string.Join("|", generatedVersions.Select(version => $"{version.VersionId}:{version.OutputPath}"));
		if (!string.Equals(outputSignature, _lastGenericOutputSignature, StringComparison.Ordinal))
		{
			_lastGenericOutputSignature = outputSignature;
			RebuildGenericOutputList(generatedVersions, descriptor);
		}
		List<WorkflowVersion> finalizedVersions = viewItem?.Versions.Where(version => string.Equals(version.Stage, AssetWorkflowService.FinalizeStage, StringComparison.Ordinal)).ToList() ?? new List<WorkflowVersion>();
		string finalizedSignature = string.Join("|", finalizedVersions.Select(version => $"{version.VersionId}:{version.OutputPath}"));
		if (!string.Equals(finalizedSignature, _lastGenericFinalizeSignature, StringComparison.Ordinal))
		{
			_lastGenericFinalizeSignature = finalizedSignature;
			RebuildGenericFinalizedOutputList(finalizedVersions, viewItem);
		}
		UpdateGenericLiveStatus(viewItem);
		UpdateGenericTabButtons(generatedVersions.Count, finalizedVersions.Count);
		UpdatePrimaryButtonStates();
	}

	private void UpdateGenericLiveStatus(AssetWorkflowItem? item)
	{
		_genericLiveStatusIsError = false;
		if (item == null)
		{
			_genericLiveStatusMessage = string.Empty;
			return;
		}
		if (item.Steps.Any(step => step.State == AssetWorkflowStepState.Running))
		{
			_genericLiveStatusMessage = TranslationServer.Translate("Generating...");
		}
		else if (item.Steps.Any(step => step.State == AssetWorkflowStepState.Queued))
		{
			_genericLiveStatusMessage = TranslationServer.Translate("Queued");
		}
		else if (item.Steps.Any(step => step.State == AssetWorkflowStepState.Failed))
		{
			_genericLiveStatusMessage = GetItemStatusText(item);
			_genericLiveStatusIsError = true;
		}
		else if (item.IsCancelled)
		{
			_genericLiveStatusMessage = TranslationServer.Translate("Cancelled");
		}
		else if (item.Steps.Count > 0 && item.Steps.All(step => step.State == AssetWorkflowStepState.Succeeded))
		{
			_genericLiveStatusMessage = TranslationServer.Translate("Done");
		}
		else
		{
			_genericLiveStatusMessage = string.Empty;
		}
	}

	private void RebuildGenericOutputList(List<WorkflowVersion> generatedVersions, AssetWorkflowDescriptor descriptor)
	{
		ClearChildren(_genericOutputList);
		WorkflowVersion? latest = generatedVersions.LastOrDefault(version => File.Exists(version.OutputPath));
		if (_selectedGenericVersionId == null || generatedVersions.All(version => !string.Equals(version.VersionId, _selectedGenericVersionId, StringComparison.Ordinal)))
		{
			_selectedGenericVersionId = latest?.VersionId;
		}
		WorkflowVersion? selectedVersion = generatedVersions.FirstOrDefault(version => string.Equals(version.VersionId, _selectedGenericVersionId, StringComparison.Ordinal) && File.Exists(version.OutputPath));
		_latestGenericOutputPath = selectedVersion?.OutputPath ?? latest?.OutputPath;
		if (generatedVersions.Count == 0)
		{
			AddEmptyListLabel(_genericOutputList, "GenericOutputListEmpty_Label", TranslationServer.Translate("No results yet. Generate an asset to see it here."));
		}
		for (int index = generatedVersions.Count - 1; index >= 0; index--)
		{
			WorkflowVersion version = generatedVersions[index];
			string versionId = version.VersionId;
			string path = version.OutputPath;
			bool fileExists = File.Exists(path);
			bool isSelected = string.Equals(versionId, _selectedGenericVersionId, StringComparison.Ordinal);
			Control leading = descriptor.IsImageWorkflow && fileExists
				? CreateThumbnailLeading($"GenericRow_{versionId}", path, new Vector2(56, 56))
				: CreateIconLeading($"GenericRow_{versionId}", descriptor.IsAudioWorkflow ? UnicodeIcons.AUDIO : GetWorkflowIcon(descriptor.Kind), descriptor.IsAudioWorkflow ? ColorAccentText : ColorTextSecondary, new Vector2(56, 56));
			PanelContainer row = CreateSelectableRow($"GenericOutput_{versionId}_PanelContainer", Path.GetFileName(path), FormatCreatedTime(version.CreatedUtc), isSelected, () => OnGenericOutputSelected(versionId), leading, null);
			row.TooltipText = path;
			_genericOutputList.AddChild(row);
		}
		UpdateGenericPreview(descriptor);
	}

	private void OnGenericOutputSelected(string versionId)
	{
		_selectedGenericVersionId = versionId;
		AssetWorkflowItem? item = _selectedQueueItemId != null ? AssetWorkflowQueueStore.GetItem(_selectedQueueItemId) : null;
		if (!AssetWorkflowDefinitions.TryGet(_selectedWorkflowKind, out AssetWorkflowDescriptor descriptor)) return;
		List<WorkflowVersion> generatedVersions = item?.Versions.Where(version => string.Equals(version.Stage, descriptor.OutputStage, StringComparison.Ordinal)).ToList() ?? new List<WorkflowVersion>();
		RebuildGenericOutputList(generatedVersions, descriptor);
		UpdatePrimaryButtonStates();
	}

	private void UpdateGenericPreview(AssetWorkflowDescriptor descriptor)
	{
		bool hasOutput = !string.IsNullOrWhiteSpace(_latestGenericOutputPath) && File.Exists(_latestGenericOutputPath);
		_genericPreviewEmpty.Visible = !hasOutput;
		_genericPreviewEmpty.Text = _genericOutputCount > 0
			? TranslationServer.Translate("Select a result to preview it.")
			: TranslationServer.Translate("No results yet. Generate an asset to see it here.");
		if (!hasOutput)
		{
			_genericPreview.Visible = false;
			_genericPreview.Texture = null;
			_genericAudioPanel.Visible = false;
			ResetGenericAudio();
			return;
		}
		string path = _latestGenericOutputPath!;
		if (descriptor.IsImageWorkflow)
		{
			ResetGenericAudio();
			_genericAudioPanel.Visible = false;
			_genericPreview.Texture = LoadTexture(path);
			_genericPreview.Visible = true;
			return;
		}
		if (descriptor.IsAudioWorkflow)
		{
			_genericPreview.Visible = false;
			_genericPreview.Texture = null;
			_genericAudioPanel.Visible = true;
			_lblGenericAudioName.Text = Path.GetFileName(path);
			if (!string.Equals(_genericAudioPath, path, StringComparison.OrdinalIgnoreCase))
			{
				LoadGenericAudio(path);
			}
			return;
		}
		_genericPreview.Visible = false;
		_genericAudioPanel.Visible = false;
		ResetGenericAudio();
	}

	private void RebuildGenericFinalizedOutputList(List<WorkflowVersion> finalizedVersions, AssetWorkflowItem? viewItem)
	{
		ClearChildren(_genericFinalizedOutputList);
		if (finalizedVersions.Count == 0)
		{
			_selectedGenericFinalizedPath = null;
			AddEmptyListLabel(_genericFinalizedOutputList, "GenericFinalizedListEmpty_Label", TranslationServer.Translate("No finalized assets yet. Use Add to Asset Library to create one."));
			return;
		}
		_selectedGenericFinalizedPath = finalizedVersions[^1].OutputPath;
		string meta = BuildFinalizedMeta(viewItem);
		for (int index = finalizedVersions.Count - 1; index >= 0; index--)
		{
			_genericFinalizedOutputList.AddChild(CreateFinalizedRow("GenericFinalizedOutput", finalizedVersions[index], meta));
		}
	}

	private void OnGenericResultsTabPressed()
	{
		_genericTab = 0;
		ApplyGenericTabSelection();
	}

	private void OnGenericFinalizedTabPressed()
	{
		_genericTab = 1;
		ApplyGenericTabSelection();
	}

	private void ApplyGenericTabSelection()
	{
		_genericResultsTabContent.Visible = _genericTab == 0;
		_genericFinalizedTabContent.Visible = _genericTab == 1;
		ApplyTabButtonStyle(_btnGenericTabResults, _genericTab == 0);
		ApplyTabButtonStyle(_btnGenericTabFinalized, _genericTab == 1);
	}

	private void UpdateGenericTabButtons(int resultsCount, int finalizedCount)
	{
		_btnGenericTabResults.Text = string.Format(TranslationServer.Translate("Results ({0})"), resultsCount);
		_btnGenericTabFinalized.Text = string.Format(TranslationServer.Translate("Finalized ({0})"), finalizedCount);
	}

	private void LoadGenericAudio(string path)
	{
		ResetGenericAudio();
		_genericAudioPath = path;
		try
		{
			string extension = Path.GetExtension(path).ToLowerInvariant();
			AudioStream? stream = null;
			if (extension == ".wav")
			{
				stream = AudioStreamWav.LoadFromFile(path, new Godot.Collections.Dictionary());
			}
			else if (extension == ".ogg")
			{
				var oggStream = AudioStreamOggVorbis.LoadFromFile(path);
				if (oggStream != null) oggStream.Loop = false;
				stream = oggStream;
			}
			else if (extension == ".raud")
			{
				byte[] raudBytes = File.ReadAllBytes(path);
				byte[]? oggBytes = RaudFile.GetEntry(raudBytes, null);
				if (oggBytes != null && oggBytes.Length > 0)
				{
					var oggStream = AudioStreamOggVorbis.LoadFromBuffer(oggBytes);
					if (oggStream != null)
					{
						oggStream.Loop = false;
						stream = oggStream;
					}
				}
			}
			if (stream == null)
			{
				_btnGenericAudioPlay.Disabled = true;
				_btnGenericAudioPlay.Text = TranslationServer.Translate("Play");
				UpdateGenericAudioTimeLabel();
				return;
			}
			_genericAudioStream = stream;
			_audioPlayer.Stream = stream;
			_btnGenericAudioPlay.Disabled = false;
			_btnGenericAudioPlay.Text = TranslationServer.Translate("Play");
			UpdateGenericAudioTimeLabel();
		}
		catch (Exception exception)
		{
			_btnGenericAudioPlay.Disabled = true;
			GameLog.LogError($"[AiAssetWorkflowDialog] Failed to load audio preview '{path}': {exception.Message}");
		}
	}

	private void ResetGenericAudio()
	{
		if (_audioPlayer != null)
		{
			if (_audioPlayer.Playing) _audioPlayer.Stop();
			_audioPlayer.StreamPaused = false;
			_audioPlayer.Stream = null;
		}
		_genericAudioStream = null;
		_genericAudioPath = string.Empty;
		if (_btnGenericAudioPlay != null)
		{
			_btnGenericAudioPlay.Text = TranslationServer.Translate("Play");
			_btnGenericAudioPlay.Disabled = false;
		}
		if (_lblGenericAudioTime != null) _lblGenericAudioTime.Text = "0:00 / 0:00";
		if (_lblGenericAudioName != null) _lblGenericAudioName.Text = string.Empty;
	}

	private void StopGenericAudioPlayback()
	{
		if (_audioPlayer != null)
		{
			if (_audioPlayer.Playing) _audioPlayer.Stop();
			_audioPlayer.StreamPaused = false;
		}
		if (_btnGenericAudioPlay != null && _genericAudioStream != null)
		{
			_btnGenericAudioPlay.Text = TranslationServer.Translate("Play");
		}
		UpdateGenericAudioTimeLabel();
	}

	private void OnGenericAudioPlayPressed()
	{
		if (_audioPlayer == null || _audioPlayer.Stream == null || _genericAudioStream == null) return;
		if (_audioPlayer.Playing)
		{
			_audioPlayer.StreamPaused = true;
			_btnGenericAudioPlay.Text = TranslationServer.Translate("Play");
		}
		else if (_audioPlayer.StreamPaused)
		{
			_audioPlayer.StreamPaused = false;
			_btnGenericAudioPlay.Text = TranslationServer.Translate("Pause");
		}
		else
		{
			_audioPlayer.Play();
			_btnGenericAudioPlay.Text = TranslationServer.Translate("Pause");
			if (!AudioService.IsMasterVolumeAudible())
			{
				Hud?.ShowFeedback(AudioService.PreviewInaudibleWarning);
			}
		}
		UpdateGenericAudioTimeLabel();
	}

	private void OnGenericAudioFinished()
	{
		if (_btnGenericAudioPlay != null && _genericAudioStream != null)
		{
			_btnGenericAudioPlay.Text = TranslationServer.Translate("Play");
		}
		UpdateGenericAudioTimeLabel();
	}

	private void UpdateGenericAudioTimeLabel()
	{
		if (_lblGenericAudioTime == null || _genericAudioStream == null) return;
		double total = _genericAudioStream.GetLength();
		double position = _audioPlayer != null && (_audioPlayer.Playing || _audioPlayer.StreamPaused) ? _audioPlayer.GetPlaybackPosition() : 0.0;
		string text = $"{FormatAudioTime(position)} / {FormatAudioTime(total)}";
		if (!string.Equals(_lblGenericAudioTime.Text, text, StringComparison.Ordinal))
		{
			_lblGenericAudioTime.Text = text;
		}
	}

	private static StyleBoxFlat CreateRowPlate(bool selected)
	{
		return CreatePlate(selected ? ColorAccentTinted : ColorOptionsBackground, selected ? ColorAccent : ColorSubtleBorder, 1, 6, 0, 0);
	}

	private PanelContainer CreateSelectableRow(string name, string title, string subtitle, bool selected, Action onClick, Control leading, Control? trailing)
	{
		PanelContainer row = CreatePanel(name, CreateRowPlate(selected));
		row.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		row.MouseFilter = MouseFilterEnum.Stop;
		row.MouseDefaultCursorShape = CursorShape.PointingHand;
		row.GuiInput += @event =>
		{
			if (@event is InputEventMouseButton mouseButton && mouseButton.Pressed && mouseButton.ButtonIndex == MouseButton.Left)
			{
				onClick();
			}
		};
		var margin = new MarginContainer { Name = $"{name}_Margin_MarginContainer", MouseFilter = MouseFilterEnum.Ignore };
		margin.AddThemeConstantOverride("margin_left", 8);
		margin.AddThemeConstantOverride("margin_right", 8);
		margin.AddThemeConstantOverride("margin_top", 6);
		margin.AddThemeConstantOverride("margin_bottom", 6);
		row.AddChild(margin);
		var rowBox = new HBoxContainer { Name = $"{name}_Row_HBoxContainer", MouseFilter = MouseFilterEnum.Ignore };
		rowBox.AddThemeConstantOverride("separation", 10);
		margin.AddChild(rowBox);
		leading.MouseFilter = MouseFilterEnum.Ignore;
		rowBox.AddChild(leading);
		var textColumn = new VBoxContainer { Name = $"{name}_Text_VBoxContainer", SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore };
		textColumn.AddThemeConstantOverride("separation", 1);
		rowBox.AddChild(textColumn);
		Label titleLabel = MakeLabel(title, 11, selected ? Colors.White : ColorText, $"{name}_Title_Label");
		titleLabel.ClipText = true;
		titleLabel.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
		textColumn.AddChild(titleLabel);
		if (subtitle.Length > 0)
		{
			Label subtitleLabel = MakeLabel(subtitle, 9, ColorTextMuted, $"{name}_Subtitle_Label");
			subtitleLabel.ClipText = true;
			textColumn.AddChild(subtitleLabel);
		}
		if (trailing != null)
		{
			trailing.MouseFilter = MouseFilterEnum.Stop;
			trailing.SizeFlagsVertical = SizeFlags.ShrinkCenter;
			rowBox.AddChild(trailing);
		}
		return row;
	}

	private Label CreateIconLeading(string name, string glyph, Color color, Vector2 size)
	{
		Label icon = MakeIconLabel(glyph, (int)Mathf.Clamp(size.Y * 0.6f, 10f, 18f), color, $"{name}_Icon_Label");
		icon.CustomMinimumSize = size;
		icon.HorizontalAlignment = HorizontalAlignment.Center;
		icon.VerticalAlignment = VerticalAlignment.Center;
		icon.SizeFlagsVertical = SizeFlags.ShrinkCenter;
		icon.MouseFilter = MouseFilterEnum.Ignore;
		return icon;
	}

	private Control CreateThumbnailLeading(string name, string path, Vector2 size)
	{
		PanelContainer frame = CreatePanel($"{name}_ThumbFrame_PanelContainer", CreatePlate(ColorPreviewBackground, ColorBorder, 1, 4, 0, 0));
		frame.CustomMinimumSize = size;
		frame.MouseFilter = MouseFilterEnum.Ignore;
		var thumb = new TextureRect
		{
			Name = $"{name}_Thumb_TextureRect",
			ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
			StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
			SizeFlagsHorizontal = SizeFlags.ExpandFill,
			SizeFlagsVertical = SizeFlags.ExpandFill,
			MouseFilter = MouseFilterEnum.Ignore,
			Texture = LoadTexture(path)
		};
		frame.AddChild(thumb);
		return frame;
	}

	private PanelContainer CreateChip(string name, string text, Color textColor, Color background, Color border, out Label label)
	{
		PanelContainer chip = CreatePanel(name, CreatePlate(background, border, 1, 4, 6, 2));
		label = MakeLabel(text, 9, textColor, $"{name}_Label");
		label.VerticalAlignment = VerticalAlignment.Center;
		chip.AddChild(label);
		return chip;
	}

	private Button CreateIconButton(string name, string glyph, Color iconColor, string tooltip)
	{
		var button = new Button
		{
			Name = name,
			FocusMode = FocusModeEnum.None,
			MouseDefaultCursorShape = CursorShape.PointingHand,
			TooltipText = tooltip,
			SizeFlagsVertical = SizeFlags.ShrinkCenter
		};
		Texture2D? texture = UIStyle.GetUnicodeIconTexture(glyph, 12, iconColor);
		if (texture != null)
		{
			button.Icon = texture;
			button.AddThemeConstantOverride("icon_max_width", 12);
			button.IconAlignment = HorizontalAlignment.Center;
		}
		ApplyIconButtonStyle(button, 24);
		return button;
	}
}
