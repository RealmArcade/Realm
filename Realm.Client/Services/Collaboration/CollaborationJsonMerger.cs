using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Realm.Client.Services.Collaboration;

public class CollaborationJsonMergeResult
{
	public bool Success { get; init; }

	public byte[] MergedBytes { get; init; } = Array.Empty<byte>();

	public IReadOnlyList<string> ConflictedPaths { get; init; } = Array.Empty<string>();

	public string ErrorMessage { get; init; } = string.Empty;
}

public static class CollaborationJsonMerger
{
	private static readonly JsonSerializerOptions SerializationOptions = new()
	{
		WriteIndented = true,
		Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
	};

	private static readonly JsonSerializerOptions CompactOptions = new()
	{
		WriteIndented = false,
		Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
	};

	private static readonly JsonDocumentOptions ParseOptions = new()
	{
		AllowTrailingCommas = true,
		CommentHandling = JsonCommentHandling.Skip
	};

	private static readonly string[] IdentityPropertyNames = { "TemplateID", "AttachmentId", "VfxId", "Id", "id", "Name", "name" };

	private readonly record struct JsonSlot(bool HasValue, JsonNode? Value);

	public static CollaborationJsonMergeResult Merge(byte[]? baseBytes, byte[] oursBytes, byte[] theirsBytes)
	{
		if (!TryParseObject(oursBytes, out JsonObject? ours, out string oursError))
		{
			return Failed(oursError);
		}

		if (!TryParseObject(theirsBytes, out JsonObject? theirs, out string theirsError))
		{
			return Failed(theirsError);
		}

		JsonObject baseObject;
		if (baseBytes == null || baseBytes.Length == 0)
		{
			baseObject = new JsonObject();
		}
		else if (!TryParseObject(baseBytes, out JsonObject? parsedBase, out string baseError))
		{
			return Failed(baseError);
		}
		else
		{
			baseObject = parsedBase!;
		}

		var conflicts = new List<string>();
		JsonNode? merged = MergeNode(baseObject, ours!, theirs!, string.Empty, conflicts);
		if (merged is not JsonObject mergedObject)
		{
			return Failed("The merged JSON document is not an object.");
		}

		string json = mergedObject.ToJsonString(SerializationOptions) + "\n";
		return new CollaborationJsonMergeResult
		{
			Success = true,
			MergedBytes = Encoding.UTF8.GetBytes(json),
			ConflictedPaths = conflicts
		};
	}

	private static CollaborationJsonMergeResult Failed(string errorMessage) => new()
	{
		Success = false,
		ErrorMessage = errorMessage
	};

	private static bool TryParseObject(byte[] bytes, out JsonObject? parsed, out string errorMessage)
	{
		parsed = null;
		errorMessage = string.Empty;
		ReadOnlyMemory<byte> payload = bytes;
		if (payload.Length >= 3 && payload.Span[0] == 0xEF && payload.Span[1] == 0xBB && payload.Span[2] == 0xBF)
		{
			payload = payload.Slice(3);
		}

		if (payload.Length == 0)
		{
			errorMessage = "The JSON document is empty.";
			return false;
		}

		try
		{
			parsed = JsonNode.Parse(payload.Span, documentOptions: ParseOptions) as JsonObject;
		}
		catch (JsonException exception)
		{
			errorMessage = exception.Message;
			return false;
		}

		if (parsed == null)
		{
			errorMessage = "The JSON document must contain an object.";
			return false;
		}

		return true;
	}

	private static JsonNode? MergeNode(JsonNode? baseNode, JsonNode? oursNode, JsonNode? theirsNode, string path, List<string> conflicts)
	{
		if (NodesEqual(oursNode, theirsNode)) return Clone(oursNode);
		if (NodesEqual(oursNode, baseNode)) return Clone(theirsNode);
		if (NodesEqual(theirsNode, baseNode)) return Clone(oursNode);

		if (oursNode is JsonObject oursObject &&
		    theirsNode is JsonObject theirsObject &&
		    (baseNode == null || baseNode is JsonObject))
		{
			return MergeObjects(baseNode as JsonObject, oursObject, theirsObject, path, conflicts);
		}

		if (oursNode is JsonArray oursArray && theirsNode is JsonArray theirsArray)
		{
			return MergeArrays(baseNode as JsonArray, oursArray, theirsArray, path, conflicts);
		}

		return ChooseConflict(baseNode, oursNode, theirsNode, path, conflicts);
	}

	private static JsonObject MergeObjects(JsonObject? baseObject, JsonObject oursObject, JsonObject theirsObject, string path, List<string> conflicts)
	{
		var keys = new SortedSet<string>(StringComparer.Ordinal);
		if (baseObject != null) foreach (KeyValuePair<string, JsonNode?> pair in baseObject) keys.Add(pair.Key);
		foreach (KeyValuePair<string, JsonNode?> pair in oursObject) keys.Add(pair.Key);
		foreach (KeyValuePair<string, JsonNode?> pair in theirsObject) keys.Add(pair.Key);

		var result = new JsonObject();
		foreach (string key in keys)
		{
			JsonSlot baseSlot = ReadSlot(baseObject, key);
			JsonSlot oursSlot = ReadSlot(oursObject, key);
			JsonSlot theirsSlot = ReadSlot(theirsObject, key);
			string childPath = path.Length == 0 ? key : path + "." + key;
			JsonSlot mergedSlot = MergeSlot(baseSlot, oursSlot, theirsSlot, childPath, conflicts);
			if (mergedSlot.HasValue)
			{
				result[key] = Clone(mergedSlot.Value);
			}
		}

		return result;
	}

	private static JsonSlot MergeSlot(JsonSlot baseSlot, JsonSlot oursSlot, JsonSlot theirsSlot, string path, List<string> conflicts)
	{
		if (SlotsEqual(oursSlot, theirsSlot)) return new JsonSlot(oursSlot.HasValue, Clone(oursSlot.Value));
		if (SlotsEqual(oursSlot, baseSlot)) return new JsonSlot(theirsSlot.HasValue, Clone(theirsSlot.Value));
		if (SlotsEqual(theirsSlot, baseSlot)) return new JsonSlot(oursSlot.HasValue, Clone(oursSlot.Value));

		if (oursSlot.HasValue && theirsSlot.HasValue &&
		    oursSlot.Value is JsonObject oursObject &&
		    theirsSlot.Value is JsonObject theirsObject &&
		    (!baseSlot.HasValue || baseSlot.Value == null || baseSlot.Value is JsonObject))
		{
			return new JsonSlot(true, MergeObjects(baseSlot.Value as JsonObject, oursObject, theirsObject, path, conflicts));
		}

		if (oursSlot.HasValue && theirsSlot.HasValue &&
		    oursSlot.Value is JsonArray oursArray &&
		    theirsSlot.Value is JsonArray theirsArray)
		{
			return new JsonSlot(true, MergeArrays(baseSlot.Value as JsonArray, oursArray, theirsArray, path, conflicts));
		}

		conflicts.Add(path);
		if (oursSlot.HasValue && !theirsSlot.HasValue) return new JsonSlot(true, Clone(oursSlot.Value));
		if (!oursSlot.HasValue && theirsSlot.HasValue) return new JsonSlot(true, Clone(theirsSlot.Value));
		if (oursSlot.Value == null && theirsSlot.Value != null) return new JsonSlot(true, Clone(theirsSlot.Value));
		if (theirsSlot.Value == null && oursSlot.Value != null) return new JsonSlot(true, Clone(oursSlot.Value));

		string oursText = Canonical(oursSlot.Value);
		string theirsText = Canonical(theirsSlot.Value);
		return string.CompareOrdinal(oursText, theirsText) >= 0
			? new JsonSlot(true, Clone(oursSlot.Value))
			: new JsonSlot(true, Clone(theirsSlot.Value));
	}

	private static JsonArray MergeArrays(JsonArray? baseArray, JsonArray oursArray, JsonArray theirsArray, string path, List<string> conflicts)
	{
		string? identityProperty = FindCommonIdentityProperty(baseArray, oursArray, theirsArray);
		if (identityProperty != null && TryMergeObjectArrays(baseArray, oursArray, theirsArray, identityProperty, path, conflicts, out JsonArray? objectMerged))
		{
			return objectMerged!;
		}

		if (TryMergeStringArrays(baseArray, oursArray, theirsArray, out JsonArray? stringMerged))
		{
			return stringMerged!;
		}

		conflicts.Add(path);
		string oursText = Canonical(oursArray);
		string theirsText = Canonical(theirsArray);
		return (JsonArray)Clone(string.CompareOrdinal(oursText, theirsText) >= 0 ? oursArray : theirsArray)!;
	}

	private static string? FindCommonIdentityProperty(JsonArray? baseArray, JsonArray oursArray, JsonArray theirsArray)
	{
		foreach (string candidate in IdentityPropertyNames)
		{
			if (AllObjectsHaveIdentity(baseArray, candidate) &&
			    AllObjectsHaveIdentity(oursArray, candidate) &&
			    AllObjectsHaveIdentity(theirsArray, candidate) &&
			    HasAnyElement(baseArray, oursArray, theirsArray))
			{
				return candidate;
			}
		}

		return null;
	}

	private static bool HasAnyElement(JsonArray? baseArray, JsonArray oursArray, JsonArray theirsArray)
	{
		return (baseArray != null && baseArray.Count > 0) || oursArray.Count > 0 || theirsArray.Count > 0;
	}

	private static bool AllObjectsHaveIdentity(JsonArray? array, string propertyName)
	{
		if (array == null) return true;
		foreach (JsonNode? element in array)
		{
			if (element is not JsonObject jsonObject) return false;
			if (!jsonObject.TryGetPropertyValue(propertyName, out JsonNode? identityNode)) return false;
			if (identityNode is not JsonValue identityValue) return false;
			if (!identityValue.TryGetValue(out string? identity) || string.IsNullOrEmpty(identity)) return false;
		}

		return true;
	}

	private static bool TryMergeObjectArrays(JsonArray? baseArray, JsonArray oursArray, JsonArray theirsArray, string identityProperty, string path, List<string> conflicts, out JsonArray? merged)
	{
		merged = null;
		if (!TryIndexObjectArray(baseArray, identityProperty, out Dictionary<string, JsonObject>? baseByKey)) return false;
		if (!TryIndexObjectArray(oursArray, identityProperty, out Dictionary<string, JsonObject>? oursByKey)) return false;
		if (!TryIndexObjectArray(theirsArray, identityProperty, out Dictionary<string, JsonObject>? theirsByKey)) return false;

		var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (string key in baseByKey!.Keys) keys.Add(key);
		foreach (string key in oursByKey!.Keys) keys.Add(key);
		foreach (string key in theirsByKey!.Keys) keys.Add(key);

		var orderedKeys = keys.ToList();
		orderedKeys.Sort((first, second) =>
		{
			int comparison = StringComparer.OrdinalIgnoreCase.Compare(first, second);
			return comparison != 0 ? comparison : StringComparer.Ordinal.Compare(first, second);
		});

		var result = new JsonArray();
		foreach (string key in orderedKeys)
		{
			JsonSlot baseSlot = ObjectSlot(baseByKey, key);
			JsonSlot oursSlot = ObjectSlot(oursByKey, key);
			JsonSlot theirsSlot = ObjectSlot(theirsByKey, key);
			string childPath = path.Length == 0 ? key : path + "." + key;
			JsonSlot mergedSlot = MergeSlot(baseSlot, oursSlot, theirsSlot, childPath, conflicts);
			if (mergedSlot.HasValue)
			{
				result.Add(Clone(mergedSlot.Value));
			}
		}

		merged = result;
		return true;
	}

	private static bool TryIndexObjectArray(JsonArray? array, string identityProperty, out Dictionary<string, JsonObject>? byKey)
	{
		byKey = new Dictionary<string, JsonObject>(StringComparer.OrdinalIgnoreCase);
		if (array == null) return true;

		foreach (JsonNode? element in array)
		{
			if (element is not JsonObject jsonObject) return false;
			if (!jsonObject.TryGetPropertyValue(identityProperty, out JsonNode? identityNode) || identityNode is not JsonValue identityValue) return false;
			if (!identityValue.TryGetValue(out string? identity) || string.IsNullOrEmpty(identity)) return false;
			if (!byKey.TryAdd(identity, jsonObject)) return false;
		}

		return true;
	}

	private static JsonSlot ObjectSlot(Dictionary<string, JsonObject> objects, string key)
	{
		return objects.TryGetValue(key, out JsonObject? value)
			? new JsonSlot(true, value)
			: new JsonSlot(false, null);
	}

	private static bool TryMergeStringArrays(JsonArray? baseArray, JsonArray oursArray, JsonArray theirsArray, out JsonArray? merged)
	{
		merged = null;
		if (!TryReadStringSet(baseArray, out List<string>? baseList, out HashSet<string>? baseSet)) return false;
		if (!TryReadStringSet(oursArray, out List<string>? oursList, out HashSet<string>? oursSet)) return false;
		if (!TryReadStringSet(theirsArray, out List<string>? theirsList, out HashSet<string>? theirsSet)) return false;

		var removed = new HashSet<string>(StringComparer.Ordinal);
		foreach (string item in baseList!)
		{
			if (!oursSet!.Contains(item) || !theirsSet!.Contains(item)) removed.Add(item);
		}

		var added = new HashSet<string>(StringComparer.Ordinal);
		foreach (string item in oursList!)
		{
			if (!baseSet!.Contains(item) && !removed.Contains(item)) added.Add(item);
		}

		foreach (string item in theirsList!)
		{
			if (!baseSet!.Contains(item) && !removed.Contains(item)) added.Add(item);
		}

		var result = new JsonArray();
		var emitted = new HashSet<string>(StringComparer.Ordinal);
		foreach (string item in baseList)
		{
			if (removed.Contains(item) || !emitted.Add(item)) continue;
			result.Add(JsonValue.Create(item));
		}

		var sortedAdded = added.ToList();
		sortedAdded.Sort(StringComparer.Ordinal);
		foreach (string item in sortedAdded)
		{
			if (!emitted.Add(item)) continue;
			result.Add(JsonValue.Create(item));
		}

		merged = result;
		return true;
	}

	private static bool TryReadStringSet(JsonArray? array, out List<string>? ordered, out HashSet<string>? set)
	{
		ordered = new List<string>();
		set = new HashSet<string>(StringComparer.Ordinal);
		if (array == null) return true;

		foreach (JsonNode? element in array)
		{
			if (element is not JsonValue value || !value.TryGetValue(out string? text) || text == null) return false;
			if (!set.Add(text)) return false;
			ordered.Add(text);
		}

		return true;
	}

	private static JsonNode? ChooseConflict(JsonNode? baseNode, JsonNode? oursNode, JsonNode? theirsNode, string path, List<string> conflicts)
	{
		conflicts.Add(path);
		if (oursNode == null && theirsNode != null) return Clone(theirsNode);
		if (theirsNode == null && oursNode != null) return Clone(oursNode);
		if (oursNode == null || theirsNode == null) return null;

		string oursText = Canonical(oursNode);
		string theirsText = Canonical(theirsNode);
		return string.CompareOrdinal(oursText, theirsText) >= 0 ? Clone(oursNode) : Clone(theirsNode);
	}

	private static JsonSlot ReadSlot(JsonObject? jsonObject, string key)
	{
		if (jsonObject == null) return new JsonSlot(false, null);
		return jsonObject.TryGetPropertyValue(key, out JsonNode? value)
			? new JsonSlot(true, value)
			: new JsonSlot(false, null);
	}

	private static bool SlotsEqual(JsonSlot first, JsonSlot second)
	{
		if (first.HasValue != second.HasValue) return false;
		if (!first.HasValue) return true;
		return NodesEqual(first.Value, second.Value);
	}

	private static bool NodesEqual(JsonNode? first, JsonNode? second)
	{
		if (first == null && second == null) return true;
		if (first == null || second == null) return false;
		return JsonNode.DeepEquals(first, second);
	}

	private static JsonNode? Clone(JsonNode? node)
	{
		return node?.DeepClone();
	}

	private static string Canonical(JsonNode? node)
	{
		return node == null ? string.Empty : node.ToJsonString(CompactOptions);
	}
}
