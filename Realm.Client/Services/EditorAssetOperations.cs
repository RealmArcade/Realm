using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Encodings.Web;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using LiteDB;
using Realm.Client.Core;
using Realm.Client.Network;
using Realm.Client.Utils;
using Realm.EditorAPI;
using Realm.Shared.Distribution;
using Realm.Shared.Metadata;
using Realm.Shared.Services;

namespace Realm.Client.Services;

/// <summary>
///     Finding and importing the assets a template points at: the index query, the search query derived from a template
///     id, template JSON traversal, asset-type mapping and the property-to-type rules. None of it reads editor state, so
///     it can run without an editor session; EditorService forwards the public methods because they are the IEditorAPI
///     surface. The random-assignment orchestration stays on EditorService because it owns the metadata-sync timestamp.
/// </summary>
public static partial class EditorAssetOperations
{
	[GeneratedRegex(@"[^a-zA-Z]+")]
	public static partial Regex NonAlphaRegex();

	private static HashSet<string>? GetAllowedTypeStrings(HashSet<AssetType>? allowedTypes)
	{
		if (allowedTypes == null || allowedTypes.Count == 0)
		{
			return null;
		}

		var typeStrings = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (var t in allowedTypes)
		{
			typeStrings.Add(t.ToString());
			typeStrings.Add(t.ToCanonicalString());
			var norm = RealmMetadataHelper.NormalizeAssetType(t);
			if (norm.HasValue)
			{
				typeStrings.Add(norm.Value.ToCanonicalString());
			}
		}

		return typeStrings;
	}

	public static List<Asset> SearchAssets(AssetType[] assetTypes, string query, int limit = 5)
	{
		string cacheFilePath = AssetIndexService.GetCacheFilePath();
		var connectionString = new ConnectionString
		{
			Filename = cacheFilePath,
			Connection = ConnectionType.Shared
		};

		var allowedTypes = assetTypes != null && assetTypes.Length > 0
			? new HashSet<AssetType>(assetTypes)
			: null;
		var allowedTypeStrings = GetAllowedTypeStrings(allowedTypes);

		if (string.IsNullOrWhiteSpace(query))
		{
			var allAssets = new List<IndexedAsset>();

			if (File.Exists(cacheFilePath))
			{
				using (var db = new LiteDatabase(connectionString))
				{
					var col = db.GetCollection<IndexedAsset>("assets");
					IEnumerable<IndexedAsset> candidates;

					if (allowedTypes != null && allowedTypes.Count > 0)
					{
						var bsonTypes = allowedTypes.Select(t => new BsonValue((int)t)).Concat(allowedTypeStrings?.Select(t => new BsonValue(t)) ?? Array.Empty<BsonValue>()).ToArray();
						candidates = col.Find(Query.In("AssetType", bsonTypes));
					}
					else
					{
						candidates = col.FindAll();
					}

					foreach (var candidate in candidates)
					{
						if (candidate == null) continue;

						var mappedType = AssetTypeMapping.MapStringToAssetType(candidate.AssetType, candidate.Extension, candidate.FilePath ?? candidate.DirectoryPath);
						if (allowedTypes != null && !allowedTypes.Contains(mappedType))
						{
							continue;
						}

						allAssets.Add(candidate);
					}
				}
			}

			if (allAssets.Count == 0)
			{
				allAssets = FallbackScanAssets(allowedTypes);
			}

			var rng = new Random();
			rng.Shuffle(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(allAssets));

			return allAssets
				.Take(limit)
				.Select(ToEditorAsset)
				.ToList();
		}

		if (!File.Exists(cacheFilePath))
		{
			var fallbackResults = FallbackScanAssets(allowedTypes);
			var rng = new Random();
			rng.Shuffle(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(fallbackResults));
			return fallbackResults
				.Take(limit)
				.Select(ToEditorAsset)
				.ToList();
		}

		string[] terms = NonAlphaRegex().Split(query)
			.Where(t => !string.IsNullOrWhiteSpace(t))
			.Select(t => t.Trim().ToLowerInvariant())
			.Distinct(StringComparer.OrdinalIgnoreCase)
			.ToArray();

		if (terms.Length == 0)
		{
			return new List<Asset>();
		}

		var indexedAssetMap = new Dictionary<string, IndexedAsset>(StringComparer.OrdinalIgnoreCase);

		using (var db = new LiteDatabase(connectionString))
		{
			var col = db.GetCollection<IndexedAsset>("assets");
			BsonValue[]? bsonTypes = allowedTypes != null && allowedTypes.Count > 0
				? allowedTypes.Select(t => new BsonValue((int)t)).Concat(allowedTypeStrings?.Select(t => new BsonValue(t)) ?? Array.Empty<BsonValue>()).ToArray()
				: null;

			foreach (string term in terms)
			{
				var termQuery = Query.Or(
					Query.Contains("Tags", term),
					Query.Contains("FileName", term)
				);

				var finalQuery = bsonTypes != null
					? Query.And(termQuery, Query.In("AssetType", bsonTypes))
					: termQuery;

				var subCandidates = col.Find(finalQuery);

				foreach (var candidate in subCandidates)
				{
					if (candidate == null) continue;
					string key = !string.IsNullOrEmpty(candidate.Blake3) ? candidate.Blake3 : candidate.FilePath;
					if (string.IsNullOrEmpty(key)) continue;

					if (!indexedAssetMap.ContainsKey(key))
					{
						indexedAssetMap[key] = candidate;
					}
				}
			}
		}

		var filteredAssets = new List<IndexedAsset>();

		foreach (var candidate in indexedAssetMap.Values)
		{
			var mappedType = AssetTypeMapping.MapStringToAssetType(candidate.AssetType, candidate.Extension, candidate.FilePath ?? candidate.DirectoryPath);
			if (allowedTypes != null && !allowedTypes.Contains(mappedType))
			{
				continue;
			}

			filteredAssets.Add(candidate);
		}

		var rankedAssets = filteredAssets
			.Select(asset => new
			{
				Asset = asset,
				MatchCount = CountMatchingTerms(asset, terms)
			})
			.Where(item => item.MatchCount > 0)
			.OrderByDescending(item => item.MatchCount)
			.ThenBy(item => item.Asset.FileName, StringComparer.OrdinalIgnoreCase)
			.Take(limit)
			.Select(item => ToEditorAsset(item.Asset))
			.ToList();

		return rankedAssets;
	}

	public static string ExtractSearchQuery(string templateSlug)
	{
		if (string.IsNullOrWhiteSpace(templateSlug))
		{
			return string.Empty;
		}

		string wsPath = MapWorkspaceService.GetActiveWorkspacePath();
		if (!GameContext.MetadataService.TryLoadMetadata(wsPath, out MapMetadata metadata))
		{
			return string.Empty;
		}

		object? foundTemplate = TemplateObjectLocator.Find(metadata, templateSlug);
		if (foundTemplate == null)
		{
			return string.Empty;
		}

		var op1Terms = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		var assetReferences = new List<string>();
		CollectTermsAndAssetReferences(foundTemplate, op1Terms, assetReferences);

		var op2Terms = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (string assetRef in assetReferences)
		{
			TemplateJsonSearch.ExtractTermsFromAssetReference(wsPath, assetRef, op2Terms);
		}

		var unionedTerms = op1Terms.Union(op2Terms, StringComparer.OrdinalIgnoreCase).ToList();
		var validTerms = new List<string>();

		foreach (string term in unionedTerms)
		{
			if (string.IsNullOrWhiteSpace(term)) continue;

			var results = SearchAssets(Array.Empty<AssetType>(), term, 1);
			if (results.Count > 0)
			{
				validTerms.Add(term);
			}
		}

		return string.Join(" ", validTerms);
	}

	public static void ImportAssets(List<Asset> assets)
	{
		if (assets == null || assets.Count == 0)
		{
			return;
		}

		string wsPath = MapWorkspaceService.GetActiveWorkspacePath();
		var manifest = MapFileService.LoadManifest(wsPath);
		manifest.Assets ??= new MapManifestAssets();

		var existingAssetsDict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		MapManifest.FlattenAssetsInto(existingAssetsDict, manifest.Assets);

		var seenHashes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (var val in existingAssetsDict.Values)
		{
			if (!string.IsNullOrEmpty(val))
			{
				seenHashes.Add(ContentAddressableStorage.NormalizeBlake3Hash(val));
			}
		}

		foreach (var asset in assets)
		{
			if (asset == null || string.IsNullOrEmpty(asset.Blake3))
			{
				continue;
			}

			string normalizedHash = ContentAddressableStorage.NormalizeBlake3Hash(asset.Blake3);
			if (seenHashes.Contains(normalizedHash) || existingAssetsDict.ContainsKey(asset.FileName))
			{
				continue;
			}

			string? casPath = MapAssetManager.Storage.FindAssetFilePath(normalizedHash);
			if (string.IsNullOrEmpty(casPath) || !File.Exists(casPath))
			{
				if (!string.IsNullOrEmpty(asset.FilePath) && File.Exists(asset.FilePath))
				{
					casPath = asset.FilePath;
				}
				else
				{
					continue;
				}
			}

			string category = AssetTypeMapping.MapAssetTypeToCategoryString(asset.AssetType);
			string targetSubFolder = AssetTypeMapping.MapCategoryToDestinationSubFolder(category);
			string targetDir = Path.Combine(wsPath, "Assets", targetSubFolder);
			Directory.CreateDirectory(targetDir);

			string targetFilePath = Path.Combine(targetDir, asset.FileName);
			if (!File.Exists(targetFilePath))
			{
				File.Copy(casPath, targetFilePath, true);
			}

			MapAssetHelper.UpdateManifestAsset(wsPath, category, asset.FileName, normalizedHash);
			seenHashes.Add(normalizedHash);
			existingAssetsDict[asset.FileName] = normalizedHash;
		}
	}

	public static string? SnapshotTemplateJson(string wsPath, string templateSlug)
	{
		if (string.IsNullOrWhiteSpace(templateSlug) || string.IsNullOrEmpty(wsPath))
		{
			return null;
		}

		if (!GameContext.MetadataService.TryLoadMetadata(wsPath, out MapMetadata metadata))
		{
			return null;
		}

		object? template = TemplateObjectLocator.Find(metadata, templateSlug);
		return template == null ? null : System.Text.Json.JsonSerializer.Serialize(template, template.GetType(), MetadataSnapshotOptions);
	}

	public static void RevertTemplateJson(string wsPath, string templateSlug, string? snapshotJson)
	{
		if (string.IsNullOrWhiteSpace(templateSlug) || string.IsNullOrEmpty(wsPath))
		{
			return;
		}

		if (!GameContext.MetadataService.TryLoadMetadata(wsPath, out MapMetadata metadata))
		{
			return;
		}

		object? existing = TemplateObjectLocator.Find(metadata, templateSlug);
		if (existing == null)
		{
			return;
		}

		if (snapshotJson == null)
		{
			if (!TemplateObjectLocator.Remove(metadata, existing)) return;
		}
		else
		{
			object? restored = System.Text.Json.JsonSerializer.Deserialize(snapshotJson, existing.GetType(), MetadataSnapshotOptions);
			if (restored == null || !TemplateObjectLocator.Replace(metadata, existing, restored)) return;
		}

		GameContext.MetadataService.SaveMetadata(wsPath, metadata);
	}

	private static readonly JsonSerializerOptions MetadataSnapshotOptions = new()
	{
		PropertyNameCaseInsensitive = true,
		IncludeFields = true,
		Converters = { new JsonStringEnumConverter() },
		Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
	};

	private static void CollectTermsAndAssetReferences(object template, HashSet<string> terms, List<string> assetReferences)
	{
		foreach (PropertyInfo property in template.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
		{
			if (!property.CanRead || property.GetIndexParameters().Length > 0) continue;

			object? value = property.GetValue(template);
			if (value is null) continue;

			if (value is string text)
			{
				if (string.IsNullOrWhiteSpace(text)) continue;

				if (TemplateJsonSearch.IsAssetExtension(text)) assetReferences.Add(text);
				else AddTerms(text, terms);
				continue;
			}

			if (value is System.Collections.IEnumerable sequence)
			{
				foreach (object? item in sequence)
				{
					if (item is null || item is string) continue;
					CollectTermsAndAssetReferences(item, terms, assetReferences);
				}

				continue;
			}

			if (IsNestedTemplateModel(value.GetType())) CollectTermsAndAssetReferences(value, terms, assetReferences);
		}
	}

	private static void AddTerms(string text, HashSet<string> terms)
	{
		foreach (string word in NonAlphaRegex().Split(text))
		{
			if (!string.IsNullOrWhiteSpace(word) && word.Length > 1) terms.Add(word.Trim().ToLowerInvariant());
		}
	}

	private static bool IsNestedTemplateModel(Type type)
	{
		return type.IsClass && type.Namespace != null && type.Namespace.StartsWith("Realm.Shared.Metadata", StringComparison.Ordinal);
	}

	private static int CountMatchingTerms(IndexedAsset asset, string[] terms)
	{
		int count = 0;
		foreach (string term in terms)
		{
			bool matches = (asset.Tags != null && asset.Tags.Any(t => t.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0)) ||
			               asset.FileName.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0 ||
			               asset.FilePath.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0 ||
			               (!string.IsNullOrEmpty(asset.MapName) && asset.MapName.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0);
			if (matches)
			{
				count++;
			}
		}

		return count;
	}

	private static Asset ToEditorAsset(IndexedAsset item)
	{
		return new Asset
		{
			FilePath = item.FilePath,
			FileName = item.FileName,
			Extension = item.Extension,
			Blake3 = item.Blake3 ?? string.Empty,
			AssetType = AssetTypeMapping.MapStringToAssetType(item.AssetType, item.Extension, item.FilePath ?? item.DirectoryPath),
			Tags = item.Tags != null ? new List<string>(item.Tags) : new List<string>()
		};
	}











	private static List<IndexedAsset> FallbackScanAssets(HashSet<AssetType>? allowedTypes)
	{
		var results = new List<IndexedAsset>();
		var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

		string wsPath = MapWorkspaceService.GetActiveWorkspacePath();
		var searchDirs = new List<string>();

		if (Directory.Exists(wsPath))
		{
			string wsAssets = Path.Combine(wsPath, "Assets");
			if (Directory.Exists(wsAssets)) searchDirs.Add(wsAssets);
		}

		string templateDir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "MapTemplate", "Assets"));
		if (Directory.Exists(templateDir))
		{
			searchDirs.Add(templateDir);
		}
		else
		{
			string altTemplateDir = @"D:\git\Realm\Realm\MapTemplate\Assets";
			if (Directory.Exists(altTemplateDir)) searchDirs.Add(altTemplateDir);
		}

		foreach (string baseDir in searchDirs)
		{
			try
			{
				foreach (string file in Directory.EnumerateFiles(baseDir, "*.*", SearchOption.AllDirectories))
				{
					string ext = Path.GetExtension(file).ToLowerInvariant();
					if (ext is not (".rtex" or ".raud" or ".rmesh" or ".ranim" or ".gdshader"))
					{
						continue;
					}

					string fileName = Path.GetFileName(file);
					if (seenPaths.Contains(fileName))
					{
						continue;
					}

					string relativePath = Path.GetRelativePath(baseDir, file).Replace('\\', '/');
					var mappedType = AssetTypeMapping.MapStringToAssetType((string?)null, ext, relativePath);
					if (allowedTypes != null && !allowedTypes.Contains(mappedType))
					{
						continue;
					}

					seenPaths.Add(fileName);
					results.Add(new IndexedAsset
					{
						FileName = fileName,
						FilePath = file,
						Extension = ext,
						AssetType = mappedType,
						DirectoryPath = Path.GetDirectoryName(file) ?? string.Empty,
						Blake3 = Path.GetFileNameWithoutExtension(fileName)
					});
				}
			}
			catch
			{
			}
		}

		return results;
	}

	public static void CollectAssetProperties(object template, List<AssetPropertyTarget> properties, bool overwriteExisting, string? templateSlug = null)
	{
		foreach (PropertyInfo property in template.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
		{
			if (!property.CanRead || !property.CanWrite || property.GetIndexParameters().Length > 0) continue;

			if (property.PropertyType == typeof(string))
			{
				string currentValue = property.GetValue(template) as string ?? string.Empty;
				if (!overwriteExisting && !string.IsNullOrWhiteSpace(currentValue)) continue;

				if (TemplateJsonSearch.IsAssetExtension(currentValue) || IsKnownAssetProperty(property.Name))
				{
					properties.Add(new AssetPropertyTarget
					{
						Parent = template,
						Property = property,
						CurrentValue = currentValue
					});
				}

				continue;
			}

			if (!IsNestedTemplateModel(property.PropertyType)) continue;
			if (typeof(System.Collections.IEnumerable).IsAssignableFrom(property.PropertyType)) continue;

			object? childTemplate = property.GetValue(template);
			if (childTemplate != null) CollectAssetProperties(childTemplate, properties, overwriteExisting, templateSlug);
		}
	}

	private static bool IsKnownAssetProperty(string propertyName)
	{
		string p = propertyName.ToLowerInvariant();
		return p is "modelpath" or "portraitmodelpath" or "projectilemodelpath" or "iconpath" or "texturepath" or "basetexture" or "noisetexture" or "ribbontexture" or "visualeffect" or "attacksound" or "castsound" or "impactsound" or "impactvisualeffect" or "texture_path";
	}

	public static AssetType[] GetAssetTypesForProperty(AssetPropertyTarget propTarget, string? templateSlug = null)
	{
		string p = propTarget.PropertyName.ToLowerInvariant();
		string curr = (propTarget.CurrentValue ?? string.Empty).ToLowerInvariant();

		if (p.Contains("ribbon"))
		{
			return new[] { AssetType.Ribbon };
		}

		if (p.Contains("noise"))
		{
			return new[] { AssetType.Noise };
		}

		if (p.Contains("icon"))
		{
			return new[] { AssetType.Icon };
		}

		if (curr.EndsWith(".raud") || p.Contains("sound") || p.Contains("audio") || p.Contains("music"))
		{
			return new[] { AssetType.SoundEffect };
		}

		if (p.Contains("effect") || p.Contains("vfx"))
		{
			return new[] { AssetType.Spritesheet, AssetType.VfxRadial, AssetType.VfxVertical };
		}

		if (curr.EndsWith(".rmesh") || p.Contains("model"))
		{
			return new[] { AssetType.Character, AssetType.Building, AssetType.Prop, AssetType.Item };
		}

		if (curr.EndsWith(".ranim") || p.Contains("anim"))
		{
			return new[] { AssetType.Animation };
		}

		if (curr.EndsWith(".gdshader") || p.Contains("shader"))
		{
			return new[] { AssetType.Shader };
		}

		if (p.Contains("decal"))
		{
			return new[] { AssetType.Decal };
		}

		if (!string.IsNullOrEmpty(templateSlug))
		{
			string slugLower = templateSlug.ToLowerInvariant();
			int slashIdx = slugLower.IndexOf('/');
			string prefix = slashIdx > 0 ? slugLower.Substring(0, slashIdx) : slugLower;

			if (AssetTypeExtensions.TryParse(prefix, out var slugType))
			{
				return new[] { slugType };
			}
		}

		if (propTarget.Parent is DecalMetadata)
		{
			return new[] { AssetType.Decal };
		}

		if (propTarget.Parent is TextureMetadata)
		{
			return new[] { AssetType.Terrain };
		}

		if (propTarget.Parent is VfxMetadata)
		{
			return new[] { AssetType.Spritesheet, AssetType.VfxRadial, AssetType.VfxVertical };
		}

		if (propTarget.Parent is SpawnShaderMetadata)
		{
			return new[] { AssetType.Shader };
		}

		return new[] { AssetType.Decal, AssetType.Terrain, AssetType.Icon, AssetType.Noise, AssetType.Ribbon, AssetType.Skybox, AssetType.Spritesheet };
	}
}

/// <summary>
///     One template property that points at an asset file, with the template it belongs to and the value currently written
///     there, so a caller can swap in a different file name without walking the template again.
/// </summary>
public class AssetPropertyTarget
{
	public object Parent { get; set; } = null!;
	public PropertyInfo Property { get; set; } = null!;
	public string PropertyName => Property.Name;
	public string CurrentValue { get; set; } = string.Empty;

	public void SetValue(string fileName)
	{
		Property.SetValue(Parent, fileName);
		CurrentValue = fileName;
	}
}

/// <summary>
///     Finds, replaces and removes the template a slug names in a map's typed metadata, across the template lists and the
///     keyed template tables, so the editor never has to name a member of the map document by string.
/// </summary>
public static class TemplateObjectLocator
{
	private static readonly string[] IdentityPropertyNames =
	{
		nameof(UnitMetadata.TemplateID),
		nameof(AttachmentMetadata.AttachmentId),
		nameof(VfxAttachmentConfig.VfxId)
	};

	public static string? GetTemplateId(object? template)
	{
		if (template == null) return null;

		foreach (string propertyName in IdentityPropertyNames)
		{
			PropertyInfo? property = template.GetType().GetProperty(propertyName, BindingFlags.Public | BindingFlags.Instance);
			if (property?.GetValue(template) is string value && !string.IsNullOrWhiteSpace(value)) return value;
		}

		return null;
	}

	public static object? Find(MapMetadata metadata, string templateSlug)
	{
		foreach (object template in EnumerateAll(metadata))
		{
			if (IsTemplateMatch(template, templateSlug)) return template;
		}

		foreach (KeyValuePair<string, object> entry in EnumerateTableEntries(metadata))
		{
			if (MatchesTableKey(entry.Key, templateSlug)) return entry.Value;
		}

		return null;
	}

	public static IEnumerable<object> EnumerateByType(MapMetadata metadata, TemplateType templateType)
	{
		return templateType switch
		{
			TemplateType.Units => Cast(metadata.Templates?.Units),
			TemplateType.Buildings => Cast(metadata.Templates?.Buildings),
			TemplateType.Resources => Cast(metadata.Templates?.Resources),
			TemplateType.Props => Cast(metadata.Templates?.Props),
			TemplateType.Abilities => Cast(metadata.Templates?.Abilities),
			TemplateType.Weapons => Cast(metadata.Templates?.Weapons),
			TemplateType.Upgrades => Cast(metadata.Templates?.Upgrades),
			TemplateType.Items => Cast(metadata.Templates?.Items),
			TemplateType.Attachments => Cast(metadata.Templates?.Attachments),
			TemplateType.Vfx => Cast(metadata.Templates?.Vfx),
			_ => Enumerable.Empty<object>()
		};
	}

	private static IEnumerable<object> Cast<T>(List<T>? items) where T : class
	{
		if (items == null) yield break;
		foreach (T item in items) yield return item;
	}

	private static IEnumerable<object> EnumerateAll(MapMetadata metadata)
	{
		foreach (TemplateType templateType in Enum.GetValues<TemplateType>())
		{
			foreach (object template in EnumerateByType(metadata, templateType)) yield return template;
		}

		if (metadata.Templates?.Consumables != null)
		{
			foreach (ItemMetadata consumable in metadata.Templates.Consumables) yield return consumable;
		}
	}

	private static IEnumerable<KeyValuePair<string, object>> EnumerateTableEntries(MapMetadata metadata)
	{
		foreach (KeyValuePair<string, object> entry in EnumerateTable(metadata.Textures)) yield return entry;
		foreach (KeyValuePair<string, object> entry in EnumerateTable(metadata.Decals)) yield return entry;
		foreach (KeyValuePair<string, object> entry in EnumerateTable(metadata.VfxSpritesheets)) yield return entry;
		foreach (KeyValuePair<string, object> entry in EnumerateTable(metadata.NoiseTextures)) yield return entry;
		foreach (KeyValuePair<string, object> entry in EnumerateTable(metadata.Icons)) yield return entry;
		foreach (KeyValuePair<string, object> entry in EnumerateTable(metadata.Skyboxes)) yield return entry;
		foreach (KeyValuePair<string, object> entry in EnumerateTable(metadata.Ribbons)) yield return entry;
		foreach (KeyValuePair<string, object> entry in EnumerateTable(metadata.SpawnShaders)) yield return entry;
		foreach (KeyValuePair<string, object> entry in EnumerateTable(metadata.GdShaders)) yield return entry;
	}

	private static IEnumerable<KeyValuePair<string, object>> EnumerateTable<T>(Dictionary<string, T>? table) where T : class
	{
		if (table == null) yield break;
		foreach (KeyValuePair<string, T> entry in table) yield return new KeyValuePair<string, object>(entry.Key, entry.Value);
	}

	private static bool MatchesTableKey(string key, string templateSlug)
	{
		if (string.Equals(key, templateSlug, StringComparison.OrdinalIgnoreCase)) return true;

		var (_, slug) = TemplateIDHelper.ParseTemplateID(templateSlug);
		if (string.IsNullOrEmpty(slug)) return false;

		return string.Equals(key, slug, StringComparison.OrdinalIgnoreCase)
		       || string.Equals(Path.GetFileNameWithoutExtension(key), slug, StringComparison.OrdinalIgnoreCase);
	}

	private static bool IsTemplateMatch(object template, string templateSlug)
	{
		string? identity = GetTemplateId(template);
		if (string.IsNullOrEmpty(identity)) return false;

		if (string.Equals(identity, templateSlug, StringComparison.OrdinalIgnoreCase)) return true;

		if (identity.Contains('/'))
		{
			string[] parts = identity.Split('/');
			if (parts.Length > 1 && string.Equals(parts[1], templateSlug, StringComparison.OrdinalIgnoreCase)) return true;
		}

		var (_, parsedSlug) = TemplateIDHelper.ParseTemplateID(templateSlug);
		if (string.IsNullOrEmpty(parsedSlug)) return false;

		if (string.Equals(identity, parsedSlug, StringComparison.OrdinalIgnoreCase)) return true;

		if (identity.Contains('/'))
		{
			string[] parts = identity.Split('/');
			if (parts.Length > 1 && string.Equals(parts[1], parsedSlug, StringComparison.OrdinalIgnoreCase)) return true;
		}

		return false;
	}

	public static bool Replace(MapMetadata metadata, object existing, object replacement)
	{
		if (metadata.Templates != null)
		{
			if (ReplaceInList(metadata.Templates.Units, existing, replacement)) return true;
			if (ReplaceInList(metadata.Templates.Buildings, existing, replacement)) return true;
			if (ReplaceInList(metadata.Templates.Resources, existing, replacement)) return true;
			if (ReplaceInList(metadata.Templates.Props, existing, replacement)) return true;
			if (ReplaceInList(metadata.Templates.Abilities, existing, replacement)) return true;
			if (ReplaceInList(metadata.Templates.Weapons, existing, replacement)) return true;
			if (ReplaceInList(metadata.Templates.Upgrades, existing, replacement)) return true;
			if (ReplaceInList(metadata.Templates.Items, existing, replacement)) return true;
			if (ReplaceInList(metadata.Templates.Consumables, existing, replacement)) return true;
			if (ReplaceInList(metadata.Templates.Attachments, existing, replacement)) return true;
			if (ReplaceInList(metadata.Templates.Vfx, existing, replacement)) return true;
		}

		return ReplaceInTable(metadata.Textures, existing, replacement)
		       || ReplaceInTable(metadata.Decals, existing, replacement)
		       || ReplaceInTable(metadata.VfxSpritesheets, existing, replacement)
		       || ReplaceInTable(metadata.NoiseTextures, existing, replacement)
		       || ReplaceInTable(metadata.Icons, existing, replacement)
		       || ReplaceInTable(metadata.Skyboxes, existing, replacement)
		       || ReplaceInTable(metadata.Ribbons, existing, replacement)
		       || ReplaceInTable(metadata.SpawnShaders, existing, replacement)
		       || ReplaceInTable(metadata.GdShaders, existing, replacement);
	}

	public static bool Remove(MapMetadata metadata, object existing)
	{
		if (metadata.Templates != null)
		{
			if (RemoveFromList(metadata.Templates.Units, existing)) return true;
			if (RemoveFromList(metadata.Templates.Buildings, existing)) return true;
			if (RemoveFromList(metadata.Templates.Resources, existing)) return true;
			if (RemoveFromList(metadata.Templates.Props, existing)) return true;
			if (RemoveFromList(metadata.Templates.Abilities, existing)) return true;
			if (RemoveFromList(metadata.Templates.Weapons, existing)) return true;
			if (RemoveFromList(metadata.Templates.Upgrades, existing)) return true;
			if (RemoveFromList(metadata.Templates.Items, existing)) return true;
			if (RemoveFromList(metadata.Templates.Consumables, existing)) return true;
			if (RemoveFromList(metadata.Templates.Attachments, existing)) return true;
			if (RemoveFromList(metadata.Templates.Vfx, existing)) return true;
		}

		return RemoveFromTable(metadata.Textures, existing)
		       || RemoveFromTable(metadata.Decals, existing)
		       || RemoveFromTable(metadata.VfxSpritesheets, existing)
		       || RemoveFromTable(metadata.NoiseTextures, existing)
		       || RemoveFromTable(metadata.Icons, existing)
		       || RemoveFromTable(metadata.Skyboxes, existing)
		       || RemoveFromTable(metadata.Ribbons, existing)
		       || RemoveFromTable(metadata.SpawnShaders, existing)
		       || RemoveFromTable(metadata.GdShaders, existing);
	}

	private static bool ReplaceInList<T>(List<T>? items, object existing, object replacement) where T : class
	{
		if (items == null || replacement is not T typedReplacement) return false;

		for (int index = 0; index < items.Count; index++)
		{
			if (!ReferenceEquals(items[index], existing)) continue;
			items[index] = typedReplacement;
			return true;
		}

		return false;
	}

	private static bool RemoveFromList<T>(List<T>? items, object existing) where T : class
	{
		if (items == null) return false;

		int index = items.FindIndex(item => ReferenceEquals(item, existing));
		if (index < 0) return false;

		items.RemoveAt(index);
		return true;
	}

	private static bool ReplaceInTable<T>(Dictionary<string, T>? table, object existing, object replacement) where T : class
	{
		if (table == null || replacement is not T typedReplacement) return false;

		string? matchedKey = null;
		foreach (KeyValuePair<string, T> entry in table)
		{
			if (!ReferenceEquals(entry.Value, existing)) continue;
			matchedKey = entry.Key;
			break;
		}

		if (matchedKey == null) return false;

		table[matchedKey] = typedReplacement;
		return true;
	}

	private static bool RemoveFromTable<T>(Dictionary<string, T>? table, object existing) where T : class
	{
		if (table == null) return false;

		string? matchedKey = null;
		foreach (KeyValuePair<string, T> entry in table)
		{
			if (!ReferenceEquals(entry.Value, existing)) continue;
			matchedKey = entry.Key;
			break;
		}

		if (matchedKey == null) return false;

		table.Remove(matchedKey);
		return true;
	}
}
