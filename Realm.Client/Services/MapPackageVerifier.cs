using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Godot;
using Realm.Shared.Distribution;
using Realm.Shared.Metadata;
using Realm.Shared.Services;

namespace Realm.Client.Services;

public static class MapPackageVerifier
{
	public const string HackedMessageKey = "Warning: This map is not the original version. It may be hacked and will not be loaded.";

	public static string VerifyDirectory(string mapDirectory)
	{
		VerifyResult result = Evaluate(mapDirectory, recordFirstUse: true);
		if (!result.IsHacked) return string.Empty;

		if (result.Reason.Length > 0)
		{
			GameLog.LogError($"[MapPackageVerifier] '{mapDirectory}' refused: {result.Reason}");
		}

		return TranslationServer.Translate(HackedMessageKey);
	}

	private readonly record struct HackedCheckCacheEntry(string Stamp, bool IsHacked);
	private static readonly ConcurrentDictionary<string, HackedCheckCacheEntry> _hackedCheckCache = new(StringComparer.OrdinalIgnoreCase);

	public static bool IsHackedMap(string mapDirectory)
	{
		if (string.IsNullOrWhiteSpace(mapDirectory)) return Evaluate(mapDirectory, recordFirstUse: false).IsHacked;

		string key;
		try
		{
			key = Path.GetFullPath(mapDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
		}
		catch
		{
			return Evaluate(mapDirectory, recordFirstUse: false).IsHacked;
		}

		string stamp = BuildHackedCheckStamp(key);
		if (_hackedCheckCache.TryGetValue(key, out HackedCheckCacheEntry cached) && string.Equals(cached.Stamp, stamp, StringComparison.Ordinal))
		{
			return cached.IsHacked;
		}

		bool isHacked = Evaluate(mapDirectory, recordFirstUse: false).IsHacked;
		_hackedCheckCache[key] = new HackedCheckCacheEntry(stamp, isHacked);
		return isHacked;
	}

	private static string BuildHackedCheckStamp(string mapDirectory)
	{
		string manifestPath = Path.Combine(mapDirectory, "manifest.json");
		string signaturePath = MapFileService.GetManifestSignaturePath(manifestPath);
		return $"{FileStamp(manifestPath)}|{FileStamp(signaturePath)}";
	}

	private static string FileStamp(string path)
	{
		try
		{
			var info = new FileInfo(path);
			return info.Exists ? $"{info.Length}:{info.LastWriteTimeUtc.Ticks}" : "missing";
		}
		catch
		{
			return "unreadable";
		}
	}

	private static VerifyResult Evaluate(string mapDirectory, bool recordFirstUse)
	{
		if (string.IsNullOrWhiteSpace(mapDirectory) || !Directory.Exists(mapDirectory))
		{
			return VerifyResult.Hacked("the map directory does not exist");
		}

		if (IsBuiltInMapDirectory(mapDirectory))
		{
			return VerifyResult.Valid;
		}

		string manifestPath = Path.Combine(mapDirectory, "manifest.json");
		if (!File.Exists(manifestPath))
		{
			return VerifyResult.Hacked("manifest.json is missing");
		}

		byte[] manifestBytes;
		MapManifest manifest;
		try
		{
			manifestBytes = File.ReadAllBytes(manifestPath);
			string manifestJson = Encoding.UTF8.GetString(manifestBytes).TrimStart('\uFEFF');
			manifest = MapManifest.LoadFromJson(manifestJson);
		}
		catch (Exception exception)
		{
			return VerifyResult.Hacked($"manifest.json cannot be read: {exception.Message}");
		}

		if (!MapNameNormalizer.IsValidMapName(manifest.MapName))
		{
			return VerifyResult.Hacked("the map name must use only ASCII characters");
		}

		string? signatureBase64 = MapFileService.ReadManifestSignature(manifestPath);
		if (!AuthorSignatureHelper.VerifyManifestSignature(manifestBytes, manifest.AuthorKey, signatureBase64))
		{
			return VerifyResult.Hacked("the manifest signature is missing or invalid");
		}

		string key = manifest.AuthorKey!.Trim();
		HashSet<string> expectedFiles = VerifyListedFiles(mapDirectory, manifest);
		if (expectedFiles == null)
		{
			return VerifyResult.Hacked("a listed map file is missing or modified");
		}

		expectedFiles.Add(Path.GetFullPath(manifestPath));
		expectedFiles.Add(Path.GetFullPath(MapFileService.GetManifestSignaturePath(manifestPath)));
		if (HasUnlistedFiles(mapDirectory, expectedFiles, manifest.Files.Values))
		{
			return VerifyResult.Hacked("the map folder holds a file the manifest does not list");
		}

		string mapName = string.IsNullOrWhiteSpace(manifest.MapName)
			? Path.GetFileName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(mapDirectory)))
			: manifest.MapName;
		string dataDirectory = Path.GetFullPath(OS.GetUserDataDir());
		if (MapFirstUsePinStore.IsPinnedToDifferentKey(dataDirectory, mapName, mapDirectory, key))
		{
			return VerifyResult.Hacked("the first-use key pinned for this map name belongs to a different author");
		}

		if (recordFirstUse && !MapFirstUsePinStore.PinIfUnpinned(dataDirectory, mapName, mapDirectory, key))
		{
			return VerifyResult.Hacked("the first-use key could not be pinned");
		}

		return VerifyResult.Valid;
	}

	private static HashSet<string>? VerifyListedFiles(string mapDirectory, MapManifest manifest)
	{
		var expectedFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (var file in manifest.Files)
		{
			string? filePath = manifest.ResolveFileOnDisk(mapDirectory, file.Key);
			if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath))
			{
				return null;
			}

			string expectedHash = ContentAddressableStorage.NormalizeBlake3Hash(file.Value);
			string actualHash;
			try
			{
				byte[] bytes = File.ReadAllBytes(filePath);
				actualHash = RealmMetadataHelper.ComputeBlake3(bytes, Path.GetExtension(filePath).ToLowerInvariant());
			}
			catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
			{
				return null;
			}

			if (!string.Equals(expectedHash, actualHash, StringComparison.OrdinalIgnoreCase))
			{
				return null;
			}

			expectedFiles.Add(Path.GetFullPath(filePath));
		}

		return expectedFiles;
	}

	private static bool HasUnlistedFiles(string mapDirectory, HashSet<string> expectedFiles, IEnumerable<string> manifestHashes)
	{
		var listedHashes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (string value in manifestHashes)
		{
			string normalized = ContentAddressableStorage.NormalizeBlake3Hash(value);
			if (normalized.Length > 0) listedHashes.Add(normalized);
		}

		try
		{
			foreach (string filePath in Directory.GetFiles(mapDirectory, "*", SearchOption.AllDirectories))
			{
				if (expectedFiles.Contains(Path.GetFullPath(filePath))) continue;

				byte[] bytes = File.ReadAllBytes(filePath);
				string hash = RealmMetadataHelper.ComputeBlake3(bytes, Path.GetExtension(filePath).ToLowerInvariant());
				if (listedHashes.Contains(hash)) continue;

				return true;
			}

			return false;
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			return true;
		}
	}

	private static bool IsBuiltInMapDirectory(string mapDirectory)
	{
		try
		{
			string normalizedInput = mapDirectory.Replace('\\', '/').TrimEnd('/');
			if (normalizedInput.Equals("res://Maps", StringComparison.OrdinalIgnoreCase)) return true;
			if (normalizedInput.StartsWith("res://Maps/", StringComparison.OrdinalIgnoreCase)) return true;

			string builtInMaps = Path.GetFullPath(ProjectSettings.GlobalizePath("res://Maps")).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
			string fullMap = Path.GetFullPath(mapDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
			if (string.Equals(fullMap, builtInMaps, StringComparison.OrdinalIgnoreCase)) return true;

			return fullMap.StartsWith(builtInMaps + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
		}
		catch (Exception)
		{
			return false;
		}
	}

	private readonly struct VerifyResult
	{
		private VerifyResult(bool isHacked, string reason)
		{
			IsHacked = isHacked;
			Reason = reason;
		}

		public bool IsHacked { get; }

		public string Reason { get; }

		public static VerifyResult Valid => new(false, string.Empty);

		public static VerifyResult Hacked(string reason) => new(true, reason);
	}
}
