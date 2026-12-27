using System;
using System.Collections.Generic;

namespace Realm.Client.Services.Collaboration;

public enum CollaborationRole
{
	Host,
	Participant
}

public enum CollaborationState
{
	Inactive,
	Starting,
	Active,
	Error
}

public enum CollaborationConflictKind
{
	Code,
	Binary,
	InvalidJson,
	JsonData
}

public enum CollaborationFileClass
{
	Ignored,
	MetadataJson,
	JsonData,
	TerrainSet,
	CodeText,
	Binary
}

public readonly record struct CollaborationOperationResult(bool Success, string ErrorMessage, string SessionId)
{
	public static CollaborationOperationResult Succeeded(string sessionId) => new(true, string.Empty, sessionId);

	public static CollaborationOperationResult Failed(string errorMessage) => new(false, errorMessage, string.Empty);
}

public readonly record struct CollaborationFileState(long Length, long LastWriteTicks);

public readonly record struct CollaborationSnapshotFile(string BlobId, CollaborationFileState State);

public class CollaborationLiveSnapshot
{
	public string MapDirectory { get; init; } = string.Empty;

	public IReadOnlyDictionary<string, string> BlobIds { get; init; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

	public IReadOnlyDictionary<string, CollaborationFileState> FileStates { get; init; } = new Dictionary<string, CollaborationFileState>(StringComparer.OrdinalIgnoreCase);
}

public class CollaborationWorkspaceChangeSet
{
	public bool MetadataChanged { get; init; }

	public bool TerrainChanged { get; init; }

	public bool AssetsChanged { get; init; }

	public bool CodeChanged { get; init; }

	public IReadOnlyList<string> ChangedPaths { get; init; } = Array.Empty<string>();
}

public class CollaborationEditorHooks
{
	public Func<string?>? GetActiveMapDirectory { get; init; }

	public Func<bool>? RequestSaveEditorBuffers { get; init; }

	public Func<CollaborationWorkspaceChangeSet, bool>? ApplyWorkspaceChanges { get; init; }
}

public class CollaborationConflictInfo
{
	public string Key { get; init; } = string.Empty;

	public string RelativePath { get; init; } = string.Empty;

	public CollaborationConflictKind Kind { get; init; }

	public string RemoteLabel { get; init; } = string.Empty;

	public string RemoteFilePath { get; init; } = string.Empty;

	public string BaseFilePath { get; init; } = string.Empty;

	public string LocalSnapshotPath { get; init; } = string.Empty;

	public string LocalFilePath { get; init; } = string.Empty;

	public bool RemoteDeleted { get; init; }

	public bool LocalDeleted { get; init; }

	public DateTime CreatedUtc { get; init; }

	public string Description { get; init; } = string.Empty;
}

public class CollaborationStatus
{
	public bool IsActive { get; init; }

	public bool IsBusy { get; init; }

	public CollaborationRole Role { get; init; }

	public CollaborationState State { get; init; }

	public string SessionId { get; init; } = string.Empty;

	public string RemoteUrl { get; init; } = string.Empty;

	public string Identity { get; init; } = string.Empty;

	public string DisplayName { get; init; } = string.Empty;

	public string SessionBranch { get; init; } = string.Empty;

	public string ParticipantBranch { get; init; } = string.Empty;

	public string Message { get; init; } = string.Empty;

	public DateTime? LastSyncUtc { get; init; }

	public IReadOnlyList<CollaborationConflictInfo> Conflicts { get; init; } = Array.Empty<CollaborationConflictInfo>();

	public IReadOnlyList<string> Participants { get; init; } = Array.Empty<string>();

	public int DataConflictCount { get; init; }

	public string DataConflictFiles { get; init; } = string.Empty;

	public static CollaborationStatus InactiveStatus => new()
	{
		IsActive = false,
		IsBusy = false,
		State = CollaborationState.Inactive
	};
}

public class CollaborationPendingConflict
{
	public string Key { get; init; } = string.Empty;

	public string RelativePath { get; init; } = string.Empty;

	public CollaborationConflictKind Kind { get; init; }

	public string RemoteLabel { get; init; } = string.Empty;

	public string BaseBlob { get; init; } = string.Empty;

	public string LocalBlob { get; init; } = string.Empty;

	public string RemoteBlob { get; init; } = string.Empty;

	public bool RemoteDeleted { get; init; }

	public bool LocalDeleted { get; init; }

	public string Description { get; init; } = string.Empty;
}

public class CollaborationDataConflict
{
	public string RelativePath { get; init; } = string.Empty;

	public string Description { get; init; } = string.Empty;
}

public class CollaborationSnapshotChange
{
	public string RelativePath { get; init; } = string.Empty;

	public bool Delete { get; init; }

	public string StagedFilePath { get; init; } = string.Empty;

	public string BlobId { get; init; } = string.Empty;

	public CollaborationFileClass FileClass { get; init; }
}

public class CollaborationSnapshotMergeResult
{
	public Dictionary<string, string> MergedFiles { get; init; } = new(StringComparer.OrdinalIgnoreCase);

	public List<CollaborationPendingConflict> PendingConflicts { get; init; } = new();

	public List<CollaborationDataConflict> DataConflicts { get; init; } = new();
}

public class CollaborationSnapshotMergeOutcome
{
	public List<CollaborationSnapshotChange> Changes { get; init; } = new();

	public List<CollaborationPendingConflict> PendingConflicts { get; init; } = new();

	public List<CollaborationDataConflict> DataConflicts { get; init; } = new();

	public List<string> ResolvedLocalPaths { get; init; } = new();
}

public class CollaborationSnapshotMergeContext
{
	public string StagingDirectory { get; init; } = string.Empty;

	public Dictionary<string, string> BaseFiles { get; init; } = new(StringComparer.OrdinalIgnoreCase);

	public Dictionary<string, string> OursFiles { get; init; } = new(StringComparer.OrdinalIgnoreCase);

	public Dictionary<string, string> TheirsFiles { get; init; } = new(StringComparer.OrdinalIgnoreCase);

	public HashSet<string> ForcedLocalPaths { get; init; } = new(StringComparer.OrdinalIgnoreCase);

	public string RemoteLabel { get; init; } = string.Empty;
}

public class CollaborationBranchUpdate
{
	public string ReferenceName { get; init; } = string.Empty;

	public string CommitSha { get; init; } = string.Empty;
}

public class CollaborationBranchPush
{
	public string LocalReferenceName { get; init; } = string.Empty;

	public string RemoteBranch { get; init; } = string.Empty;
}

public class CollaborationCyclePlan
{
	public CollaborationLiveSnapshot LiveSnapshot { get; init; } = new();

	public string StagingDirectory { get; init; } = string.Empty;

	public List<CollaborationSnapshotChange> Changes { get; init; } = new();

	public List<CollaborationBranchUpdate> BranchUpdates { get; init; } = new();

	public List<CollaborationBranchPush> BranchPushes { get; init; } = new();

	public Dictionary<string, string> PreviousReferenceTargets { get; init; } = new(StringComparer.Ordinal);

	public List<CollaborationPendingConflict> PendingConflicts { get; init; } = new();

	public List<CollaborationDataConflict> DataConflicts { get; init; } = new();

	public List<string> Participants { get; init; } = new();

	public string Summary { get; init; } = string.Empty;

	public bool HasApplicableChanges => Changes.Count > 0;
}

public class CollaborationPreparedCycle
{
	public CollaborationCyclePlan Plan { get; init; } = new();

	public List<CollaborationConflictInfo> Conflicts { get; init; } = new();

	public List<CollaborationDataConflict> DataConflicts { get; init; } = new();

	public List<string> Participants { get; init; } = new();

	public List<string> ForcedLocalPaths { get; init; } = new();
}

public class CollaborationDataConflictSummary
{
	public int Count { get; init; }

	public string Files { get; init; } = string.Empty;
}
