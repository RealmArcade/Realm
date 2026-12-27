using System;
using System.IO;
using Godot;
using Realm.Client.Services;
using Realm.Client.Services.Collaboration;
using Realm.Client.UI.MapEditor;

namespace Realm.Client.UI;

public partial class MapEditorHUD
{
	private CollaborationDialog? _collaborationDialog;
	private bool _collaborationHooksRegistered;
	private string _lastCollaborationDataConflictSignature = string.Empty;
	private string _lastCollaborationErrorMessage = string.Empty;

	private void InitializeCollaboration()
	{
		GameContext.Collaboration.SetEditorHooks(new CollaborationEditorHooks
		{
			GetActiveMapDirectory = GetActiveEditingDirectory,
			RequestSaveEditorBuffers = RequestCollaborationSaveEditorBuffers,
			ApplyWorkspaceChanges = ApplyCollaborationWorkspaceChanges
		});
		_collaborationHooksRegistered = true;
		_lastCollaborationDataConflictSignature = string.Empty;
		_lastCollaborationErrorMessage = string.Empty;
	}

	private void ShutdownCollaborationHooks()
	{
		if (!_collaborationHooksRegistered) return;
		_collaborationHooksRegistered = false;
		GameContext.Collaboration.SetEditorHooks(null);
	}

	private bool RequestCollaborationSaveEditorBuffers()
	{
		if (!OperatingSystem.IsWindows()) return false;
		if (!GameContext.VSCode.IsVisible) return false;
		_ = GameContext.VSCode.SaveAllOpenFilesAsync();
		return true;
	}

	public bool ApplyCollaborationWorkspaceChanges(CollaborationWorkspaceChangeSet changeSet)
	{
		string editingDirectory = GetActiveEditingDirectory();
		if (string.IsNullOrEmpty(editingDirectory) || !Directory.Exists(editingDirectory)) return false;
		if (GameContext.Host == null) return false;

		try
		{
			if (changeSet.MetadataChanged)
			{
				CanonicalizeMetadataForOpen(editingDirectory);
			}

			if (changeSet.MetadataChanged || changeSet.AssetsChanged)
			{
				ViewLoadMapProperties();
				ReadMetadataAndRefreshTextures();
				UpdateMapNameHeader();
				RefreshEntityPalette();
			}

			if (changeSet.TerrainChanged)
			{
				string terrainPath = Path.Combine(editingDirectory, "terrain.json");
				if (!File.Exists(terrainPath)) return false;
				bool success = GameContext.Host.LoadMapFromFile(terrainPath, ensureGlbOptimized: false);
				if (!success) return false;
				GameContext.Host.EditorHasUnsavedChanges = false;
				GameContext.EditorService.LastTerrainSyncTime = GameContext.EditorService.GetMaxTerrainWriteTime(terrainPath);
				GameContext.EditorService.LastMetadataSyncTime = GameContext.EditorService.GetLastWriteTimeSafe(Path.Combine(editingDirectory, "metadata.json"));
			}

			if (changeSet.MetadataChanged || changeSet.TerrainChanged || changeSet.AssetsChanged || changeSet.CodeChanged)
			{
				if (OperatingSystem.IsWindows())
				{
					GameContext.VSCode.QueueWorkspaceMetadataReload();
				}

				GameContext.Host.EditorHasUnsavedChanges = false;
				UpdateMapNameHeader();
				RefreshSavedDirectoryHash();
			}

			EditorWorkspaceWatcher.ReconcileKnownFileStatesFromDisk(clearPendingChanges: true);
			EditorWorkspaceWatcher.UpdateWatchedFileTimestamps();
			return true;
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[MapEditorHUD] Applying a collaboration workspace update failed: {exception.Message}");
			return false;
		}
	}

	private void OpenCollaborationDialog()
	{
		if (_collaborationDialog == null || !GodotObject.IsInstanceValid(_collaborationDialog))
		{
			_collaborationDialog = new CollaborationDialog(this);
		}

		_collaborationDialog.OpenDialog();
		_collaborationDialog.RefreshFromStatus(GameContext.Collaboration.GetStatus());
	}

	public void UpdateCollaborationUi()
	{
		GameContext.Collaboration.ProcessMainThreadRequests();
		CollaborationStatus status = GameContext.Collaboration.GetStatus();
		_topToolbar?.UpdateCollaborationStatus(status);
		if (_collaborationDialog != null && GodotObject.IsInstanceValid(_collaborationDialog) && _collaborationDialog.IsOpen)
		{
			_collaborationDialog.RefreshFromStatus(status);
		}

		string dataConflictSignature = status.DataConflictCount > 0
			? status.DataConflictCount + "|" + status.DataConflictFiles
			: string.Empty;
		if (dataConflictSignature != _lastCollaborationDataConflictSignature)
		{
			_lastCollaborationDataConflictSignature = dataConflictSignature;
			if (status.DataConflictCount > 0)
			{
				ShowFeedback(string.Format(
					TranslationServer.Translate("Automatic merge resolved conflicting data fields in: {0}"),
					status.DataConflictFiles));
			}
		}

		string errorMessage = status.IsActive ? status.Message : string.Empty;
		if (!string.Equals(errorMessage, _lastCollaborationErrorMessage, StringComparison.Ordinal))
		{
			_lastCollaborationErrorMessage = errorMessage;
			if (errorMessage.Length > 0)
			{
				ShowFeedback(string.Format(TranslationServer.Translate("Collaboration sync problem: {0}"), errorMessage));
			}
		}
	}

	private bool StopCollaborationIfMapChanges(string? targetDirectory)
	{
		if (string.IsNullOrWhiteSpace(targetDirectory)) return true;
		CollaborationStatus status = GameContext.Collaboration.GetStatus();
		if (!status.IsActive && status.State != CollaborationState.Starting) return true;
		string currentDirectory = GetActiveEditingDirectory();
		if (string.IsNullOrWhiteSpace(currentDirectory)) return true;
		try
		{
			string currentFull = Path.GetFullPath(currentDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
			string targetFull = Path.GetFullPath(targetDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
			if (string.Equals(currentFull, targetFull, StringComparison.OrdinalIgnoreCase)) return true;
		}
		catch (Exception)
		{
			return true;
		}

		GameContext.Collaboration.StopCollaborating();
		ShowFeedback(TranslationServer.Translate("Collaboration stopped because a different map was opened."));
		return true;
	}

	public void OpenCollaborationConflictFile(CollaborationConflictInfo conflict, bool openRemote)
	{
		if (!OperatingSystem.IsWindows()) return;
		if (openRemote)
		{
			if (string.IsNullOrEmpty(conflict.RemoteFilePath) || !File.Exists(conflict.RemoteFilePath)) return;
			GameContext.VSCode.SetVisible(true);
			GameContext.VSCode.OpenAbsoluteFile(conflict.RemoteFilePath);
			return;
		}

		GameContext.VSCode.SetVisible(true);
		GameContext.VSCode.OpenFile(conflict.RelativePath);
	}
}
