using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Realm.Client.Network;
using Realm.Client.Utils;
using Realm.Shared.Metadata;
using Realm.Shared.Services;

namespace Realm.Client.Services;

/// <summary>
///     Reading a template's JSON for search terms: finding the object a slug names, collecting the text a
///     template carries, and following the asset references it makes into the asset index's names.
/// </summary>
public static class TemplateJsonSearch
{
	public static JsonObject? FindTemplateOrEntryObject(JsonObject rootObj, string templateSlug)
	{
		object? template = FindTemplateOrEntryObject(rootObj, templateSlug, out _);
		return template == null ? null : JsonSerializer.SerializeToNode(template) as JsonObject;
	}

	public static object? FindTemplateOrEntryObject(JsonObject rootObj, string templateSlug, out MapMetadata metadata)
	{
		metadata = LoadMetadataDocument(rootObj);
		return FindTemplateOrEntry(metadata, templateSlug);
	}

	public static MapMetadata LoadMetadataDocument(JsonObject rootObj)
	{
		if (rootObj == null) return new MapMetadata();

		try
		{
			return MapFileService.LoadMetadataFromJson(rootObj.ToJsonString());
		}
		catch (JsonException)
		{
			return new MapMetadata();
		}
	}

	public static object? FindTemplateOrEntry(MapMetadata metadata, string templateSlug)
	{
		if (metadata == null || string.IsNullOrWhiteSpace(templateSlug)) return null;

		TemplateContainer? templates = metadata.Templates;
		if (templates != null)
		{
			object? template = FindInList(templates.Units, unit => unit.TemplateID, templateSlug)
				?? FindInList(templates.Buildings, building => building.TemplateID, templateSlug)
				?? FindInList(templates.Resources, resource => resource.TemplateID, templateSlug)
				?? FindInList(templates.Props, prop => prop.TemplateID, templateSlug)
				?? FindInList(templates.Abilities, ability => ability.TemplateID, templateSlug)
				?? FindInList(templates.Weapons, weapon => weapon.TemplateID, templateSlug)
				?? FindInList(templates.Upgrades, upgrade => upgrade.TemplateID, templateSlug)
				?? FindInList(templates.Items, item => item.TemplateID, templateSlug)
				?? FindInList(templates.Consumables, consumable => consumable.TemplateID, templateSlug)
				?? FindInList(templates.Attachments, attachment => attachment.AttachmentId, templateSlug)
				?? FindInList(templates.Vfx, vfx => vfx.VfxId, templateSlug);

			if (template != null) return template;
		}

		return FindInDictionary(metadata.Textures, templateSlug)
			?? FindInDictionary(metadata.VfxSpritesheets, templateSlug)
			?? FindInDictionary(metadata.Decals, templateSlug)
			?? FindInDictionary(metadata.SpawnShaders, templateSlug)
			?? FindInDictionary(metadata.Icons, templateSlug)
			?? FindInDictionary(metadata.Skyboxes, templateSlug)
			?? FindInDictionary(metadata.Ribbons, templateSlug)
			?? FindInDictionary(metadata.NoiseTextures, templateSlug)
			?? FindInDictionary(metadata.GdShaders, templateSlug);
	}

	private static object? FindInList<T>(List<T>? items, Func<T, string?> identity, string templateSlug) where T : class
	{
		if (items == null) return null;

		foreach (T item in items)
		{
			if (item == null) continue;
			if (IsTemplateIdentityMatch(identity(item), templateSlug)) return item;
		}

		return null;
	}

	private static object? FindInDictionary<T>(Dictionary<string, T>? items, string templateSlug)
	{
		if (items == null) return null;

		var (_, slug) = TemplateIDHelper.ParseTemplateID(templateSlug);
		foreach (KeyValuePair<string, T> pair in items)
		{
			if (IsDictionaryKeyMatch(pair.Key, templateSlug, slug)) return pair.Value;
		}

		return null;
	}

	private static bool IsDictionaryKeyMatch(string key, string templateSlug, string? slug)
	{
		if (string.Equals(key, templateSlug, StringComparison.OrdinalIgnoreCase)) return true;
		if (string.IsNullOrEmpty(slug)) return false;
		if (string.Equals(key, slug, StringComparison.OrdinalIgnoreCase)) return true;
		return string.Equals(Path.GetFileNameWithoutExtension(key), slug, StringComparison.OrdinalIgnoreCase);
	}

	public static bool IsTemplateMatch(JsonObject obj, string templateSlug)
	{
		return IsTemplateIdentityMatch(GetTemplateSlugFromJsonObject(obj), templateSlug);
	}

	public static bool IsTemplateIdentityMatch(string? identity, string templateSlug)
	{
		if (string.IsNullOrEmpty(identity)) return false;

		if (string.Equals(identity, templateSlug, StringComparison.OrdinalIgnoreCase))
		{
			return true;
		}

		if (identity.Contains('/'))
		{
			string[] parts = identity.Split('/');
			if (parts.Length > 1 && string.Equals(parts[1], templateSlug, StringComparison.OrdinalIgnoreCase))
			{
				return true;
			}
		}

		var (_, parsedSlug) = TemplateIDHelper.ParseTemplateID(templateSlug);
		if (string.IsNullOrEmpty(parsedSlug))
		{
			return false;
		}

		if (string.Equals(identity, parsedSlug, StringComparison.OrdinalIgnoreCase))
		{
			return true;
		}

		if (!identity.Contains('/'))
		{
			return false;
		}

		string[] identityParts = identity.Split('/');
		return identityParts.Length > 1 && string.Equals(identityParts[1], parsedSlug, StringComparison.OrdinalIgnoreCase);
	}

	public static string? GetTemplateSlugFromJsonObject(JsonObject obj)
	{
		if (obj == null) return null;

		try
		{
			return obj.Deserialize<TemplateIdentityProbe>()?.Resolve();
		}
		catch (JsonException)
		{
			return null;
		}
	}

	[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Skip)]
	private class TemplateIdentityProbe
	{
		public string? TemplateID { get; set; }

		[JsonPropertyName("template_id")]
		public string? TemplateId { get; set; }

		public string? AttachmentId { get; set; }

		public string? VfxId { get; set; }

		public string? DecalId { get; set; }

		[JsonPropertyName("decal_id")]
		public string? DecalIdSnakeCase { get; set; }

		public string? Resolve() => TemplateID ?? TemplateId ?? AttachmentId ?? VfxId ?? DecalId ?? DecalIdSnakeCase;
	}

	public static void TraverseJsonForTermsAndAssetReferences(JsonNode node, HashSet<string> op1Terms, List<string> assetReferences)
	{
		if (node is JsonObject obj)
		{
			foreach (var kvp in obj)
			{
				if (kvp.Value == null) continue;

				if (kvp.Value is JsonValue val && val.TryGetValue<string>(out string? strVal) && !string.IsNullOrWhiteSpace(strVal))
				{
					if (IsAssetExtension(strVal))
					{
						assetReferences.Add(strVal);
					}
					else
					{
						SplitAndAddTerms(strVal, op1Terms);
					}
				}
				else
				{
					TraverseJsonForTermsAndAssetReferences(kvp.Value, op1Terms, assetReferences);
				}
			}
		}
		else if (node is JsonArray arr)
		{
			foreach (var item in arr)
			{
				if (item == null) continue;

				if (item is JsonValue val && val.TryGetValue<string>(out string? strVal) && !string.IsNullOrWhiteSpace(strVal))
				{
					if (IsAssetExtension(strVal))
					{
						assetReferences.Add(strVal);
					}
					else
					{
						SplitAndAddTerms(strVal, op1Terms);
					}
				}
				else
				{
					TraverseJsonForTermsAndAssetReferences(item, op1Terms, assetReferences);
				}
			}
		}
	}

	public static bool IsAssetExtension(string? value)
	{
		if (value == null)
		{
			return false;
		}

		string lower = value.ToLowerInvariant();
		return lower.EndsWith(".rtex") || lower.EndsWith(".raud") || lower.EndsWith(".rmesh") || lower.EndsWith(".ranim");
	}

	private static void SplitAndAddTerms(string text, HashSet<string> termsSet)
	{
		string[] words = EditorAssetOperations.NonAlphaRegex().Split(text);
		foreach (string word in words)
		{
			if (!string.IsNullOrWhiteSpace(word) && word.Length > 1)
			{
				termsSet.Add(word.Trim().ToLowerInvariant());
			}
		}
	}

	public static void ExtractTermsFromAssetReference(string wsPath, string assetRef, HashSet<string> termsSet)
	{
		string fileName = Path.GetFileName(assetRef);
		string fileNameWithoutExt = Path.GetFileNameWithoutExtension(assetRef);
		SplitAndAddTerms(fileNameWithoutExt, termsSet);

		string? fullDiskPath = null;
		if (File.Exists(assetRef))
		{
			fullDiskPath = assetRef;
		}
		else
		{
			string directWs = Path.Combine(wsPath, assetRef.TrimStart('/', '\\'));
			if (File.Exists(directWs))
			{
				fullDiskPath = directWs;
			}
			else
			{
				string assetsWs = Path.Combine(wsPath, "Assets", assetRef.TrimStart('/', '\\'));
				if (File.Exists(assetsWs))
				{
					fullDiskPath = assetsWs;
				}
				else
				{
					var manifest = MapFileService.LoadManifest(wsPath);
					if (manifest.Assets != null)
					{
						var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
						MapManifest.FlattenAssetsInto(dict, manifest.Assets);
						if (dict.TryGetValue(fileName, out string? hash) && !string.IsNullOrEmpty(hash))
						{
							fullDiskPath = MapAssetManager.Storage.FindAssetFilePath(hash);
						}
					}
				}
			}
		}

		if (fullDiskPath != null && File.Exists(fullDiskPath))
		{
			string? metaJson = RealmMetadataHelper.ExtractMetadata(fullDiskPath);
			if (!string.IsNullOrEmpty(metaJson))
			{
				try
				{
					var metaObj = JsonNode.Parse(metaJson) as JsonObject;
					if (metaObj != null && metaObj.TryGetPropertyValue("tags", out var tagsNode) && tagsNode is JsonArray tagArr)
					{
						foreach (var t in tagArr)
						{
							if (t != null)
							{
								SplitAndAddTerms(t.ToString(), termsSet);
							}
						}
					}
				}
				catch
				{
				}
			}
		}
	}
}
