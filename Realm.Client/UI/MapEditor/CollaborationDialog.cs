using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Realm.Client.Services;
using Realm.Client.Services.Collaboration;

namespace Realm.Client.UI.MapEditor;

[GlobalClass]
public partial class CollaborationDialog : FloatingDialogBase
{
	private CollaborationStatus _status = CollaborationStatus.InactiveStatus;
	private bool _isSubmitting;
	private string _uiMessage = string.Empty;
	private string _lastStatusKey = string.Empty;
	private string _lastConflictSignature = string.Empty;

	private Label _statusLabel = null!;
	private Label _detailLabel = null!;
	private VBoxContainer _inactiveSection = null!;
	private VBoxContainer _activeSection = null!;
	private LineEdit _remoteEdit = null!;
	private LineEdit _sessionEdit = null!;
	private Button _btnHost = null!;
	private Button _btnJoin = null!;
	private Label _sessionInfoLabel = null!;
	private Label _dataConflictLabel = null!;
	private Button _btnCopySession = null!;
	private Button _btnLeave = null!;
	private Label _conflictsHeader = null!;
	private VBoxContainer _conflictsList = null!;

	public CollaborationDialog(MapEditorHUD hud)
		: base(hud, TranslationServer.Translate("COLLABORATION"), new Vector2(620, 560))
	{
		Name = "CollaborationDialog";
		SetFooterCloseOnly(TranslationServer.Translate("CLOSE"));
		BuildControls();
	}

	private void BuildControls()
	{
		VBoxContainer scrollBody = CreateScrollBody(430);
		scrollBody.Name = "CollaborationBody_VBoxContainer";

		_statusLabel = AddLabel(scrollBody, TranslationServer.Translate("Collaboration is not active."), 13, UIStyle.ColorGold);
		_statusLabel.Name = "CollaborationStatusLabel_Label";
		_statusLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
		_statusLabel.CustomMinimumSize = new Vector2(500, 0);
		_statusLabel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		LocalizedText.Bind(_statusLabel, RenderStatusText);

		_detailLabel = AddLabel(scrollBody, string.Empty, 10, new Color(0.95f, 0.78f, 0.45f));
		_detailLabel.Name = "CollaborationDetailLabel_Label";
		_detailLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
		_detailLabel.CustomMinimumSize = new Vector2(500, 0);
		_detailLabel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		LocalizedText.Bind(_detailLabel, RenderDetailText);

		_inactiveSection = new VBoxContainer();
		_inactiveSection.Name = "InactiveSection_VBoxContainer";
		_inactiveSection.AddThemeConstantOverride("separation", 8);
		scrollBody.AddChild(_inactiveSection);

		var explanation = AddLabel(
			_inactiveSection,
			TranslationServer.Translate("Collaboration continuously syncs this map through a Git remote. Each participant pushes to a personal branch and the host merges everyone into the shared session branch. Stop collaborating at any time to stop syncing."),
			10,
			new Color(0.78f, 0.82f, 0.85f));
		explanation.Name = "CollaborationExplanation_Label";
		explanation.AutowrapMode = TextServer.AutowrapMode.WordSmart;
		explanation.CustomMinimumSize = new Vector2(500, 0);
		explanation.SizeFlagsHorizontal = SizeFlags.ExpandFill;

		AddSectionHeader(_inactiveSection, TranslationServer.Translate("REMOTE REPOSITORY"), UIStyle.ColorGold);
		_remoteEdit = new LineEdit();
		_remoteEdit.Name = "CollaborationRemoteEdit_LineEdit";
		_remoteEdit.PlaceholderText = TranslationServer.Translate("https://github.com/owner/repository.git");
		_remoteEdit.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		_remoteEdit.AddThemeFontSizeOverride("font_size", 11);
		_inactiveSection.AddChild(_remoteEdit);

		_btnHost = AddButton(
			_inactiveSection,
			TranslationServer.Translate("HOST NEW SESSION"),
			() => _ = StartHostFromInputAsync(),
			TranslationServer.Translate("Create a shared session branch that other editors join"),
			11,
			new Vector2(190, 30));
		_btnHost.Name = "CollaborationHostButton";

		AddSectionHeader(_inactiveSection, TranslationServer.Translate("JOIN SESSION"), UIStyle.ColorGold);
		_sessionEdit = new LineEdit();
		_sessionEdit.Name = "CollaborationSessionEdit_LineEdit";
		_sessionEdit.PlaceholderText = TranslationServer.Translate("Session id shared by the host");
		_sessionEdit.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		_sessionEdit.AddThemeFontSizeOverride("font_size", 11);
		_inactiveSection.AddChild(_sessionEdit);

		_btnJoin = AddButton(
			_inactiveSection,
			TranslationServer.Translate("JOIN SESSION"),
			() => _ = JoinSessionFromInputAsync(),
			TranslationServer.Translate("Join the host's shared session branch"),
			11,
			new Vector2(160, 30));
		_btnJoin.Name = "CollaborationJoinButton";

		_activeSection = new VBoxContainer();
		_activeSection.Name = "ActiveSection_VBoxContainer";
		_activeSection.AddThemeConstantOverride("separation", 8);
		_activeSection.Visible = false;
		scrollBody.AddChild(_activeSection);

		_sessionInfoLabel = AddLabel(_activeSection, string.Empty, 11, new Color(0.82f, 0.88f, 0.92f));
		_sessionInfoLabel.Name = "CollaborationSessionInfo_Label";
		_sessionInfoLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
		_sessionInfoLabel.CustomMinimumSize = new Vector2(500, 0);
		_sessionInfoLabel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		LocalizedText.Bind(_sessionInfoLabel, RenderSessionInfoText);

		_dataConflictLabel = AddLabel(_activeSection, string.Empty, 10, new Color(0.95f, 0.78f, 0.45f));
		_dataConflictLabel.Name = "CollaborationDataConflictLabel_Label";
		_dataConflictLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
		_dataConflictLabel.CustomMinimumSize = new Vector2(500, 0);
		_dataConflictLabel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		LocalizedText.Bind(_dataConflictLabel, RenderDataConflictText);

		var activeActions = new HBoxContainer();
		activeActions.Name = "CollaborationActiveActions_HBoxContainer";
		activeActions.AddThemeConstantOverride("separation", 8);
		_activeSection.AddChild(activeActions);

		_btnCopySession = AddButton(
			activeActions,
			TranslationServer.Translate("COPY SESSION ID"),
			CopySessionId,
			TranslationServer.Translate("Copy the session id so another editor can join"),
			10,
			new Vector2(150, 28));
		_btnCopySession.Name = "CollaborationCopySessionButton";

		_btnLeave = AddButton(
			activeActions,
			TranslationServer.Translate("STOP COLLABORATING"),
			RequestStopCollaborating,
			TranslationServer.Translate("Stop syncing this map and leave the collaboration session"),
			10,
			new Vector2(180, 28));
		_btnLeave.Name = "CollaborationStopButton";

		_conflictsHeader = AddSectionHeader(scrollBody, TranslationServer.Translate("UNRESOLVED CONFLICTS"), UIStyle.ColorGold);
		_conflictsHeader.Name = "CollaborationConflictsHeader";

		_conflictsList = new VBoxContainer();
		_conflictsList.Name = "CollaborationConflicts_VBoxContainer";
		_conflictsList.AddThemeConstantOverride("separation", 6);
		_conflictsList.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		scrollBody.AddChild(_conflictsList);
	}

	public void RefreshFromStatus(CollaborationStatus status)
	{
		_status = status ?? CollaborationStatus.InactiveStatus;
		string statusKey = string.Join(
			"|",
			_status.IsActive,
			_status.IsBusy,
			_status.State,
			_status.Role,
			_status.SessionId,
			_status.Participants.Count,
			_status.Conflicts.Count,
			_status.DataConflictCount,
			_status.DataConflictFiles,
			_status.Message,
			_status.LastSyncUtc?.Ticks,
			_isSubmitting,
			_uiMessage);
		string conflictSignature = string.Join(
			"|",
			_status.Conflicts.Select(conflict =>
				string.Join(",", conflict.Key, conflict.RelativePath, conflict.Kind, conflict.RemoteLabel, conflict.RemoteDeleted, conflict.LocalDeleted, conflict.RemoteFilePath)));

		bool showActive = _status.IsActive;
		if (_inactiveSection != null && GodotObject.IsInstanceValid(_inactiveSection))
		{
			_inactiveSection.Visible = !showActive;
		}

		if (_activeSection != null && GodotObject.IsInstanceValid(_activeSection))
		{
			_activeSection.Visible = showActive;
		}

		bool buttonsDisabled = _isSubmitting || _status.State == CollaborationState.Starting;
		if (_btnHost != null && GodotObject.IsInstanceValid(_btnHost)) _btnHost.Disabled = buttonsDisabled || _status.IsActive;
		if (_btnJoin != null && GodotObject.IsInstanceValid(_btnJoin)) _btnJoin.Disabled = buttonsDisabled || _status.IsActive;

		if (!string.Equals(statusKey, _lastStatusKey, StringComparison.Ordinal))
		{
			_lastStatusKey = statusKey;
			LocalizedText.RefreshAll();
		}

		if (!string.Equals(conflictSignature, _lastConflictSignature, StringComparison.Ordinal))
		{
			_lastConflictSignature = conflictSignature;
			RebuildConflictRows();
		}
	}

	private string RenderStatusText()
	{
		if (_isSubmitting)
		{
			return TranslationServer.Translate("Contacting the collaboration remote...");
		}

		if (_status.State == CollaborationState.Starting)
		{
			return TranslationServer.Translate("Starting collaboration...");
		}

		if (_status.State == CollaborationState.Error)
		{
			return TranslationServer.Translate("Collaboration could not start.");
		}

		if (!_status.IsActive)
		{
			return TranslationServer.Translate("Collaboration is not active.");
		}

		string role = _status.Role == CollaborationRole.Host
			? TranslationServer.Translate("Host")
			: TranslationServer.Translate("Participant");
		if (_status.IsBusy)
		{
			return string.Format(TranslationServer.Translate("Collaborating as {0} - syncing..."), role);
		}

		if (_status.LastSyncUtc.HasValue)
		{
			return string.Format(
				TranslationServer.Translate("Collaborating as {0} - last sync {1:HH:mm:ss}"),
				role,
				_status.LastSyncUtc.Value.ToLocalTime());
		}

		return string.Format(TranslationServer.Translate("Collaborating as {0}"), role);
	}

	private string RenderDetailText()
	{
		if (!string.IsNullOrEmpty(_uiMessage))
		{
			return _uiMessage;
		}

		if (!string.IsNullOrEmpty(_status.Message))
		{
			return _status.Message;
		}

		if (_status.State == CollaborationState.Error || (_status.IsActive && _status.Role == CollaborationRole.Host))
		{
			return _status.IsActive
				? TranslationServer.Translate("You are the host. Keep this editor open while collaborating. Running a playtest or leaving the editor stops collaboration.")
				: string.Empty;
		}

		return string.Empty;
	}

	private string RenderSessionInfoText()
	{
		if (!_status.IsActive) return string.Empty;
		string hostLine = string.Format(TranslationServer.Translate("Session: {0}"), _status.SessionId);
		string identityLine = string.Format(
			TranslationServer.Translate("You: {0} ({1})"),
			_status.DisplayName,
			_status.Identity);
		string branchLine = _status.Role == CollaborationRole.Host
			? string.Format(TranslationServer.Translate("Shared branch: {0}"), _status.SessionBranch)
			: string.Format(TranslationServer.Translate("Your branch: {0}"), _status.ParticipantBranch);
		string remoteLine = string.Format(TranslationServer.Translate("Remote: {0}"), _status.RemoteUrl);
		string participantsLine = _status.Participants.Count > 0
			? string.Format(TranslationServer.Translate("Connected participants: {0}"), string.Join(", ", _status.Participants))
			: TranslationServer.Translate("Connected participants: only you");
		return string.Join("\n", hostLine, identityLine, branchLine, remoteLine, participantsLine);
	}

	private string RenderDataConflictText()
	{
		if (_status.DataConflictCount <= 0) return string.Empty;
		return string.Format(
			TranslationServer.Translate("Automatic merge resolved conflicting data fields in {0} file(s): {1}"),
			_status.DataConflictCount,
			_status.DataConflictFiles);
	}

	private void RebuildConflictRows()
	{
		if (_conflictsList == null || !GodotObject.IsInstanceValid(_conflictsList)) return;
		foreach (Node child in _conflictsList.GetChildren())
		{
			_conflictsList.RemoveChild(child);
			child.QueueFree();
		}

		if (_status.Conflicts.Count == 0)
		{
			Label emptyLabel = AddLabel(_conflictsList, TranslationServer.Translate("No unresolved conflicts."), 10, new Color(0.7f, 0.78f, 0.72f));
			emptyLabel.Name = "CollaborationNoConflicts_Label";
			emptyLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
			emptyLabel.CustomMinimumSize = new Vector2(500, 0);
			emptyLabel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
			return;
		}

		foreach (CollaborationConflictInfo conflict in _status.Conflicts)
		{
			BuildConflictRow(conflict);
		}
	}

	private void BuildConflictRow(CollaborationConflictInfo conflict)
	{
		var panel = new PanelContainer();
		panel.Name = "CollaborationConflict_" + conflict.Key;
		panel.AddThemeStyleboxOverride("panel", UIStyle.CreateLightInnerPanel());
		panel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		_conflictsList.AddChild(panel);

		var column = new VBoxContainer();
		column.Name = "ConflictColumn_VBoxContainer";
		column.AddThemeConstantOverride("separation", 4);
		panel.AddChild(column);

		Label titleLabel = AddLabel(column, string.Empty, 12, UIStyle.ColorGold);
		titleLabel.Name = "ConflictPath_Label";
		titleLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
		titleLabel.CustomMinimumSize = new Vector2(480, 0);
		titleLabel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		LocalizedText.Bind(titleLabel, () => conflict.RelativePath);

		Label descriptionLabel = AddLabel(column, string.Empty, 10, new Color(0.92f, 0.82f, 0.65f));
		descriptionLabel.Name = "ConflictDescription_Label";
		descriptionLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
		descriptionLabel.CustomMinimumSize = new Vector2(480, 0);
		descriptionLabel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		LocalizedText.Bind(descriptionLabel, () => DescribeConflict(conflict));

		Label remoteLabel = AddLabel(
			column,
			string.Empty,
			10,
			new Color(0.75f, 0.82f, 0.88f));
		remoteLabel.Name = "ConflictRemoteLabel";
		remoteLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
		remoteLabel.CustomMinimumSize = new Vector2(480, 0);
		remoteLabel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		LocalizedText.Bind(remoteLabel, () => string.Format(TranslationServer.Translate("Remote version: {0}"), conflict.RemoteLabel));

		var actions = new HFlowContainer();
		actions.Name = "ConflictActions_HFlowContainer";
		actions.AddThemeConstantOverride("h_separation", 6);
		actions.AddThemeConstantOverride("v_separation", 6);
		column.AddChild(actions);

		bool hasRemoteFile = !conflict.RemoteDeleted && !string.IsNullOrEmpty(conflict.RemoteFilePath) && File.Exists(conflict.RemoteFilePath);
		if (hasRemoteFile)
		{
			Button openRemoteButton = AddButton(
				actions,
				TranslationServer.Translate("OPEN REMOTE FILE"),
				() => RequireHud.OpenCollaborationConflictFile(conflict, openRemote: true),
				TranslationServer.Translate("Open the remote version sidecar in the code editor"),
				10,
				new Vector2(145, 26));
			openRemoteButton.Name = "ConflictOpenRemoteButton";
			openRemoteButton.Disabled = !OperatingSystem.IsWindows();
		}

		Button openLocalButton = AddButton(
			actions,
			TranslationServer.Translate("OPEN LOCAL FILE"),
			() => RequireHud.OpenCollaborationConflictFile(conflict, openRemote: false),
			TranslationServer.Translate("Open the local file in the code editor to resolve it manually"),
			10,
			new Vector2(135, 26));
		openLocalButton.Name = "ConflictOpenLocalButton";
		openLocalButton.Disabled = !OperatingSystem.IsWindows();

		Button useLocalButton = AddButton(
			actions,
			TranslationServer.Translate("USE LOCAL FILE"),
			() => ResolveConflictWithLocal(conflict),
			TranslationServer.Translate("Keep the current local file and sync it as the resolved version."),
			10,
			new Vector2(135, 26));
		useLocalButton.Name = "ConflictUseLocalButton";

		Button useRemoteButton = AddButton(
			actions,
			TranslationServer.Translate("USE REMOTE FILE"),
			() => UseRemoteForConflict(conflict),
			TranslationServer.Translate("Replace the local file with the remote version"),
			10,
			new Vector2(145, 26));
		useRemoteButton.Name = "ConflictUseRemoteButton";
	}

	private static string DescribeConflict(CollaborationConflictInfo conflict)
	{
		return conflict.Kind switch
		{
			CollaborationConflictKind.Code => TranslationServer.Translate("Both sides edited overlapping code. Open the local and remote versions, resolve the local file, then choose USE LOCAL FILE to sync the resolution."),
			CollaborationConflictKind.Binary => TranslationServer.Translate("Both sides changed this binary file. Use USE REMOTE FILE, or edit the local file and choose USE LOCAL FILE."),
			CollaborationConflictKind.InvalidJson => TranslationServer.Translate("This JSON file could not be merged automatically. Fix the local file and choose USE LOCAL FILE, or use the remote version."),
			CollaborationConflictKind.JsonData => TranslationServer.Translate("This JSON file was deleted on one side and changed on the other. Edit the local file and choose USE LOCAL FILE, or use the remote version."),
			_ => TranslationServer.Translate("Both sides changed this file differently.")
		};
	}

	private void ResolveConflictWithLocal(CollaborationConflictInfo conflict)
	{
		CollaborationOperationResult result = GameContext.Collaboration.ResolveConflictWithLocalFile(conflict.Key);
		if (!result.Success)
		{
			_uiMessage = string.Format(TranslationServer.Translate("Could not use the local file: {0}"), result.ErrorMessage);
			RequireHud.ShowFeedback(_uiMessage);
		}
		else
		{
			_uiMessage = string.Empty;
			RequireHud.ShowFeedback(TranslationServer.Translate("The local version will be synced as the resolved version on the next sync."));
		}

		RefreshFromStatus(GameContext.Collaboration.GetStatus());
	}

	private void UseRemoteForConflict(CollaborationConflictInfo conflict)
	{
		CollaborationOperationResult result = GameContext.Collaboration.UseRemoteFileForConflict(conflict.Key);
		if (!result.Success)
		{
			_uiMessage = string.Format(TranslationServer.Translate("Could not use the remote file: {0}"), result.ErrorMessage);
			RequireHud.ShowFeedback(_uiMessage);
		}
		else
		{
			_uiMessage = string.Empty;
			RequireHud.ShowFeedback(TranslationServer.Translate("The remote version was applied to the local file."));
		}

		RefreshFromStatus(GameContext.Collaboration.GetStatus());
	}

	private async Task StartHostFromInputAsync()
	{
		if (_isSubmitting) return;
		_isSubmitting = true;
		_uiMessage = string.Empty;
		RefreshFromStatus(GameContext.Collaboration.GetStatus());
		CollaborationOperationResult result;
		try
		{
			result = await GameContext.Collaboration.StartHostAsync(_remoteEdit.Text);
		}
		finally
		{
			_isSubmitting = false;
		}

		if (!result.Success)
		{
			_uiMessage = string.Format(TranslationServer.Translate("Could not start collaboration: {0}"), result.ErrorMessage);
			RequireHud.ShowFeedback(_uiMessage);
		}
		else
		{
			_uiMessage = string.Empty;
			RequireHud.ShowFeedback(TranslationServer.Translate("Collaboration session started."));
		}

		RefreshFromStatus(GameContext.Collaboration.GetStatus());
	}

	private async Task JoinSessionFromInputAsync()
	{
		if (_isSubmitting) return;
		_isSubmitting = true;
		_uiMessage = string.Empty;
		RefreshFromStatus(GameContext.Collaboration.GetStatus());
		CollaborationOperationResult result;
		try
		{
			result = await GameContext.Collaboration.JoinSessionAsync(_remoteEdit.Text, _sessionEdit.Text);
		}
		finally
		{
			_isSubmitting = false;
		}

		if (!result.Success)
		{
			_uiMessage = string.Format(TranslationServer.Translate("Could not join collaboration: {0}"), result.ErrorMessage);
			RequireHud.ShowFeedback(_uiMessage);
		}
		else
		{
			_uiMessage = string.Empty;
			RequireHud.ShowFeedback(TranslationServer.Translate("Joined the collaboration session."));
		}

		RefreshFromStatus(GameContext.Collaboration.GetStatus());
	}

	private void CopySessionId()
	{
		if (string.IsNullOrEmpty(_status.SessionId)) return;
		DisplayServer.ClipboardSet(_status.SessionId);
		RequireHud.ShowFeedback(TranslationServer.Translate("Collaboration session id copied to the clipboard."));
	}

	private void RequestStopCollaborating()
	{
		RequireHud.ShowConfirmationDialog(
			TranslationServer.Translate("Stop collaborating? Continuous syncing stops immediately. If you are the host, other participants can no longer receive updates for this session."),
			() =>
			{
				GameContext.Collaboration.StopCollaborating();
				_uiMessage = string.Empty;
				RefreshFromStatus(GameContext.Collaboration.GetStatus());
				RequireHud.ShowFeedback(TranslationServer.Translate("Collaboration stopped."));
			},
			TranslationServer.Translate("STOP"),
			TranslationServer.Translate("STAY"));
	}
}
