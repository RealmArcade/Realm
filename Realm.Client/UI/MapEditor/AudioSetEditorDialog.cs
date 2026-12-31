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

[GlobalClass]
public partial class AudioSetEditorDialog : FloatingDialogBase
{
	public AudioSetEditorDialog() { }

	private readonly List<string> _setPaths = new();
	private string _selectedSetRelativePath = string.Empty;
	private string _selectedClipId = string.Empty;
	private AudioSetSnapshot? _currentSnapshot;
	private string? _pendingOpenSet;
	private AudioStreamPlayer _audioPlayer = null!;

	private VBoxContainer _setsList = null!;
	private PanelContainer _newSetPanel = null!;
	private LineEdit _txtNewSetName = null!;
	private LineEdit _txtNewReferencePath = null!;
	private LineEdit _txtNewInstruction = null!;
	private LineEdit _txtNewReferenceText = null!;
	private LineEdit _txtNewLanguage = null!;
	private CheckBox _chkSoundSet = null!;

	private VBoxContainer _editorPanel = null!;
	private Label _lblSetTitle = null!;
	private Label _lblProfileInfo = null!;
	private LineEdit _txtNewTags = null!;
	private VBoxContainer _clipsList = null!;
	private LineEdit _txtClipDisplayName = null!;
	private LineEdit _txtClipTranscript = null!;
	private LineEdit _txtClipTags = null!;
	private Label _lblStatus = null!;
	private Button _btnAddImported = null!;
	private Button _btnGenerateLines = null!;

	public AudioSetEditorDialog(MapEditorHUD hud)
		: base(hud, TranslationServer.Translate("Audio Sets"), new Vector2(820, 720))
	{
		_audioPlayer = new AudioStreamPlayer { Name = "AudioSetPreviewPlayer", Bus = AudioService.PreviewBusName };
		_audioPlayer.Finished += () => { };
		AddChild(_audioPlayer);
		BuildControls();
		SetFooterCloseOnly();
	}

	private void BuildControls()
	{
		BodyContainer.AddThemeConstantOverride("separation", 8);
		AddDescription(BodyContainer, TranslationServer.Translate("Create and manage voice sets and sound sets. Each set is one .raud archive. Voice sets keep a reusable voice profile and event tags on their clips."));

		var topRow = new HBoxContainer();
		topRow.AddThemeConstantOverride("separation", 8);
		BodyContainer.AddChild(topRow);
		AddButton(topRow, $"➕ {TranslationServer.Translate("New Voice Set")}", () => ShowNewSetPanel(soundSet: false), "Create a new voice set archive with a reference voice clip", 11, new Vector2(150, 28));
		AddButton(topRow, $"➕ {TranslationServer.Translate("New Sound Set")}", () => ShowNewSetPanel(soundSet: true), "Create an optional sound set archive without a voice profile", 11, new Vector2(150, 28));

		_newSetPanel = new PanelContainer();
		_newSetPanel.Name = "NewSetPanel_PanelContainer";
		_newSetPanel.Visible = false;
		_newSetPanel.AddThemeStyleboxOverride("panel", UIStyle.CreateLightInnerPanel());
		BodyContainer.AddChild(_newSetPanel);
		var newSetColumn = new VBoxContainer();
		newSetColumn.AddThemeConstantOverride("separation", 5);
		_newSetPanel.AddChild(newSetColumn);

		_txtNewSetName = AddLabeledInput(newSetColumn, TranslationServer.Translate("Set name"), "orc_grunt_voice");
		var referenceRow = new HBoxContainer();
		referenceRow.AddThemeConstantOverride("separation", 6);
		newSetColumn.AddChild(referenceRow);
		_txtNewReferencePath = AddLabeledInput(referenceRow, TranslationServer.Translate("Reference clip"), TranslationServer.Translate("Reference voice file (wav, ogg, raud), optional when created by AI"));
		_txtNewReferencePath.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
		AddButton(referenceRow, "📁", () => BrowseForFile(path => { _txtNewReferencePath.Text = path; }, new[] { "*.wav,*.ogg,*.raud ; Audio Files" }), "Browse reference clip", 11, new Vector2(36, 28));
		_txtNewInstruction = AddLabeledInput(newSetColumn, TranslationServer.Translate("Voice instruction"), TranslationServer.Translate("e.g. Deep, gravelly orc commander with a slow, menacing tone"));
		_txtNewReferenceText = AddLabeledInput(newSetColumn, TranslationServer.Translate("Reference transcript"), TranslationServer.Translate("Text spoken in the reference clip"));
		_txtNewLanguage = AddLabeledInput(newSetColumn, TranslationServer.Translate("Language"), "English");
		_chkSoundSet = new CheckBox { Name = "ChkSoundSet_CheckBox", Text = TranslationServer.Translate("Sound set (no voice profile)"), FocusMode = Control.FocusModeEnum.None };
		newSetColumn.AddChild(_chkSoundSet);
		var createRow = new HBoxContainer();
		createRow.AddThemeConstantOverride("separation", 8);
		newSetColumn.AddChild(createRow);
		AddButton(createRow, $"✔ {TranslationServer.Translate("Create Set")}", OnCreateSetPressed, "Create the archive in Assets/audio/sfx", 11, new Vector2(140, 28));
		AddButton(createRow, TranslationServer.Translate("Cancel"), () => _newSetPanel.Visible = false, "Close the new set form", 11, new Vector2(90, 28));

		var mainRow = new HBoxContainer();
		mainRow.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
		mainRow.AddThemeConstantOverride("separation", 10);
		BodyContainer.AddChild(mainRow);

		var leftColumn = new VBoxContainer();
		leftColumn.CustomMinimumSize = new Vector2(220, 0);
		leftColumn.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
		mainRow.AddChild(leftColumn);
		leftColumn.AddChild(new Label { Text = TranslationServer.Translate("Audio sets in this map"), Name = "LblSetsHeader_Label" });
		_setsList = CreateScrollBody(460);
		_setsList.Name = "SetsList_VBoxContainer";
		leftColumn.AddChild(_setsList);

		var rightScroll = CreateScrollBody(460);
		rightScroll.Name = "EditorScroll_ScrollContainer";
		rightScroll.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
		rightScroll.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
		mainRow.AddChild(rightScroll);
		_editorPanel = CreateExpandingContentColumn();
		_editorPanel.Name = "EditorPanel_VBoxContainer";
		rightScroll.AddChild(_editorPanel);

		_lblSetTitle = AddSectionHeader(_editorPanel, TranslationServer.Translate("AUDIO SET"), UIStyle.ColorGold);
		_lblProfileInfo = new Label
		{
			Name = "LblProfileInfo_Label",
			AutowrapMode = TextServer.AutowrapMode.WordSmart,
			CustomMinimumSize = new Vector2(0, 0)
		};
		_lblProfileInfo.AddThemeFontSizeOverride("font_size", 11);
		_editorPanel.AddChild(_lblProfileInfo);

		var addRow = new HBoxContainer();
		addRow.AddThemeConstantOverride("separation", 6);
		_editorPanel.AddChild(addRow);
		_btnGenerateLines = AddButton(addRow, $"✨ {TranslationServer.Translate("Generate Lines (AI)")}", OnGenerateLinesPressed, "Queue the voice set workflow with the saved profile", 11, new Vector2(170, 28));
		_btnAddImported = AddButton(addRow, $"📥 {TranslationServer.Translate("Add Audio Files")}", OnAddImportedPressed, "Add existing audio files to this set", 11, new Vector2(150, 28));
		_txtNewTags = new LineEdit { Name = "TxtNewTags_LineEdit", PlaceholderText = TranslationServer.Translate("Event tags for new clips, e.g. Select,MoveOrder,Death"), CustomMinimumSize = new Vector2(220, 28), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
		addRow.AddChild(_txtNewTags);

		_editorPanel.AddChild(new Label { Text = TranslationServer.Translate("Clips (select one to preview, tag, export or remove)"), Name = "LblClipsHeader_Label" });
		_clipsList = new VBoxContainer { Name = "ClipsList_VBoxContainer" };
		_clipsList.AddThemeConstantOverride("separation", 3);
		_editorPanel.AddChild(_clipsList);

		_editorPanel.AddChild(AddSectionHeader(_editorPanel, TranslationServer.Translate("SELECTED CLIP"), UIStyle.ColorGold));
		_txtClipDisplayName = AddLabeledInput(_editorPanel, TranslationServer.Translate("Display name"), TranslationServer.Translate("Name shown in lists; changing it keeps the stable clip ID"));
		_txtClipTranscript = AddLabeledInput(_editorPanel, TranslationServer.Translate("Transcript"), TranslationServer.Translate("Spoken line text"));
		_txtClipTags = AddLabeledInput(_editorPanel, TranslationServer.Translate("Event tags"), TranslationServer.Translate("Comma separated, e.g. Select,AttackOrder,AttackImpact,Death"));

		var clipActions = new HFlowContainer();
		clipActions.AddThemeConstantOverride("h_separation", 6);
		clipActions.AddThemeConstantOverride("v_separation", 4);
		_editorPanel.AddChild(clipActions);
		AddButton(clipActions, $"▶ {TranslationServer.Translate("Play")}", PlaySelectedClip, "Preview this clip", 11, new Vector2(80, 26));
		AddButton(clipActions, $"💾 {TranslationServer.Translate("Save Clip")}", OnSaveClipPressed, "Save display name, transcript and event tags", 11, new Vector2(104, 26));
		AddButton(clipActions, $"📤 {TranslationServer.Translate("Export .raud")}", OnExportClipPressed, "Export this clip as a single-clip .raud archive that keeps its metadata", 11, new Vector2(130, 26));
		AddButton(clipActions, $"🗑 {TranslationServer.Translate("Remove Clip")}", OnRemoveClipPressed, "Remove this clip from the set", 11, new Vector2(120, 26));

		_lblStatus = new Label { Name = "LblStatus_Label", AutowrapMode = TextServer.AutowrapMode.WordSmart };
		_lblStatus.AddThemeFontSizeOverride("font_size", 10);
		_lblStatus.AddThemeColorOverride("font_color", new Color(0.65f, 0.65f, 0.7f));
		_editorPanel.AddChild(_lblStatus);

		UpdateEditorEnabled(false);
	}

	private static LineEdit AddLabeledInput(Control parent, string label, string placeholder)
	{
		var row = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
		row.AddThemeConstantOverride("separation", 6);
		parent.AddChild(row);
		var lbl = new Label { Text = label, CustomMinimumSize = new Vector2(130, 0) };
		lbl.AddThemeFontSizeOverride("font_size", 11);
		row.AddChild(lbl);
		var edit = new LineEdit { PlaceholderText = placeholder, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(160, 28) };
		edit.AddThemeFontSizeOverride("font_size", 11);
		row.AddChild(edit);
		return edit;
	}

	private static string GetWorkspacePath() => MapWorkspaceService.GetActiveWorkspacePath();

	private static string SfxDirectory(string workspacePath) => Path.Combine(workspacePath, "Assets", "audio", "sfx");

	public override void OpenDialog()
	{
		base.OpenDialog();
		_newSetPanel.Visible = false;
		RefreshSetsList();
		if (!string.IsNullOrEmpty(_pendingOpenSet))
		{
			string pending = _pendingOpenSet;
			_pendingOpenSet = null;
			SelectSet(pending);
		}
		else if (_setPaths.Count > 0 && string.IsNullOrEmpty(_selectedSetRelativePath))
		{
			SelectSet(_setPaths[0]);
		}
	}

	public void OpenForSet(string setPath)
	{
		_pendingOpenSet = setPath;
		OpenDialog();
	}

	private void ShowNewSetPanel(bool soundSet)
	{
		_newSetPanel.Visible = true;
		_chkSoundSet.ButtonPressed = soundSet;
		_chkSoundSet.Disabled = true;
		_txtNewInstruction.Editable = !soundSet;
		_txtNewReferenceText.Editable = !soundSet;
		_txtNewSetName.GrabFocus();
	}

	private void RefreshSetsList()
	{
		foreach (Node child in _setsList.GetChildren()) child.QueueFree();
		_setPaths.Clear();
		string workspacePath = GetWorkspacePath();
		string sfxDirectory = SfxDirectory(workspacePath);
		if (Directory.Exists(sfxDirectory))
		{
			foreach (string file in Directory.EnumerateFiles(sfxDirectory, "*.raud").OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
			{
				string relative = $"Assets/audio/sfx/{Path.GetFileName(file)}";
				_setPaths.Add(relative);
				AudioSetSnapshot? snapshot = AudioSetService.LoadFile(file);
				string kind = snapshot?.Document.ArchiveKind.ToString() ?? "Unreadable";
				int clips = snapshot?.Document.Clips.Count ?? 0;
				var button = new Button
				{
					Name = "SetButton_" + Path.GetFileNameWithoutExtension(file),
					Text = $"{Path.GetFileName(file)} ({kind}, {clips} clips)",
					Alignment = HorizontalAlignment.Left,
					CustomMinimumSize = new Vector2(0, 30),
					ToggleMode = true,
					ButtonPressed = string.Equals(relative, _selectedSetRelativePath, StringComparison.OrdinalIgnoreCase)
				};
				button.AddThemeFontSizeOverride("font_size", 11);
				string captured = relative;
				button.Pressed += () => SelectSet(captured);
				_setsList.AddChild(button);
			}
		}
		if (_setPaths.Count == 0)
		{
			var empty = new Label { Text = TranslationServer.Translate("No audio sets found yet. Use New Voice Set or run the Voice Set AI workflow."), AutowrapMode = TextServer.AutowrapMode.WordSmart };
			empty.AddThemeFontSizeOverride("font_size", 10);
			_setsList.AddChild(empty);
		}
	}

	private void SelectSet(string relativePath)
	{
		_selectedSetRelativePath = relativePath ?? string.Empty;
		_selectedClipId = string.Empty;
		_currentSnapshot = null;
		foreach (Node child in _setsList.GetChildren())
		{
			if (child is Button button && button.Name.ToString().StartsWith("SetButton_", StringComparison.Ordinal))
			{
				string name = Path.GetFileNameWithoutExtension(relativePath);
				button.ButtonPressed = string.Equals(button.Name.ToString(), "SetButton_" + name, StringComparison.OrdinalIgnoreCase);
			}
		}
		ReloadCurrentSet();
	}

	private string? ResolveCurrentArchivePath()
	{
		if (string.IsNullOrWhiteSpace(_selectedSetRelativePath)) return null;
		string workspacePath = GetWorkspacePath();
		string path = Path.IsPathRooted(_selectedSetRelativePath)
			? _selectedSetRelativePath
			: Path.Combine(workspacePath, _selectedSetRelativePath.Replace('/', Path.DirectorySeparatorChar));
		return File.Exists(path) ? path : null;
	}

	private void ReloadCurrentSet()
	{
		string? archivePath = ResolveCurrentArchivePath();
		if (archivePath == null)
		{
			UpdateEditorEnabled(false);
			_lblSetTitle.Text = TranslationServer.Translate("AUDIO SET");
			_lblProfileInfo.Text = string.Empty;
			return;
		}
		_currentSnapshot = AudioSetService.LoadFile(archivePath);
		UpdateEditorEnabled(true);
		if (_currentSnapshot == null)
		{
			_lblProfileInfo.Text = TranslationServer.Translate("This archive could not be read.");
			return;
		}
		AudioSetDocument document = _currentSnapshot.Document;
		AudioVoiceProfile? profile = document.VoiceProfile;
		bool isVoiceSet = document.ArchiveKind == AudioArchiveKind.VoiceSet || profile != null;
		_lblSetTitle.Text = $"{Path.GetFileName(archivePath)} — {document.ArchiveKind}";
		_lblProfileInfo.Text = profile != null
			? $"{TranslationServer.Translate("Voice profile")}: {profile.ProfileId}\n" +
			  $"{TranslationServer.Translate("Model")}: {profile.ModelId} ({profile.ModelKind})\n" +
			  $"{TranslationServer.Translate("Language")}: {profile.Language}\n" +
			  $"{TranslationServer.Translate("Instruction")}: {profile.Instruction}\n" +
			  $"{TranslationServer.Translate("Reference clip")}: {profile.ReferenceEntry} / {profile.ReferenceClipId}\n" +
			  $"{TranslationServer.Translate("Reference text")}: {profile.ReferenceText}"
			: TranslationServer.Translate("This audio set has no voice profile (sound set or single clip).");
		_btnGenerateLines.Visible = isVoiceSet;
		BuildClipsList(document);
		if (!string.IsNullOrEmpty(_selectedClipId) && document.Clips.All(clip => !string.Equals(clip.ClipId, _selectedClipId, StringComparison.OrdinalIgnoreCase)))
		{
			_selectedClipId = string.Empty;
		}
		PopulateClipEditor(document);
	}

	private void UpdateEditorEnabled(bool enabled)
	{
		_btnAddImported.Disabled = !enabled;
		_btnGenerateLines.Disabled = !enabled;
		_txtNewTags.Editable = enabled;
		if (!enabled) _btnGenerateLines.Visible = true;
	}

	private void BuildClipsList(AudioSetDocument document)
	{
		foreach (Node child in _clipsList.GetChildren()) child.QueueFree();
		if (document.Clips.Count == 0)
		{
			_clipsList.AddChild(new Label { Text = TranslationServer.Translate("This set has no clips yet.") });
			return;
		}
		foreach (AudioClipRecord clip in document.Clips)
		{
			string clipId = clip.ClipId;
			bool isSelected = string.Equals(clipId, _selectedClipId, StringComparison.OrdinalIgnoreCase);
			bool isReference = document.VoiceProfile != null && string.Equals(clipId, document.VoiceProfile.ReferenceClipId, StringComparison.OrdinalIgnoreCase);
			string tags = clip.EventTags != null && clip.EventTags.Length > 0 ? string.Join(", ", clip.EventTags) : TranslationServer.Translate("untagged");
			var row = new HBoxContainer { Name = "ClipRow_" + clipId, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
			row.AddThemeConstantOverride("separation", 4);
			var label = new Label
			{
				Text = $"{(isReference ? "🎙 " : "")}{clip.DisplayName} [{tags}] {(string.IsNullOrWhiteSpace(clip.Transcript) ? string.Empty : "— " + clip.Transcript)}",
				ClipText = true,
				TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
				SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
				TooltipText = $"ID: {clipId}\nEntry: {clip.Entry}\nSource: {clip.Source}"
			};
			label.AddThemeFontSizeOverride("font_size", 11);
			if (isSelected) label.AddThemeColorOverride("font_color", UIStyle.ColorGold);
			row.AddChild(label);
			var selectButton = new Button { Text = isSelected ? "●" : "○", TooltipText = TranslationServer.Translate("Select clip"), CustomMinimumSize = new Vector2(26, 26) };
			selectButton.Pressed += () => { _selectedClipId = clipId; ReloadCurrentSet(); };
			row.AddChild(selectButton);
			var playButton = new Button { Text = UnicodeIcons.PLAY, TooltipText = TranslationServer.Translate("Play clip"), CustomMinimumSize = new Vector2(26, 26) };
			playButton.Pressed += () => PlayClip(clip.Entry);
			row.AddChild(playButton);
			_clipsList.AddChild(row);
		}
	}

	private void PopulateClipEditor(AudioSetDocument document)
	{
		AudioClipRecord? clip = document.Clips.FirstOrDefault(candidate => string.Equals(candidate.ClipId, _selectedClipId, StringComparison.OrdinalIgnoreCase));
		_txtClipDisplayName.Text = clip?.DisplayName ?? string.Empty;
		_txtClipTranscript.Text = clip?.Transcript ?? string.Empty;
		_txtClipTags.Text = clip?.EventTags != null ? string.Join(", ", clip.EventTags) : string.Empty;
		_txtClipDisplayName.Editable = clip != null;
		_txtClipTranscript.Editable = clip != null;
		_txtClipTags.Editable = clip != null;
	}

	private void BrowseForFile(Action<string> onSelected, string[] filters)
	{
		string workspacePath = GetWorkspacePath();
		Error error = DisplayServer.FileDialogShow(
			TranslationServer.Translate("Select Audio File"),
			string.IsNullOrWhiteSpace(workspacePath) ? PathUtils.GetProjectRoot() : workspacePath,
			string.Empty,
			false,
			DisplayServer.FileDialogMode.OpenFile,
			filters,
			Callable.From((bool status, string[] selectedPaths, int selectedFilterIndex) =>
			{
				if (status && selectedPaths.Length > 0) onSelected(selectedPaths[0]);
			}));
		if (error != Error.Ok) ShowStatus(TranslationServer.Translate("Failed to show file dialog"), true);
	}

	private void OnCreateSetPressed()
	{
		string setName = _txtNewSetName.Text.Trim();
		bool soundSet = _chkSoundSet.ButtonPressed;
		EditorOperationResult result;
		if (soundSet)
		{
			string referencePath = _txtNewReferencePath.Text.Trim();
			if (referencePath.Length == 0) { ShowStatus(TranslationServer.Translate("Select at least one audio clip file for the sound set."), true); return; }
			result = GameContext.IEditorAPI.CreateSoundSet(setName, new[] { referencePath }, ParseTags(_txtNewTags.Text));
		}
		else
		{
			string referencePath = _txtNewReferencePath.Text.Trim();
			if (referencePath.Length == 0) { ShowStatus(TranslationServer.Translate("Select a reference voice clip, or use Generate Lines (AI) to create a voice profile automatically."), true); return; }
			result = GameContext.IEditorAPI.CreateVoiceSet(setName, referencePath, _txtNewInstruction.Text.Trim(), _txtNewReferenceText.Text.Trim(), string.IsNullOrWhiteSpace(_txtNewLanguage.Text) ? "English" : _txtNewLanguage.Text.Trim());
		}
		if (!result.Success) { ShowStatus(result.Error, true); return; }
		string createdRelative = $"Assets/audio/sfx/{AssetFinalizeService.NormalizeAssetName(setName, "audio_set")}.raud";
		_newSetPanel.Visible = false;
		_txtNewSetName.Text = string.Empty;
		_txtNewReferencePath.Text = string.Empty;
		RefreshSetsList();
		if (_setPaths.Contains(createdRelative, StringComparer.OrdinalIgnoreCase)) SelectSet(createdRelative);
		else if (_setPaths.Count > 0) SelectSet(_setPaths[_setPaths.Count - 1]);
		ShowStatus(TranslationServer.Translate("Audio set created."), false);
	}

	private void OnGenerateLinesPressed()
	{
		if (_currentSnapshot == null) return;
		string workspacePath = GetWorkspacePath();
		if (string.IsNullOrWhiteSpace(workspacePath)) { ShowStatus(TranslationServer.Translate("No map workspace is open."), true); return; }
		AudioVoiceProfile? profile = _currentSnapshot.Document.VoiceProfile;
		if (profile == null) { ShowStatus(TranslationServer.Translate("Only voice sets with a saved profile can generate lines."), true); return; }
		string subject = string.IsNullOrWhiteSpace(profile.Instruction) ? Path.GetFileNameWithoutExtension(_selectedSetRelativePath) : profile.Instruction;
		AiAssetGenerationLaunchResult launch = GameContext.IEditorAPI.GenerateAiAssetVoiceSet(subject, existingSetPath: _selectedSetRelativePath, eventTags: _txtNewTags.Text.Trim());
		if (!launch.Success) { ShowStatus(launch.Error, true); return; }
		ShowStatus(TranslationServer.Translate("Voice set generation queued. Preview and select the generated lines in the Asset Generator dialog, then commit them."), false);
		Hud?.OpenAiAssetWorkflowDialog(AssetWorkflowKinds.VoiceSet);
	}

	private void OnAddImportedPressed()
	{
		if (_currentSnapshot == null) return;
		string setPath = _selectedSetRelativePath;
		string expectedRevision = _currentSnapshot.Revision;
		string[] tags = ParseTags(_txtNewTags.Text);
		string workspacePath = GetWorkspacePath();
		Error error = DisplayServer.FileDialogShow(
			TranslationServer.Translate("Select Audio Files to Add"),
			string.IsNullOrWhiteSpace(workspacePath) ? PathUtils.GetProjectRoot() : workspacePath,
			string.Empty,
			true,
			DisplayServer.FileDialogMode.OpenFile,
			new[] { "*.wav,*.ogg ; Audio Files (*.wav, *.ogg)" },
			Callable.From((bool status, string[] selectedPaths, int selectedFilterIndex) =>
			{
				if (!status || selectedPaths.Length == 0) return;
				string[] tagPerClip = selectedPaths.Select(_ => string.Join(",", tags)).ToArray();
				EditorOperationResult result = GameContext.IEditorAPI.AddVoiceSetLines(setPath, selectedPaths, tagPerClip, expectedRevision: expectedRevision);
				if (!result.Success) { ShowStatus(result.Error, true); return; }
				ReloadCurrentSet();
				RefreshSetsList();
				ShowStatus(TranslationServer.Translate("Clips added to the set."), false);
			}));
		if (error != Error.Ok) ShowStatus(TranslationServer.Translate("Failed to show file dialog"), true);
	}

	private void PlaySelectedClip()
	{
		AudioClipRecord? clip = _currentSnapshot?.Document.Clips.FirstOrDefault(candidate => string.Equals(candidate.ClipId, _selectedClipId, StringComparison.OrdinalIgnoreCase));
		if (clip != null) PlayClip(clip.Entry);
	}

	private void PlayClip(string entry)
	{
		string? archivePath = ResolveCurrentArchivePath();
		if (archivePath == null) return;
		AudioStream? stream = GameContext.AudioService?.LoadVoiceClipStream(archivePath, entry);
		if (stream == null) { ShowStatus(TranslationServer.Translate("Could not load this clip for playback."), true); return; }
		_audioPlayer.Stop();
		_audioPlayer.Stream = stream;
		_audioPlayer.Play();
		if (!AudioService.IsMasterVolumeAudible()) ShowStatus(AudioService.PreviewInaudibleWarning, false);
	}

	private void OnSaveClipPressed()
	{
		if (_currentSnapshot == null || string.IsNullOrEmpty(_selectedClipId)) { ShowStatus(TranslationServer.Translate("Select a clip first."), true); return; }
		string[]? tags = _txtClipTags.Text.Trim().Length == 0 ? Array.Empty<string>() : ParseTags(_txtClipTags.Text);
		EditorOperationResult result = GameContext.IEditorAPI.UpdateAudioSetClip(_selectedSetRelativePath, _selectedClipId, _txtClipDisplayName.Text.Trim(), _txtClipTranscript.Text.Trim(), tags);
		if (!result.Success) { ShowStatus(result.Error, true); return; }
		ReloadCurrentSet();
		ShowStatus(TranslationServer.Translate("Clip saved."), false);
	}

	private void OnExportClipPressed()
	{
		if (_currentSnapshot == null || string.IsNullOrEmpty(_selectedClipId)) { ShowStatus(TranslationServer.Translate("Select a clip first."), true); return; }
		string workspacePath = GetWorkspacePath();
		string suggestedName = _selectedClipId + ".raud";
		Error error = DisplayServer.FileDialogShow(
			TranslationServer.Translate("Export Clip as .raud"),
			string.IsNullOrWhiteSpace(workspacePath) ? PathUtils.GetProjectRoot() : SfxDirectory(workspacePath),
			suggestedName,
			false,
			DisplayServer.FileDialogMode.SaveFile,
			new[] { "*.raud ; Realm Audio Archive (*.raud)" },
			Callable.From((bool status, string[] selectedPaths, int selectedFilterIndex) =>
			{
				if (!status || selectedPaths.Length == 0) return;
				string outputPath = selectedPaths[0];
				if (!outputPath.EndsWith(".raud", StringComparison.OrdinalIgnoreCase)) outputPath += ".raud";
				EditorOperationResult result = GameContext.IEditorAPI.ExportAudioSetClip(_selectedSetRelativePath, _selectedClipId, outputPath);
				if (!result.Success) { ShowStatus(result.Error, true); return; }
				ShowStatus(string.Format(TranslationServer.Translate("Clip exported to {0}"), outputPath), false);
			}));
		if (error != Error.Ok) ShowStatus(TranslationServer.Translate("Failed to show file dialog"), true);
	}

	private void OnRemoveClipPressed()
	{
		if (_currentSnapshot == null || string.IsNullOrEmpty(_selectedClipId)) { ShowStatus(TranslationServer.Translate("Select a clip first."), true); return; }
		EditorOperationResult result = GameContext.IEditorAPI.RemoveAudioSetClip(_selectedSetRelativePath, _selectedClipId, _currentSnapshot.Revision);
		if (!result.Success) { ShowStatus(result.Error, true); return; }
		_selectedClipId = string.Empty;
		ReloadCurrentSet();
		RefreshSetsList();
		ShowStatus(TranslationServer.Translate("Clip removed."), false);
	}

	private static string[] ParseTags(string? text)
	{
		return (text ?? string.Empty).Split(new[] { ',', ';', '|' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
	}

	private void ShowStatus(string message, bool isError)
	{
		if (_lblStatus == null) return;
		_lblStatus.Text = message ?? string.Empty;
		_lblStatus.AddThemeColorOverride("font_color", isError ? new Color(0.95f, 0.45f, 0.4f) : new Color(0.55f, 0.85f, 0.55f));
		if (isError) Hud?.ShowFeedback(message);
	}
}
