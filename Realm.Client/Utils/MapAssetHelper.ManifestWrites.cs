using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Godot;
using Realm.Client.Services;
using Realm.Shared.Distribution;
using Realm.Shared.Maps;
using Realm.Shared.Metadata;
using Realm.Shared.Services;

namespace Realm.Client.Utils;


public static partial class MapAssetHelper
{
	public static void SaveAssetsToManifest(string mapDirectory, MapManifestAssets assets, bool removeFromMetadata = true)
	{
		if (assets == null) return;

		string targetDirectory = string.IsNullOrEmpty(mapDirectory)
			? MapWorkspaceService.GetActiveWorkspacePath()
			: mapDirectory;

		if (!Directory.Exists(targetDirectory))
		{
			Directory.CreateDirectory(targetDirectory);
		}

		EnsureAllAssetsHaveBlake3Hashes(assets, targetDirectory);

		var manifest = MapFileService.LoadManifest(targetDirectory);
		manifest.Assets = assets;
		MapFileService.SaveManifest(targetDirectory, manifest);
	}

	public static void UpdateManifestAsset(
		string mapDirectory,
		string category,
		string fileName,
		string blake3Hash)
	{
		string targetDirectory = string.IsNullOrEmpty(mapDirectory)
			? MapWorkspaceService.GetActiveWorkspacePath()
			: mapDirectory;

		var manifest = MapFileService.LoadManifest(targetDirectory);
		manifest.Assets ??= new MapManifestAssets();

		string normalizedCategory = NormalizeCategoryKey(category);
		var dict = manifest.Assets.GetCategory(normalizedCategory);
		if (dict == null)
		{
			dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
			manifest.Assets.SetCategory(normalizedCategory, dict);
		}

		dict[fileName] = blake3Hash;
		MapFileService.SaveManifest(targetDirectory, manifest);
	}

	public static void RemoveManifestAsset(
		string? mapDirectory,
		string category,
		string fileName)
	{
		string targetDirectory = string.IsNullOrEmpty(mapDirectory)
			? MapWorkspaceService.GetActiveWorkspacePath()
			: mapDirectory;

		var manifest = MapFileService.LoadManifest(targetDirectory);
		if (manifest.Assets != null)
		{
			string normalizedCategory = NormalizeCategoryKey(category);
			var dict = manifest.Assets.GetCategory(normalizedCategory);
			if (dict != null)
			{
				dict.Remove(fileName);
				MapFileService.SaveManifest(targetDirectory, manifest);
			}
		}
	}

	public static void SyncManifestWithWorkspace(string mapDirectory)
	{
		string targetDirectory = string.IsNullOrEmpty(mapDirectory)
			? MapWorkspaceService.GetActiveWorkspacePath()
			: mapDirectory;

		if (!Directory.Exists(targetDirectory)) return;
		string manifestPath = Path.Combine(targetDirectory, "manifest.json");
		if (!File.Exists(manifestPath)) return;

		try
		{
			MapManifest manifest = MapFileService.LoadManifest(targetDirectory);
			MapMetadata metadata = MapFileService.LoadMetadata(targetDirectory);
			string metadataJson = MapFileService.SaveMetadataToJson(metadata);
			string fullRoot = Path.GetFullPath(targetDirectory);
			var flatFiles = new Dictionary<string, string>(manifest.Files, StringComparer.OrdinalIgnoreCase);
			var listedDiskPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			bool changed = false;

			foreach (string key in flatFiles.Keys.ToList())
			{
				string? diskPath = manifest.ResolveFileOnDisk(targetDirectory, key);
				if (string.IsNullOrEmpty(diskPath) || !File.Exists(diskPath))
				{
					flatFiles.Remove(key);
					changed = true;
					continue;
				}

				string relativePath = Path.GetRelativePath(fullRoot, diskPath).Replace('\\', '/');
				if (MapManifest.IsIgnoredPath(relativePath))
				{
					flatFiles.Remove(key);
					changed = true;
					continue;
				}

				listedDiskPaths.Add(Path.GetFullPath(diskPath));
				string assetKey = ComputeManifestAssetKey(diskPath);
				if (!string.Equals(flatFiles[key], assetKey, StringComparison.OrdinalIgnoreCase))
				{
					flatFiles[key] = assetKey;
					changed = true;
				}
			}

			manifest.Files = flatFiles;

			foreach (string filePath in EnumerateSyncFiles(fullRoot))
			{
				string relativePath = Path.GetRelativePath(fullRoot, filePath).Replace('\\', '/');
				if (MapManifest.IsIgnoredPath(relativePath)) continue;

				string fullPath = Path.GetFullPath(filePath);
				if (listedDiskPaths.Contains(fullPath)) continue;
				if (flatFiles.ContainsKey(relativePath)) continue;

				bool include = relativePath.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase)
					? IsAssetReferencedInMetadataJson(metadataJson, relativePath)
					: manifest.IsCandidateFile(relativePath);
				if (!include) continue;

				flatFiles[relativePath] = ComputeManifestAssetKey(filePath);
				listedDiskPaths.Add(fullPath);
				changed = true;
			}

			if (!changed) return;

			manifest.Assets = MapManifest.UnflattenFilesToAssets(flatFiles);
			MapFileService.SaveManifest(targetDirectory, manifest);
		}
		catch (Exception ex)
		{
			GameLog.LogError($"[MapAssetHelper] SyncManifestWithWorkspace error: {ex.Message}");
		}
	}

	private static string ComputeManifestAssetKey(string filePath)
	{
		byte[] fileBytes = File.ReadAllBytes(filePath);
		string extension = Path.GetExtension(filePath).ToLowerInvariant();
		string hash = RealmMetadataHelper.ComputeBlake3(fileBytes, extension);
		return string.IsNullOrEmpty(extension) ? hash : $"{hash}{extension}";
	}

	private static IEnumerable<string> EnumerateSyncFiles(string root)
	{
		var directories = new Stack<string>();
		directories.Push(root);

		while (directories.Count > 0)
		{
			string directory = directories.Pop();
			string[] files;
			try
			{
				files = Directory.GetFiles(directory);
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				continue;
			}

			foreach (string file in files)
			{
				yield return file;
			}

			string[] children;
			try
			{
				children = Directory.GetDirectories(directory);
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				continue;
			}

			foreach (string child in children)
			{
				string relativeDirectory = Path.GetRelativePath(root, child).Replace('\\', '/');
				if (IsIgnoredSyncDirectory(relativeDirectory)) continue;
				directories.Push(child);
			}
		}
	}

	private static bool IsIgnoredSyncDirectory(string relativeDirectory)
	{
		string[] ignored = { ".git", ".vs", ".vscode", ".godot", ".sidecarcache", "obj" };
		foreach (string name in ignored)
		{
			if (string.Equals(relativeDirectory, name, StringComparison.OrdinalIgnoreCase) ||
			    relativeDirectory.EndsWith("/" + name, StringComparison.OrdinalIgnoreCase))
			{
				return true;
			}
		}

		return false;
	}

	public static void PruneNonExistentAssetsFromManifest(string mapDirectory)
	{
		string targetDirectory = string.IsNullOrEmpty(mapDirectory)
			? MapWorkspaceService.GetActiveWorkspacePath()
			: mapDirectory;

		if (!Directory.Exists(targetDirectory)) return;

		try
		{
			var manifest = MapFileService.LoadManifest(targetDirectory);
			if (manifest.Assets == null) return;

			foreach (var categoryKvp in manifest.Assets.GetAllCategories())
			{
				PruneCategoryAssets(targetDirectory, categoryKvp.Key, categoryKvp.Value);
			}

			MapFileService.SaveManifest(targetDirectory, manifest);
		}
		catch (Exception ex)
		{
			GameLog.LogError($"[MapAssetHelper] PruneNonExistentAssetsFromManifest error: {ex.Message}");
		}
	}

	public static void PruneUnusedAssetsFromManifest(string mapDirectory)
	{
		string targetDirectory = string.IsNullOrEmpty(mapDirectory)
			? MapWorkspaceService.GetActiveWorkspacePath()
			: mapDirectory;

		if (!Directory.Exists(targetDirectory)) return;

		try
		{
			var existingManifest = MapFileService.LoadManifest(targetDirectory);
			if (existingManifest.Assets == null) return;

			MapManifest manifest = RebuildManifestFromDisk(targetDirectory, existingManifest);

			var metadata = MapFileService.LoadMetadata(targetDirectory);
			if (PruneUnusedTerrainSwatches(targetDirectory, metadata))
			{
				MapFileService.SaveMetadata(targetDirectory, metadata);
			}

			string metadataJson = MapFileService.SaveMetadataToJson(metadata);
			string referenceText = metadataJson + "\n" + CollectSourceReferenceText(targetDirectory);

			foreach (var categoryKvp in manifest.Assets.GetAllCategories())
			{
				if (string.Equals(categoryKvp.Key, "other", StringComparison.OrdinalIgnoreCase)) continue;
				PruneUnusedCategoryAssets(categoryKvp.Value, referenceText);
			}

			MapFileService.SaveManifest(targetDirectory, manifest);
			DeleteUnreferencedAssetFiles(targetDirectory);
		}
		catch (Exception ex)
		{
			GameLog.LogError($"[MapAssetHelper] PruneUnusedAssetsFromManifest error: {ex.Message}");
		}
	}

	private static MapManifest RebuildManifestFromDisk(string mapDirectory, MapManifest existingManifest)
	{
		MapManifest rebuilt = MapManifest.CreateFromDirectory(
			mapDirectory,
			existingManifest.MapName,
			existingManifest.Author,
			existingManifest.Version,
			existingManifest.Description,
			existingManifest.Tags);

		rebuilt.Maintainers = existingManifest.Maintainers != null ? new List<string>(existingManifest.Maintainers) : new List<string>();
		rebuilt.Attribution_SourceMap = existingManifest.Attribution_SourceMap != null ? new List<string>(existingManifest.Attribution_SourceMap) : new List<string>();
		rebuilt.IsTestVersion = existingManifest.IsTestVersion;

		foreach (var categoryKvp in rebuilt.Assets!.GetAllCategories())
		{
			PruneCategoryAssets(mapDirectory, categoryKvp.Key, categoryKvp.Value);
		}

		return rebuilt;
	}

	private static string CollectSourceReferenceText(string mapDirectory)
	{
		var builder = new StringBuilder();
		try
		{
			foreach (string filePath in Directory.EnumerateFiles(mapDirectory, "*.cs", SearchOption.AllDirectories))
			{
				string relativePath = Path.GetRelativePath(mapDirectory, filePath).Replace('\\', '/');
				if (IsIgnoredReferenceSourcePath(relativePath)) continue;

				try
				{
					builder.Append(File.ReadAllText(filePath)).Append('\n');
				}
				catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
				{
				}
			}
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
		}

		return builder.ToString();
	}

	private static bool IsIgnoredReferenceSourcePath(string relativePath)
	{
		return relativePath.StartsWith("bin/", StringComparison.OrdinalIgnoreCase) ||
		       relativePath.StartsWith("obj/", StringComparison.OrdinalIgnoreCase) ||
		       relativePath.StartsWith(".git/", StringComparison.OrdinalIgnoreCase) ||
		       relativePath.StartsWith(".vscode/", StringComparison.OrdinalIgnoreCase) ||
		       relativePath.StartsWith(".godot/", StringComparison.OrdinalIgnoreCase) ||
		       relativePath.StartsWith(".vs/", StringComparison.OrdinalIgnoreCase) ||
		       relativePath.StartsWith(".sidecarcache/", StringComparison.OrdinalIgnoreCase) ||
		       relativePath.StartsWith(".backups/", StringComparison.OrdinalIgnoreCase) ||
		       relativePath.StartsWith(".tmp/", StringComparison.OrdinalIgnoreCase) ||
		       relativePath.StartsWith(".agent/", StringComparison.OrdinalIgnoreCase) ||
		       relativePath.StartsWith(".freebuff/", StringComparison.OrdinalIgnoreCase) ||
		       relativePath.Contains("/obj/", StringComparison.OrdinalIgnoreCase) ||
		       relativePath.Contains("/bin/", StringComparison.OrdinalIgnoreCase);
	}

	private static void DeleteUnreferencedAssetFiles(string mapDirectory)
	{
		string assetsDirectory = Path.Combine(mapDirectory, "Assets");
		if (!Directory.Exists(assetsDirectory)) return;

		MapManifest manifest = MapFileService.LoadManifest(mapDirectory);
		HashSet<string> referencedFiles = manifest.ResolveFilesOnDisk(mapDirectory);

		foreach (string filePath in Directory.GetFiles(assetsDirectory, "*", SearchOption.AllDirectories))
		{
			string fullPath = Path.GetFullPath(filePath);
			if (referencedFiles.Contains(fullPath)) continue;

			try
			{
				File.Delete(fullPath);
			}
			catch (Exception ex)
			{
				GameLog.LogError($"[MapAssetHelper] Failed to delete unreferenced asset '{fullPath}': {ex.Message}");
			}
		}
	}

	private static bool PruneUnusedTerrainSwatches(string mapDirectory, MapMetadata metadata)
	{
		if (metadata?.Textures == null || metadata.Textures.Count == 0) return false;

		var usedSwatchIndices = new HashSet<int>();
		if (!TryCollectSplatSwatchIndices(mapDirectory, MapTerrainFiles.SplatPrefix, 0, usedSwatchIndices) ||
		    !TryCollectSplatSwatchIndices(mapDirectory, MapTerrainFiles.CliffSplatPrefix, 1, usedSwatchIndices))
		{
			return false;
		}

		if (usedSwatchIndices.Count == 0) return false;

		SwatchSlotInfo[] slots = TextureSwatchSlots.ResolveSlots(metadata.Textures, mapDirectory);
		var usedTextures = new HashSet<TextureMetadata>();
		foreach (int swatchIndex in usedSwatchIndices)
		{
			if (swatchIndex < 0 || swatchIndex >= slots.Length) continue;

			TextureMetadata? texture = slots[swatchIndex].MetadataNode;
			if (texture == null) continue;

			texture.SwatchIndex = swatchIndex;
			usedTextures.Add(texture);
		}

		var keysToRemove = new List<string>();
		foreach (var textureKvp in metadata.Textures)
		{
			if (textureKvp.Value == null || !usedTextures.Contains(textureKvp.Value))
			{
				keysToRemove.Add(textureKvp.Key);
			}
		}

		foreach (string key in keysToRemove)
		{
			metadata.Textures.Remove(key);
		}

		return keysToRemove.Count > 0;
	}

	private static bool TryCollectSplatSwatchIndices(string mapDirectory, string prefix, int fallbackIndex, HashSet<int> usedIndices)
	{
		float[]? indices = MapTerrainFiles.TryReadSplatIndices(mapDirectory, prefix, out int indicesWidth, out int indicesHeight);
		float[]? weights = MapTerrainFiles.TryReadSplatWeights(mapDirectory, prefix, out int weightsWidth, out int weightsHeight);
		if (indices == null || weights == null)
		{
			usedIndices.Add(fallbackIndex);
			return true;
		}

		if (indicesWidth != weightsWidth || indicesHeight != weightsHeight) return false;

		int texelCount = indicesWidth * indicesHeight;
		int requiredLength = texelCount * MapTerrainFiles.ChannelsPerTexel;
		if (texelCount <= 0 || indices.Length < requiredLength || weights.Length < requiredLength) return false;

		for (int texel = 0; texel < texelCount; texel++)
		{
			int baseIndex = texel * MapTerrainFiles.ChannelsPerTexel;
			for (int channel = 0; channel < MapTerrainFiles.ChannelsPerTexel; channel++)
			{
				if (weights[baseIndex + channel] <= 0f) continue;

				int swatchIndex = (int)MathF.Round(indices[baseIndex + channel]);
				if (swatchIndex >= 0 && swatchIndex < TextureSwatchSlots.MaxSlots)
				{
					usedIndices.Add(swatchIndex);
				}
			}
		}

		return true;
	}

	private static void PruneUnusedCategoryAssets(Dictionary<string, string> catDict, string metadataJson)
	{
		var itemsToRemove = new List<string>();
		foreach (var itemKvp in catDict)
		{
			string assetName = itemKvp.Key;
			if (!IsAssetReferencedInMetadataJson(metadataJson, assetName))
			{
				itemsToRemove.Add(assetName);
			}
		}

		foreach (var item in itemsToRemove)
		{
			catDict.Remove(item);
		}
	}

	public static bool IsAssetReferencedInMetadataJson(string metadataJson, string assetName)
	{
		if (string.IsNullOrWhiteSpace(assetName)) return false;

		if (ContainsJsonReference(metadataJson, assetName)) return true;

		string baseName = Path.GetFileName(assetName);
		if (!string.Equals(baseName, assetName, StringComparison.OrdinalIgnoreCase) &&
		    ContainsJsonReference(metadataJson, baseName))
		{
			return true;
		}

		string stem = Path.GetFileNameWithoutExtension(baseName);
		if (!string.IsNullOrEmpty(stem) &&
		    !string.Equals(stem, baseName, StringComparison.OrdinalIgnoreCase) &&
		    ContainsJsonReference(metadataJson, stem))
		{
			return true;
		}

		return false;
	}

	private static bool ContainsJsonReference(string text, string value)
	{
		return text.Contains($"\"{value}\"", StringComparison.OrdinalIgnoreCase) ||
		       text.Contains($"'{value}'", StringComparison.OrdinalIgnoreCase) ||
		       text.Contains($"/{value}\"", StringComparison.OrdinalIgnoreCase) ||
		       text.Contains($"/{value}'", StringComparison.OrdinalIgnoreCase) ||
		       text.Contains($"\\{value}\"", StringComparison.OrdinalIgnoreCase) ||
		       text.Contains($"\\{value}'", StringComparison.OrdinalIgnoreCase);
	}

	private static void PruneCategoryAssets(string targetDirectory, string rawCategory, Dictionary<string, string> catDict)
	{
		string category = NormalizeCategoryKey(rawCategory);
		string subFolder = GetSubFolderForCategory(category);
		bool isModel = IsModelCategory(category);

		var itemsToRemove = new List<string>();
		foreach (var itemKvp in catDict)
		{
			string fileName = itemKvp.Key;
			string? diskPath = isModel
				? FindModelOnDisk(targetDirectory, subFolder, fileName)
				: FindAssetOnDisk(targetDirectory, subFolder, fileName);

			if (string.IsNullOrEmpty(diskPath) || !File.Exists(diskPath))
			{
				itemsToRemove.Add(fileName);
			}
			else if (string.IsNullOrEmpty(itemKvp.Value))
			{
				string hash = RealmMetadataHelper.ComputeBlake3(diskPath);
				if (!string.IsNullOrEmpty(hash))
				{
					catDict[fileName] = hash;
				}
			}
		}

		foreach (var item in itemsToRemove)
		{
			catDict.Remove(item);
		}
	}

	private static readonly Dictionary<string, string> CategoryToSubFolder = new(StringComparer.OrdinalIgnoreCase)
	{
		{ "Character", "models/units" },
		{ "Building", "models/buildings" },
		{ "Prop", "models/props" },
		{ "Item", "models/items" },
		{ "Spritesheet", "vfx_spritesheets" },
		{ "vfx_spritesheets", "vfx_spritesheets" },
		{ "vfxspritesheets", "vfx_spritesheets" },
		{ "vfx", "vfx_spritesheets" },
		{ "vfx_radial", "vfx_radial" },
		{ "vfx_vertical", "vfx_vertical" },
		{ "Animation", "animations" },
		{ "SoundEffect", "audio/sfx" },
		{ "Music", "audio/music" },
		{ "Icon", "icons" },
		{ "Decal", "decals" },
		{ "Ribbon", "ribbons" },
		{ "Noise", "noise" },
		{ "Skybox", "skyboxes" },
		{ "Terrain", "textures" },
		{ "Shader", "shaders" }
	};

	public static string GetSubFolderForCategoryKey(string category)
	{
		return GetSubFolderForCategory(NormalizeCategoryKey(category));
	}

	private static string GetSubFolderForCategory(string category)
	{
		if (CategoryToSubFolder.TryGetValue(category, out string? subFolder))
		{
			return subFolder;
		}

		return category.ToLowerInvariant();
	}

	private static bool IsModelCategory(string category)
	{
		return category is "Character" or "Building" or "Prop" or "Item";
	}

	public static void EnsureManifestJson(string directory)
	{
		if (string.IsNullOrEmpty(directory)) return;

		string manifestPath = Path.Combine(directory, "manifest.json");
		if (!File.Exists(manifestPath) || new FileInfo(manifestPath).Length == 0)
		{
			string templateManifest = MapWorkspaceService.GetTemplatePath("manifest.json");
			if (!string.IsNullOrEmpty(templateManifest) && File.Exists(templateManifest))
			{
				try
				{
					File.Copy(templateManifest, manifestPath, true);
				}
				catch
				{
				}
			}
		}

		var manifest = MapFileService.LoadManifest(directory);
		if (manifest.Assets == null)
		{
			manifest.Assets = new MapManifestAssets();
			MapFileService.SaveManifest(directory, manifest);
		}
	}

}
