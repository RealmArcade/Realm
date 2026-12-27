using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Realm.Client.Services.Collaboration;

public class CollaborationService
{
	private const int VSCodeSaveDelayMilliseconds = 650;
	private const int NormalCycleDelayMilliseconds = 1500;
	private const int ChangedCycleDelayMilliseconds = 400;
	private const int ErrorCycleDelayMilliseconds = 3000;

	private readonly object _gate = new();
	private readonly Queue<PendingMainThreadRequest> _pendingMainRequests = new();
	private CollaborationStatus _status = CollaborationStatus.InactiveStatus;
	private CollaborationEditorHooks? _hooks;
	private CollaborationSyncEngine? _engine;
	private CancellationTokenSource? _sessionCancellation;
	private Task? _workerTask;
	private Task? _stoppingWorker;
	private string _activeMapDirectory = string.Empty;
	private int _generation;
	private bool _starting;

	private enum PendingRequestKind
	{
		SaveBuffers,
		ApplyWorkspace
	}

	public CollaborationStatus GetStatus()
	{
		lock (_gate)
		{
			return _status;
		}
	}

	public void SetEditorHooks(CollaborationEditorHooks? hooks)
	{
		lock (_gate)
		{
			_hooks = hooks;
		}
	}

	public async Task<CollaborationOperationResult> StartHostAsync(string? remoteUrl)
	{
		string validationError = ValidateRemoteUrl(remoteUrl, out string normalizedRemote);
		if (validationError.Length > 0) return CollaborationOperationResult.Failed(validationError);

		CollaborationIdentity identity;
		try
		{
			identity = new CollaborationIdentityProvider().Resolve();
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			return CollaborationOperationResult.Failed("The local collaboration identity could not be created: " + exception.Message);
		}

		string sessionId = CollaborationBranchNaming.GenerateSessionId();
		StartPreparation preparation = PrepareLifecycle(
			CollaborationRole.Host,
			normalizedRemote,
			sessionId,
			identity,
			out string lifecycleError);
		if (preparation.CancellationToken == default) return CollaborationOperationResult.Failed(lifecycleError);

		return await Task.Run(async () =>
		{
			CollaborationOperationResult result = await PrepareEngineAndStartWorkerAsync(
				preparation.Generation,
				preparation.Role,
				preparation.MapDirectory,
				preparation.RemoteUrl,
				preparation.SessionId,
				preparation.Identity,
				preparation.CancellationToken).ConfigureAwait(false);
			return result;
		}).ConfigureAwait(false);
	}

	public async Task<CollaborationOperationResult> JoinSessionAsync(string? remoteUrl, string? sessionId)
	{
		string validationError = ValidateRemoteUrl(remoteUrl, out string normalizedRemote);
		if (validationError.Length > 0) return CollaborationOperationResult.Failed(validationError);
		if (!CollaborationBranchNaming.TryValidateSessionId(sessionId, out string normalizedSessionId, out string sessionError))
		{
			return CollaborationOperationResult.Failed(sessionError);
		}

		CollaborationIdentity identity;
		try
		{
			identity = new CollaborationIdentityProvider().Resolve();
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			return CollaborationOperationResult.Failed("The local collaboration identity could not be created: " + exception.Message);
		}

		StartPreparation preparation = PrepareLifecycle(
			CollaborationRole.Participant,
			normalizedRemote,
			normalizedSessionId,
			identity,
			out string lifecycleError);
		if (preparation.CancellationToken == default) return CollaborationOperationResult.Failed(lifecycleError);

		return await Task.Run(async () =>
		{
			return await PrepareEngineAndStartWorkerAsync(
				preparation.Generation,
				preparation.Role,
				preparation.MapDirectory,
				preparation.RemoteUrl,
				preparation.SessionId,
				preparation.Identity,
				preparation.CancellationToken).ConfigureAwait(false);
		}).ConfigureAwait(false);
	}

	public void StopCollaborating()
	{
		lock (_gate)
		{
			if (!_status.IsActive && !_starting && _sessionCancellation == null) return;
			_generation++;
			_starting = false;
			_sessionCancellation?.Cancel();
			_sessionCancellation = null;
			_stoppingWorker = _workerTask ?? _stoppingWorker;
			_workerTask = null;
			_engine = null;
			_activeMapDirectory = string.Empty;
			_pendingMainRequests.Clear();
			_status = CollaborationStatus.InactiveStatus;
		}
	}

	public void Shutdown()
	{
		StopCollaborating();
		lock (_gate)
		{
			_hooks = null;
		}
	}

	public void ProcessMainThreadRequests()
	{
		while (true)
		{
			PendingMainThreadRequest? request;
			lock (_gate)
			{
				if (_pendingMainRequests.Count == 0) return;
				request = _pendingMainRequests.Dequeue();
			}

			if (request.Cancellation.IsCancellationRequested)
			{
				request.Completion.TrySetResult(false);
				continue;
			}

			if (request.Kind == PendingRequestKind.SaveBuffers)
			{
				bool requested = false;
				CollaborationEditorHooks? hooks;
				lock (_gate)
				{
					hooks = _hooks;
				}

				try
				{
					requested = hooks?.RequestSaveEditorBuffers?.Invoke() ?? false;
				}
				catch (Exception exception)
				{
					GameLog.LogError($"[Collaboration] The editor buffers could not be saved before syncing: {exception.Message}");
				}

				request.Completion.TrySetResult(requested);
				continue;
			}

			bool applied = false;
			try
			{
				applied = ApplyPreparedCycleOnMainThread(request.PreparedCycle!, request.Cancellation);
			}
			catch (Exception exception)
			{
				GameLog.LogError($"[Collaboration] The collaboration update could not be applied: {exception.Message}");
			}

			request.Completion.TrySetResult(applied);
		}
	}

	public CollaborationOperationResult UseRemoteFileForConflict(string conflictKey)
	{
		CollaborationConflictInfo? conflict;
		string mapDirectory;
		string sessionId;
		CollaborationEditorHooks? hooks;
		int generation;
		lock (_gate)
		{
			if (!_status.IsActive) return CollaborationOperationResult.Failed("Collaboration is not active.");
			conflict = _status.Conflicts.FirstOrDefault(candidate => string.Equals(candidate.Key, conflictKey, StringComparison.Ordinal));
			mapDirectory = _activeMapDirectory;
			sessionId = _status.SessionId;
			hooks = _hooks;
			generation = _generation;
		}

		if (conflict == null) return CollaborationOperationResult.Failed("The conflict no longer exists.");
		if (mapDirectory.Length == 0 || hooks?.ApplyWorkspaceChanges == null)
		{
			return CollaborationOperationResult.Failed("The map editor is not available to apply the conflict resolution.");
		}

		if (!CollaborationFilePolicy.IsSynchronizedPath(conflict.RelativePath))
		{
			return CollaborationOperationResult.Failed("The conflict path is not a synchronized map file.");
		}

		CollaborationFileClass fileClass = CollaborationFilePolicy.Classify(conflict.RelativePath);
		var changes = new List<CollaborationSnapshotChange>();
		if (conflict.RemoteDeleted)
		{
			changes.Add(new CollaborationSnapshotChange
			{
				RelativePath = conflict.RelativePath,
				Delete = true,
				FileClass = fileClass
			});
		}
		else
		{
			if (string.IsNullOrEmpty(conflict.RemoteFilePath) || !File.Exists(conflict.RemoteFilePath))
			{
				return CollaborationOperationResult.Failed("The remote conflict file is no longer available.");
			}

			changes.Add(new CollaborationSnapshotChange
			{
				RelativePath = conflict.RelativePath,
				Delete = false,
				StagedFilePath = conflict.RemoteFilePath,
				FileClass = fileClass
			});
		}

		FlushAutosave();
		CollaborationWorkspaceChangeSet changeSet = BuildChangeSet(changes);
		bool previousWatcherSyncing = EditorWorkspaceWatcher.IsSyncing;
		bool previousEditorSyncing = GameContext.EditorService.IsSyncing;
		EditorWorkspaceWatcher.IsSyncing = true;
		GameContext.EditorService.IsSyncing = true;
		using var transaction = new CollaborationSnapshotTransaction(mapDirectory);
		try
		{
			if (!transaction.Apply(changes, out string applyError))
			{
				return CollaborationOperationResult.Failed(applyError);
			}

			bool reloadSuccess = false;
			try
			{
				reloadSuccess = hooks.ApplyWorkspaceChanges(changeSet);
			}
			catch (Exception exception)
			{
				GameLog.LogError($"[Collaboration] The conflict resolution could not be reloaded: {exception.Message}");
			}

			if (!reloadSuccess)
			{
				transaction.Rollback();
				try
				{
					hooks.ApplyWorkspaceChanges(changeSet);
				}
				catch (Exception)
				{
				}

				return CollaborationOperationResult.Failed("The conflict resolution could not be reloaded into the editor.");
			}

			transaction.Commit();
			new CollaborationConflictStore(CollaborationPaths.RepositoryRoot(mapDirectory)).RemoveConflict(conflictKey);
			lock (_gate)
			{
				if (generation == _generation)
				{
					_status = CopyStatus(
						_status,
						conflicts: _status.Conflicts.Where(candidate => !string.Equals(candidate.Key, conflictKey, StringComparison.Ordinal)).ToList());
				}
			}

			return CollaborationOperationResult.Succeeded(sessionId);
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			transaction.Rollback();
			return CollaborationOperationResult.Failed(exception.Message);
		}
		finally
		{
			EditorWorkspaceWatcher.IsSyncing = previousWatcherSyncing;
			GameContext.EditorService.IsSyncing = previousEditorSyncing;
		}
	}

	public CollaborationOperationResult ResolveConflictWithLocalFile(string conflictKey)
	{
		CollaborationConflictInfo? conflict;
		CollaborationSyncEngine? engine;
		string sessionId;
		lock (_gate)
		{
			if (!_status.IsActive) return CollaborationOperationResult.Failed("Collaboration is not active.");
			conflict = _status.Conflicts.FirstOrDefault(candidate => string.Equals(candidate.Key, conflictKey, StringComparison.Ordinal));
			engine = _engine;
			sessionId = _status.SessionId;
		}

		if (conflict == null) return CollaborationOperationResult.Failed("The conflict no longer exists.");
		if (engine == null) return CollaborationOperationResult.Failed("The collaboration session is not ready.");
		if (!CollaborationFilePolicy.IsSynchronizedPath(conflict.RelativePath))
		{
			return CollaborationOperationResult.Failed("The conflict path is not a synchronized map file.");
		}

		engine.MarkConflictResolvedWithLocal(conflict.RelativePath);
		return CollaborationOperationResult.Succeeded(sessionId);
	}

	private readonly record struct StartPreparation(
		int Generation,
		CollaborationRole Role,
		string MapDirectory,
		string RemoteUrl,
		string SessionId,
		CollaborationIdentity Identity,
		CancellationToken CancellationToken);

	private StartPreparation PrepareLifecycle(
		CollaborationRole role,
		string remoteUrl,
		string sessionId,
		CollaborationIdentity identity,
		out string errorMessage)
	{
		errorMessage = string.Empty;
		string mapDirectory = string.Empty;
		CollaborationEditorHooks? hooks;
		lock (_gate)
		{
			if (_starting || _status.IsActive)
			{
				errorMessage = "A collaboration session is already active.";
				return default;
			}

			hooks = _hooks;
		}

		mapDirectory = hooks?.GetActiveMapDirectory?.Invoke() ?? string.Empty;
		if (string.IsNullOrWhiteSpace(mapDirectory) || !Directory.Exists(mapDirectory))
		{
			errorMessage = "Open a map in the editor before starting collaboration.";
			return default;
		}

		mapDirectory = Path.GetFullPath(mapDirectory);
		lock (_gate)
		{
			if (_starting || _status.IsActive)
			{
				errorMessage = "A collaboration session is already active.";
				return default;
			}

			_generation++;
			int generation = _generation;
			_sessionCancellation = new CancellationTokenSource();
			CancellationToken token = _sessionCancellation.Token;
			_starting = true;
			string sessionBranch = CollaborationBranchNaming.SessionBranch(sessionId);
			_status = new CollaborationStatus
			{
				IsActive = false,
				IsBusy = false,
				Role = role,
				State = CollaborationState.Starting,
				SessionId = sessionId,
				RemoteUrl = remoteUrl,
				Identity = identity.Id,
				DisplayName = identity.DisplayName,
				SessionBranch = sessionBranch,
				ParticipantBranch = CollaborationBranchNaming.ParticipantBranch(sessionId, identity.Id),
				Message = string.Empty
			};
			return new StartPreparation(generation, role, mapDirectory, remoteUrl, sessionId, identity, token);
		}
	}

	private async Task<CollaborationOperationResult> PrepareEngineAndStartWorkerAsync(
		int generation,
		CollaborationRole role,
		string mapDirectory,
		string remoteUrl,
		string sessionId,
		CollaborationIdentity identity,
		CancellationToken cancellationToken)
	{
		try
		{
			Task? stoppingWorker;
			lock (_gate)
			{
				stoppingWorker = _stoppingWorker;
				_stoppingWorker = null;
			}

			if (stoppingWorker != null)
			{
				try
				{
					await stoppingWorker.ConfigureAwait(false);
				}
				catch (Exception)
				{
				}
			}

			cancellationToken.ThrowIfCancellationRequested();
			string repositoryRoot = CollaborationPaths.RepositoryRoot(mapDirectory);
			var setupStore = new CollaborationGitStore(Path.Combine(repositoryRoot, "repository.git"));
			string repositoryError = await setupStore.EnsureRepositoryAsync(remoteUrl, cancellationToken).ConfigureAwait(false);
			if (repositoryError.Length > 0) return FailSetup(generation, repositoryError);

			var engine = new CollaborationSyncEngine(mapDirectory, repositoryRoot, role, sessionId, identity.Id);
			if (role == CollaborationRole.Host)
			{
				await engine.InitializeHostAsync(cancellationToken).ConfigureAwait(false);
			}
			else
			{
				await engine.InitializeParticipantAsync(cancellationToken).ConfigureAwait(false);
			}

			lock (_gate)
			{
				if (generation != _generation || cancellationToken.IsCancellationRequested)
				{
					return CollaborationOperationResult.Failed("The collaboration session startup was cancelled.");
				}

				_engine = engine;
				_activeMapDirectory = mapDirectory;
				_workerTask = Task.Run(() => RunWorkerAsync(generation, engine, cancellationToken));
				_starting = false;
				_status = CopyStatus(_status, isActive: true, isBusy: false, state: CollaborationState.Active, message: string.Empty);
			}

			return CollaborationOperationResult.Succeeded(sessionId);
		}
		catch (OperationCanceledException)
		{
			return FailSetup(generation, "The collaboration session startup was cancelled.");
		}
		catch (Exception exception)
		{
			return FailSetup(generation, exception.Message);
		}
	}

	private CollaborationOperationResult FailSetup(int generation, string message)
	{
		lock (_gate)
		{
			if (generation == _generation)
			{
				_starting = false;
				_engine = null;
				_activeMapDirectory = string.Empty;
				_sessionCancellation = null;
				_workerTask = null;
				_status = CopyStatus(_status, isActive: false, isBusy: false, state: CollaborationState.Error, message: message);
			}
		}

		return CollaborationOperationResult.Failed(message);
	}

	private async Task RunWorkerAsync(int generation, CollaborationSyncEngine engine, CancellationToken cancellationToken)
	{
		try
		{
			while (!cancellationToken.IsCancellationRequested)
			{
				CycleRunResult result = await RunSingleCycleAsync(generation, engine, cancellationToken).ConfigureAwait(false);
				if (cancellationToken.IsCancellationRequested) break;
				int delay = result.Failed
					? ErrorCycleDelayMilliseconds
					: result.Changed
						? ChangedCycleDelayMilliseconds
						: NormalCycleDelayMilliseconds;
				await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
			}
		}
		catch (OperationCanceledException)
		{
		}
		catch (Exception exception)
		{
			UpdateCycleError(generation, exception.Message);
		}
	}

	private async Task<CycleRunResult> RunSingleCycleAsync(int generation, CollaborationSyncEngine engine, CancellationToken cancellationToken)
	{
		CollaborationEditorHooks? hooks;
		lock (_gate)
		{
			if (!_status.IsActive || generation != _generation) return new CycleRunResult(false, false);
			hooks = _hooks;
		}

		if (hooks == null) return new CycleRunResult(false, false);

		UpdateBusy(generation, true);
		CollaborationPreparedCycle? preparedCycle = null;
		bool stagingCleaned = false;
		try
		{
			if (OperatingSystem.IsWindows())
			{
				var saveRequest = new PendingMainThreadRequest(PendingRequestKind.SaveBuffers, null, cancellationToken);
				EnqueueMainThreadRequest(saveRequest);
				bool requestedSave = await saveRequest.Completion.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
				if (requestedSave)
				{
					await Task.Delay(VSCodeSaveDelayMilliseconds, cancellationToken).ConfigureAwait(false);
				}
			}

			preparedCycle = await engine.PrepareCycleAsync(cancellationToken).ConfigureAwait(false);
			cancellationToken.ThrowIfCancellationRequested();

			if (preparedCycle.Plan.HasApplicableChanges)
			{
				var applyRequest = new PendingMainThreadRequest(PendingRequestKind.ApplyWorkspace, preparedCycle, cancellationToken);
				EnqueueMainThreadRequest(applyRequest);
				bool applied = await applyRequest.Completion.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
				if (!applied)
				{
					engine.CleanupStagingDirectory(preparedCycle.Plan.StagingDirectory);
					stagingCleaned = true;
					UpdateCycleStatus(generation, preparedCycle, false, "The map folder changed while a collaboration update was being applied. Retrying.");
					return new CycleRunResult(false, false);
				}
			}

			await engine.CompleteCycleAsync(preparedCycle, cancellationToken).ConfigureAwait(false);
			engine.CleanupStagingDirectory(preparedCycle.Plan.StagingDirectory);
			stagingCleaned = true;
			bool hadActivity = preparedCycle.Plan.HasApplicableChanges ||
			                   preparedCycle.Plan.BranchUpdates.Count > 0 ||
			                   preparedCycle.Plan.BranchPushes.Count > 0;
			UpdateCycleStatus(generation, preparedCycle, true, string.Empty);
			return new CycleRunResult(hadActivity, false);
		}
		catch (OperationCanceledException)
		{
			if (preparedCycle != null && !stagingCleaned) engine.CleanupStagingDirectory(preparedCycle.Plan.StagingDirectory);
			throw;
		}
		catch (Exception exception)
		{
			if (preparedCycle != null && !stagingCleaned) engine.CleanupStagingDirectory(preparedCycle.Plan.StagingDirectory);
			UpdateCycleError(generation, exception.Message);
			return new CycleRunResult(false, true);
		}
		finally
		{
			UpdateBusy(generation, false);
		}
	}

	private bool ApplyPreparedCycleOnMainThread(CollaborationPreparedCycle preparedCycle, CancellationToken cancellationToken)
	{
		if (cancellationToken.IsCancellationRequested) return false;
		CollaborationEditorHooks? hooks;
		string mapDirectory;
		lock (_gate)
		{
			hooks = _hooks;
			mapDirectory = _activeMapDirectory;
		}

		if (hooks?.ApplyWorkspaceChanges == null || string.IsNullOrEmpty(mapDirectory)) return false;
		if (!Directory.Exists(mapDirectory)) return false;
		FlushAutosave();
		if (!CollaborationWorkspaceScanner.StatesMatchSnapshot(mapDirectory, preparedCycle.Plan.LiveSnapshot, out string stateError))
		{
			GameLog.LogError($"[Collaboration] {stateError}");
			return false;
		}

		CollaborationWorkspaceChangeSet changeSet = BuildChangeSet(preparedCycle.Plan.Changes);
		bool previousWatcherSyncing = EditorWorkspaceWatcher.IsSyncing;
		bool previousEditorSyncing = GameContext.EditorService.IsSyncing;
		EditorWorkspaceWatcher.IsSyncing = true;
		GameContext.EditorService.IsSyncing = true;
		using var transaction = new CollaborationSnapshotTransaction(mapDirectory);
		try
		{
			if (!transaction.Apply(preparedCycle.Plan.Changes, out string applyError))
			{
				GameLog.LogError($"[Collaboration] The collaboration update could not be written: {applyError}");
				return false;
			}

			bool reloadSuccess = false;
			try
			{
				reloadSuccess = hooks.ApplyWorkspaceChanges(changeSet);
			}
			catch (Exception exception)
			{
				GameLog.LogError($"[Collaboration] The collaboration update could not be reloaded: {exception.Message}");
			}

			if (!reloadSuccess)
			{
				transaction.Rollback();
				try
				{
					hooks.ApplyWorkspaceChanges(changeSet);
				}
				catch (Exception)
				{
				}

				return false;
			}

			transaction.Commit();
			return true;
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			transaction.Rollback();
			try
			{
				hooks.ApplyWorkspaceChanges(changeSet);
			}
			catch (Exception)
			{
			}

			GameLog.LogError($"[Collaboration] The collaboration update failed: {exception.Message}");
			return false;
		}
		finally
		{
			EditorWorkspaceWatcher.IsSyncing = previousWatcherSyncing;
			GameContext.EditorService.IsSyncing = previousEditorSyncing;
		}
	}

	private void FlushAutosave()
	{
		try
		{
			GameContext.MapAutosaveService.FlushPendingWrites(TimeSpan.FromSeconds(3));
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[Collaboration] Pending terrain writes could not be flushed before syncing: {exception.Message}");
		}
	}

	private static CollaborationWorkspaceChangeSet BuildChangeSet(IReadOnlyList<CollaborationSnapshotChange> changes)
	{
		bool metadataChanged = false;
		bool terrainChanged = false;
		bool assetsChanged = false;
		bool codeChanged = false;
		var changedPaths = new List<string>();

		foreach (CollaborationSnapshotChange change in changes)
		{
			changedPaths.Add(change.RelativePath);
			CollaborationFileClass fileClass = change.FileClass == CollaborationFileClass.Ignored
				? CollaborationFilePolicy.Classify(change.RelativePath)
				: change.FileClass;
			switch (fileClass)
			{
				case CollaborationFileClass.MetadataJson:
					metadataChanged = true;
					break;
				case CollaborationFileClass.TerrainSet:
					terrainChanged = true;
					break;
				case CollaborationFileClass.CodeText:
					codeChanged = true;
					break;
				case CollaborationFileClass.JsonData:
				case CollaborationFileClass.Binary:
					assetsChanged = true;
					break;
			}
		}

		return new CollaborationWorkspaceChangeSet
		{
			MetadataChanged = metadataChanged,
			TerrainChanged = terrainChanged,
			AssetsChanged = assetsChanged,
			CodeChanged = codeChanged,
			ChangedPaths = changedPaths
		};
	}

	private void EnqueueMainThreadRequest(PendingMainThreadRequest request)
	{
		lock (_gate)
		{
			_pendingMainRequests.Enqueue(request);
		}
	}

	private void UpdateBusy(int generation, bool isBusy)
	{
		lock (_gate)
		{
			if (generation != _generation || !_status.IsActive) return;
			if (_status.IsBusy == isBusy) return;
			_status = CopyStatus(_status, isBusy: isBusy);
		}
	}

	private void UpdateCycleStatus(int generation, CollaborationPreparedCycle preparedCycle, bool synced, string errorMessage)
	{
		int dataConflictCount = preparedCycle.DataConflicts.Count;
		string dataConflictFiles = string.Join(
			", ",
			preparedCycle.DataConflicts
				.Select(conflict => conflict.RelativePath)
				.Distinct(StringComparer.OrdinalIgnoreCase));
		lock (_gate)
		{
			if (generation != _generation || !_status.IsActive) return;
			_status = CopyStatus(
				_status,
				isActive: true,
				isBusy: _status.IsBusy,
				state: CollaborationState.Active,
				message: errorMessage,
				updateLastSync: synced,
				lastSyncUtc: synced ? DateTime.UtcNow : null,
				conflicts: preparedCycle.Conflicts,
				participants: preparedCycle.Participants.Count > 0 ? preparedCycle.Participants : _status.Participants,
				dataConflictCount: dataConflictCount,
				dataConflictFiles: dataConflictFiles);
		}
	}

	private void UpdateCycleError(int generation, string message)
	{
		lock (_gate)
		{
			if (generation != _generation || !_status.IsActive) return;
			_status = CopyStatus(_status, isActive: true, isBusy: false, state: CollaborationState.Active, message: message);
		}
	}

	private static string ValidateRemoteUrl(string? remoteUrl, out string normalizedRemote)
	{
		normalizedRemote = (remoteUrl ?? string.Empty).Trim();
		if (normalizedRemote.Length == 0) return "A remote repository URL is required.";
		if (normalizedRemote.StartsWith('-')) return "The remote repository URL is not valid.";
		return string.Empty;
	}

	private static CollaborationStatus CopyStatus(
		CollaborationStatus source,
		bool? isActive = null,
		bool? isBusy = null,
		CollaborationState? state = null,
		string? message = null,
		bool updateLastSync = false,
		DateTime? lastSyncUtc = null,
		IReadOnlyList<CollaborationConflictInfo>? conflicts = null,
		IReadOnlyList<string>? participants = null,
		int? dataConflictCount = null,
		string? dataConflictFiles = null)
	{
		return new CollaborationStatus
		{
			IsActive = isActive ?? source.IsActive,
			IsBusy = isBusy ?? source.IsBusy,
			Role = source.Role,
			State = state ?? source.State,
			SessionId = source.SessionId,
			RemoteUrl = source.RemoteUrl,
			Identity = source.Identity,
			DisplayName = source.DisplayName,
			SessionBranch = source.SessionBranch,
			ParticipantBranch = source.ParticipantBranch,
			Message = message ?? source.Message,
			LastSyncUtc = updateLastSync ? lastSyncUtc : source.LastSyncUtc,
			Conflicts = conflicts ?? source.Conflicts,
			Participants = participants ?? source.Participants,
			DataConflictCount = dataConflictCount ?? source.DataConflictCount,
			DataConflictFiles = dataConflictFiles ?? source.DataConflictFiles
		};
	}

	private readonly record struct CycleRunResult(bool Changed, bool Failed);

	private class PendingMainThreadRequest
	{
		public PendingMainThreadRequest(PendingRequestKind kind, CollaborationPreparedCycle? preparedCycle, CancellationToken cancellation)
		{
			Kind = kind;
			PreparedCycle = preparedCycle;
			Cancellation = cancellation;
		}

		public PendingRequestKind Kind { get; }

		public CollaborationPreparedCycle? PreparedCycle { get; }

		public CancellationToken Cancellation { get; }

		public TaskCompletionSource<bool> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
	}
}
