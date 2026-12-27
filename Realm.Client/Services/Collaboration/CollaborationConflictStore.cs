using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Realm.Client.Services.Collaboration;

public class CollaborationConflictStore
{
	public CollaborationConflictStore(string repositoryRoot)
	{
		ConflictsDirectory = Path.Combine(repositoryRoot, "conflicts");
	}

	public string ConflictsDirectory { get; }

	public List<CollaborationConflictInfo> Materialize(string mapDirectory, CollaborationGitStore gitStore, IReadOnlyList<CollaborationPendingConflict> pendingConflicts)
	{
		Directory.CreateDirectory(ConflictsDirectory);
		var activeKeys = new HashSet<string>(StringComparer.Ordinal);
		var result = new List<CollaborationConflictInfo>();

		foreach (CollaborationPendingConflict pending in pendingConflicts)
		{
			string key = ComputeConflictKey(pending.RelativePath);
			activeKeys.Add(key);
			string conflictDirectory = Path.Combine(ConflictsDirectory, key);
			string relativePath = CollaborationFilePolicy.NormalizeRelativePath(pending.RelativePath);

			string remoteFilePath = string.Empty;
			if (!pending.RemoteDeleted && !string.IsNullOrEmpty(pending.RemoteBlob))
			{
				remoteFilePath = Path.Combine(conflictDirectory, "remote", relativePath.Replace('/', Path.DirectorySeparatorChar));
				WriteBlobFile(gitStore, pending.RemoteBlob, remoteFilePath);
			}
			else
			{
				DeleteIfExists(Path.Combine(conflictDirectory, "remote", relativePath.Replace('/', Path.DirectorySeparatorChar)));
			}

			string baseFilePath = Path.Combine(conflictDirectory, "base", relativePath.Replace('/', Path.DirectorySeparatorChar));
			if (!string.IsNullOrEmpty(pending.BaseBlob))
			{
				WriteBlobFile(gitStore, pending.BaseBlob, baseFilePath);
			}
			else
			{
				DeleteIfExists(baseFilePath);
				baseFilePath = string.Empty;
			}

			string localSnapshotPath = string.Empty;
			if (!pending.LocalDeleted && !string.IsNullOrEmpty(pending.LocalBlob))
			{
				localSnapshotPath = Path.Combine(conflictDirectory, "local", relativePath.Replace('/', Path.DirectorySeparatorChar));
				WriteBlobFile(gitStore, pending.LocalBlob, localSnapshotPath);
			}
			else
			{
				DeleteIfExists(Path.Combine(conflictDirectory, "local", relativePath.Replace('/', Path.DirectorySeparatorChar)));
			}

			string localFilePath = Path.Combine(mapDirectory, relativePath.Replace('/', Path.DirectorySeparatorChar));
			string readmePath = Path.Combine(conflictDirectory, "README.txt");
			string readme = BuildReadme(pending, localFilePath, localSnapshotPath, baseFilePath, remoteFilePath);
			WriteTextFile(readmePath, readme);

			result.Add(new CollaborationConflictInfo
			{
				Key = key,
				RelativePath = relativePath,
				Kind = pending.Kind,
				RemoteLabel = pending.RemoteLabel,
				RemoteFilePath = remoteFilePath,
				BaseFilePath = baseFilePath,
				LocalSnapshotPath = localSnapshotPath,
				LocalFilePath = localFilePath,
				RemoteDeleted = pending.RemoteDeleted,
				LocalDeleted = pending.LocalDeleted,
				CreatedUtc = DateTime.UtcNow,
				Description = pending.Description
			});
		}

		CleanupStaleConflicts(activeKeys);
		return result;
	}

	public void ClearAll()
	{
		try
		{
			if (Directory.Exists(ConflictsDirectory))
			{
				Directory.Delete(ConflictsDirectory, true);
			}
		}
		catch (IOException)
		{
		}
		catch (UnauthorizedAccessException)
		{
		}
	}

	public void RemoveConflict(string conflictKey)
	{
		if (string.IsNullOrWhiteSpace(conflictKey)) return;
		string directory = Path.Combine(ConflictsDirectory, conflictKey);
		try
		{
			if (Directory.Exists(directory)) Directory.Delete(directory, true);
		}
		catch (IOException)
		{
		}
		catch (UnauthorizedAccessException)
		{
		}
	}

	public static string ComputeConflictKey(string relativePath)
	{
		string normalized = CollaborationFilePolicy.NormalizeRelativePath(relativePath).ToLowerInvariant();
		byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(normalized));
		string hashPrefix = Convert.ToHexStringLower(hash).Substring(0, 12);
		string fileName = Path.GetFileName(normalized);
		var sanitizedBuilder = new StringBuilder();
		foreach (char character in fileName)
		{
			bool allowed = (character >= 'a' && character <= 'z') ||
			               (character >= 'A' && character <= 'Z') ||
			               (character >= '0' && character <= '9') ||
			               character == '.' ||
			               character == '-' ||
			               character == '_';
			sanitizedBuilder.Append(allowed ? character : '_');
		}

		string sanitized = sanitizedBuilder.ToString();
		if (sanitized.Length > 48) sanitized = sanitized.Substring(sanitized.Length - 48);
		return sanitized.Length == 0 ? hashPrefix : hashPrefix + "-" + sanitized;
	}

	private void CleanupStaleConflicts(HashSet<string> activeKeys)
	{
		try
		{
			foreach (string directory in Directory.EnumerateDirectories(ConflictsDirectory))
			{
				if (!activeKeys.Contains(Path.GetFileName(directory)))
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
		}
		catch (IOException)
		{
		}
		catch (UnauthorizedAccessException)
		{
		}
	}

	private static void WriteBlobFile(CollaborationGitStore gitStore, string blobId, string targetPath)
	{
		string? directory = Path.GetDirectoryName(targetPath);
		if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
		string temporaryPath = targetPath + ".tmp-" + Guid.NewGuid().ToString("N");
		try
		{
			gitStore.WriteBlobToFile(blobId, temporaryPath);
			File.Move(temporaryPath, targetPath, true);
		}
		finally
		{
			DeleteIfExists(temporaryPath);
		}
	}

	private static void WriteTextFile(string targetPath, string content)
	{
		string? directory = Path.GetDirectoryName(targetPath);
		if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
		string temporaryPath = targetPath + ".tmp-" + Guid.NewGuid().ToString("N");
		try
		{
			File.WriteAllText(temporaryPath, content, new UTF8Encoding(false));
			File.Move(temporaryPath, targetPath, true);
		}
		finally
		{
			DeleteIfExists(temporaryPath);
		}
	}

	private static void DeleteIfExists(string path)
	{
		try
		{
			if (File.Exists(path)) File.Delete(path);
		}
		catch (IOException)
		{
		}
		catch (UnauthorizedAccessException)
		{
		}
	}

	private static string BuildReadme(CollaborationPendingConflict pending, string localFilePath, string localSnapshotPath, string baseFilePath, string remoteFilePath)
	{
		var builder = new StringBuilder();
		builder.AppendLine("Realm collaboration conflict");
		builder.AppendLine("File: " + pending.RelativePath);
		builder.AppendLine("Kind: " + pending.Kind);
		builder.AppendLine("Remote: " + pending.RemoteLabel);
		builder.AppendLine("Local: " + localFilePath + (pending.LocalDeleted ? " (deleted locally)" : string.Empty));
		builder.AppendLine("Local snapshot: " + (pending.LocalDeleted ? "(deleted)" : localSnapshotPath));
		builder.AppendLine("Base: " + (string.IsNullOrEmpty(baseFilePath) ? "(none)" : baseFilePath));
		builder.AppendLine("Remote file: " + (pending.RemoteDeleted ? "(deleted on remote)" : remoteFilePath));
		builder.AppendLine("Description: " + pending.Description);
		builder.AppendLine("Resolve by editing the local file and choosing 'Use local file', or choose 'Use remote file' in the collaboration dialog.");
		return builder.ToString();
	}
}
