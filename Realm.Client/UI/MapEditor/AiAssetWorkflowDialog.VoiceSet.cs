using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using Realm.Client.Core;
using Realm.Client.Services;
using Realm.EditorAPI;
using Realm.Shared.Audio;
using Realm.Shared.Generation.Workflows;

namespace Realm.Client.UI.MapEditor;

public partial class AiAssetWorkflowDialog
{
	private string SelectedVoiceSetPath => _optVoiceSet != null && _optVoiceSet.Selected > 0 && _optVoiceSet.Selected - 1 < _voiceSetArchivePaths.Count
		? _voiceSetArchivePaths[_optVoiceSet.Selected - 1]
		: string.Empty;

	private void RefreshVoiceSetOptions()
	{
		if (_optVoiceSet == null) return;
		string previous = SelectedVoiceSetPath;
		_voiceSetArchivePaths.Clear();
		_optVoiceSet.Clear();
		_optVoiceSet.AddItem(TranslationServer.Translate("New voice set (create voice profile)"));
		string workspacePath = MapWorkspaceService.GetActiveWorkspacePath();
		if (!string.IsNullOrWhiteSpace(workspacePath))
		{
			string sfxDirectory = Path.Combine(workspacePath, "Assets", "audio", "sfx");
			if (Directory.Exists(sfxDirectory))
			{
				foreach (string file in Directory.EnumerateFiles(sfxDirectory, "*.raud").OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
				{
					AudioSetSnapshot? snapshot = AudioSetService.LoadFile(file);
					if (snapshot?.Document.VoiceProfile == null) continue;
					_voiceSetArchivePaths.Add(file);
					string instruction = snapshot.Document.VoiceProfile.Instruction ?? string.Empty;
					string label = Path.GetFileNameWithoutExtension(file) + (string.IsNullOrWhiteSpace(instruction) ? string.Empty : $" — {(instruction.Length > 40 ? instruction[..40] + "..." : instruction)}");
					_optVoiceSet.AddItem(label);
				}
			}
		}
		int selectedIndex = 0;
		if (!string.IsNullOrEmpty(previous))
		{
			int existing = _voiceSetArchivePaths.FindIndex(path => string.Equals(path, previous, StringComparison.OrdinalIgnoreCase));
			if (existing >= 0) selectedIndex = existing + 1;
		}
		_optVoiceSet.Selected = selectedIndex;
		OnVoiceSetOptionSelected();
	}

	private void OnVoiceSetOptionSelected()
	{
		bool creatingNew = SelectedVoiceSetPath.Length == 0;
		if (_txtVoiceSetReference != null) _txtVoiceSetReference.Editable = creatingNew;
		if (_btnVoiceSetReference != null) _btnVoiceSetReference.Disabled = !creatingNew;
	}

	private void OnVoiceSetBrowseReferencePressed()
	{
		Error dialogError = DisplayServer.FileDialogShow(
			TranslationServer.Translate("Select Reference Voice Clip"),
			PathUtils.GetProjectRoot(),
			string.Empty,
			false,
			DisplayServer.FileDialogMode.OpenFile,
			new[] { "*.wav,*.ogg,*.raud ; Audio Files (*.wav, *.ogg, *.raud)" },
			Callable.From((bool status, string[] selectedPaths, int selectedFilterIndex) =>
			{
				if (status && selectedPaths.Length > 0 && _txtVoiceSetReference != null) _txtVoiceSetReference.Text = selectedPaths[0];
			}));
		if (dialogError != Error.Ok) Hud?.ShowFeedback(TranslationServer.Translate("Failed to show file dialog"));
	}

	private void OnVoiceSetGeneratePressed(string subject, string workspacePath)
	{
		string cleanAssetName = AssetFinalizeService.NormalizeAssetName(_txtGenericAssetName.Text.Trim(), Guid.NewGuid().ToString("N"));
		string existingSet = SelectedVoiceSetPath;
		string referencePath = existingSet.Length == 0 ? _txtVoiceSetReference.Text.Trim() : string.Empty;
		string tags = _txtVoiceSetTags.Text.Trim();
		AiAssetGenerationLaunchResult launch = GameContext.IEditorAPI.GenerateAiAssetVoiceSet(subject, existingSet, referencePath, cleanAssetName, string.Empty, tags);
		if (!launch.Success)
		{
			SetGenericPromptStatus(launch.Error, isError: true);
			return;
		}
		_selectedQueueItemId = launch.JobId;
		_txtGenericAssetName.Text = string.Empty;
		_txtGenericSubject.Text = string.Empty;
		OnGenericSubjectTextChanged();
		ResetItemViewState();
		_lastQueueListSignature = string.Empty;
		_lastQueueDetailSignature = string.Empty;
		SetGenericPromptStatus(TranslationServer.Translate("Queued voice set workflow."));
		ShowToast(TranslationServer.Translate("Queued voice set workflow."));
		RefreshRuntimeState();
	}

	private void OnVoiceSetCommitPressed()
	{
		AssetWorkflowItem? item = !string.IsNullOrEmpty(_selectedQueueItemId) ? AssetWorkflowQueueStore.GetItem(_selectedQueueItemId) : null;
		if (item == null || !string.Equals(item.WorkflowKind, AssetWorkflowKinds.VoiceSet, StringComparison.Ordinal))
		{
			SetGenericPromptStatus(TranslationServer.Translate("No voice set workflow result is selected."), isError: true);
			return;
		}
		if (string.IsNullOrEmpty(_selectedGenericVersionId))
		{
			SetGenericPromptStatus(TranslationServer.Translate("Select a generated line first."), isError: true);
			return;
		}
		string tags = _txtVoiceSetTags.Text.Trim();
		EditorOperationResult result = GameContext.IEditorAPI.CommitAiVoiceSetLines(item.ItemId, string.Empty, new[] { _selectedGenericVersionId }, string.IsNullOrEmpty(tags) ? null : new[] { tags });
		if (!result.Success)
		{
			SetGenericPromptStatus(result.Error, isError: true);
			return;
		}
		SetGenericPromptStatus(TranslationServer.Translate("Selected line added to the voice set."));
		ShowToast(TranslationServer.Translate("Selected line added to the voice set."));
		ContextAudioService()?.InvalidateAudioSet(item.Options.TryGetValue("VoiceSetArchivePath", out string? archivePath) ? archivePath : string.Empty);
		RefreshRuntimeState();
	}

	private static AudioService? ContextAudioService() => GameContext.AudioService;
}
