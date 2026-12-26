using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Godot;
using Realm.Client.ReplaySystem;
using Realm.Client.UI;
using Realm.MapGeneration;

namespace Realm.Client.Services;

public class ReplayStorageService
{
	private const string ReplayDirectoryDomain = "user://replays";
	private const string EditorReplayExtension = ".json";
	private const string GameReplayExtension = ".rep";
	private const string SnapshotFolderExtension = ".map";
	private const string PreserveMarkerExtension = ".preserve";

	public string ReplayDirectory => ProjectSettings.GlobalizePath(ReplayDirectoryDomain);

	public void EnsureReplayDirectory()
	{
		string replayDirectory = ReplayDirectory;
		if (!Directory.Exists(replayDirectory))
		{
			Directory.CreateDirectory(replayDirectory);
		}
	}

	public List<string> GetReplayFiles()
	{
		EnsureReplayDirectory();
		var files = new List<string>();
		files.AddRange(Directory.GetFiles(ReplayDirectory, "*" + GameReplayExtension));
		files.AddRange(Directory.GetFiles(ReplayDirectory, "*" + EditorReplayExtension));
		files.Sort((left, right) => File.GetLastWriteTime(right).CompareTo(File.GetLastWriteTime(left)));
		return files;
	}

	public string GetSnapshotDirectory(string replayPath)
	{
		return Path.ChangeExtension(replayPath, SnapshotFolderExtension);
	}

	public bool IsReplayPreserved(string replayPath)
	{
		return File.Exists(GetPreserveMarkerPath(replayPath));
	}

	public bool SetReplayPreserved(string replayPath, bool preserved)
	{
		try
		{
			string markerPath = GetPreserveMarkerPath(replayPath);
			if (preserved)
			{
				string? directory = Path.GetDirectoryName(markerPath);
				if (!string.IsNullOrEmpty(directory))
				{
					Directory.CreateDirectory(directory);
				}

				File.WriteAllText(markerPath, string.Empty);
			}
			else if (File.Exists(markerPath))
			{
				File.Delete(markerPath);
			}

			return true;
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[ReplayStorageService] Failed to update preserve state for '{replayPath}': {exception.Message}");
			return false;
		}
	}

	public bool ExportReplay(string sourcePath, string destinationPath)
	{
		try
		{
			if (!File.Exists(sourcePath))
			{
				return false;
			}

			string? destinationDirectory = Path.GetDirectoryName(destinationPath);
			if (!string.IsNullOrEmpty(destinationDirectory))
			{
				Directory.CreateDirectory(destinationDirectory);
			}

			if (string.Equals(Path.GetFullPath(sourcePath), Path.GetFullPath(destinationPath), StringComparison.OrdinalIgnoreCase))
			{
				return true;
			}

			if (!IsEditorReplayPath(sourcePath))
			{
				File.Copy(sourcePath, destinationPath, overwrite: true);
				return true;
			}

			TerrainTutorialReplay replay = TerrainTutorialReplayStore.Load(sourcePath);
			string sourceSnapshotDirectory = ResolveSnapshotDirectory(sourcePath, replay.StartMapFolder);
			if (Directory.Exists(sourceSnapshotDirectory))
			{
				string destinationSnapshotDirectory = GetSnapshotDirectory(destinationPath);
				if (!string.Equals(Path.GetFullPath(sourceSnapshotDirectory), Path.GetFullPath(destinationSnapshotDirectory), StringComparison.OrdinalIgnoreCase))
				{
					CopyMapSnapshot(sourceSnapshotDirectory, destinationSnapshotDirectory);
				}

				replay.StartMapFolder = Path.GetFileName(destinationSnapshotDirectory);
			}

			TerrainTutorialReplayStore.Save(destinationPath, replay);
			return true;
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[ReplayStorageService] Failed to export replay '{sourcePath}' to '{destinationPath}': {exception}");
			return false;
		}
	}

	public string? ImportReplay(string sourcePath)
	{
		try
		{
			if (!File.Exists(sourcePath))
			{
				return null;
			}

			string extension = Path.GetExtension(sourcePath);
			if (string.Equals(extension, GameReplayExtension, StringComparison.OrdinalIgnoreCase))
			{
				int totalTicks;
				if (ReplayPlaybackManager.ReadReplayHeader(sourcePath, out totalTicks) == null)
				{
					return null;
				}

				string destinationPath = GetUniqueReplayPath(Path.GetFileName(sourcePath));
				File.Copy(sourcePath, destinationPath, overwrite: false);
				return destinationPath;
			}

			if (!string.Equals(extension, EditorReplayExtension, StringComparison.OrdinalIgnoreCase))
			{
				return null;
			}

			TerrainTutorialReplay replay = TerrainTutorialReplayStore.Load(sourcePath);
			if (!HasRecordedEditorInput(replay))
			{
				return null;
			}

			string importedReplayPath = GetUniqueReplayPath(Path.GetFileName(sourcePath));
			string importedSnapshotDirectory = GetSnapshotDirectory(importedReplayPath);
			string? sourceSnapshotDirectory = FindCompanionSnapshotDirectory(sourcePath, replay);
			if (sourceSnapshotDirectory != null)
			{
				CopyMapSnapshot(sourceSnapshotDirectory, importedSnapshotDirectory);
			}

			replay.StartMapFolder = Path.GetFileName(importedSnapshotDirectory);
			TerrainTutorialReplayStore.Save(importedReplayPath, replay);
			return importedReplayPath;
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[ReplayStorageService] Failed to import replay '{sourcePath}': {exception}");
			return null;
		}
	}

	public string ResolveSnapshotDirectory(string replayPath, string startMapFolder)
	{
		if (string.IsNullOrWhiteSpace(startMapFolder))
		{
			return GetSnapshotDirectory(replayPath);
		}

		if (Path.IsPathRooted(startMapFolder))
		{
			return startMapFolder;
		}

		return Path.Combine(Path.GetDirectoryName(replayPath) ?? ReplayDirectory, startMapFolder);
	}

	public void CopyMapSnapshot(string sourceDirectory, string destinationDirectory)
	{
		if (Directory.Exists(destinationDirectory))
		{
			DeleteDirectory(destinationDirectory);
		}

		CopyDirectory(sourceDirectory, destinationDirectory);
	}

	public void DeleteSnapshotDirectory(string directoryPath)
	{
		DeleteDirectory(directoryPath);
	}

	public void DeleteReplay(string replayPath)
	{
		if (File.Exists(replayPath))
		{
			File.Delete(replayPath);
		}

		TryDeleteFile(GetPreserveMarkerPath(replayPath));

		if (IsEditorReplayPath(replayPath))
		{
			DeleteDirectory(GetSnapshotDirectory(replayPath));
		}
	}

	public void DeleteAllReplays()
	{
		EnsureReplayDirectory();
		foreach (string file in Directory.GetFiles(ReplayDirectory, "*" + GameReplayExtension))
		{
			TryDeleteFile(file);
		}

		foreach (string file in Directory.GetFiles(ReplayDirectory, "*" + EditorReplayExtension))
		{
			TryDeleteFile(file);
			DeleteDirectory(GetSnapshotDirectory(file));
		}

		foreach (string directory in Directory.GetDirectories(ReplayDirectory, "*" + SnapshotFolderExtension))
		{
			DeleteDirectory(directory);
		}

		foreach (string file in Directory.GetFiles(ReplayDirectory, "*" + PreserveMarkerExtension))
		{
			TryDeleteFile(file);
		}
	}

	public int PruneOldReplays()
	{
		EnsureReplayDirectory();
		int days = Math.Clamp(GameSettings.PruneOldReplaysDays, GameSettings.MinPruneOldReplaysDays, GameSettings.MaxPruneOldReplaysDays);
		DateTime cutoff = DateTime.UtcNow.AddDays(-days);
		int deletedCount = 0;

		foreach (string file in Directory.GetFiles(ReplayDirectory, "*" + GameReplayExtension))
		{
			if (IsReplayPreserved(file) || GetReplayTimestampUtc(file) >= cutoff)
			{
				continue;
			}

			if (TryDeleteFile(file))
			{
				deletedCount++;
				TryDeleteFile(GetPreserveMarkerPath(file));
			}
		}

		var retainedSnapshotDirectories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (string file in Directory.GetFiles(ReplayDirectory, "*" + EditorReplayExtension))
		{
			if (IsReplayPreserved(file))
			{
				retainedSnapshotDirectories.Add(Path.GetFullPath(GetSnapshotDirectory(file)));
				continue;
			}

			if (GetReplayTimestampUtc(file) < cutoff)
			{
				if (TryDeleteFile(file))
				{
					deletedCount++;
					TryDeleteFile(GetPreserveMarkerPath(file));
					DeleteDirectory(GetSnapshotDirectory(file));
				}

				continue;
			}

			retainedSnapshotDirectories.Add(Path.GetFullPath(GetSnapshotDirectory(file)));
		}

		foreach (string directory in Directory.GetDirectories(ReplayDirectory, "*" + SnapshotFolderExtension))
		{
			bool isPlaybackWorkspace = Path.GetFileName(directory).StartsWith("playback_", StringComparison.OrdinalIgnoreCase);
			if (!isPlaybackWorkspace)
			{
				if (retainedSnapshotDirectories.Contains(Path.GetFullPath(directory)))
				{
					continue;
				}

				if (Directory.GetLastWriteTimeUtc(directory) >= cutoff)
				{
					continue;
				}
			}

			DeleteDirectory(directory);
		}

		foreach (string markerPath in Directory.GetFiles(ReplayDirectory, "*" + PreserveMarkerExtension))
		{
			string replayPath = markerPath.Substring(0, markerPath.Length - PreserveMarkerExtension.Length);
			if (!File.Exists(replayPath))
			{
				TryDeleteFile(markerPath);
			}
		}

		return deletedCount;
	}

	private static string GetPreserveMarkerPath(string replayPath)
	{
		return replayPath + PreserveMarkerExtension;
	}

	private string GetUniqueReplayPath(string fileName)
	{
		EnsureReplayDirectory();
		string directory = ReplayDirectory;
		string baseName = Path.GetFileNameWithoutExtension(fileName);
		if (string.IsNullOrWhiteSpace(baseName))
		{
			baseName = "replay";
		}

		string extension = Path.GetExtension(fileName);
		string candidatePath = Path.Combine(directory, fileName);
		int suffix = 1;
		while (File.Exists(candidatePath)
		       || Directory.Exists(GetSnapshotDirectory(candidatePath))
		       || File.Exists(GetPreserveMarkerPath(candidatePath)))
		{
			candidatePath = Path.Combine(directory, $"{baseName}_{suffix}{extension}");
			suffix++;
		}

		return candidatePath;
	}

	private static string? FindCompanionSnapshotDirectory(string replayPath, TerrainTutorialReplay replay)
	{
		string sourceSnapshotDirectory = Path.ChangeExtension(replayPath, SnapshotFolderExtension);
		if (Directory.Exists(sourceSnapshotDirectory))
		{
			return sourceSnapshotDirectory;
		}

		if (string.IsNullOrWhiteSpace(replay.StartMapFolder))
		{
			return null;
		}

		string candidateDirectory = Path.IsPathRooted(replay.StartMapFolder)
			? replay.StartMapFolder
			: Path.Combine(Path.GetDirectoryName(replayPath) ?? string.Empty, replay.StartMapFolder);
		return Directory.Exists(candidateDirectory) ? candidateDirectory : null;
	}

	private static bool HasRecordedEditorInput(TerrainTutorialReplay replay)
	{
		if (replay.ReplayKind == "map_editor")
		{
			return true;
		}

		foreach (TerrainTutorialEvent replayEvent in replay.Events)
		{
			if (replayEvent.Input != null || replayEvent.Kind == "input")
			{
				return true;
			}
		}

		return false;
	}

	private static DateTime GetReplayTimestampUtc(string replayPath)
	{
		DateTime lastWriteTime = File.GetLastWriteTimeUtc(replayPath);
		if (!IsEditorReplayPath(replayPath))
		{
			return lastWriteTime;
		}

		try
		{
			using FileStream stream = File.OpenRead(replayPath);
			int length = (int)Math.Min(stream.Length, 32768);
			byte[] buffer = new byte[length];
			int bytesRead = stream.Read(buffer, 0, length);
			string prefix = Encoding.UTF8.GetString(buffer, 0, bytesRead);
			int marker = prefix.IndexOf("\"Timestamp\":", StringComparison.Ordinal);
			if (marker >= 0)
			{
				int index = marker + "\"Timestamp\":".Length;
				while (index < prefix.Length && char.IsWhiteSpace(prefix[index]))
				{
					index++;
				}

				int start = index;
				if (index < prefix.Length && prefix[index] == '-')
				{
					index++;
				}

				while (index < prefix.Length && char.IsDigit(prefix[index]))
				{
					index++;
				}

				if (index > start
				    && long.TryParse(prefix.AsSpan(start, index - start), out long timestamp)
				    && timestamp > 0)
				{
					DateTime recordedTime = DateTimeOffset.FromUnixTimeSeconds(timestamp).UtcDateTime;
					if (recordedTime < lastWriteTime)
					{
						return recordedTime;
					}
				}
			}
		}
		catch (Exception)
		{
		}

		return lastWriteTime;
	}

	public static bool IsEditorReplayPath(string replayPath)
	{
		return string.Equals(Path.GetExtension(replayPath), EditorReplayExtension, StringComparison.OrdinalIgnoreCase);
	}

	private static void CopyDirectory(string sourceDirectory, string destinationDirectory)
	{
		Directory.CreateDirectory(destinationDirectory);

		foreach (string file in Directory.EnumerateFiles(sourceDirectory))
		{
			if (Path.GetFileName(file).EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
			{
				continue;
			}

			string target = Path.Combine(destinationDirectory, Path.GetFileName(file));
			File.Copy(file, target, overwrite: true);
			MakeWritable(target);
		}

		foreach (string childDirectory in Directory.EnumerateDirectories(sourceDirectory))
		{
			string name = Path.GetFileName(childDirectory);
			if (IsIgnoredSnapshotDirectory(name))
			{
				continue;
			}

			CopyDirectory(childDirectory, Path.Combine(destinationDirectory, name));
		}
	}

	private static bool IsIgnoredSnapshotDirectory(string name)
	{
		return string.Equals(name, ".git", StringComparison.OrdinalIgnoreCase)
		       || string.Equals(name, ".godot", StringComparison.OrdinalIgnoreCase)
		       || string.Equals(name, ".vscode", StringComparison.OrdinalIgnoreCase)
		       || string.Equals(name, "obj", StringComparison.OrdinalIgnoreCase)
		       || name.StartsWith(".build-", StringComparison.OrdinalIgnoreCase);
	}

	private static void MakeWritable(string filePath)
	{
		try
		{
			FileAttributes attributes = File.GetAttributes(filePath);
			if ((attributes & FileAttributes.ReadOnly) != 0)
			{
				File.SetAttributes(filePath, attributes & ~FileAttributes.ReadOnly);
			}
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[ReplayStorageService] Failed to make replay file writable '{filePath}': {exception.Message}");
		}
	}

	private static bool TryDeleteFile(string filePath)
	{
		try
		{
			if (!File.Exists(filePath))
			{
				return false;
			}

			File.Delete(filePath);
			return true;
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[ReplayStorageService] Failed to delete replay file '{filePath}': {exception.Message}");
			return false;
		}
	}

	private static void DeleteDirectory(string directoryPath)
	{
		if (!Directory.Exists(directoryPath))
		{
			return;
		}

		try
		{
			foreach (string file in Directory.EnumerateFiles(directoryPath, "*", SearchOption.AllDirectories))
			{
				FileAttributes attributes = File.GetAttributes(file);
				if ((attributes & FileAttributes.ReadOnly) != 0)
				{
					File.SetAttributes(file, attributes & ~FileAttributes.ReadOnly);
				}
			}

			Directory.Delete(directoryPath, recursive: true);
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[ReplayStorageService] Failed to delete replay snapshot '{directoryPath}': {exception.Message}");
		}
	}
}
