using System.IO.Compression;
using System.Text;
using Blake3;
using Realm.Shared.Metadata;
using Realm.Shared.Services;

namespace Realm.Shared.Distribution;

public static class MapArchiveHelper
{
	public static readonly byte[] RmapMagic = "RMAP"u8.ToArray();
	public const uint CurrentVersion = 1;

	public static string CreateRmapArchive(
		string sourceDirectory,
		string destinationRmapPath,
		Action<float, string>? progressCallback = null,
		int compressionLevel = 1)
	{
		PrepareArchiveDestination(sourceDirectory, destinationRmapPath);

		DistributionReferences? references = BuildDistributionReferences(sourceDirectory);
		var filesToArchive = GetFilesToArchive(sourceDirectory);
		if (IndexArchivedFilesInManifest(sourceDirectory, filesToArchive, references))
		{
			string signaturePath = Path.GetFullPath(MapFileService.GetManifestSignaturePath(sourceDirectory));
			filesToArchive.RemoveAll(file => string.Equals(Path.GetFullPath(file), signaturePath, StringComparison.OrdinalIgnoreCase));
		}

		SortFilesForArchive(filesToArchive, sourceDirectory);

		WriteFilesToZipArchive(filesToArchive, sourceDirectory, destinationRmapPath, progressCallback, references);

		return AppendContentHashToRmapFileName(destinationRmapPath, sourceDirectory);
	}

	public static void StageCanonicalCopy(string sourceDirectory, string destinationDirectory)
	{
		if (Directory.Exists(destinationDirectory) && !DirectoryDeletion.TryDelete(destinationDirectory, out string deleteError))
		{
			throw new IOException($"The old staging folder '{destinationDirectory}' could not be removed: {deleteError}");
		}

		Directory.CreateDirectory(destinationDirectory);

		DistributionReferences? references = BuildDistributionReferences(sourceDirectory);
		var filesToCopy = GetFilesToArchive(sourceDirectory);
		foreach (string file in filesToCopy)
		{
			string relativePath = Path.GetRelativePath(sourceDirectory, file).Replace('\\', '/');
			string targetPath = Path.Combine(destinationDirectory, relativePath);
			Directory.CreateDirectory(Path.GetDirectoryName(targetPath) ?? destinationDirectory);
			if (references != null && string.Equals(relativePath, references.RelativePath, StringComparison.OrdinalIgnoreCase))
			{
				File.WriteAllBytes(targetPath, references.Bytes);
				continue;
			}

			File.Copy(file, targetPath, overwrite: true);
			ClearReadOnly(targetPath);
		}
	}

	private static void ClearReadOnly(string filePath)
	{
		FileAttributes attributes = File.GetAttributes(filePath);
		if ((attributes & FileAttributes.ReadOnly) != 0)
		{
			File.SetAttributes(filePath, attributes & ~FileAttributes.ReadOnly);
		}
	}

	private static string AppendContentHashToRmapFileName(string rmapPath, string sourceDirectory)
	{
		string shortHash = MapPackageHash.Short(MapPackageHash.ReadManifestHash(sourceDirectory));
		if (string.IsNullOrEmpty(shortHash)) return rmapPath;

		string directory = Path.GetDirectoryName(rmapPath) ?? string.Empty;
		string baseName = Path.GetFileNameWithoutExtension(rmapPath);
		if (baseName.Length > MapPackageHash.DisplayLength + 1 && baseName[baseName.Length - MapPackageHash.DisplayLength - 1] == '_')
		{
			string suffix = baseName.Substring(baseName.Length - MapPackageHash.DisplayLength);
			if (suffix.All(Uri.IsHexDigit))
			{
				baseName = baseName.Substring(0, baseName.Length - MapPackageHash.DisplayLength - 1);
			}
		}

		string renamedPath = Path.Combine(directory, $"{baseName}_{shortHash}.rmap");
		if (string.Equals(Path.GetFullPath(rmapPath), Path.GetFullPath(renamedPath), StringComparison.OrdinalIgnoreCase)) return rmapPath;

		File.Move(rmapPath, renamedPath, overwrite: true);
		return renamedPath;
	}

	private static void PrepareArchiveDestination(string sourceDirectory, string destinationRmapPath)
	{
		if (string.IsNullOrWhiteSpace(sourceDirectory) || !Directory.Exists(sourceDirectory))
		{
			throw new DirectoryNotFoundException($"Source directory '{sourceDirectory}' does not exist.");
		}

		string? destinationDir = Path.GetDirectoryName(destinationRmapPath);
		if (!string.IsNullOrEmpty(destinationDir) && !Directory.Exists(destinationDir))
		{
			Directory.CreateDirectory(destinationDir);
		}

		if (File.Exists(destinationRmapPath))
		{
			File.Delete(destinationRmapPath);
		}
	}

public static void SyncManifestReferences(string sourceDirectory)
	{
		if (string.IsNullOrWhiteSpace(sourceDirectory) || !Directory.Exists(sourceDirectory)) return;
		DistributionReferences? references = BuildDistributionReferences(sourceDirectory);
		if (references == null) return;
		IndexArchivedFilesInManifest(sourceDirectory, GetFilesToArchive(sourceDirectory), references, requireArchiveMembership: false);
	}

	private static bool IndexArchivedFilesInManifest(string sourceDirectory, IReadOnlyList<string> filesToArchive, DistributionReferences? references, bool requireArchiveMembership = true)
	{
		if (references == null) return false;

		bool carriesReferences = !requireArchiveMembership && File.Exists(Path.Combine(sourceDirectory, references.RelativePath));
		if (requireArchiveMembership)
		{
			foreach (string filePath in filesToArchive)
			{
				string relativePath = Path.GetRelativePath(sourceDirectory, filePath).Replace('\\', '/');
				if (string.Equals(relativePath, references.RelativePath, StringComparison.OrdinalIgnoreCase))
				{
					carriesReferences = true;
					break;
				}
			}
		}

		if (!carriesReferences) return false;

		string manifestPath = Path.Combine(sourceDirectory, "manifest.json");
		if (!File.Exists(manifestPath)) return false;

		MapManifest manifest;
		try
		{
			manifest = MapManifest.LoadFromJson(File.ReadAllText(manifestPath));
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
		{
			return false;
		}

		if (manifest == null) return false;

		Dictionary<string, string> listedFiles = manifest.Files;
		string normalizedAssetKey = ContentAddressableStorage.NormalizeBlake3Hash(references.AssetKey);
		if (listedFiles.TryGetValue(references.RelativePath, out string? existingHash) &&
		    string.Equals(ContentAddressableStorage.NormalizeBlake3Hash(existingHash), normalizedAssetKey, StringComparison.OrdinalIgnoreCase))
		{
			return false;
		}

		listedFiles[references.RelativePath] = normalizedAssetKey;
		manifest.FileSizes![references.RelativePath] = references.Bytes.Length;
		manifest.AuthorKey = null;
		MapFileService.WriteAllTextAtomically(manifestPath, manifest.ToJson());
		MapFileService.DeleteManifestSignature(manifestPath);
		return true;
	}

	private static bool IsIgnoredPath(string relPath)
	{
		string[] prefixes = [".git/", ".agent/", "obj/", ".godot/", ".sidecarcache/", ".vscode/", ".vs/", $"bin/{MapFileService.DebugBuildFlavor}/", $"bin/{MapFileService.ReleaseBuildFlavor}/", $"bin/{MapFileService.ScriptStagingDirectoryNamePrefix}"];
		string[] suffixes = [".tmp", ".rmap", ".7z", ".zip", ".rar", ".tar", ".gz", ".bak", ".backup", ".rkey", ".elf", ".jit.elf"];

		if (prefixes.Any(p => relPath.StartsWith(p, StringComparison.OrdinalIgnoreCase))) return true;
		if (suffixes.Any(s => relPath.EndsWith(s, StringComparison.OrdinalIgnoreCase))) return true;
		if (relPath.Contains("/obj/", StringComparison.OrdinalIgnoreCase)) return true;
		if (string.Equals(Path.GetFileName(relPath), MapFileService.RetiredBuildFlavorFileName, StringComparison.OrdinalIgnoreCase)) return true;
		if (MapFileService.IsDebugScriptFileName(relPath)) return true;

		string fileName = Path.GetFileName(relPath);
		if (string.Equals(fileName, MapMetadataMerger.MetadataPartialFileName, StringComparison.OrdinalIgnoreCase)) return true;

		return string.Equals(fileName, "authorship_key.pem", StringComparison.OrdinalIgnoreCase);
	}

	private static List<string> GetFilesToArchive(string sourceDirectory)
	{
		string manifestPath = Path.Combine(sourceDirectory, "manifest.json");
		if (!File.Exists(manifestPath))
		{
			throw new FileNotFoundException("The map has no manifest.json, so there is no file list to package.", manifestPath);
		}

		MapManifest manifest = MapFileService.LoadManifest(manifestPath);
		HashSet<string> manifestFiles = manifest.ResolveFilesOnDisk(sourceDirectory);
		manifestFiles.Add(Path.GetFullPath(manifestPath));
		string manifestSignaturePath = MapFileService.GetManifestSignaturePath(manifestPath);
		if (File.Exists(manifestSignaturePath)) manifestFiles.Add(Path.GetFullPath(manifestSignaturePath));

		var allFiles = Directory.GetFiles(sourceDirectory, "*", SearchOption.AllDirectories);
		var filesToArchive = new List<string>(allFiles.Length);

		foreach (var file in allFiles)
		{
			if (!manifestFiles.Contains(Path.GetFullPath(file))) continue;
			if (ShouldIncludeFile(file, sourceDirectory))
			{
				filesToArchive.Add(file);
			}
		}

		return filesToArchive;
	}

	private static bool ShouldIncludeFile(string file, string sourceDirectory)
	{
		string relativePath = Path.GetRelativePath(sourceDirectory, file).Replace('\\', '/');

		if (IsIgnoredPath(relativePath)) return false;

		var fileInfo = new FileInfo(file);
		if (!fileInfo.Exists) return false;
		if (fileInfo.Length == 0) return false;

		return true;
	}

	private static void SortFilesForArchive(List<string> filesToArchive, string sourceDirectory)
	{
		filesToArchive.Sort((a, b) =>
		{
			string relA = Path.GetRelativePath(sourceDirectory, a).Replace('\\', '/');
			string relB = Path.GetRelativePath(sourceDirectory, b).Replace('\\', '/');
			int priorityA = GetFilePriority(relA);
			int priorityB = GetFilePriority(relB);
			if (priorityA != priorityB) return priorityA.CompareTo(priorityB);
			return string.Compare(relA, relB, StringComparison.OrdinalIgnoreCase);
		});
	}

	private static void WriteFilesToZipArchive(List<string> filesToArchive, string sourceDirectory, string destinationRmapPath, Action<float, string>? progressCallback, DistributionReferences? references)
	{
		using var fileStream = new FileStream(destinationRmapPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920);
		using var zipArchive = new ZipArchive(fileStream, ZipArchiveMode.Create, leaveOpen: false);

		int total = filesToArchive.Count;
		for (int i = 0; i < total; i++)
		{
			string file = filesToArchive[i];
			string relativePath = Path.GetRelativePath(sourceDirectory, file).Replace('\\', '/');
			progressCallback?.Invoke((float)(i + 1) / Math.Max(1, total), relativePath);

			if (references != null && string.Equals(relativePath, references.RelativePath, StringComparison.OrdinalIgnoreCase))
			{
				var referencesEntry = zipArchive.CreateEntry(relativePath, CompressionLevel.NoCompression);
				using var referencesStream = referencesEntry.Open();
				referencesStream.Write(references.Bytes, 0, references.Bytes.Length);
				continue;
			}

			var entry = zipArchive.CreateEntry(relativePath, CompressionLevel.NoCompression);
			using var entryStream = entry.Open();
			using var inputFs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.SequentialScan);
			inputFs.CopyTo(entryStream, 81920);
		}
	}

	public static byte[]? GetReferencesDistributionBytes(string sourceDirectory)
	{
		if (string.IsNullOrWhiteSpace(sourceDirectory) || !Directory.Exists(sourceDirectory)) return null;
		return BuildDistributionReferences(sourceDirectory)?.Bytes;
	}

	private static DistributionReferences? BuildDistributionReferences(string sourceDirectory)
	{
		string path = Path.Combine(sourceDirectory, MapReferences.FileName);
		if (!File.Exists(path)) return null;

		MapReferences? references = MapReferences.Load(sourceDirectory);
		if (references == null)
		{
			throw new InvalidDataException($"The map keeps '{MapReferences.FileName}' and it cannot be read, so the package cannot state the maps it is composed from.");
		}

		const string extension = ".json";
		byte[] bytes = Encoding.UTF8.GetBytes(references.ToDistributionJson());
		return new DistributionReferences
		{
			RelativePath = MapReferences.FileName,
			Bytes = bytes,
			AssetKey = $"{RealmMetadataHelper.ComputeBlake3(bytes, extension)}{extension}"
		};
	}

	private class DistributionReferences
	{
		public string RelativePath { get; init; } = string.Empty;

		public byte[] Bytes { get; init; } = Array.Empty<byte>();

		public string AssetKey { get; init; } = string.Empty;
	}

	public static RmapHeaderInfo? ReadHeaderFromRmap(string rmapFilePath)
	{
		if (string.IsNullOrWhiteSpace(rmapFilePath) || !File.Exists(rmapFilePath)) return null;

		var (manifestJson, _) = ReadManifestFromArchive(rmapFilePath);
		if (string.IsNullOrWhiteSpace(manifestJson)) return null;

		try
		{
			var manifest = MapManifest.LoadFromJson(manifestJson);
			if (manifest == null) return null;
			return ReadHeaderFromManifest(manifest);
		}
		catch
		{
			return null;
		}
	}

	public static RmapHeaderInfo? ReadHeaderFromManifest(MapManifest manifest)
	{
		if (manifest == null) return null;
		return new RmapHeaderInfo
		{
			MapName = manifest.MapName ?? string.Empty,
			Version = manifest.Version ?? "1.0.0",
			Author = manifest.Author ?? "Unknown",
			Description = manifest.Description ?? string.Empty,
			Tags = manifest.Tags ?? new List<string>()
		};
	}

	public static (byte[]? ManifestBytes, string RootPrefix) ReadManifestBytesFromArchive(ZipArchive zipArchive)
	{
		if (zipArchive == null) return (null, string.Empty);
		foreach (var entry in zipArchive.Entries)
		{
			string norm = entry.FullName.Replace('\\', '/');
			if (norm.EndsWith("manifest.json", StringComparison.OrdinalIgnoreCase) &&
			    (norm.Equals("manifest.json", StringComparison.OrdinalIgnoreCase) || norm.EndsWith("/manifest.json", StringComparison.OrdinalIgnoreCase)))
			{
				string rootPrefix = norm.Length > "manifest.json".Length
					? norm.Substring(0, norm.Length - "manifest.json".Length)
					: string.Empty;

				using var entryStream = entry.Open();
				using var memoryStream = new MemoryStream();
				entryStream.CopyTo(memoryStream);
				return (memoryStream.ToArray(), rootPrefix);
			}
		}

		return (null, string.Empty);
	}

	public static (string? ManifestJson, string RootPrefix) ReadManifestFromArchive(ZipArchive zipArchive)
	{
		var (manifestBytes, rootPrefix) = ReadManifestBytesFromArchive(zipArchive);
		return (manifestBytes == null ? null : Encoding.UTF8.GetString(manifestBytes), rootPrefix);
	}

	public static (string? ManifestJson, string RootPrefix) ReadManifestFromArchive(string archiveFilePath)
	{
		if (string.IsNullOrWhiteSpace(archiveFilePath) || !File.Exists(archiveFilePath))
		{
			return (null, string.Empty);
		}

		using var zipArchive = ZipFile.OpenRead(archiveFilePath);
		return ReadManifestFromArchive(zipArchive);
	}

	public static void ExtractArchiveToCasAndTarget(
		ZipArchive zipArchive,
		ContentAddressableStorage cas,
		string targetDirectory,
		MapManifest manifest,
		string rootPrefix,
		Action<float>? progressCallback = null)
	{
		if (zipArchive == null) throw new ArgumentNullException(nameof(zipArchive));
		if (cas == null) throw new ArgumentNullException(nameof(cas));
		if (string.IsNullOrWhiteSpace(targetDirectory)) throw new ArgumentNullException(nameof(targetDirectory));

		if (!Directory.Exists(targetDirectory))
		{
			Directory.CreateDirectory(targetDirectory);
		}

		var casFileMap = BuildCasFileMap(manifest);

		var nonDirectoryEntries = zipArchive.Entries
			.Where(e => !(string.IsNullOrWhiteSpace(e.Name) && e.FullName.EndsWith("/")))
			.ToList();

		ProcessEntriesWithProgress(nonDirectoryEntries, rootPrefix, targetDirectory, cas, casFileMap, progressCallback);
		ProcessManifestLinks(manifest, targetDirectory, cas);
	}

	private static void ProcessEntriesWithProgress(
		List<ZipArchiveEntry> entries,
		string rootPrefix,
		string targetDirectory,
		ContentAddressableStorage cas,
		Dictionary<string, string> casFileMap,
		Action<float>? progressCallback)
	{
		int totalEntries = Math.Max(1, entries.Count);
		int processed = 0;
		long lastProgressReportTicks = 0;

		foreach (var entry in entries)
		{
			ProcessArchiveEntry(entry, rootPrefix, targetDirectory, cas, casFileMap);

			processed++;
			long now = Environment.TickCount64;
			if (now - lastProgressReportTicks >= 50 || processed == totalEntries)
			{
				lastProgressReportTicks = now;
				progressCallback?.Invoke((float)processed / totalEntries);
			}
		}
	}

	private static void ProcessManifestLinks(MapManifest manifest, string targetDirectory, ContentAddressableStorage cas)
	{
		if (manifest.Files == null) return;

		foreach (var kvp in manifest.Files)
		{
			ProcessManifestFileLink(kvp, targetDirectory, cas);
		}
	}

	private static readonly string[] ModelSubFolders = { "items", "attachments", "projectiles", "weapons", "props", "units", "buildings", "resources" };

	private static Dictionary<string, string> BuildCasFileMap(MapManifest manifest)
	{
		var casFileMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		if (manifest.Files == null) return casFileMap;

		foreach (var kvp in manifest.Files)
		{
			string relKey = NormalizeManifestKey(kvp.Key);
			casFileMap[relKey] = ContentAddressableStorage.NormalizeBlake3Hash(kvp.Value);
		}

		foreach (var kvp in manifest.Files)
		{
			string relKey = NormalizeManifestKey(kvp.Key);
			if (!relKey.StartsWith("Assets/models/", StringComparison.OrdinalIgnoreCase)) continue;

			string normHash = ContentAddressableStorage.NormalizeBlake3Hash(kvp.Value);
			string fileName = Path.GetFileName(relKey);
			foreach (var sub in ModelSubFolders)
			{
				casFileMap.TryAdd($"Assets/models/{sub}/{fileName}", normHash);
			}
		}

		return casFileMap;
	}

	private static string NormalizeManifestKey(string manifestKey)
	{
		string relativeKey = manifestKey.StartsWith("res://", StringComparison.OrdinalIgnoreCase) ? manifestKey.Substring(6) : manifestKey;
		return relativeKey.TrimStart('/', '\\').Replace('\\', '/');
	}

	private static void ProcessManifestFileLink(KeyValuePair<string, string> kvp, string targetDirectory, ContentAddressableStorage cas)
	{
		string rel = kvp.Key.StartsWith("res://", StringComparison.OrdinalIgnoreCase) ? kvp.Key.Substring(6) : kvp.Key;
		rel = rel.TrimStart('/', '\\').Replace('\\', '/');
		string destFilePath = Path.Combine(targetDirectory, rel.Replace('/', Path.DirectorySeparatorChar));

		if (File.Exists(destFilePath)) return;

		string normHash = ContentAddressableStorage.NormalizeBlake3Hash(kvp.Value);
		string? casFilePath = cas.FindAssetFilePath(normHash);

		if (casFilePath != null)
		{
			HardLinkHelper.CreateHardLinkOrCopy(destFilePath, casFilePath, overwrite: false);
		}
	}

	private static void ProcessArchiveEntry(
		ZipArchiveEntry entry,
		string rootPrefix,
		string targetDirectory,
		ContentAddressableStorage cas,
		Dictionary<string, string> casFileMap)
	{
		WriteEntryToTarget(entry, rootPrefix, targetDirectory, cas, casFileMap);
	}

	private static void WriteEntryToTarget(
		ZipArchiveEntry entry,
		string rootPrefix,
		string targetDirectory,
		ContentAddressableStorage cas,
		Dictionary<string, string> casFileMap)
	{
		string norm = entry.FullName.Replace('\\', '/');
		if (!string.IsNullOrEmpty(rootPrefix) && norm.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
		{
			norm = norm.Substring(rootPrefix.Length);
		}

		norm = norm.TrimStart('/');
		if (string.IsNullOrEmpty(norm)) return;

		string destFilePath = Path.Combine(targetDirectory, norm.Replace('/', Path.DirectorySeparatorChar));

		string? destDir = Path.GetDirectoryName(destFilePath);
		if (!string.IsNullOrEmpty(destDir) && !Directory.Exists(destDir))
		{
			Directory.CreateDirectory(destDir);
		}

		using (var outStream = new FileStream(destFilePath, FileMode.Create, FileAccess.Write, FileShare.None, 81920))
		using (var inStream = entry.Open())
		{
			inStream.CopyTo(outStream, 81920);
		}

		if (!casFileMap.TryGetValue(norm, out string? normHash) || string.IsNullOrEmpty(normHash)) return;

		string extension = Path.GetExtension(norm).ToLowerInvariant();
		if (!cas.HasAsset(normHash))
		{
			cas.StoreAssetFromFile(destFilePath, normHash);
		}

		string? casFilePath = cas.FindAssetFilePath(normHash);
		if (casFilePath == null || !File.Exists(casFilePath)) return;

		if (ContentAddressableStorage.FilesHaveIdenticalContent(destFilePath, casFilePath))
		{
			HardLinkHelper.CreateHardLinkOrCopy(destFilePath, casFilePath, overwrite: true);
			return;
		}

		Console.Error.WriteLine($"[MapArchiveHelper] Archive entry '{norm}' does not match the cached asset '{normHash}{extension}'. Keeping the archive copy.");
	}

	public static void ExtractArchiveIntoCas(string archiveFilePath, ContentAddressableStorage cas, Action<float>? progressCallback = null)
	{
		if (string.IsNullOrWhiteSpace(archiveFilePath) || !File.Exists(archiveFilePath))
		{
			throw new FileNotFoundException($"Archive file '{archiveFilePath}' not found.");
		}

		if (cas == null)
		{
			throw new ArgumentNullException(nameof(cas));
		}

		var (manifestJson, rootPrefix) = ReadManifestFromArchive(archiveFilePath);
		if (string.IsNullOrWhiteSpace(manifestJson))
		{
			return;
		}

		var manifest = MapManifest.LoadFromJson(manifestJson);
		if (manifest == null || manifest.Files == null || manifest.Files.Count == 0)
		{
			return;
		}

		using var zipArchive = ZipFile.OpenRead(archiveFilePath);

		var entriesByKey = BuildEntriesMap(zipArchive, rootPrefix);
		ProcessManifestFilesIntoCas(manifest, entriesByKey, cas, progressCallback);
	}

	private static Dictionary<string, ZipArchiveEntry> BuildEntriesMap(ZipArchive zipArchive, string rootPrefix)
	{
		var entriesByKey = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
		foreach (var entry in zipArchive.Entries)
		{
			string norm = entry.FullName.Replace('\\', '/');
			if (!string.IsNullOrEmpty(rootPrefix) && norm.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
			{
				norm = norm.Substring(rootPrefix.Length);
			}

			norm = norm.TrimStart('/');
			entriesByKey[norm] = entry;
		}

		return entriesByKey;
	}

	private static void ProcessManifestFilesIntoCas(
		MapManifest manifest,
		Dictionary<string, ZipArchiveEntry> entriesByKey,
		ContentAddressableStorage cas,
		Action<float>? progressCallback)
	{
		int total = manifest.Files!.Count;
		int processed = 0;

		foreach (var kvp in manifest.Files)
		{
			string relPath = kvp.Key.StartsWith("res://", StringComparison.OrdinalIgnoreCase)
				? kvp.Key.Substring(6)
				: kvp.Key;
			relPath = relPath.TrimStart('/', '\\').Replace('\\', '/');

			string hashOrKey = kvp.Value;
			string normHash = ContentAddressableStorage.NormalizeBlake3Hash(hashOrKey);

			if (!cas.HasAsset(normHash) && entriesByKey.TryGetValue(relPath, out var zipEntry))
			{
				using var entryStream = zipEntry.Open();
				string ext = Path.GetExtension(relPath).ToLowerInvariant();
				cas.StoreAsset(entryStream, ext, precomputedBlake3: normHash);
			}

			processed++;
			if (total > 0)
			{
				progressCallback?.Invoke((float)processed / total);
			}
		}
	}

	public static void ExtractArchive(string archiveFilePath, string targetDirectory, Action<float>? progressCallback = null)
	{
		if (string.IsNullOrWhiteSpace(archiveFilePath) || !File.Exists(archiveFilePath))
		{
			throw new FileNotFoundException($"Archive file '{archiveFilePath}' not found.");
		}

		if (!Directory.Exists(targetDirectory))
		{
			Directory.CreateDirectory(targetDirectory);
		}

		using var zipArchive = ZipFile.OpenRead(archiveFilePath);
		var (_, rootPrefix) = ReadManifestFromArchive(zipArchive);
		var fileEntries = zipArchive.Entries
			.Where(e => !(string.IsNullOrWhiteSpace(e.Name) && e.FullName.EndsWith("/")))
			.ToList();
		int total = fileEntries.Count;
		int processed = 0;

		foreach (var entry in fileEntries)
		{
			string relativePath = StripRootPrefix(entry.FullName.Replace('\\', '/'), rootPrefix);
			if (string.IsNullOrEmpty(relativePath)) continue;

			string destinationPath = Path.Combine(targetDirectory, relativePath.Replace('/', Path.DirectorySeparatorChar));
			string? destinationDir = Path.GetDirectoryName(destinationPath);
			if (!string.IsNullOrEmpty(destinationDir) && !Directory.Exists(destinationDir))
			{
				Directory.CreateDirectory(destinationDir);
			}

			using (var outStream = new FileStream(destinationPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920))
			using (var entryStream = entry.Open())
			{
				entryStream.CopyTo(outStream, 81920);
			}

			processed++;
			if (total > 0)
			{
				progressCallback?.Invoke((float)processed / total);
			}
		}
	}

	private static string StripRootPrefix(string entryPath, string rootPrefix)
	{
		string normalized = entryPath;
		if (!string.IsNullOrEmpty(rootPrefix) && normalized.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
		{
			normalized = normalized.Substring(rootPrefix.Length);
		}

		return normalized.TrimStart('/');
	}

	private static bool IsWorkspaceApiLibFile(string fileName)
	{
		return fileName.Equals("Realm.MapAPI.dll", StringComparison.OrdinalIgnoreCase) ||
		       fileName.Equals("Realm.MapAPI.pdb", StringComparison.OrdinalIgnoreCase) ||
		       fileName.Equals("Realm.MapAPI.xml", StringComparison.OrdinalIgnoreCase) ||
		       fileName.Equals("Realm.Ecs.dll", StringComparison.OrdinalIgnoreCase) ||
		       fileName.Equals("Realm.Ecs.pdb", StringComparison.OrdinalIgnoreCase);
	}

	private static int GetFilePriority(string relPath)
	{
		if (relPath.Equals("manifest.json", StringComparison.OrdinalIgnoreCase)) return 0;
		if (relPath.Equals(MapFileService.ManifestSignatureFileName, StringComparison.OrdinalIgnoreCase)) return 1;
		if (relPath.Equals("metadata.json", StringComparison.OrdinalIgnoreCase)) return 2;
		return 10;
	}
	public static void DeduplicateWorkspaceBuildArtifacts(string workspacePath)
	{
		if (string.IsNullOrEmpty(workspacePath) || !Directory.Exists(workspacePath)) return;

		try
		{
			string binDir = Path.Combine(workspacePath, "bin");
			if (Directory.Exists(binDir))
			{
				string scriptDirectory = MapFileService.ResolveScriptOutputDirectory(workspacePath);

				foreach (string entry in Directory.GetFileSystemEntries(binDir))
				{
					if (string.Equals(entry, scriptDirectory, StringComparison.OrdinalIgnoreCase)) continue;
					DeleteEntry(entry);
				}

				if (Directory.Exists(scriptDirectory))
				{
					foreach (string file in Directory.GetFiles(scriptDirectory, "Realm.*", SearchOption.TopDirectoryOnly))
					{
						if (!IsWorkspaceApiLibFile(Path.GetFileName(file))) continue;

						try { File.Delete(file); }
						catch (Exception exception)
						{
							Console.Error.WriteLine($"[MapArchiveHelper] could not remove the stale API library {file}: {exception.GetType().Name}: {exception.Message}");
						}
					}

					string retiredFlavorMarker = Path.Combine(scriptDirectory, MapFileService.RetiredBuildFlavorFileName);
					if (File.Exists(retiredFlavorMarker))
					{
						try { File.Delete(retiredFlavorMarker); }
						catch (Exception exception)
						{
							Console.Error.WriteLine($"[MapArchiveHelper] could not remove the retired build marker {retiredFlavorMarker}: {exception.GetType().Name}: {exception.Message}");
						}
					}
				}
			}

			var elfFiles = Directory.GetFiles(workspacePath, "*.elf", SearchOption.AllDirectories);
			foreach (var file in elfFiles)
			{
				try { File.Delete(file); }
				catch (Exception exception)
				{
					Console.Error.WriteLine($"[MapArchiveHelper] could not remove the stray ELF {file}: {exception.GetType().Name}: {exception.Message}");
				}
			}
		}
		catch (Exception ex)
		{
			Console.Error.WriteLine($"[MapArchiveHelper] could not deduplicate the workspace build artifacts under {workspacePath}: {ex.GetType().Name}: {ex.Message}");
		}
	}

	private static void DeleteEntry(string path)
	{
		try
		{
			if (Directory.Exists(path)) Directory.Delete(path, true);
			else File.Delete(path);
		}
		catch
		{
		}
	}
}