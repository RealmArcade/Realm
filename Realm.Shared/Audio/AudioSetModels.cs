using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Realm.Shared.Audio;

public enum AudioArchiveKind
{
	SingleClip,
	SoundSet,
	VoiceSet
}

public class AudioVoiceProfile
{
	public string ProfileId { get; set; } = string.Empty;
	public string ModelId { get; set; } = string.Empty;
	public string ModelKind { get; set; } = string.Empty;
	public string Instruction { get; set; } = string.Empty;
	public string ReferenceClipId { get; set; } = string.Empty;
	public string ReferenceEntry { get; set; } = string.Empty;
	public string ReferenceText { get; set; } = string.Empty;
	public string Language { get; set; } = string.Empty;
	public string CreatedUtc { get; set; } = string.Empty;
	public Dictionary<string, string> Parameters { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public class AudioClipRecord
{
	public string ClipId { get; set; } = string.Empty;
	public string Entry { get; set; } = string.Empty;
	public string DisplayName { get; set; } = string.Empty;
	public string Transcript { get; set; } = string.Empty;
	public string[] EventTags { get; set; } = Array.Empty<string>();
	public string Source { get; set; } = string.Empty;
	public string CreatedUtc { get; set; } = string.Empty;
	public Dictionary<string, string> SourceData { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public class AudioSetDocument
{
	public string Format { get; set; } = RaudFile.Format;
	public AudioArchiveKind ArchiveKind { get; set; } = AudioArchiveKind.SingleClip;
	public AudioVoiceProfile? VoiceProfile { get; set; }
	public List<AudioClipRecord> Clips { get; set; } = new();

	[JsonExtensionData]
	public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}

public class AudioSetSnapshot
{
	public string Path { get; set; } = string.Empty;
	public string Revision { get; set; } = string.Empty;
	public AudioSetDocument Document { get; set; } = new();
	public List<RaudEntry> Entries { get; set; } = new();
	public string? RawMetadataJson { get; set; }
}

public class AudioSetOperationResult
{
	public bool Success { get; set; }
	public bool Conflict { get; set; }
	public string Error { get; set; } = string.Empty;
	public AudioSetSnapshot? Snapshot { get; set; }

	public static AudioSetOperationResult Ok(AudioSetSnapshot snapshot) => new() { Success = true, Snapshot = snapshot };

	public static AudioSetOperationResult Fail(string error, bool conflict = false) => new() { Success = false, Error = error, Conflict = conflict };
}

public class AudioClipUpdate
{
	public string ClipId { get; set; } = string.Empty;
	public string? DisplayName { get; set; }
	public string? Transcript { get; set; }
	public string[]? EventTags { get; set; }
	public Dictionary<string, string>? SourceData { get; set; }
}

public class AudioClipInput
{
	public string ClipId { get; set; } = string.Empty;
	public string Entry { get; set; } = string.Empty;
	public string DisplayName { get; set; } = string.Empty;
	public string Transcript { get; set; } = string.Empty;
	public string[]? EventTags { get; set; }
	public string Source { get; set; } = string.Empty;
	public Dictionary<string, string>? SourceData { get; set; }
	public byte[]? AudioData { get; set; }
}

public static class AudioSetMetadata
{
	public const string ArchiveKindKey = "archive_kind";
	public const string VoiceProfileKey = "voice_profile";
	public const string ClipsKey = "clips";

	private static readonly JsonSerializerOptions SerializerOptions = new()
	{
		PropertyNameCaseInsensitive = true,
		WriteIndented = false,
		DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
		Converters = { new JsonStringEnumConverter() }
	};

	public static AudioSetDocument ParseDocument(string? metadataJson, IReadOnlyList<RaudEntry> entries)
	{
		AudioSetDocument document = new();
		JsonObjectMeta meta = ParseObject(metadataJson);

		if (meta.Root != null)
		{
			AudioArchiveKind? declaredKind = ReadKind(meta.Root);
			if (declaredKind.HasValue) document.ArchiveKind = declaredKind.Value;
			document.VoiceProfile = ReadNode<AudioVoiceProfile>(meta.Root, VoiceProfileKey);
			document.Clips = ReadNode<List<AudioClipRecord>>(meta.Root, ClipsKey) ?? new List<AudioClipRecord>();
			document.ExtensionData = meta.ExtensionData;
			string? formatText = null;
			if (meta.Root.TryGetPropertyValue("format", out var formatNode) && formatNode is JsonValue formatValue)
			{
				formatValue.TryGetValue(out formatText);
			}
			document.Format = string.IsNullOrWhiteSpace(formatText) ? RaudFile.Format : formatText;
		}

		NormalizeDocument(document, entries);
		return document;
	}

	public static string BuildMetadataJson(AudioSetDocument document, string? baseMetadataJson = null)
	{
		JsonObjectMeta meta = ParseObject(baseMetadataJson);
		JsonObjectBuilder builder = new(meta.Root);
		builder.Set("format", RaudFile.Format);
		builder.Set(ArchiveKindKey, JsonSerializer.Serialize(document.ArchiveKind, SerializerOptions).Trim('"'));
		if (document.VoiceProfile != null) builder.Set(VoiceProfileKey, JsonSerializer.SerializeToNode(document.VoiceProfile, SerializerOptions));
		else builder.Remove(VoiceProfileKey);
		builder.Set(ClipsKey, JsonSerializer.SerializeToNode(document.Clips, SerializerOptions));
		if (document.ExtensionData != null)
		{
			foreach (var pair in document.ExtensionData)
			{
				builder.Set(pair.Key, JsonNode.Parse(pair.Value.GetRawText()));
			}
		}
		return builder.ToJsonString();
	}

	public static void NormalizeDocument(AudioSetDocument document, IReadOnlyList<RaudEntry> entries)
	{
		document.Format = RaudFile.Format;
		document.Clips ??= new List<AudioClipRecord>();
		foreach (AudioClipRecord clip in document.Clips)
		{
			clip.ClipId = string.IsNullOrWhiteSpace(clip.ClipId) ? CreateDeterministicClipId(clip.Entry, entries) : clip.ClipId.Trim();
			clip.Entry = RaudFile.NormalizeEntryName(clip.Entry);
			clip.DisplayName = string.IsNullOrWhiteSpace(clip.DisplayName) ? clip.Entry : clip.DisplayName.Trim();
			clip.Transcript ??= string.Empty;
			clip.Source ??= string.Empty;
			clip.SourceData ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
			clip.EventTags = NormalizeEventTags(clip.EventTags);
		}

		var knownEntries = new HashSet<string>(document.Clips.Select(c => c.Entry), StringComparer.OrdinalIgnoreCase);
		foreach (RaudEntry entry in entries)
		{
			string normalized = RaudFile.NormalizeEntryName(entry.Name);
			if (normalized.Length == 0 || knownEntries.Contains(normalized)) continue;
			string clipId = CreateDeterministicClipId(normalized, entries);
			while (document.Clips.Any(c => string.Equals(c.ClipId, clipId, StringComparison.OrdinalIgnoreCase)))
			{
				clipId = Guid.NewGuid().ToString("N");
			}
			document.Clips.Add(new AudioClipRecord
			{
				ClipId = clipId,
				Entry = normalized,
				DisplayName = normalized,
				Source = "existing"
			});
			knownEntries.Add(normalized);
		}

		if (document.VoiceProfile != null)
		{
			if (document.ArchiveKind == AudioArchiveKind.SingleClip) document.ArchiveKind = AudioArchiveKind.VoiceSet;
			AudioVoiceProfile profile = document.VoiceProfile;
			profile.ProfileId = string.IsNullOrWhiteSpace(profile.ProfileId) ? Guid.NewGuid().ToString("N") : profile.ProfileId.Trim();
			profile.ModelId ??= string.Empty;
			profile.ModelKind ??= string.Empty;
			profile.Instruction ??= string.Empty;
			profile.ReferenceClipId ??= string.Empty;
			profile.ReferenceEntry = RaudFile.NormalizeEntryName(profile.ReferenceEntry);
			profile.ReferenceText ??= string.Empty;
			profile.Language ??= string.Empty;
			profile.Parameters ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
			if (string.IsNullOrWhiteSpace(profile.ReferenceClipId))
			{
				AudioClipRecord? reference = profile.ReferenceEntry.Length > 0
					? document.Clips.FirstOrDefault(c => string.Equals(c.Entry, profile.ReferenceEntry, StringComparison.OrdinalIgnoreCase))
					: null;
				if (reference != null) profile.ReferenceClipId = reference.ClipId;
			}
		}

		if (document.VoiceProfile == null && document.ArchiveKind == AudioArchiveKind.SingleClip && document.Clips.Count > 1)
		{
			document.ArchiveKind = AudioArchiveKind.SoundSet;
		}
	}

	public static string[] NormalizeEventTags(IEnumerable<string>? tags)
	{
		if (tags == null) return Array.Empty<string>();
		var result = new List<string>();
		foreach (string raw in tags)
		{
			if (string.IsNullOrWhiteSpace(raw)) continue;
			string canonical = UnitSoundEvents.TryParse(raw.Trim(), out UnitSoundEvent parsed)
				? UnitSoundEvents.ToTag(parsed)
				: raw.Trim();
			if (!result.Contains(canonical, StringComparer.OrdinalIgnoreCase)) result.Add(canonical);
		}
		return result.ToArray();
	}

	public static string CreateDeterministicClipId(string entry, IReadOnlyList<RaudEntry> entries)
	{
		byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{RaudFile.NormalizeEntryName(entry)}|{entries.Count}"));
		byte[] bytes = new byte[16];
		Array.Copy(hash, bytes, 16);
		return new Guid(bytes).ToString("N");
	}

	private static AudioArchiveKind? ReadKind(System.Text.Json.Nodes.JsonObject root)
	{
		string? raw = null;
		if (root.TryGetPropertyValue(ArchiveKindKey, out var node) && node is JsonValue value)
		{
			if (value.TryGetValue(out string? text)) raw = text;
		}
		if (string.IsNullOrWhiteSpace(raw)) return null;
		if (Enum.TryParse(raw, true, out AudioArchiveKind kind)) return kind;
		return null;
	}

	private static T? ReadNode<T>(System.Text.Json.Nodes.JsonObject root, string key) where T : class
	{
		if (!root.TryGetPropertyValue(key, out var node) || node == null) return null;
		try
		{
			return node.Deserialize<T>(SerializerOptions);
		}
		catch
		{
			return null;
		}
	}

	private static JsonObjectMeta ParseObject(string? metadataJson)
	{
		if (string.IsNullOrWhiteSpace(metadataJson)) return new JsonObjectMeta(null, null);
		try
		{
			System.Text.Json.Nodes.JsonObject root = System.Text.Json.Nodes.JsonNode.Parse(metadataJson)?.AsObject() ?? new();
			var extension = new Dictionary<string, JsonElement>();
			foreach (var pair in root)
			{
				if (pair.Key is ArchiveKindKey or VoiceProfileKey or ClipsKey or "format") continue;
				extension[pair.Key] = JsonSerializer.SerializeToElement(pair.Value);
			}
			return new JsonObjectMeta(root, extension);
		}
		catch
		{
			return new JsonObjectMeta(null, null);
		}
	}

	private record JsonObjectMeta(System.Text.Json.Nodes.JsonObject? Root, Dictionary<string, JsonElement>? ExtensionData);

	private class JsonObjectBuilder
	{
		private readonly System.Text.Json.Nodes.JsonObject _root;

		public JsonObjectBuilder(System.Text.Json.Nodes.JsonObject? existing)
		{
			_root = existing != null ? (System.Text.Json.Nodes.JsonObject)existing.DeepClone() : new System.Text.Json.Nodes.JsonObject();
		}

		public void Set(string key, string? value)
		{
			_root[key] = value;
		}

		public void Set(string key, System.Text.Json.Nodes.JsonNode? value)
		{
			if (value == null) _root.Remove(key);
			else _root[key] = value;
		}

		public void Remove(string key) => _root.Remove(key);
		public string ToJsonString() => _root.ToJsonString();
	}
}
