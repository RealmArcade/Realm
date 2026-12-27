using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Realm.Client.Services.Collaboration;

public class CollaborationWorkspaceScanResult
{
	public bool Success { get; init; }

	public Dictionary<string, string> BlobIds { get; init; } = new(StringComparer.OrdinalIgnoreCase);

	public Dictionary<string, CollaborationFileState> FileStates { get; init; } = new(StringComparer.OrdinalIgnoreCase);

	public string ErrorMessage { get; init; } = string.Empty;
}

public static class CollaborationWorkspaceScanner
{
	public static CollaborationWorkspaceScanResult Scan(string mapDirectory, CollaborationGitStore store, IReadOnlyDictionary<string, CollaborationSnapshotFile>? previousSnapshot, CancellationToken cancellationToken)
	{
		string fullMapDirectory = Path.GetFullPath(mapDirectory);
		if (!Directory.Exists(fullMapDirectory))
		{
			return Failed("The map folder no longer exists.");
		}

		var blobIds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		var fileStates = new Dictionary<string, CollaborationFileState>(StringComparer.OrdinalIgnoreCase);
		try
		{
			string? walkError = WalkDirectory(fullMapDirectory, fullMapDirectory, store, previousSnapshot, blobIds, fileStates, cancellationToken);
			if (walkError != null) return Failed(walkError);
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or CollaborationGitException)
		{
			return Failed(exception.Message);
		}

		return new CollaborationWorkspaceScanResult
		{
			Success = true,
			BlobIds = blobIds,
			FileStates = fileStates
		};
	}

	public static bool StatesMatchSnapshot(string mapDirectory, CollaborationLiveSnapshot liveSnapshot, out string errorMessage)
	{
		errorMessage = string.Empty;
		string fullMapDirectory = Path.GetFullPath(mapDirectory);
		if (!Directory.Exists(fullMapDirectory))
		{
			errorMessage = "The map folder no longer exists.";
			return false;
		}

		var currentStates = new Dictionary<string, CollaborationFileState>(StringComparer.OrdinalIgnoreCase);
		try
		{
			string? walkError = CollectStates(fullMapDirectory, fullMapDirectory, currentStates);
			if (walkError != null)
			{
				errorMessage = walkError;
				return false;
			}
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			errorMessage = exception.Message;
			return false;
		}

		if (currentStates.Count != liveSnapshot.FileStates.Count)
		{
			errorMessage = "The map folder changed while a collaboration update was being prepared.";
			return false;
		}

		foreach (KeyValuePair<string, CollaborationFileState> pair in liveSnapshot.FileStates)
		{
			if (!currentStates.TryGetValue(pair.Key, out CollaborationFileState currentState) || currentState != pair.Value)
			{
				errorMessage = "The map folder changed while a collaboration update was being prepared.";
				return false;
			}
		}

		return true;
	}

	private static CollaborationWorkspaceScanResult Failed(string errorMessage) => new()
	{
		Success = false,
		ErrorMessage = errorMessage
	};

	private static string? WalkDirectory(
		string mapDirectory,
		string currentDirectory,
		CollaborationGitStore store,
		IReadOnlyDictionary<string, CollaborationSnapshotFile>? previousSnapshot,
		Dictionary<string, string> blobIds,
		Dictionary<string, CollaborationFileState> fileStates,
		CancellationToken cancellationToken)
	{
		cancellationToken.ThrowIfCancellationRequested();

		foreach (string filePath in Directory.EnumerateFiles(currentDirectory))
		{
			cancellationToken.ThrowIfCancellationRequested();
			string relativePath = CollaborationFilePolicy.NormalizeRelativePath(Path.GetRelativePath(mapDirectory, filePath));
			if (!CollaborationFilePolicy.IsSynchronizedPath(relativePath)) continue;

			var fileInfo = new FileInfo(filePath);
			if (!fileInfo.Exists) return "A map file disappeared while collaboration was reading it.";
			var state = new CollaborationFileState(fileInfo.Length, fileInfo.LastWriteTimeUtc.Ticks);

			string? blobId = null;
			if (previousSnapshot != null &&
			    previousSnapshot.TryGetValue(relativePath, out CollaborationSnapshotFile previousFile) &&
			    previousFile.State == state)
			{
				blobId = previousFile.BlobId;
			}

			if (blobId == null)
			{
				using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
				blobId = store.WriteBlobFromStream(stream);
			}

			blobIds[relativePath] = blobId;
			fileStates[relativePath] = state;
		}

		foreach (string directoryPath in Directory.EnumerateDirectories(currentDirectory))
		{
			cancellationToken.ThrowIfCancellationRequested();
			string directoryName = Path.GetFileName(directoryPath);
			if (CollaborationFilePolicy.IsExcludedDirectoryName(directoryName)) continue;

			FileAttributes attributes;
			try
			{
				attributes = File.GetAttributes(directoryPath);
			}
			catch (IOException)
			{
				continue;
			}

			if ((attributes & FileAttributes.ReparsePoint) != 0) continue;
			string? error = WalkDirectory(mapDirectory, directoryPath, store, previousSnapshot, blobIds, fileStates, cancellationToken);
			if (error != null) return error;
		}

		return null;
	}

	private static string? CollectStates(string mapDirectory, string currentDirectory, Dictionary<string, CollaborationFileState> states)
	{
		foreach (string filePath in Directory.EnumerateFiles(currentDirectory))
		{
			string relativePath = CollaborationFilePolicy.NormalizeRelativePath(Path.GetRelativePath(mapDirectory, filePath));
			if (!CollaborationFilePolicy.IsSynchronizedPath(relativePath)) continue;
			var fileInfo = new FileInfo(filePath);
			if (!fileInfo.Exists) return "A map file disappeared while collaboration was reading it.";
			states[relativePath] = new CollaborationFileState(fileInfo.Length, fileInfo.LastWriteTimeUtc.Ticks);
		}

		foreach (string directoryPath in Directory.EnumerateDirectories(currentDirectory))
		{
			string directoryName = Path.GetFileName(directoryPath);
			if (CollaborationFilePolicy.IsExcludedDirectoryName(directoryName)) continue;
			FileAttributes attributes;
			try
			{
				attributes = File.GetAttributes(directoryPath);
			}
			catch (IOException)
			{
				continue;
			}

			if ((attributes & FileAttributes.ReparsePoint) != 0) continue;
			string? error = CollectStates(mapDirectory, directoryPath, states);
			if (error != null) return error;
		}

		return null;
	}
}
