using System;
using System.IO;
using Godot;
using Realm.Shared.Distribution;

namespace Realm.Client.Services;

public class MapSaveDataService
{
	public void WriteSavedData(string mapName, string fileName, string content)
	{
		if (IsInvalidPathString(fileName))
		{
			GameLog.LogError($"[Sandbox block] Blocked invalid or traversal save file path: '{fileName}'");
			return;
		}

		string mapKey = ResolveActiveMapKey(mapName);
		string targetDir = MapSaveStorage.DirectoryFor(OS.GetUserDataDir(), mapName, mapKey);
		Directory.CreateDirectory(targetDir);
		string targetFile = Path.Combine(targetDir, fileName);

		CreateBackupFile(mapName, mapKey, fileName, targetFile);

		File.WriteAllText(targetFile, content);
	}

	public string ReadSavedData(string mapName, string fileName)
	{
		if (IsInvalidPathString(fileName)) return ReadInvalidPathError(fileName);

		string mapKey = ResolveActiveMapKey(mapName);
		string targetFile = Path.Combine(MapSaveStorage.DirectoryFor(OS.GetUserDataDir(), mapName, mapKey), fileName);

		if (!File.Exists(targetFile))
		{
			return string.Empty;
		}

		return File.ReadAllText(targetFile);
	}

	public bool SavedDataExists(string mapName, string fileName)
	{
		if (IsInvalidPathString(fileName)) return false;

		string mapKey = ResolveActiveMapKey(mapName);
		string targetFile = Path.Combine(MapSaveStorage.DirectoryFor(OS.GetUserDataDir(), mapName, mapKey), fileName);
		return File.Exists(targetFile);
	}

	private static string ReadInvalidPathError(string fileName)
	{
		GameLog.LogError($"[Sandbox block] Blocked invalid or traversal save file path: '{fileName}'");
		return string.Empty;
	}

	private static string ResolveActiveMapKey(string mapName)
	{
		string? sessionDirectory = GameContext.Lobby?.ActiveMapSessionDirectory;
		if (!string.IsNullOrWhiteSpace(sessionDirectory))
		{
			string sessionKey = MapSaveStorage.ReadMapKey(sessionDirectory);
			if (sessionKey.Length > 0) return sessionKey;
		}

		return MapSaveStorage.ResolveMapKey(OS.GetUserDataDir(), mapName);
	}

	private static bool IsInvalidPathString(string path)
	{
		return string.IsNullOrWhiteSpace(path) ||
		       path.Contains("..") ||
		       path.Contains('/') ||
		       path.Contains('\\') ||
		       path.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0;
	}

	private static void CreateBackupFile(string mapName, string mapKey, string fileName, string targetFile)
	{
		if (!File.Exists(targetFile))
		{
			return;
		}

		try
		{
			string backupsDir = MapSaveStorage.BackupsDirectoryFor(OS.GetUserDataDir(), mapName, mapKey);
			Directory.CreateDirectory(backupsDir);

			string fileNameWithoutExt = Path.GetFileNameWithoutExtension(fileName);
			string timestamp = DateTime.UtcNow.ToString("yyyyMMdd_HHmmssfff");
			string backupFileName = $"{fileNameWithoutExt}_{timestamp}.rsav";
			string backupPath = Path.Combine(backupsDir, backupFileName);

			File.Copy(targetFile, backupPath, true);
		}
		catch (Exception ex)
		{
			GameLog.LogError($"[MapSaveDataService] Failed to create backup before overwrite: {ex.Message}");
		}
	}
}