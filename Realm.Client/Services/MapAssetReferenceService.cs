using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Realm.Client.Utils;
using Realm.Shared.Distribution;
using Realm.Shared.Metadata;
using Realm.Shared.Services;

namespace Realm.Client.Services;

public class ReferencedMapAsset
{
	public string Blake3 { get; set; } = string.Empty;
	public string FileName { get; set; } = string.Empty;
	public string ManifestKey { get; set; } = string.Empty;
	public string Category { get; set; } = string.Empty;
	public string FilePath { get; set; } = string.Empty;
	public string Extension { get; set; } = string.Empty;
}

public static class MapAssetReferenceService
{
	public static Dictionary<string, ReferencedMapAsset> CollectReferencedMapAssets(string workspacePath)
	{
		var result = new Dictionary<string, ReferencedMapAsset>(StringComparer.OrdinalIgnoreCase);
		BuildManifestAssetIndex(workspacePath, out Dictionary<string, ReferencedMapAsset> _, out Dictionary<string, ReferencedMapAsset> byBlake3);
		if (byBlake3.Count == 0) return result;

		MapMetadata metadata = MapFileService.LoadMetadata(workspacePath);
		string metadataJson = MapFileService.SaveMetadataToJson(metadata);
		foreach (ReferencedMapAsset asset in byBlake3.Values)
		{
			if (string.IsNullOrWhiteSpace(asset.FileName)) continue;
			if (!MapAssetHelper.IsAssetReferencedInMetadataJson(metadataJson, asset.FileName)) continue;
			result[asset.Blake3] = asset;
		}

		return result;
	}

	public static Dictionary<string, ReferencedMapAsset> CollectManifestAssetsByFileName(string workspacePath)
	{
		BuildManifestAssetIndex(workspacePath, out Dictionary<string, ReferencedMapAsset> byFileName, out Dictionary<string, ReferencedMapAsset> _);
		return byFileName;
	}

	public static Dictionary<string, ReferencedMapAsset> CollectManifestAssetsByBlake3(string workspacePath)
	{
		BuildManifestAssetIndex(workspacePath, out Dictionary<string, ReferencedMapAsset> _, out Dictionary<string, ReferencedMapAsset> byBlake3);
		return byBlake3;
	}

	private static void BuildManifestAssetIndex(
		string workspacePath,
		out Dictionary<string, ReferencedMapAsset> byFileName,
		out Dictionary<string, ReferencedMapAsset> byBlake3)
	{
		byFileName = new Dictionary<string, ReferencedMapAsset>(StringComparer.OrdinalIgnoreCase);
		byBlake3 = new Dictionary<string, ReferencedMapAsset>(StringComparer.OrdinalIgnoreCase);
		if (string.IsNullOrWhiteSpace(workspacePath) || !Directory.Exists(workspacePath)) return;

		MapManifest manifest;
		try
		{
			manifest = MapFileService.LoadManifest(workspacePath);
		}
		catch
		{
			return;
		}

		if (manifest.Assets == null) return;
		var hashToPath = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		foreach (KeyValuePair<string, string> fileEntry in manifest.Files)
		{
			string normalizedHash = ContentAddressableStorage.NormalizeBlake3Hash(fileEntry.Value);
			if (normalizedHash.Length == 0 || hashToPath.ContainsKey(normalizedHash)) continue;
			string? resolvedPath = manifest.ResolveFileOnDisk(workspacePath, fileEntry.Key);
			if (!string.IsNullOrEmpty(resolvedPath))
			{
				hashToPath[normalizedHash] = resolvedPath;
			}
		}

		foreach (KeyValuePair<string, Dictionary<string, string>> categoryEntry in manifest.Assets.GetAllCategories())
		{
			foreach (KeyValuePair<string, string> itemEntry in categoryEntry.Value)
			{
				string normalizedHash = ContentAddressableStorage.NormalizeBlake3Hash(itemEntry.Value);
				if (normalizedHash.Length == 0) continue;
				string fileName = Path.GetFileName(itemEntry.Key.Replace('\\', '/'));
				if (string.IsNullOrWhiteSpace(fileName)) continue;
				if (byBlake3.ContainsKey(normalizedHash)) continue;
				hashToPath.TryGetValue(normalizedHash, out string? filePath);
				if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath)) continue;

				var asset = new ReferencedMapAsset
				{
					Blake3 = normalizedHash,
					FileName = fileName,
					ManifestKey = itemEntry.Key,
					Category = MapAssetHelper.NormalizeCategoryKey(categoryEntry.Key),
					FilePath = filePath,
					Extension = Path.GetExtension(fileName).ToLowerInvariant()
				};
				byBlake3[normalizedHash] = asset;
				if (!byFileName.ContainsKey(fileName)) byFileName[fileName] = asset;
			}
		}
	}

	public static int ReplaceAssetReferences(MapMetadata metadata, string oldFileName, string newFileName)
	{
		if (metadata == null || string.IsNullOrWhiteSpace(oldFileName) || string.IsNullOrWhiteSpace(newFileName)) return 0;
		string oldName = Path.GetFileName(oldFileName.Replace('\\', '/'));
		string newName = Path.GetFileName(newFileName.Replace('\\', '/'));
		if (oldName.Length == 0 || newName.Length == 0 || string.Equals(oldName, newName, StringComparison.OrdinalIgnoreCase)) return 0;

		int replacedCount = 0;
		var visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
		ReplaceInObject(metadata, oldName, newName, visited, ref replacedCount);
		return replacedCount;
	}

	private static void ReplaceInObject(object target, string oldName, string newName, HashSet<object> visited, ref int replacedCount)
	{
		Type type = target.GetType();
		if (!IsMetadataObjectType(type)) return;
		if (!visited.Add(target)) return;

		foreach (PropertyInfo property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
		{
			if (!property.CanRead || property.GetIndexParameters().Length > 0) continue;
			if (property.PropertyType == typeof(string))
			{
				if (!property.CanWrite) continue;
				string? currentValue = property.GetValue(target) as string;
				if (!MatchesAssetReference(currentValue, oldName)) continue;
				property.SetValue(target, ReplaceReferenceValue(currentValue!, oldName, newName));
				replacedCount++;
				continue;
			}

			object? value = property.GetValue(target);
			if (value == null) continue;
			ReplaceInValue(value, oldName, newName, visited, ref replacedCount);
		}
	}

	private static void ReplaceInValue(object value, string oldName, string newName, HashSet<object> visited, ref int replacedCount)
	{
		if (value is IDictionary dictionary)
		{
			var keys = new List<object>();
			foreach (object key in dictionary.Keys) keys.Add(key);
			foreach (object key in keys)
			{
				object? entryValue = dictionary[key];
				object effectiveKey = key;
				if (key is string keyString && MatchesAssetReference(keyString, oldName))
				{
					effectiveKey = ReplaceReferenceValue(keyString, oldName, newName);
					replacedCount++;
				}

				object? effectiveValue = entryValue;
				if (entryValue is string stringValue)
				{
					if (MatchesAssetReference(stringValue, oldName))
					{
						effectiveValue = ReplaceReferenceValue(stringValue, oldName, newName);
						replacedCount++;
					}
				}
				else if (entryValue != null && IsMetadataObjectType(entryValue.GetType()))
				{
					ReplaceInObject(entryValue, oldName, newName, visited, ref replacedCount);
				}

				if (!Equals(effectiveKey, key))
				{
					dictionary.Remove(key);
					dictionary[effectiveKey] = effectiveValue;
				}
				else if (!Equals(effectiveValue, entryValue))
				{
					dictionary[key] = effectiveValue;
				}
			}

			return;
		}

		if (value is IList list)
		{
			for (int index = 0; index < list.Count; index++)
			{
				object? item = list[index];
				if (item is string stringItem)
				{
					if (!MatchesAssetReference(stringItem, oldName)) continue;
					list[index] = ReplaceReferenceValue(stringItem, oldName, newName);
					replacedCount++;
				}
				else if (item != null && IsMetadataObjectType(item.GetType()))
				{
					ReplaceInObject(item, oldName, newName, visited, ref replacedCount);
				}
			}

			return;
		}

		if (IsMetadataObjectType(value.GetType()))
		{
			ReplaceInObject(value, oldName, newName, visited, ref replacedCount);
		}
	}

	private static bool IsMetadataObjectType(Type type)
	{
		if (type == null || type.IsPrimitive || type.IsEnum || type == typeof(string)) return false;
		string? typeNamespace = type.Namespace;
		return typeNamespace != null
			&& (typeNamespace.StartsWith("Realm.Shared.Metadata", StringComparison.Ordinal)
				|| typeNamespace.StartsWith("Realm.EditorAPI", StringComparison.Ordinal));
	}

	private static bool MatchesAssetReference(string? value, string oldName)
	{
		if (string.IsNullOrWhiteSpace(value)) return false;
		string fileName = Path.GetFileName(value.Trim().Replace('\\', '/'));
		return string.Equals(fileName, oldName, StringComparison.OrdinalIgnoreCase);
	}

	private static string ReplaceReferenceValue(string value, string oldName, string newName)
	{
		if (string.IsNullOrEmpty(value)) return value;
		int separatorIndex = value.LastIndexOfAny(['/', '\\']);
		if (separatorIndex < 0) return newName;
		return value[..(separatorIndex + 1)] + newName;
	}
}
