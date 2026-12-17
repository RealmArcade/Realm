using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Godot;
using Realm.Client.Services.Steam;
using Realm.Shared;
using Realm.Shared.Metadata;
using Realm.Shared.Services;

namespace Realm.Client.Services;

public class MapSessionCopyService
{
	public const string SessionRootFolderName = "map_sessions";

	private const string CopyFolderName = "map";
	private const string SessionFileName = "session.json";
	private const string BuildingFolderInfix = ".building";

	private static readonly string[] IgnoredFolderNames = { ".git", ".godot", "obj", ".vscode" };

	public string LastRefusal { get; private set; } = string.Empty;

	public string LastSessionDirectory { get; private set; } = string.Empty;

	public string LastOriginalHash { get; private set; } = string.Empty;

	public int LastEngineGeneration { get; private set; } = RealmVersion.EngineGeneration;

	public string? TryPrepare(string installedMapDirectory)
	{
		LastRefusal = string.Empty;

		if (string.IsNullOrWhiteSpace(installedMapDirectory) || !Directory.Exists(installedMapDirectory))
		{
			LastRefusal = TranslationServer.Translate("This map is not on this machine.");
			return null;
		}

		string fullSource = Path.GetFullPath(installedMapDirectory);
		string sessionRoot = ProjectSettings.GlobalizePath($"user://{SessionRootFolderName}");

		if (IsInside(sessionRoot, fullSource))
		{
			LastSessionDirectory = fullSource;
			return fullSource;
		}

		MapSessionIdentity identity = ReadIdentity(fullSource);
		if (identity.EngineGeneration > RealmVersion.EngineGeneration)
		{
			LastRefusal = TranslationServer.Translate("This map needs a newer version of Realm. Update the game and try again.");
			return null;
		}

		string packageSignature = ComputePackageSignature(fullSource);
		if (packageSignature.Length == 0)
		{
			LastRefusal = TranslationServer.Translate("This map's files could not be read.");
			return null;
		}

		LastEngineGeneration = identity.EngineGeneration;
		LastOriginalHash = ReadStatedPackageHash(fullSource) is { Length: > 0 } statedHash ? statedHash : packageSignature;

		string retainedDirectory = Path.Combine(sessionRoot, packageSignature);
		string retainedCopy = Path.Combine(retainedDirectory, CopyFolderName);
		if (IsComplete(retainedDirectory, packageSignature) && Directory.Exists(retainedCopy))
		{
			LastSessionDirectory = retainedCopy;
			return retainedCopy;
		}

		string buildingDirectory = retainedDirectory + BuildingFolderInfix;
		string buildingCopy = Path.Combine(buildingDirectory, CopyFolderName);
		TryDeleteDirectory(buildingDirectory);

		try
		{
			Directory.CreateDirectory(buildingDirectory);
			CopyDirectory(fullSource, buildingCopy);
			WriteSessionRecord(buildingDirectory, packageSignature, identity, LastOriginalHash, complete: false);

			UpgradeResult upgrade = GameContext.MapUpgradeService.UpgradeMap(buildingCopy);
			if (!upgrade.Success)
			{
				LastRefusal = TranslationServer.Translate("This map was built for an older version of Realm and needs to be upgraded by its author.");
				GameLog.LogError($"[MapSessionCopy] '{fullSource}' could not be upgraded: {upgrade.ErrorMessage}");
				TryDeleteDirectory(buildingDirectory);
				return null;
			}

			WriteSessionRecord(buildingDirectory, packageSignature, identity, LastOriginalHash, complete: true);

			TryDeleteDirectory(retainedDirectory);
			Directory.Move(buildingDirectory, retainedDirectory);
			SweepSessionFolders(sessionRoot, retainedDirectory);
		}
		catch (Exception exception)
		{
			LastRefusal = TranslationServer.Translate("This map could not be prepared for play.");
			GameLog.LogError($"[MapSessionCopy] '{fullSource}' could not be prepared: {exception}");
			TryDeleteDirectory(buildingDirectory);
			return null;
		}

		LastSessionDirectory = retainedCopy;
		return retainedCopy;
	}

	public string? TryResolvePlayableDirectory(string installedMapDirectory)
	{
		if (string.IsNullOrWhiteSpace(installedMapDirectory) || !Directory.Exists(installedMapDirectory)) return TryPrepare(installedMapDirectory);

		string fullSource = Path.GetFullPath(installedMapDirectory);
		string sessionRoot = ProjectSettings.GlobalizePath($"user://{SessionRootFolderName}");
		if (!IsInside(sessionRoot, fullSource) && !IsCurrentBuildPackage(fullSource)) return TryPrepare(fullSource);

		if (IsSteamOwnedFolder(fullSource))
		{
			GameLog.LogToConsole($"[MapSessionCopy] Steam installed '{Path.GetFileName(fullSource)}' as a Workshop item and replaces that folder on its next update, so this match plays a private copy.");
			return TryPrepare(fullSource);
		}

		MapSessionIdentity identity = ReadIdentity(fullSource);
		LastRefusal = string.Empty;
		LastSessionDirectory = fullSource;
		LastEngineGeneration = identity.EngineGeneration;
		LastOriginalHash = ReadStatedPackageHash(fullSource);
		GameLog.LogToConsole($"[MapSessionCopy] '{Path.GetFileName(fullSource)}' states build {identity.GameBuildNumber}, so it plays where it sits instead of being copied.");
		return fullSource;
	}

	private static bool IsSteamOwnedFolder(string mapDirectory)
	{
		if (!SteamWorkshopService.IsAvailable) return false;

		string normalizedMapDirectory = Path.GetFullPath(mapDirectory).TrimEnd(Path.DirectorySeparatorChar);
		foreach (ulong itemId in SteamWorkshopService.GetSubscribedItemIds())
		{
			string? itemFolder = SteamWorkshopService.GetInstalledFolder(itemId);
			if (string.IsNullOrEmpty(itemFolder)) continue;
			if (string.Equals(Path.GetFullPath(itemFolder).TrimEnd(Path.DirectorySeparatorChar), normalizedMapDirectory, StringComparison.OrdinalIgnoreCase)) return true;
			if (IsInside(itemFolder, mapDirectory)) return true;
		}

		return false;
	}

	private static bool IsCurrentBuildPackage(string mapDirectory)
	{
		MapSessionIdentity identity = ReadIdentity(mapDirectory);
		if (identity.GameBuildNumber.Length == 0) return false;
		if (identity.EngineGeneration > RealmVersion.EngineGeneration) return false;

		return string.Equals(identity.GameBuildNumber, RealmVersion.GameBuildNumber, StringComparison.OrdinalIgnoreCase);
	}

	public void SweepOrphans()
	{
		string sessionRoot = ProjectSettings.GlobalizePath($"user://{SessionRootFolderName}");
		if (!Directory.Exists(sessionRoot)) return;

		SweepSessionFolders(sessionRoot, keepDirectory: string.Empty, keepMostRecentCompleteFolder: true);
	}

	public static MapSessionIdentity ReadIdentity(string mapDirectory)
	{
		string metadataPath = Path.Combine(mapDirectory, "metadata.json");
		if (!File.Exists(metadataPath)) return new MapSessionIdentity();

		try
		{
			using JsonDocument document = JsonDocument.Parse(File.ReadAllText(metadataPath));
			MapIdentityProbe? probe = document.RootElement.Deserialize<MapIdentityProbe>(IdentityProbeJsonOptions);

			return new MapSessionIdentity
			{
				EngineGeneration = probe?.EngineGeneration ?? 1,
				GameBuildNumber = probe?.GameBuildNumber ?? string.Empty
			};
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[MapSessionCopy] the metadata at '{metadataPath}' could not be read: {exception.Message}");
			return new MapSessionIdentity();
		}
	}

	private static readonly JsonSerializerOptions IdentityProbeJsonOptions = new()
	{
		PropertyNameCaseInsensitive = true,
		UnmappedMemberHandling = JsonUnmappedMemberHandling.Skip
	};

	private class MapIdentityProbe
	{
		public string? GameBuildNumber { get; set; }

		public int? EngineGeneration { get; set; }
	}

	public static string ReadStatedPackageHash(string mapDirectory)
	{
		string manifestPath = Path.Combine(mapDirectory, "manifest.json");
		if (!File.Exists(manifestPath)) return string.Empty;

		try
		{
			byte[] manifest = File.ReadAllBytes(manifestPath);
			if (manifest.Length == 0) return string.Empty;

			return Convert.ToHexString(SHA256.HashData(manifest)).ToLowerInvariant();
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[MapSessionCopy] '{manifestPath}' could not be read: {exception.Message}");
			return string.Empty;
		}
	}

	public static string ComputePackageSignature(string mapDirectory)
	{
		string[] files;
		try
		{
			var collected = new List<string>(256);
			CollectPackageFiles(mapDirectory, mapDirectory, collected);
			if (collected.Count == 0) return string.Empty;

			collected.Sort(StringComparer.Ordinal);
			files = collected.ToArray();
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[MapSessionCopy] '{mapDirectory}' could not be walked: {exception.Message}");
			return string.Empty;
		}

		using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
		var header = new StringBuilder(256);
		foreach (string file in files)
		{
			string relative = Path.GetRelativePath(mapDirectory, file).Replace('\\', '/');
			byte[] content;
			try
			{
				content = File.ReadAllBytes(file);
			}
			catch (IOException exception)
			{
				GameLog.LogError($"[MapSessionCopy] '{file}' could not be read while keying the map: {exception.Message}");
				return string.Empty;
			}

			header.Clear();
			header.Append(relative).Append('\n').Append(content.Length.ToString(CultureInfo.InvariantCulture)).Append('\n');
			digest.AppendData(Encoding.UTF8.GetBytes(header.ToString()));
			digest.AppendData(content);
		}

		return Convert.ToHexString(digest.GetHashAndReset()).ToLowerInvariant();
	}

	private static void CollectPackageFiles(string root, string directory, List<string> collected)
	{
		foreach (string file in Directory.EnumerateFiles(directory))
		{
			string name = Path.GetFileName(file);
			if (name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)) continue;
			collected.Add(file);
		}

		foreach (string child in Directory.EnumerateDirectories(directory))
		{
			string name = Path.GetFileName(child);
			if (IsIgnoredFolder(name)) continue;
			if (name.StartsWith(".build-", StringComparison.Ordinal)) continue;

			CollectPackageFiles(root, child, collected);
		}
	}

	private static bool IsIgnoredFolder(string name)
	{
		foreach (string ignored in IgnoredFolderNames)
		{
			if (string.Equals(name, ignored, StringComparison.OrdinalIgnoreCase)) return true;
		}

		return false;
	}

	private static void CopyDirectory(string source, string destination)
	{
		Directory.CreateDirectory(destination);

		foreach (string file in Directory.EnumerateFiles(source))
		{
			string target = Path.Combine(destination, Path.GetFileName(file));
			File.Copy(file, target, overwrite: true);
			MakeWritable(target);
		}

		foreach (string child in Directory.EnumerateDirectories(source))
		{
			string name = Path.GetFileName(child);
			if (IsIgnoredFolder(name)) continue;
			if (name.StartsWith(".build-", StringComparison.Ordinal)) continue;

			CopyDirectory(child, Path.Combine(destination, name));
		}
	}

	private static void MakeWritable(string path)
	{
		try
		{
			FileAttributes attributes = File.GetAttributes(path);
			if ((attributes & FileAttributes.ReadOnly) != 0) File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly);
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[MapSessionCopy] '{path}' could not be made writable: {exception.Message}");
		}
	}

	private static void WriteSessionRecord(string directory, string packageSignature, MapSessionIdentity identity, string originalHash, bool complete)
	{
		var record = new SessionCopyRecord
		{
			PackageSignature = packageSignature,
			EngineGeneration = identity.EngineGeneration,
			StatedBuildNumber = identity.GameBuildNumber,
			OriginalHash = originalHash,
			PreparedEngineGeneration = RealmVersion.EngineGeneration,
			Complete = complete,
			PreparedAtUtc = DateTimeOffset.UtcNow
		};

		string target = Path.Combine(directory, SessionFileName);
		File.WriteAllText(target, JsonSerializer.Serialize(record, SessionCopyRecord.SerializerOptions));
	}

	private static bool IsComplete(string directory, string packageSignature)
	{
		SessionCopyRecord? record = ReadRecord(Path.Combine(directory, SessionFileName));
		return record is { Complete: true } && string.Equals(record.PackageSignature, packageSignature, StringComparison.Ordinal);
	}

	private static SessionCopyRecord? ReadRecord(string recordPath)
	{
		if (!File.Exists(recordPath)) return null;

		try
		{
			return JsonSerializer.Deserialize<SessionCopyRecord>(File.ReadAllText(recordPath), SessionCopyRecord.SerializerOptions);
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[MapSessionCopy] '{recordPath}' could not be read: {exception.Message}");
			return null;
		}
	}

	private static void SweepSessionFolders(string sessionRoot, string keepDirectory, bool keepMostRecentCompleteFolder = false)
	{
		if (!Directory.Exists(sessionRoot)) return;

		string retained = keepDirectory;
		if (keepMostRecentCompleteFolder && retained.Length == 0)
		{
			retained = FindMostRecentCompleteFolder(sessionRoot);
		}

		foreach (string directory in Directory.EnumerateDirectories(sessionRoot))
		{
			string full = Path.GetFullPath(directory);
			if (retained.Length > 0 && string.Equals(full, Path.GetFullPath(retained), StringComparison.OrdinalIgnoreCase)) continue;

			TryDeleteDirectory(full);
		}
	}

	private static string FindMostRecentCompleteFolder(string sessionRoot)
	{
		string newest = string.Empty;
		DateTime newestWrite = DateTime.MinValue;

		foreach (string directory in Directory.EnumerateDirectories(sessionRoot))
		{
			if (Path.GetFileName(directory).EndsWith(BuildingFolderInfix, StringComparison.Ordinal)) continue;

			string recordPath = Path.Combine(directory, SessionFileName);
			if (!File.Exists(recordPath)) continue;
			if (ReadRecord(recordPath) is not { Complete: true }) continue;

			DateTime written = File.GetLastWriteTimeUtc(recordPath);
			if (written <= newestWrite) continue;

			newestWrite = written;
			newest = directory;
		}

		return newest;
	}

	private static void TryDeleteDirectory(string directory)
	{
		if (!Directory.Exists(directory)) return;

		try
		{
			foreach (string file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
			{
				MakeWritable(file);
			}

			Directory.Delete(directory, recursive: true);
		}
		catch (Exception exception)
		{
			GameLog.LogError($"[MapSessionCopy] '{directory}' could not be removed: {exception.Message}");
		}
	}

	private static bool IsInside(string root, string candidate)
	{
		string normalizedRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
		return candidate.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase);
	}

	public readonly struct MapSessionIdentity
	{
		public int EngineGeneration { get; init; }

		public string GameBuildNumber { get; init; }
	}

	private class SessionCopyRecord
	{
		public static readonly JsonSerializerOptions SerializerOptions = new() { WriteIndented = true };

		public string PackageSignature { get; set; } = string.Empty;
		public int EngineGeneration { get; set; }
		public string StatedBuildNumber { get; set; } = string.Empty;
		public string OriginalHash { get; set; } = string.Empty;
		public int PreparedEngineGeneration { get; set; } = RealmVersion.EngineGeneration;
		public bool Complete { get; set; }
		public DateTimeOffset PreparedAtUtc { get; set; }
	}
}
