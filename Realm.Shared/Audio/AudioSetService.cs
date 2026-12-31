using System.Security.Cryptography;
using System.Text.Json;

namespace Realm.Shared.Audio;

public static class AudioSetService
{
	private static readonly object SyncRoot = new();
	private static readonly JsonSerializerOptions JsonOptions = new()
	{
		PropertyNameCaseInsensitive = true,
		WriteIndented = false,
		Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() }
	};

	public static string ComputeRevision(ReadOnlySpan<byte> bytes) => Convert.ToHexString(SHA256.HashData(bytes));

	public static AudioSetSnapshot? LoadFile(string raudPath)
	{
		if (!TryLoadFile(raudPath, out AudioSetSnapshot snapshot, out _)) return null;
		return snapshot;
	}

	public static bool TryLoadFile(string raudPath, out AudioSetSnapshot snapshot, out string error)
	{
		snapshot = new AudioSetSnapshot();
		error = string.Empty;
		if (string.IsNullOrWhiteSpace(raudPath) || !File.Exists(raudPath))
		{
			error = $"Audio archive not found: {raudPath}";
			return false;
		}

		try
		{
			byte[] bytes = File.ReadAllBytes(raudPath);
			snapshot = LoadBytes(bytes, Path.GetFullPath(raudPath));
			return true;
		}
		catch (Exception ex)
		{
			error = ex.Message;
			return false;
		}
	}

	public static AudioSetSnapshot LoadBytes(ReadOnlySpan<byte> bytes, string path = "")
	{
		var (metadataJson, entries, _) = RaudFile.Parse(bytes);
		AudioSetDocument document = AudioSetMetadata.ParseDocument(metadataJson, entries);
		return new AudioSetSnapshot
		{
			Path = path,
			Revision = ComputeRevision(bytes),
			Document = document,
			Entries = entries,
			RawMetadataJson = metadataJson
		};
	}

	public static AudioSetOperationResult CreateVoiceSet(string raudPath, AudioVoiceProfile profile, AudioClipInput referenceClip, string? baseMetadataJson = null)
	{
		if (string.IsNullOrWhiteSpace(raudPath)) return AudioSetOperationResult.Fail("An archive path is required.");
		if (profile == null) return AudioSetOperationResult.Fail("A voice profile is required.");
		if (referenceClip == null || referenceClip.AudioData == null || referenceClip.AudioData.Length == 0)
			return AudioSetOperationResult.Fail("A reference audio clip is required.");
		if (string.IsNullOrWhiteSpace(referenceClip.Entry)) referenceClip.Entry = "reference";
		referenceClip.Entry = RaudFile.NormalizeEntryName(referenceClip.Entry);
		referenceClip.ClipId = string.IsNullOrWhiteSpace(referenceClip.ClipId) ? Guid.NewGuid().ToString("N") : referenceClip.ClipId;
		referenceClip.Source = string.IsNullOrWhiteSpace(referenceClip.Source) ? "reference" : referenceClip.Source;
		profile.ProfileId = string.IsNullOrWhiteSpace(profile.ProfileId) ? Guid.NewGuid().ToString("N") : profile.ProfileId;
		profile.ReferenceClipId = referenceClip.ClipId;
		profile.ReferenceEntry = referenceClip.Entry;
		if (string.IsNullOrEmpty(profile.CreatedUtc)) profile.CreatedUtc = DateTime.UtcNow.ToString("O");

		var document = new AudioSetDocument
		{
			ArchiveKind = AudioArchiveKind.VoiceSet,
			VoiceProfile = profile,
			Clips = new List<AudioClipRecord>
			{
				ToRecord(referenceClip, "reference")
			}
		};
		var entries = new List<RaudEntry> { new(referenceClip.Entry, referenceClip.AudioData) };
		AudioSetMetadata.NormalizeDocument(document, entries);
		return CommitNew(raudPath, document, entries, baseMetadataJson);
	}

	public static AudioSetOperationResult CreateSoundSet(string raudPath, IEnumerable<AudioClipInput> clips, string? baseMetadataJson = null)
	{
		if (string.IsNullOrWhiteSpace(raudPath)) return AudioSetOperationResult.Fail("An archive path is required.");
		var clipList = clips?.Where(c => c != null).ToList() ?? new List<AudioClipInput>();
		if (clipList.Count == 0) return AudioSetOperationResult.Fail("At least one audio clip is required.");
		var entries = new List<RaudEntry>();
		var records = new List<AudioClipRecord>();
		foreach (AudioClipInput input in clipList)
		{
			if (input.AudioData == null || input.AudioData.Length == 0) return AudioSetOperationResult.Fail("Each clip requires audio data.");
			string entry = RaudFile.NormalizeEntryName(string.IsNullOrWhiteSpace(input.Entry) ? $"clip_{entries.Count + 1}" : input.Entry);
			if (entries.Any(e => string.Equals(e.Name, entry, StringComparison.OrdinalIgnoreCase)))
				return AudioSetOperationResult.Fail($"Duplicate entry name '{entry}'.");
			input.Entry = entry;
			input.ClipId = string.IsNullOrWhiteSpace(input.ClipId) ? Guid.NewGuid().ToString("N") : input.ClipId;
			entries.Add(new RaudEntry(entry, input.AudioData));
			records.Add(ToRecord(input, "imported"));
		}
		var document = new AudioSetDocument
		{
			ArchiveKind = entries.Count > 1 ? AudioArchiveKind.SoundSet : AudioArchiveKind.SingleClip,
			Clips = records
		};
		AudioSetMetadata.NormalizeDocument(document, entries);
		return CommitNew(raudPath, document, entries, baseMetadataJson);
	}

	public static AudioSetOperationResult AddClips(string raudPath, string? expectedRevision, IEnumerable<AudioClipInput> clips)
	{
		if (!TryLoadFile(raudPath, out AudioSetSnapshot snapshot, out string error))
			return AudioSetOperationResult.Fail(error);
		if (!RevisionMatches(snapshot, expectedRevision))
			return AudioSetOperationResult.Fail("The audio archive changed during generation. Reload it and try again.", conflict: true);
		if (snapshot.Document.VoiceProfile == null && snapshot.Document.ArchiveKind == AudioArchiveKind.VoiceSet)
			return AudioSetOperationResult.Fail("The voice set has no voice profile.");

		var inputs = clips?.Where(c => c != null).ToList() ?? new List<AudioClipInput>();
		if (inputs.Count == 0) return AudioSetOperationResult.Fail("No clips were supplied.");

		var entries = snapshot.Entries.Select(e => new RaudEntry(e.Name, e.Data)).ToList();
		var existingIds = new HashSet<string>(snapshot.Document.Clips.Select(c => c.ClipId), StringComparer.OrdinalIgnoreCase);
		var existingEntries = new HashSet<string>(entries.Select(e => RaudFile.NormalizeEntryName(e.Name)), StringComparer.OrdinalIgnoreCase);
		var additions = new List<AudioClipRecord>();

		foreach (AudioClipInput input in inputs)
		{
			if (input.AudioData == null || input.AudioData.Length == 0)
				return AudioSetOperationResult.Fail("Each added clip requires OGG audio data.");
			string entry = RaudFile.NormalizeEntryName(string.IsNullOrWhiteSpace(input.Entry) ? $"clip_{entries.Count + 1}" : input.Entry);
			if (existingEntries.Contains(entry))
				return AudioSetOperationResult.Fail($"The entry '{entry}' already exists in the set.");
			string clipId = string.IsNullOrWhiteSpace(input.ClipId) ? Guid.NewGuid().ToString("N") : input.ClipId.Trim();
			if (existingIds.Contains(clipId))
				return AudioSetOperationResult.Fail($"The clip id '{clipId}' already exists in the set.");
			input.Entry = entry;
			input.ClipId = clipId;
			existingEntries.Add(entry);
			existingIds.Add(clipId);
			entries.Add(new RaudEntry(entry, input.AudioData));
			additions.Add(ToRecord(input, "generated"));
		}

		snapshot.Document.Clips.AddRange(additions);
		AudioSetMetadata.NormalizeDocument(snapshot.Document, entries);
		return CommitExisting(snapshot, entries, expectedRevision, documentUnchanged: false);
	}

	public static AudioSetOperationResult RemoveClips(string raudPath, string? expectedRevision, IEnumerable<string> clipIds)
	{
		if (!TryLoadFile(raudPath, out AudioSetSnapshot snapshot, out string error))
			return AudioSetOperationResult.Fail(error);
		if (!RevisionMatches(snapshot, expectedRevision))
			return AudioSetOperationResult.Fail("The audio archive changed. Reload it and try again.", conflict: true);
		var ids = new HashSet<string>(clipIds ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
		if (ids.Count == 0) return AudioSetOperationResult.Fail("No clips were selected.");

		var removed = snapshot.Document.Clips.Where(c => ids.Contains(c.ClipId)).ToList();
		if (removed.Count == 0) return AudioSetOperationResult.Fail("No matching clips were found.");
		if (snapshot.Document.VoiceProfile != null)
		{
			string referenceClipId = snapshot.Document.VoiceProfile.ReferenceClipId;
			if (removed.Any(c => string.Equals(c.ClipId, referenceClipId, StringComparison.OrdinalIgnoreCase)))
				return AudioSetOperationResult.Fail("The reference clip of the voice profile cannot be removed.");
		}

		snapshot.Document.Clips.RemoveAll(c => ids.Contains(c.ClipId));
		var entries = snapshot.Entries.Where(e => snapshot.Document.Clips.Any(c => string.Equals(c.Entry, RaudFile.NormalizeEntryName(e.Name), StringComparison.OrdinalIgnoreCase))).ToList();
		if (entries.Count == 0) return AudioSetOperationResult.Fail("An audio set cannot be empty.");
		AudioSetMetadata.NormalizeDocument(snapshot.Document, entries);
		return CommitExisting(snapshot, entries, expectedRevision, documentUnchanged: false);
	}

	public static AudioSetOperationResult UpdateClip(string raudPath, string? expectedRevision, AudioClipUpdate update)
	{
		if (update == null || string.IsNullOrWhiteSpace(update.ClipId)) return AudioSetOperationResult.Fail("A clip id is required.");
		if (!TryLoadFile(raudPath, out AudioSetSnapshot snapshot, out string error))
			return AudioSetOperationResult.Fail(error);
		if (!RevisionMatches(snapshot, expectedRevision))
			return AudioSetOperationResult.Fail("The audio archive changed. Reload it and try again.", conflict: true);

		AudioClipRecord? clip = snapshot.Document.Clips.FirstOrDefault(c => string.Equals(c.ClipId, update.ClipId, StringComparison.OrdinalIgnoreCase));
		if (clip == null) return AudioSetOperationResult.Fail($"Clip '{update.ClipId}' was not found.");
		if (update.DisplayName != null) clip.DisplayName = string.IsNullOrWhiteSpace(update.DisplayName) ? clip.Entry : update.DisplayName.Trim();
		if (update.Transcript != null) clip.Transcript = update.Transcript;
		if (update.EventTags != null) clip.EventTags = AudioSetMetadata.NormalizeEventTags(update.EventTags);
		if (update.SourceData != null) clip.SourceData = new Dictionary<string, string>(update.SourceData, StringComparer.OrdinalIgnoreCase);
		return CommitExisting(snapshot, snapshot.Entries, expectedRevision, documentUnchanged: false);
	}

	public static AudioSetOperationResult ExportClipAsRaud(string raudPath, string clipId, string outputRaudPath)
	{
		if (!TryLoadFile(raudPath, out AudioSetSnapshot snapshot, out string error))
			return AudioSetOperationResult.Fail(error);
		if (string.IsNullOrWhiteSpace(clipId)) return AudioSetOperationResult.Fail("A clip id is required.");
		AudioClipRecord? clip = snapshot.Document.Clips.FirstOrDefault(c => string.Equals(c.ClipId, clipId, StringComparison.OrdinalIgnoreCase));
		if (clip == null) return AudioSetOperationResult.Fail($"Clip '{clipId}' was not found.");
		RaudEntry entry = default;
		bool foundEntry = false;
		foreach (RaudEntry candidate in snapshot.Entries)
		{
			if (!string.Equals(RaudFile.NormalizeEntryName(candidate.Name), clip.Entry, StringComparison.OrdinalIgnoreCase)) continue;
			entry = candidate;
			foundEntry = true;
			break;
		}
		if (!foundEntry) return AudioSetOperationResult.Fail($"Audio entry '{clip.Entry}' was not found.");

		var document = new AudioSetDocument
		{
			ArchiveKind = AudioArchiveKind.SingleClip,
			VoiceProfile = snapshot.Document.VoiceProfile,
			Clips = new List<AudioClipRecord> { CloneClip(clip) },
			ExtensionData = snapshot.Document.ExtensionData != null ? new Dictionary<string, JsonElement>(snapshot.Document.ExtensionData) : null
		};
		var entries = new List<RaudEntry> { new(entry.Name, entry.Data) };
		AudioSetMetadata.NormalizeDocument(document, entries);
		return CommitNew(outputRaudPath, document, entries, null);
	}

	public static AudioSetOperationResult ImportClip(string raudPath, string? expectedRevision, string sourceAudioPath, string displayName, IEnumerable<string>? eventTags, string? entryName = null, string? clipId = null)
	{
		if (!AudioConverter.TryReadOggBytes(sourceAudioPath, out byte[] oggBytes, out string conversionError))
			return AudioSetOperationResult.Fail(conversionError);
		string entry = RaudFile.NormalizeEntryName(string.IsNullOrWhiteSpace(entryName) ? Path.GetFileNameWithoutExtension(sourceAudioPath) : entryName);
		var input = new AudioClipInput
		{
			ClipId = clipId ?? string.Empty,
			Entry = entry,
			DisplayName = string.IsNullOrWhiteSpace(displayName) ? Path.GetFileNameWithoutExtension(sourceAudioPath) : displayName,
			EventTags = eventTags?.ToArray(),
			Source = "imported",
			AudioData = oggBytes,
			SourceData = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["source_file"] = Path.GetFileName(sourceAudioPath) }
		};
		return AddClips(raudPath, expectedRevision, new[] { input });
	}

	public static byte[]? GetClipBytes(AudioSetSnapshot snapshot, string clipId)
	{
		AudioClipRecord? clip = snapshot.Document.Clips.FirstOrDefault(c => string.Equals(c.ClipId, clipId, StringComparison.OrdinalIgnoreCase));
		if (clip == null) return null;
		foreach (RaudEntry entry in snapshot.Entries)
		{
			if (string.Equals(RaudFile.NormalizeEntryName(entry.Name), clip.Entry, StringComparison.OrdinalIgnoreCase)) return entry.Data;
		}
		return null;
	}

	private static AudioSetOperationResult CommitNew(string raudPath, AudioSetDocument document, List<RaudEntry> entries, string? baseMetadataJson)
	{
		lock (SyncRoot)
		{
			string tempPath = string.Empty;
			try
			{
				string fullPath = Path.GetFullPath(raudPath);
				if (File.Exists(fullPath)) return AudioSetOperationResult.Fail($"An archive already exists at '{fullPath}'.");
				string? directory = Path.GetDirectoryName(fullPath);
				if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
				string metadataJson = AudioSetMetadata.BuildMetadataJson(document, baseMetadataJson);
				byte[] bytes = RaudFile.Build(metadataJson, entries);
				tempPath = fullPath + $".tmp_{Guid.NewGuid():N}";
				WriteAndFlush(tempPath, bytes);
				File.Move(tempPath, fullPath, overwrite: false);
				tempPath = string.Empty;
				AudioSetSnapshot snapshot = LoadBytes(bytes, fullPath);
				return AudioSetOperationResult.Ok(snapshot);
			}
			catch (Exception ex)
			{
				return AudioSetOperationResult.Fail($"Failed to create the audio set: {ex.Message}");
			}
			finally
			{
				SafeDelete(tempPath);
			}
		}
	}

	private static AudioSetOperationResult CommitExisting(AudioSetSnapshot snapshot, List<RaudEntry> entries, string? expectedRevision, bool documentUnchanged)
	{
		lock (SyncRoot)
		{
			string tempPath = string.Empty;
			try
			{
				byte[] currentBytes = File.ReadAllBytes(snapshot.Path);
				if (!RevisionMatches(ComputeRevision(currentBytes), expectedRevision))
					return AudioSetOperationResult.Fail("The audio archive changed during generation. Reload it and try again.", conflict: true);
				string metadataJson = AudioSetMetadata.BuildMetadataJson(snapshot.Document, snapshot.RawMetadataJson);
				byte[] bytes = RaudFile.Build(metadataJson, entries);
				tempPath = snapshot.Path + $".tmp_{Guid.NewGuid():N}";
				WriteAndFlush(tempPath, bytes);
				File.Move(tempPath, snapshot.Path, overwrite: true);
				tempPath = string.Empty;
				AudioSetSnapshot updated = LoadBytes(bytes, snapshot.Path);
				return AudioSetOperationResult.Ok(updated);
			}
			catch (Exception ex)
			{
				return AudioSetOperationResult.Fail($"Failed to update the audio set: {ex.Message}");
			}
			finally
			{
				SafeDelete(tempPath);
			}
		}
	}

	private static void WriteAndFlush(string path, byte[] bytes)
	{
		using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
		stream.Write(bytes, 0, bytes.Length);
		stream.Flush(flushToDisk: true);
	}

	private static void SafeDelete(string path)
	{
		if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;
		try { File.Delete(path); } catch { }
	}

	private static bool RevisionMatches(AudioSetSnapshot snapshot, string? expectedRevision)
	{
		if (string.IsNullOrWhiteSpace(expectedRevision)) return false;
		return string.Equals(snapshot.Revision, expectedRevision.Trim(), StringComparison.OrdinalIgnoreCase);
	}

	private static bool RevisionMatches(string actualRevision, string? expectedRevision)
	{
		if (string.IsNullOrWhiteSpace(expectedRevision)) return false;
		return string.Equals(actualRevision, expectedRevision.Trim(), StringComparison.OrdinalIgnoreCase);
	}

	private static AudioClipRecord ToRecord(AudioClipInput input, string defaultSource)
	{
		return new AudioClipRecord
		{
			ClipId = input.ClipId,
			Entry = RaudFile.NormalizeEntryName(input.Entry),
			DisplayName = string.IsNullOrWhiteSpace(input.DisplayName) ? RaudFile.NormalizeEntryName(input.Entry) : input.DisplayName.Trim(),
			Transcript = input.Transcript ?? string.Empty,
			EventTags = AudioSetMetadata.NormalizeEventTags(input.EventTags),
			Source = string.IsNullOrWhiteSpace(input.Source) ? defaultSource : input.Source,
			CreatedUtc = DateTime.UtcNow.ToString("O"),
			SourceData = input.SourceData != null ? new Dictionary<string, string>(input.SourceData, StringComparer.OrdinalIgnoreCase) : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
		};
	}

	private static AudioClipRecord CloneClip(AudioClipRecord clip)
	{
		return new AudioClipRecord
		{
			ClipId = clip.ClipId,
			Entry = clip.Entry,
			DisplayName = clip.DisplayName,
			Transcript = clip.Transcript,
			EventTags = clip.EventTags?.ToArray() ?? Array.Empty<string>(),
			Source = clip.Source,
			CreatedUtc = clip.CreatedUtc,
			SourceData = clip.SourceData != null ? new Dictionary<string, string>(clip.SourceData, StringComparer.OrdinalIgnoreCase) : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
		};
	}
}
