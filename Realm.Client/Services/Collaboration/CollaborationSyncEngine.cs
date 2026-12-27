using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Realm.Client.Services.Collaboration;

public class CollaborationSyncEngine
{
	private readonly CollaborationGitStore _gitStore;
	private readonly CollaborationConflictStore _conflictStore;
	private readonly CollaborationSnapshotMerger _snapshotMerger;
	private readonly string _mapDirectory;
	private readonly string _repositoryRoot;
	private readonly string _stagingRoot;
	private readonly CollaborationRole _role;
	private readonly string _sessionId;
	private readonly string _identity;
	private readonly string _sessionBranch;
	private readonly string _participantBranch;
	private readonly string _localSessionReference;
	private readonly string _localParticipantReference;
	private Dictionary<string, CollaborationSnapshotFile> _lastScanFiles = new(StringComparer.OrdinalIgnoreCase);
	private bool _initialized;
	private readonly object _forcedLocalGate = new();
	private readonly HashSet<string> _forcedLocalPaths = new(StringComparer.OrdinalIgnoreCase);
	private bool _participantWorkspaceAdopted = true;

	public CollaborationSyncEngine(
		string mapDirectory,
		string repositoryRoot,
		CollaborationRole role,
		string sessionId,
		string identity)
	{
		_mapDirectory = Path.GetFullPath(mapDirectory);
		_repositoryRoot = Path.GetFullPath(repositoryRoot);
		_stagingRoot = Path.Combine(_repositoryRoot, "staging");
		_gitStore = new CollaborationGitStore(Path.Combine(_repositoryRoot, "repository.git"));
		_conflictStore = new CollaborationConflictStore(_repositoryRoot);
		_snapshotMerger = new CollaborationSnapshotMerger(_gitStore);
		_role = role;
		_sessionId = sessionId;
		_identity = CollaborationBranchNaming.SanitizeIdentity(identity);
		_sessionBranch = CollaborationBranchNaming.SessionBranch(sessionId);
		_participantBranch = CollaborationBranchNaming.ParticipantBranch(sessionId, _identity);
		_localSessionReference = CollaborationBranchNaming.LocalSessionBranch(sessionId);
		_localParticipantReference = CollaborationBranchNaming.LocalParticipantBranch(_identity);
	}

	public void MarkConflictResolvedWithLocal(string relativePath)
	{
		string normalizedPath = CollaborationFilePolicy.NormalizeRelativePath(relativePath);
		if (!CollaborationFilePolicy.IsSynchronizedPath(normalizedPath)) return;
		lock (_forcedLocalGate)
		{
			_forcedLocalPaths.Add(normalizedPath);
		}
	}

	private HashSet<string> SnapshotForcedLocalPaths()
	{
		lock (_forcedLocalGate)
		{
			return new HashSet<string>(_forcedLocalPaths, StringComparer.OrdinalIgnoreCase);
		}
	}

	private void RemoveForcedLocalPaths(IReadOnlyList<string> paths)
	{
		if (paths.Count == 0) return;
		lock (_forcedLocalGate)
		{
			for (int index = 0; index < paths.Count; index++)
			{
				_forcedLocalPaths.Remove(paths[index]);
			}
		}
	}

	public async Task InitializeHostAsync(CancellationToken cancellationToken)
	{
		EnsureNotInitialized();
		CleanupStaleStaging();
		List<CollaborationRemoteHead> remoteHeads = await _gitStore.ListRemoteHeadsAsync(_sessionBranch, cancellationToken).ConfigureAwait(false);
		if (remoteHeads.Any(head => string.Equals(head.Branch, _sessionBranch, StringComparison.Ordinal)))
		{
			throw new CollaborationGitException($"The collaboration session '{_sessionId}' already exists on the remote.");
		}

		CollaborationWorkspaceScanResult scanResult = ScanWorkspace(cancellationToken);
		if (!scanResult.Success) throw new CollaborationGitException(scanResult.ErrorMessage);

		string commitSha = _gitStore.CreateCommit(
			scanResult.BlobIds,
			Array.Empty<string>(),
			$"collaboration: start session {_sessionId}");
		_gitStore.SetReferenceTip(_localSessionReference, commitSha);
		_gitStore.SetReferenceTip(_localParticipantReference, commitSha);
		_lastScanFiles = BuildCache(scanResult);
		await _gitStore.PushBranchAsync(_localSessionReference, _sessionBranch, cancellationToken).ConfigureAwait(false);
		_initialized = true;
	}

	public async Task InitializeParticipantAsync(CancellationToken cancellationToken)
	{
		EnsureNotInitialized();
		CleanupStaleStaging();
		List<CollaborationRemoteHead> remoteHeads = await _gitStore.ListRemoteHeadsAsync(_sessionBranch, cancellationToken).ConfigureAwait(false);
		if (!remoteHeads.Any(head => string.Equals(head.Branch, _sessionBranch, StringComparison.Ordinal)))
		{
			throw new CollaborationGitException($"The collaboration session '{_sessionId}' was not found on the remote.");
		}

		bool hasOwnBranch = remoteHeads.Any(head => string.Equals(head.Branch, _participantBranch, StringComparison.Ordinal));
		var branchesToFetch = new List<string> { _sessionBranch };
		if (hasOwnBranch) branchesToFetch.Add(_participantBranch);
		await _gitStore.FetchBranchesAsync(branchesToFetch, cancellationToken).ConfigureAwait(false);

		string? sessionTip = _gitStore.GetReferenceTip(CollaborationBranchNaming.RemoteTrackingReference(_sessionBranch));
		if (string.IsNullOrEmpty(sessionTip))
		{
			throw new CollaborationGitException("The shared collaboration branch could not be read after fetching it.");
		}

		string localStart = sessionTip;
		if (hasOwnBranch)
		{
			string? ownTip = _gitStore.GetReferenceTip(CollaborationBranchNaming.RemoteTrackingReference(_participantBranch));
			if (!string.IsNullOrEmpty(ownTip)) localStart = ownTip;
		}

		_participantWorkspaceAdopted = hasOwnBranch;
		_gitStore.SetReferenceTip(_localSessionReference, sessionTip);
		_gitStore.SetReferenceTip(_localParticipantReference, localStart);
		_lastScanFiles = new Dictionary<string, CollaborationSnapshotFile>(StringComparer.OrdinalIgnoreCase);
		_initialized = true;
	}

	public async Task<CollaborationPreparedCycle> PrepareCycleAsync(CancellationToken cancellationToken)
	{
		EnsureInitialized();
		List<CollaborationRemoteHead> remoteHeads = await _gitStore.ListRemoteHeadsAsync(_sessionBranch, cancellationToken).ConfigureAwait(false);
		if (!remoteHeads.Any(head => string.Equals(head.Branch, _sessionBranch, StringComparison.Ordinal)))
		{
			throw new CollaborationGitException("The shared collaboration branch is missing from the remote.");
		}

		await _gitStore.FetchBranchesAsync(remoteHeads.Select(head => head.Branch), cancellationToken).ConfigureAwait(false);
		string? remoteSessionTip = _gitStore.GetReferenceTip(CollaborationBranchNaming.RemoteTrackingReference(_sessionBranch));
		if (string.IsNullOrEmpty(remoteSessionTip))
		{
			throw new CollaborationGitException("The shared collaboration branch could not be read after fetching it.");
		}

		string? localTip = _gitStore.GetReferenceTip(_role == CollaborationRole.Host ? _localSessionReference : _localParticipantReference);
		if (string.IsNullOrEmpty(localTip))
		{
			throw new CollaborationGitException("The local collaboration branch is missing.");
		}

		if (_role == CollaborationRole.Host &&
		    !string.Equals(remoteSessionTip, localTip, StringComparison.OrdinalIgnoreCase) &&
		    !_gitStore.IsAncestor(remoteSessionTip, localTip))
		{
			throw new CollaborationGitException("The shared collaboration branch changed unexpectedly. Stop collaborating and start a new session.");
		}

		CollaborationWorkspaceScanResult scanResult = ScanWorkspace(cancellationToken);
		if (!scanResult.Success) throw new CollaborationGitException(scanResult.ErrorMessage);
		_lastScanFiles = BuildCache(scanResult);

		var liveSnapshot = new CollaborationLiveSnapshot
		{
			MapDirectory = _mapDirectory,
			BlobIds = scanResult.BlobIds,
			FileStates = scanResult.FileStates
		};

		string stagingDirectory = Path.Combine(_stagingRoot, Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(stagingDirectory);
		HashSet<string> forcedLocalPaths = SnapshotForcedLocalPaths();

		try
		{
			if (_role == CollaborationRole.Host)
			{
				return await PrepareHostCycleAsync(remoteHeads, localTip!, remoteSessionTip!, scanResult, liveSnapshot, stagingDirectory, forcedLocalPaths, cancellationToken).ConfigureAwait(false);
			}

			return await PrepareParticipantCycleAsync(localTip!, remoteSessionTip!, scanResult, liveSnapshot, stagingDirectory, forcedLocalPaths, cancellationToken).ConfigureAwait(false);
		}
		catch (Exception)
		{
			CleanupStagingDirectory(stagingDirectory);
			throw;
		}
	}

	public async Task CompleteCycleAsync(CollaborationPreparedCycle preparedCycle, CancellationToken cancellationToken)
	{
		EnsureInitialized();
		CollaborationCyclePlan plan = preparedCycle.Plan;
		foreach (CollaborationBranchUpdate update in plan.BranchUpdates)
		{
			string? currentTip = _gitStore.GetReferenceTip(update.ReferenceName);
			if (!string.Equals(currentTip, update.CommitSha, StringComparison.OrdinalIgnoreCase))
			{
				_gitStore.SetReferenceTip(update.ReferenceName, update.CommitSha);
			}
		}

		foreach (CollaborationBranchPush push in plan.BranchPushes)
		{
			await _gitStore.PushBranchAsync(push.LocalReferenceName, push.RemoteBranch, cancellationToken).ConfigureAwait(false);
			string? pushedTip = _gitStore.GetReferenceTip(push.LocalReferenceName);
			if (!string.IsNullOrEmpty(pushedTip))
			{
				_gitStore.SetReferenceTip(CollaborationBranchNaming.RemoteTrackingReference(push.RemoteBranch), pushedTip);
			}
		}

		foreach (CollaborationSnapshotChange change in plan.Changes)
		{
			_lastScanFiles.Remove(change.RelativePath);
		}

		if (preparedCycle.Conflicts.Count == 0)
		{
			RemoveForcedLocalPaths(preparedCycle.ForcedLocalPaths);
		}

		if (_role == CollaborationRole.Participant)
		{
			_participantWorkspaceAdopted = true;
		}
	}

	public void CleanupStagingDirectory(string stagingDirectory)
	{
		if (string.IsNullOrWhiteSpace(stagingDirectory)) return;
		string fullPath = Path.GetFullPath(stagingDirectory);
		string fullRoot = Path.GetFullPath(_stagingRoot);
		if (!fullPath.StartsWith(fullRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return;
		try
		{
			if (Directory.Exists(fullPath)) Directory.Delete(fullPath, true);
		}
		catch (IOException)
		{
		}
		catch (UnauthorizedAccessException)
		{
		}
	}

	private async Task<CollaborationPreparedCycle> PrepareHostCycleAsync(
		List<CollaborationRemoteHead> remoteHeads,
		string hostLocalTip,
		string remoteSessionTip,
		CollaborationWorkspaceScanResult scanResult,
		CollaborationLiveSnapshot liveSnapshot,
		string stagingDirectory,
		HashSet<string> forcedLocalPaths,
		CancellationToken cancellationToken)
	{
		Dictionary<string, string> hostLocalFiles = _gitStore.ReadTreeFiles(hostLocalTip);
		var mergedFiles = new Dictionary<string, string>(scanResult.BlobIds, StringComparer.OrdinalIgnoreCase);
		var pendingConflicts = new List<CollaborationPendingConflict>();
		var dataConflicts = new List<CollaborationDataConflict>();
		var participants = new SortedSet<string>(StringComparer.Ordinal);
		var mergedParticipantTips = new List<string>();
		int mergeIndex = 0;

		foreach (CollaborationRemoteHead head in remoteHeads.OrderBy(head => head.Branch, StringComparer.Ordinal))
		{
			cancellationToken.ThrowIfCancellationRequested();
			if (string.Equals(head.Branch, _sessionBranch, StringComparison.Ordinal)) continue;
			if (!CollaborationBranchNaming.TryDescribeParticipantBranch(_sessionId, head.Branch, out string participantIdentity)) continue;
			participants.Add(participantIdentity);
			if (string.Equals(participantIdentity, _identity, StringComparison.OrdinalIgnoreCase)) continue;

			string? participantTip = _gitStore.GetReferenceTip(CollaborationBranchNaming.RemoteTrackingReference(head.Branch));
			if (string.IsNullOrEmpty(participantTip)) continue;
			if (string.Equals(participantTip, hostLocalTip, StringComparison.OrdinalIgnoreCase)) continue;
			if (_gitStore.IsAncestor(participantTip, hostLocalTip)) continue;

			string? baseCommitSha = _gitStore.FindMergeBase(hostLocalTip, participantTip);
			Dictionary<string, string> baseFiles = string.IsNullOrEmpty(baseCommitSha)
				? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
				: _gitStore.ReadTreeFiles(baseCommitSha);
			Dictionary<string, string> participantFiles = _gitStore.ReadTreeFiles(participantTip);
			mergeIndex++;
			string mergeStagingDirectory = Path.Combine(stagingDirectory, "merge-" + mergeIndex);
			var context = new CollaborationSnapshotMergeContext
			{
				StagingDirectory = mergeStagingDirectory,
				BaseFiles = baseFiles,
				OursFiles = mergedFiles,
				TheirsFiles = participantFiles,
				ForcedLocalPaths = forcedLocalPaths,
				RemoteLabel = $"{head.Branch}@{ShortSha(participantTip)}"
			};

			CollaborationSnapshotMergeOutcome outcome = await _snapshotMerger.MergeAsync(context, cancellationToken).ConfigureAwait(false);
			mergedFiles = ApplyOutcome(mergedFiles, outcome.Changes);
			pendingConflicts.AddRange(outcome.PendingConflicts);
			dataConflicts.AddRange(outcome.DataConflicts);
			if (outcome.PendingConflicts.Count == 0 && !mergedParticipantTips.Contains(participantTip))
			{
				mergedParticipantTips.Add(participantTip);
			}
		}

		string netStagingDirectory = Path.Combine(stagingDirectory, "net");
		List<CollaborationSnapshotChange> netChanges = BuildNetChanges(scanResult.BlobIds, mergedFiles, netStagingDirectory);
		bool treeChanged = !FilesEqual(hostLocalFiles, mergedFiles);
		bool ancestryAdvanced = mergedParticipantTips.Count > 0;
		string targetCommit = hostLocalTip;
		if (treeChanged || ancestryAdvanced)
		{
			var parents = new List<string> { hostLocalTip };
			foreach (string tip in mergedParticipantTips)
			{
				if (string.Equals(tip, hostLocalTip, StringComparison.OrdinalIgnoreCase)) continue;
				if (!parents.Contains(tip, StringComparer.OrdinalIgnoreCase)) parents.Add(tip);
			}

			targetCommit = _gitStore.CreateCommit(mergedFiles, parents, $"collaboration: sync session {_sessionId}");
		}

		List<CollaborationPendingConflict> dedupedPending = DedupePendingConflicts(pendingConflicts);
		List<CollaborationDataConflict> dedupedData = DedupeDataConflicts(dataConflicts);
		var plan = new CollaborationCyclePlan
		{
			LiveSnapshot = liveSnapshot,
			StagingDirectory = stagingDirectory,
			Changes = netChanges,
			PendingConflicts = dedupedPending,
			DataConflicts = dedupedData,
			Participants = participants.ToList(),
			BranchUpdates = new List<CollaborationBranchUpdate>(),
			BranchPushes = new List<CollaborationBranchPush>()
		};

		if (!string.Equals(targetCommit, hostLocalTip, StringComparison.OrdinalIgnoreCase))
		{
			plan.BranchUpdates.Add(new CollaborationBranchUpdate
			{
				ReferenceName = _localSessionReference,
				CommitSha = targetCommit
			});
		}

		if (!string.Equals(targetCommit, remoteSessionTip, StringComparison.OrdinalIgnoreCase))
		{
			plan.BranchPushes.Add(new CollaborationBranchPush
			{
				LocalReferenceName = _localSessionReference,
				RemoteBranch = _sessionBranch
			});
		}

		List<CollaborationConflictInfo> conflicts = _conflictStore.Materialize(_mapDirectory, _gitStore, dedupedPending);
		return new CollaborationPreparedCycle
		{
			Plan = plan,
			Conflicts = conflicts,
			DataConflicts = dedupedData,
			Participants = participants.ToList(),
			ForcedLocalPaths = forcedLocalPaths.ToList()
		};
	}

	private async Task<CollaborationPreparedCycle> PrepareParticipantCycleAsync(
		string localParticipantTip,
		string remoteSessionTip,
		CollaborationWorkspaceScanResult scanResult,
		CollaborationLiveSnapshot liveSnapshot,
		string stagingDirectory,
		HashSet<string> forcedLocalPaths,
		CancellationToken cancellationToken)
	{
		Dictionary<string, string> localCommitFiles = _gitStore.ReadTreeFiles(localParticipantTip);
		var initialWorkspaceFiles = new Dictionary<string, string>(scanResult.BlobIds, StringComparer.OrdinalIgnoreCase);
		var pendingConflicts = new List<CollaborationPendingConflict>();
		var dataConflicts = new List<CollaborationDataConflict>();
		Dictionary<string, string> mergedFiles;
		string finalLocalTip;

		if (!_participantWorkspaceAdopted)
		{
			mergedFiles = _gitStore.ReadTreeFiles(remoteSessionTip);
			finalLocalTip = remoteSessionTip;
		}
		else
		{
			string localTipAfterWorkspaceCommit = localParticipantTip;
			if (!FilesEqual(localCommitFiles, initialWorkspaceFiles))
			{
				localTipAfterWorkspaceCommit = _gitStore.CreateCommit(
					initialWorkspaceFiles,
					new[] { localParticipantTip },
					$"collaboration: local update {_sessionId}");
			}

			mergedFiles = new Dictionary<string, string>(initialWorkspaceFiles, StringComparer.OrdinalIgnoreCase);
			finalLocalTip = localTipAfterWorkspaceCommit;
			bool remoteAlreadyIncluded = string.Equals(remoteSessionTip, localTipAfterWorkspaceCommit, StringComparison.OrdinalIgnoreCase) ||
			                            _gitStore.IsAncestor(remoteSessionTip, localTipAfterWorkspaceCommit);

			if (!remoteAlreadyIncluded)
			{
				string? baseCommitSha = _gitStore.FindMergeBase(localTipAfterWorkspaceCommit, remoteSessionTip);
				Dictionary<string, string> baseFiles = string.IsNullOrEmpty(baseCommitSha)
					? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
					: _gitStore.ReadTreeFiles(baseCommitSha);
				Dictionary<string, string> sessionFiles = _gitStore.ReadTreeFiles(remoteSessionTip);
				var context = new CollaborationSnapshotMergeContext
				{
					StagingDirectory = Path.Combine(stagingDirectory, "merge-1"),
					BaseFiles = baseFiles,
					OursFiles = initialWorkspaceFiles,
					TheirsFiles = sessionFiles,
					ForcedLocalPaths = forcedLocalPaths,
					RemoteLabel = $"{_sessionBranch}@{ShortSha(remoteSessionTip)}"
				};

				CollaborationSnapshotMergeOutcome outcome = await _snapshotMerger.MergeAsync(context, cancellationToken).ConfigureAwait(false);
				mergedFiles = ApplyOutcome(initialWorkspaceFiles, outcome.Changes);
				pendingConflicts.AddRange(outcome.PendingConflicts);
				dataConflicts.AddRange(outcome.DataConflicts);

				bool mergedTreeChanged = !FilesEqual(initialWorkspaceFiles, mergedFiles);
				bool resolvedWithLocal = outcome.ResolvedLocalPaths.Count > 0;
				if (pendingConflicts.Count > 0)
				{
					if (mergedTreeChanged)
					{
						finalLocalTip = _gitStore.CreateCommit(
							mergedFiles,
							new[] { localTipAfterWorkspaceCommit },
							$"collaboration: local merge {_sessionId}");
					}
				}
				else if (mergedTreeChanged || resolvedWithLocal)
				{
					finalLocalTip = _gitStore.CreateCommit(
						mergedFiles,
						new[] { localTipAfterWorkspaceCommit, remoteSessionTip },
						$"collaboration: merge session {_sessionId}");
				}
			}
		}

		string netStagingDirectory = Path.Combine(stagingDirectory, "net");
		List<CollaborationSnapshotChange> netChanges = BuildNetChanges(initialWorkspaceFiles, mergedFiles, netStagingDirectory);
		List<CollaborationPendingConflict> dedupedPending = DedupePendingConflicts(pendingConflicts);
		List<CollaborationDataConflict> dedupedData = DedupeDataConflicts(dataConflicts);

		string? participantTarget = _gitStore.GetReferenceTip(CollaborationBranchNaming.RemoteTrackingReference(_participantBranch));
		var plan = new CollaborationCyclePlan
		{
			LiveSnapshot = liveSnapshot,
			StagingDirectory = stagingDirectory,
			Changes = netChanges,
			PendingConflicts = dedupedPending,
			DataConflicts = dedupedData,
			BranchUpdates = new List<CollaborationBranchUpdate>(),
			BranchPushes = new List<CollaborationBranchPush>()
		};

		if (!string.Equals(finalLocalTip, localParticipantTip, StringComparison.OrdinalIgnoreCase))
		{
			plan.BranchUpdates.Add(new CollaborationBranchUpdate
			{
				ReferenceName = _localParticipantReference,
				CommitSha = finalLocalTip
			});
		}

		if (!string.Equals(remoteSessionTip, _gitStore.GetReferenceTip(_localSessionReference), StringComparison.OrdinalIgnoreCase))
		{
			plan.BranchUpdates.Add(new CollaborationBranchUpdate
			{
				ReferenceName = _localSessionReference,
				CommitSha = remoteSessionTip
			});
		}

		if (string.IsNullOrEmpty(participantTarget) || !string.Equals(finalLocalTip, participantTarget, StringComparison.OrdinalIgnoreCase))
		{
			plan.BranchPushes.Add(new CollaborationBranchPush
			{
				LocalReferenceName = _localParticipantReference,
				RemoteBranch = _participantBranch
			});
		}

		List<CollaborationConflictInfo> conflicts = _conflictStore.Materialize(_mapDirectory, _gitStore, dedupedPending);
		return new CollaborationPreparedCycle
		{
			Plan = plan,
			Conflicts = conflicts,
			DataConflicts = dedupedData,
			ForcedLocalPaths = forcedLocalPaths.ToList()
		};
	}

	private CollaborationWorkspaceScanResult ScanWorkspace(CancellationToken cancellationToken)
	{
		return CollaborationWorkspaceScanner.Scan(_mapDirectory, _gitStore, _lastScanFiles, cancellationToken);
	}

	private static Dictionary<string, CollaborationSnapshotFile> BuildCache(CollaborationWorkspaceScanResult scanResult)
	{
		var cache = new Dictionary<string, CollaborationSnapshotFile>(StringComparer.OrdinalIgnoreCase);
		foreach (KeyValuePair<string, string> pair in scanResult.BlobIds)
		{
			if (scanResult.FileStates.TryGetValue(pair.Key, out CollaborationFileState state))
			{
				cache[pair.Key] = new CollaborationSnapshotFile(pair.Value, state);
			}
		}

		return cache;
	}

	private static Dictionary<string, string> ApplyOutcome(Dictionary<string, string> files, List<CollaborationSnapshotChange> changes)
	{
		var result = new Dictionary<string, string>(files, StringComparer.OrdinalIgnoreCase);
		foreach (CollaborationSnapshotChange change in changes)
		{
			if (change.Delete) result.Remove(change.RelativePath);
			else result[change.RelativePath] = change.BlobId;
		}

		return result;
	}

	private List<CollaborationSnapshotChange> BuildNetChanges(
		Dictionary<string, string> initialFiles,
		Dictionary<string, string> finalFiles,
		string netStagingDirectory)
	{
		var changes = new List<CollaborationSnapshotChange>();
		var allPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (string path in initialFiles.Keys) allPaths.Add(path);
		foreach (string path in finalFiles.Keys) allPaths.Add(path);

		foreach (string path in allPaths.OrderBy(path => path, StringComparer.Ordinal))
		{
			bool hasInitial = initialFiles.TryGetValue(path, out string? initialBlob);
			bool hasFinal = finalFiles.TryGetValue(path, out string? finalBlob);
			if (hasInitial && hasFinal && string.Equals(initialBlob, finalBlob, StringComparison.OrdinalIgnoreCase)) continue;

			if (!hasFinal)
			{
				changes.Add(new CollaborationSnapshotChange
				{
					RelativePath = path,
					Delete = true,
					FileClass = CollaborationFilePolicy.Classify(path)
				});
				continue;
			}

			string stagedPath = Path.Combine(netStagingDirectory, path.Replace('/', Path.DirectorySeparatorChar));
			string? directory = Path.GetDirectoryName(stagedPath);
			if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
			_gitStore.WriteBlobToFile(finalBlob!, stagedPath);
			changes.Add(new CollaborationSnapshotChange
			{
				RelativePath = path,
				Delete = false,
				StagedFilePath = stagedPath,
				BlobId = finalBlob!,
				FileClass = CollaborationFilePolicy.Classify(path)
			});
		}

		return changes;
	}

	private static bool FilesEqual(Dictionary<string, string> first, Dictionary<string, string> second)
	{
		if (first.Count != second.Count) return false;
		foreach (KeyValuePair<string, string> pair in first)
		{
			if (!second.TryGetValue(pair.Key, out string? secondBlob)) return false;
			if (!string.Equals(pair.Value, secondBlob, StringComparison.OrdinalIgnoreCase)) return false;
		}

		return true;
	}

	private static List<CollaborationPendingConflict> DedupePendingConflicts(List<CollaborationPendingConflict> conflicts)
	{
		var seen = new HashSet<string>(StringComparer.Ordinal);
		var result = new List<CollaborationPendingConflict>();
		foreach (CollaborationPendingConflict conflict in conflicts)
		{
			if (seen.Add(conflict.Key)) result.Add(conflict);
		}

		return result;
	}

	private static List<CollaborationDataConflict> DedupeDataConflicts(List<CollaborationDataConflict> conflicts)
	{
		var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		var result = new List<CollaborationDataConflict>();
		foreach (CollaborationDataConflict conflict in conflicts)
		{
			string key = conflict.RelativePath + "\0" + conflict.Description;
			if (seen.Add(key)) result.Add(conflict);
		}

		return result;
	}

	private static string ShortSha(string commitSha)
	{
		return commitSha.Length > 8 ? commitSha.Substring(0, 8) : commitSha;
	}

	private void CleanupStaleStaging()
	{
		try
		{
			if (!Directory.Exists(_stagingRoot)) return;
			foreach (string directory in Directory.EnumerateDirectories(_stagingRoot))
			{
				try
				{
					Directory.Delete(directory, true);
				}
				catch (IOException)
				{
				}
				catch (UnauthorizedAccessException)
				{
				}
			}
		}
		catch (IOException)
		{
		}
		catch (UnauthorizedAccessException)
		{
		}
	}

	private void EnsureInitialized()
	{
		if (!_initialized) throw new InvalidOperationException("The collaboration engine has not been initialized.");
	}

	private void EnsureNotInitialized()
	{
		if (_initialized) throw new InvalidOperationException("The collaboration engine has already been initialized.");
	}
}
