using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using Realm.Client.Network;
using Realm.Shared.Distribution;
using Realm.Shared.Metadata;
using Realm.Shared.Services;

namespace Realm.Client.Services;

public static class LocalGeneratedAssetLibrary
{
	private static readonly object SyncRoot = new();
	private static readonly string[] ManifestTags = ["ai", "ai-generated", "generated"];

	public static string FolderName => MapAssetManager.LocalGeneratedAssetsFolderName;
	public static string RootDirectory => MapAssetManager.LocalGeneratedArchiveDirectory;
	public static string ManifestPath => Path.Combine(RootDirectory, "manifest.json");

	public static string StoreFinalizedAsset(byte[] bytes, string extension, string category, string fileName, IEnumerable<string>? tags = null)
	{
		if (bytes == null || bytes.Length == 0)
		{
			throw new InvalidOperationException("Finalized asset is empty.");
		}

		string normalizedExtension = extension.StartsWith('.') ? extension.ToLowerInvariant() : "." + extension.ToLowerInvariant();
		string hash = ContentAddressableStorage.NormalizeBlake3Hash(RealmMetadataHelper.ComputeBlake3(bytes, normalizedExtension));
		if (hash.Length != 64)
		{
			throw new InvalidOperationException("Finalized asset hash is invalid.");
		}

		lock (SyncRoot)
		{
			ContentAddressableStorage storage = MapAssetManager.LocalGeneratedStorage;
			var result = storage.StoreAsset(new MemoryStream(bytes, writable: false), normalizedExtension, precomputedBlake3: hash);
			if (!result.Success)
			{
				throw new InvalidOperationException($"Could not store finalized asset in '{FolderName}': {result.Message}");
			}

			string storedHash = ContentAddressableStorage.NormalizeBlake3Hash(result.Blake3Hash);
			WriteSidecarTags(storage, storedHash, category, tags);
			UpdateManifest(category, fileName, storedHash);
			return storedHash;
		}
	}

	public static (string FileName, string Category) FindManifestEntryByHash(string blake3Hash)
	{
		string normalizedHash = ContentAddressableStorage.NormalizeBlake3Hash(blake3Hash);
		if (normalizedHash.Length == 0) return (string.Empty, string.Empty);
		MapManifest manifest;
		try
		{
			manifest = MapFileService.LoadManifest(RootDirectory);
		}
		catch
		{
			return (string.Empty, string.Empty);
		}

		if (manifest.Assets == null) return (string.Empty, string.Empty);
		foreach (KeyValuePair<string, Dictionary<string, string>> categoryEntry in manifest.Assets.GetAllCategories())
		{
			foreach (KeyValuePair<string, string> itemEntry in categoryEntry.Value)
			{
				if (!string.Equals(ContentAddressableStorage.NormalizeBlake3Hash(itemEntry.Value), normalizedHash, StringComparison.Ordinal)) continue;
				return (Path.GetFileName(itemEntry.Key), categoryEntry.Key);
			}
		}

		return (string.Empty, string.Empty);
	}

	private static void UpdateManifest(string category, string fileName, string hash)
	{
		string root = RootDirectory;
		MapManifest manifest = MapFileService.LoadManifest(root);
		manifest.MapName = FolderName;
		if (string.IsNullOrWhiteSpace(manifest.Author)) manifest.Author = "Realm";
		if (string.IsNullOrWhiteSpace(manifest.Version)) manifest.Version = "1.0.0";
		manifest.Assets ??= new MapManifestAssets();
		manifest.Tags ??= new List<string>();
		foreach (string tag in ManifestTags)
		{
			if (!manifest.Tags.Contains(tag, StringComparer.OrdinalIgnoreCase)) manifest.Tags.Add(tag);
		}

		SetManifestAsset(manifest.Assets, category, fileName, hash);
		MapFileService.SaveManifest(root, manifest);
	}

	private static void SetManifestAsset(MapManifestAssets assets, string category, string fileName, string hash)
	{
		Dictionary<string, string>? categoryMap = assets.GetCategory(category);
		if (categoryMap == null)
		{
			try
			{
				assets.SetCategory(category, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));
				categoryMap = assets.GetCategory(category);
			}
			catch (ArgumentException)
			{
				categoryMap = assets.GetCategory("Other");
				if (categoryMap == null)
				{
					assets.SetCategory("Other", new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));
					categoryMap = assets.GetCategory("Other");
				}
			}
		}

		if (categoryMap == null)
		{
			throw new InvalidOperationException($"Could not add finalized asset category '{category}' to '{FolderName}'.");
		}

		categoryMap[fileName] = hash;
	}

	private static void WriteSidecarTags(ContentAddressableStorage storage, string hash, string category, IEnumerable<string>? tags)
	{
		string? existingMetadata = storage.GetAssetMetadata(hash);
		JsonObject metadataObject;
		if (!string.IsNullOrWhiteSpace(existingMetadata))
		{
			try
			{
				metadataObject = JsonNode.Parse(existingMetadata) as JsonObject ?? new JsonObject();
			}
			catch
			{
				metadataObject = new JsonObject();
			}
		}
		else
		{
			metadataObject = new JsonObject();
		}

		var mergedTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		if (metadataObject["tags"] is JsonArray existingTags)
		{
			foreach (JsonNode? tagNode in existingTags)
			{
				string? existingTag = tagNode?.ToString()?.Trim();
				if (!string.IsNullOrEmpty(existingTag)) mergedTags.Add(existingTag);
			}
		}

		mergedTags.Add("ai");
		mergedTags.Add("ai-generated");
		mergedTags.Add("generated");
		mergedTags.Add(category);
		if (tags != null)
		{
			foreach (string tag in tags)
			{
				string? cleanTag = tag?.Trim();
				if (!string.IsNullOrEmpty(cleanTag)) mergedTags.Add(cleanTag);
			}
		}

		metadataObject["tags"] = new JsonArray(mergedTags
			.OrderBy(tag => tag, StringComparer.OrdinalIgnoreCase)
			.Select(tag => (JsonNode)JsonValue.Create(tag)!)
			.ToArray());
		string metadataJson = metadataObject.ToJsonString(new JsonSerializerOptions { WriteIndented = true });

		try
		{
			string shardDirectory = Path.Combine(storage.SidecarCacheDirectory, hash.Substring(0, 2));
			Directory.CreateDirectory(shardDirectory);
			File.WriteAllText(Path.Combine(shardDirectory, $"{hash}.json"), metadataJson);
			storage.UpdateSidecarCache(hash, metadataJson);
		}
		catch
		{
		}
	}
}
