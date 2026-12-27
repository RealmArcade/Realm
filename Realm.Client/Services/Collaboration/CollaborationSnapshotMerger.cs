using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Realm.Client.Services.Collaboration;

public class CollaborationSnapshotMerger
{
	private readonly CollaborationGitStore _gitStore;

	public CollaborationSnapshotMerger(CollaborationGitStore gitStore)
	{
		_gitStore = gitStore;
	}

	public async Task<CollaborationSnapshotMergeOutcome> MergeAsync(CollaborationSnapshotMergeContext context, CancellationToken cancellationToken)
	{
		var outcome = new CollaborationSnapshotMergeOutcome();
		var allPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (string path in context.BaseFiles.Keys) allPaths.Add(CollaborationFilePolicy.NormalizeRelativePath(path));
		foreach (string path in context.OursFiles.Keys) allPaths.Add(CollaborationFilePolicy.NormalizeRelativePath(path));
		foreach (string path in context.TheirsFiles.Keys) allPaths.Add(CollaborationFilePolicy.NormalizeRelativePath(path));

		List<string> orderedPaths = allPaths
			.Where(CollaborationFilePolicy.IsSynchronizedPath)
			.OrderBy(path => path, StringComparer.Ordinal)
			.ToList();

		foreach (string path in orderedPaths)
		{
			cancellationToken.ThrowIfCancellationRequested();
			string? baseBlob = ReadBlob(context.BaseFiles, path);
			string? oursBlob = ReadBlob(context.OursFiles, path);
			string? theirsBlob = ReadBlob(context.TheirsFiles, path);
			if (string.Equals(oursBlob, theirsBlob, StringComparison.Ordinal)) continue;

			if (string.Equals(oursBlob, baseBlob, StringComparison.Ordinal))
			{
				AddTheirChange(context, outcome.Changes, path, theirsBlob);
				continue;
			}

			if (string.Equals(theirsBlob, baseBlob, StringComparison.Ordinal))
			{
				continue;
			}

			await MergeBothChangedAsync(context, outcome, path, baseBlob, oursBlob, theirsBlob, cancellationToken).ConfigureAwait(false);
		}

		return outcome;
	}

	private async Task MergeBothChangedAsync(
		CollaborationSnapshotMergeContext context,
		CollaborationSnapshotMergeOutcome outcome,
		string path,
		string? baseBlob,
		string? oursBlob,
		string? theirsBlob,
		CancellationToken cancellationToken)
	{
		CollaborationFileClass fileClass = CollaborationFilePolicy.Classify(path);
		if (context.ForcedLocalPaths.Contains(path))
		{
			outcome.ResolvedLocalPaths.Add(path);
			return;
		}

		if (oursBlob == null || theirsBlob == null)
		{
			outcome.PendingConflicts.Add(BuildPendingConflict(
				path,
				ConflictKindForDeletion(fileClass),
				baseBlob,
				oursBlob,
				theirsBlob,
				context.RemoteLabel,
				"The file was deleted on one side and changed on the other."));
			return;
		}

		if (fileClass == CollaborationFileClass.MetadataJson || fileClass == CollaborationFileClass.JsonData ||
		    (fileClass == CollaborationFileClass.TerrainSet && path.EndsWith(".json", StringComparison.OrdinalIgnoreCase)))
		{
			await MergeJsonAsync(context, outcome, path, baseBlob, oursBlob, theirsBlob, cancellationToken).ConfigureAwait(false);
			return;
		}

		if (fileClass == CollaborationFileClass.CodeText)
		{
			await MergeTextAsync(context, outcome, path, baseBlob, oursBlob, theirsBlob, cancellationToken).ConfigureAwait(false);
			return;
		}

		outcome.PendingConflicts.Add(BuildPendingConflict(
			path,
			CollaborationConflictKind.Binary,
			baseBlob,
			oursBlob,
			theirsBlob,
			context.RemoteLabel,
			"Both sides changed the same binary file."));
	}

	private async Task MergeJsonAsync(
		CollaborationSnapshotMergeContext context,
		CollaborationSnapshotMergeOutcome outcome,
		string path,
		string? baseBlob,
		string? oursBlob,
		string? theirsBlob,
		CancellationToken cancellationToken)
	{
		byte[]? baseBytes = ReadBlobBytesOrNull(baseBlob);
		byte[] oursBytes = _gitStore.ReadBlobBytes(oursBlob!);
		byte[] theirsBytes = _gitStore.ReadBlobBytes(theirsBlob!);
		CollaborationJsonMergeResult mergeResult = CollaborationJsonMerger.Merge(baseBytes, oursBytes, theirsBytes);
		if (!mergeResult.Success)
		{
			outcome.PendingConflicts.Add(BuildPendingConflict(
				path,
				CollaborationConflictKind.InvalidJson,
				baseBlob,
				oursBlob,
				theirsBlob,
				context.RemoteLabel,
				"Automatic JSON merge failed: " + mergeResult.ErrorMessage));
			return;
		}

		if (mergeResult.ConflictedPaths.Count > 0)
		{
			string conflictedPaths = string.Join(", ", mergeResult.ConflictedPaths.Take(20));
			if (mergeResult.ConflictedPaths.Count > 20) conflictedPaths += ", ...";
			outcome.DataConflicts.Add(new CollaborationDataConflict
			{
				RelativePath = path,
				Description = "Conflicting fields were resolved deterministically: " + conflictedPaths
			});
		}

		await StageMergedBytesAsync(context, outcome.Changes, path, mergeResult.MergedBytes, CollaborationFilePolicy.Classify(path), cancellationToken).ConfigureAwait(false);
	}

	private async Task MergeTextAsync(
		CollaborationSnapshotMergeContext context,
		CollaborationSnapshotMergeOutcome outcome,
		string path,
		string? baseBlob,
		string? oursBlob,
		string? theirsBlob,
		CancellationToken cancellationToken)
	{
		byte[]? baseBytes = ReadBlobBytesOrNull(baseBlob);
		byte[] oursBytes = _gitStore.ReadBlobBytes(oursBlob!);
		byte[] theirsBytes = _gitStore.ReadBlobBytes(theirsBlob!);
		string mergeTemporaryDirectory = Path.Combine(
			Path.GetDirectoryName(context.StagingDirectory) ?? context.StagingDirectory,
			"merge-temp");
		CollaborationTextMergeResult mergeResult = await CollaborationTextMerger.MergeAsync(
			baseBytes,
			oursBytes,
			theirsBytes,
			mergeTemporaryDirectory,
			cancellationToken).ConfigureAwait(false);
		if (!mergeResult.Success)
		{
			outcome.PendingConflicts.Add(BuildPendingConflict(
				path,
				CollaborationConflictKind.Code,
				baseBlob,
				oursBlob,
				theirsBlob,
				context.RemoteLabel,
				"The text merge could not be completed: " + mergeResult.ErrorMessage));
			return;
		}

		if (mergeResult.HasConflicts)
		{
			outcome.PendingConflicts.Add(BuildPendingConflict(
				path,
				CollaborationConflictKind.Code,
				baseBlob,
				oursBlob,
				theirsBlob,
				context.RemoteLabel,
				"Both sides changed overlapping lines in this code file."));
			return;
		}

		await StageMergedBytesAsync(context, outcome.Changes, path, mergeResult.MergedBytes, CollaborationFileClass.CodeText, cancellationToken).ConfigureAwait(false);
	}

	private async Task StageMergedBytesAsync(
		CollaborationSnapshotMergeContext context,
		List<CollaborationSnapshotChange> changes,
		string path,
		byte[] mergedBytes,
		CollaborationFileClass fileClass,
		CancellationToken cancellationToken)
	{
		string stagedPath = Path.Combine(context.StagingDirectory, path.Replace('/', Path.DirectorySeparatorChar));
		string? directory = Path.GetDirectoryName(stagedPath);
		if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
		await File.WriteAllBytesAsync(stagedPath, mergedBytes, cancellationToken).ConfigureAwait(false);
		changes.Add(new CollaborationSnapshotChange
		{
			RelativePath = path,
			Delete = false,
			StagedFilePath = stagedPath,
			BlobId = _gitStore.WriteBlobBytes(mergedBytes),
			FileClass = fileClass
		});
	}

	private void AddTheirChange(CollaborationSnapshotMergeContext context, List<CollaborationSnapshotChange> changes, string path, string? theirsBlob)
	{
		if (theirsBlob == null)
		{
			changes.Add(new CollaborationSnapshotChange
			{
				RelativePath = path,
				Delete = true,
				FileClass = CollaborationFilePolicy.Classify(path)
			});
			return;
		}

		string stagedPath = Path.Combine(context.StagingDirectory, path.Replace('/', Path.DirectorySeparatorChar));
		string? directory = Path.GetDirectoryName(stagedPath);
		if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
		_gitStore.WriteBlobToFile(theirsBlob, stagedPath);
		changes.Add(new CollaborationSnapshotChange
		{
			RelativePath = path,
			Delete = false,
			StagedFilePath = stagedPath,
			BlobId = theirsBlob,
			FileClass = CollaborationFilePolicy.Classify(path)
		});
	}

	private byte[]? ReadBlobBytesOrNull(string? blobId)
	{
		return string.IsNullOrEmpty(blobId) ? null : _gitStore.ReadBlobBytes(blobId);
	}

	private static string? ReadBlob(Dictionary<string, string> files, string path)
	{
		return files.TryGetValue(path, out string? blobId) ? blobId : null;
	}

	private static CollaborationConflictKind ConflictKindForDeletion(CollaborationFileClass fileClass)
	{
		return fileClass switch
		{
			CollaborationFileClass.CodeText => CollaborationConflictKind.Code,
			CollaborationFileClass.MetadataJson => CollaborationConflictKind.JsonData,
			CollaborationFileClass.JsonData => CollaborationConflictKind.JsonData,
			CollaborationFileClass.TerrainSet => CollaborationConflictKind.JsonData,
			_ => CollaborationConflictKind.Binary
		};
	}

	private static CollaborationPendingConflict BuildPendingConflict(
		string path,
		CollaborationConflictKind kind,
		string? baseBlob,
		string? oursBlob,
		string? theirsBlob,
		string remoteLabel,
		string description)
	{
		return new CollaborationPendingConflict
		{
			Key = CollaborationConflictStore.ComputeConflictKey(path),
			RelativePath = path,
			Kind = kind,
			RemoteLabel = remoteLabel,
			BaseBlob = baseBlob ?? string.Empty,
			LocalBlob = oursBlob ?? string.Empty,
			RemoteBlob = theirsBlob ?? string.Empty,
			LocalDeleted = oursBlob == null,
			RemoteDeleted = theirsBlob == null,
			Description = description
		};
	}
}
