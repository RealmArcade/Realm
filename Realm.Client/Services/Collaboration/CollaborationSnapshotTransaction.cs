using System;
using System.Collections.Generic;
using System.IO;

namespace Realm.Client.Services.Collaboration;

public class CollaborationSnapshotTransaction : IDisposable
{
	private readonly string _mapDirectory;
	private readonly string _backupDirectory;
	private readonly List<ChangeRecord> _records = new();
	private bool _applied;
	private bool _finished;

	public CollaborationSnapshotTransaction(string mapDirectory)
	{
		_mapDirectory = Path.GetFullPath(mapDirectory);
		_backupDirectory = Path.Combine(Path.GetTempPath(), "RealmCollaborationTransaction", Guid.NewGuid().ToString("N"));
	}

	public bool Apply(IReadOnlyList<CollaborationSnapshotChange> changes, out string errorMessage)
	{
		errorMessage = string.Empty;
		if (_applied) throw new InvalidOperationException("The collaboration transaction was already applied.");
		Directory.CreateDirectory(_backupDirectory);

		try
		{
			foreach (CollaborationSnapshotChange change in changes)
			{
				if (!ApplyChange(change))
				{
					errorMessage = $"The collaboration update could not apply '{change.RelativePath}'.";
					RollbackInternal();
					return false;
				}
			}

			_applied = true;
			return true;
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
		{
			errorMessage = exception.Message;
			RollbackInternal();
			return false;
		}
	}

	public void Commit()
	{
		if (!_applied || _finished) return;
		_finished = true;
		CleanupDirectories();
	}

	public void Rollback()
	{
		if (!_applied || _finished) return;
		_finished = true;
		RollbackInternal();
	}

	public void Dispose()
	{
		if (!_finished)
		{
			if (_applied) RollbackInternal();
			_finished = true;
		}

		CleanupDirectories();
	}

	private bool ApplyChange(CollaborationSnapshotChange change)
	{
		if (!CollaborationPaths.IsSafeRelativePath(change.RelativePath))
		{
			return false;
		}

		string relativePath = CollaborationFilePolicy.NormalizeRelativePath(change.RelativePath);
		string targetPath = Path.GetFullPath(Path.Combine(_mapDirectory, relativePath.Replace('/', Path.DirectorySeparatorChar)));
		string mapRootWithSeparator = _mapDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
		if (!targetPath.StartsWith(mapRootWithSeparator, StringComparison.OrdinalIgnoreCase))
		{
			return false;
		}

		bool hadOriginal = File.Exists(targetPath);
		string backupPath = Path.Combine(_backupDirectory, relativePath.Replace('/', Path.DirectorySeparatorChar));
		if (hadOriginal)
		{
			string? backupParent = Path.GetDirectoryName(backupPath);
			if (!string.IsNullOrEmpty(backupParent)) Directory.CreateDirectory(backupParent);
			File.Copy(targetPath, backupPath, true);
		}

		_records.Add(new ChangeRecord
		{
			TargetPath = targetPath,
			BackupPath = backupPath,
			HadOriginal = hadOriginal
		});

		if (change.Delete)
		{
			if (hadOriginal)
			{
				File.Delete(targetPath);
				PruneEmptyDirectories(Path.GetDirectoryName(targetPath));
			}

			return true;
		}

		if (string.IsNullOrEmpty(change.StagedFilePath) || !File.Exists(change.StagedFilePath))
		{
			return false;
		}

		string? targetDirectory = Path.GetDirectoryName(targetPath);
		if (!string.IsNullOrEmpty(targetDirectory)) Directory.CreateDirectory(targetDirectory);
		string temporaryPath = targetPath + ".realm-collab-" + Guid.NewGuid().ToString("N") + ".tmp";
		try
		{
			File.Copy(change.StagedFilePath, temporaryPath, true);
			File.Move(temporaryPath, targetPath, true);
		}
		finally
		{
			try
			{
				if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
			}
			catch (IOException)
			{
			}
			catch (UnauthorizedAccessException)
			{
			}
		}

		return true;
	}

	private void RollbackInternal()
	{
		for (int index = _records.Count - 1; index >= 0; index--)
		{
			ChangeRecord record = _records[index];
			try
			{
				if (record.HadOriginal && File.Exists(record.BackupPath))
				{
					string? targetDirectory = Path.GetDirectoryName(record.TargetPath);
					if (!string.IsNullOrEmpty(targetDirectory)) Directory.CreateDirectory(targetDirectory);
					string temporaryPath = record.TargetPath + ".realm-collab-restore-" + Guid.NewGuid().ToString("N") + ".tmp";
					try
					{
						File.Copy(record.BackupPath, temporaryPath, true);
						File.Move(temporaryPath, record.TargetPath, true);
					}
					finally
					{
						try
						{
							if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
						}
						catch (IOException)
						{
						}
						catch (UnauthorizedAccessException)
						{
						}
					}
				}
				else if (File.Exists(record.TargetPath))
				{
					File.Delete(record.TargetPath);
				}
			}
			catch (IOException)
			{
			}
			catch (UnauthorizedAccessException)
			{
			}
		}
	}

	private void PruneEmptyDirectories(string? directoryPath)
	{
		if (string.IsNullOrEmpty(directoryPath)) return;
		string current = Path.GetFullPath(directoryPath);
		string mapRoot = _mapDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
		while (current.StartsWith(mapRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
		{
			try
			{
				if (!Directory.Exists(current) || Directory.EnumerateFileSystemEntries(current).GetEnumerator().MoveNext()) return;
				Directory.Delete(current);
				current = Path.GetDirectoryName(current) ?? string.Empty;
			}
			catch (IOException)
			{
				return;
			}
			catch (UnauthorizedAccessException)
			{
				return;
			}
		}
	}

	private void CleanupDirectories()
	{
		try
		{
			if (Directory.Exists(_backupDirectory)) Directory.Delete(_backupDirectory, true);
		}
		catch (IOException)
		{
		}
		catch (UnauthorizedAccessException)
		{
		}
	}

	private class ChangeRecord
	{
		public string TargetPath { get; init; } = string.Empty;

		public string BackupPath { get; init; } = string.Empty;

		public bool HadOriginal { get; init; }
	}
}
