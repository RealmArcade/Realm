using System.Numerics;
using Realm.Ecs;
using Realm.Ecs.Components.Core;
using Realm.Ecs.Components.Meta;
using Realm.MapAPI;
using Realm.Shared.Audio;
using Realm.Shared.Metadata;
using Realm.Shared.Network;

namespace Realm.ListenServer;

public partial class ServerGameAPI
{
	public bool PlayUnitVoiceLine(UnitId unit, string soundEvent)
	{
		if (!UnitSoundEvents.TryParse(soundEvent, out UnitSoundEvent parsedEvent)) return false;
		Entity entity = ResolveUnit(unit);
		if (entity == Entity.Null) return false;
		if (!TryGetUnitVoiceMetadata(entity, out UnitMetadata? metadata)) return false;
		List<UnitVoiceClip> pool = UnitVoicePoolBuilder.Build(metadata.Sounds, parsedEvent, ResolveServerAudioSetDocument);
		if (pool.Count == 0) return false;
		Vector3 position = ReadUnitVoicePosition(entity);
		_presentation.Write(PresentationKind.UnitVoiceEvent, AllPlayers, entity.Id, UnitSoundEvents.ToTag(parsedEvent), metadata.TemplateID ?? string.Empty, string.Empty, string.Empty, null,
			position, Vector3.Zero, Vector3.Zero, 0, 0, 0f, 0f, 0f, false);
		return true;
	}

	public bool PlayUnitVoiceClip(UnitId unit, string clipId, bool bypassRateLimits = true)
	{
		if (string.IsNullOrWhiteSpace(clipId)) return false;
		Entity entity = ResolveUnit(unit);
		if (entity == Entity.Null) return false;
		if (!TryGetUnitVoiceMetadata(entity, out UnitMetadata? metadata)) return false;
		List<UnitVoiceClip> clips = CollectUnitVoiceClips(metadata, null);
		UnitVoiceClip? clip = clips.FirstOrDefault(candidate => string.Equals(candidate.ClipId, clipId, StringComparison.OrdinalIgnoreCase))
			?? clips.FirstOrDefault(candidate => string.Equals(candidate.Key, clipId, StringComparison.OrdinalIgnoreCase))
			?? clips.FirstOrDefault(candidate => string.Equals(candidate.Entry, RaudFile.NormalizeEntryName(clipId), StringComparison.OrdinalIgnoreCase));
		if (clip == null) return false;
		Vector3 position = ReadUnitVoicePosition(entity);
		_presentation.Write(PresentationKind.UnitVoiceClip, AllPlayers, entity.Id, UnitVoiceClipKey.Build(clip.SetPath, clip.Entry), clip.ClipId, metadata.TemplateID ?? string.Empty, string.Empty, null,
			position, Vector3.Zero, Vector3.Zero, 0, 0, 0f, 0f, 0f, bypassRateLimits);
		return true;
	}

	public IReadOnlyList<string> GetUnitVoiceClips(UnitId unit, string soundEvent = "")
	{
		Entity entity = ResolveUnit(unit);
		if (entity == Entity.Null) return Array.Empty<string>();
		if (!TryGetUnitVoiceMetadata(entity, out UnitMetadata? metadata)) return Array.Empty<string>();
		UnitSoundEvent? filter = null;
		if (!string.IsNullOrWhiteSpace(soundEvent))
		{
			if (!UnitSoundEvents.TryParse(soundEvent, out UnitSoundEvent parsedEvent)) return Array.Empty<string>();
			filter = parsedEvent;
		}
		List<UnitVoiceClip> clips = CollectUnitVoiceClips(metadata, filter);
		var result = new List<string>(clips.Count);
		var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (UnitVoiceClip clip in clips)
		{
			string id = string.IsNullOrWhiteSpace(clip.ClipId) ? clip.Entry : clip.ClipId;
			if (seen.Add(id)) result.Add(id);
		}
		return result;
	}

	private bool TryGetUnitVoiceMetadata(Entity entity, out UnitMetadata metadata)
	{
		metadata = null!;
		if (!_context.World.TryGet<DefinitionId>(entity, out DefinitionId definitionId)) return false;
		UnitMetadata? found = _map.Catalog.FindUnitOrBuilding(definitionId.Value);
		if (found == null) return false;
		metadata = found;
		return true;
	}

	private Vector3 ReadUnitVoicePosition(Entity entity)
	{
		return _context.World.TryGet<Position>(entity, out Position position) ? position.Value : Vector3.Zero;
	}

	private List<UnitVoiceClip> CollectUnitVoiceClips(UnitMetadata metadata, UnitSoundEvent? filter)
	{
		if (filter.HasValue)
			return UnitVoicePoolBuilder.Build(metadata.Sounds, filter.Value, ResolveServerAudioSetDocument);

		var result = new List<UnitVoiceClip>();
		var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		if (metadata.Sounds?.VoiceSets != null)
		{
			foreach (string rawSetPath in metadata.Sounds.VoiceSets)
			{
				if (string.IsNullOrWhiteSpace(rawSetPath)) continue;
				string setPath = rawSetPath.Trim();
				AudioSetDocument? document = ResolveServerAudioSetDocument(setPath);
				if (document?.Clips == null) continue;
				foreach (AudioClipRecord clip in document.Clips)
				{
					if (clip == null) continue;
					string key = UnitVoiceClipKey.Build(setPath, clip.Entry);
					if (!seen.Add(key)) continue;
					result.Add(new UnitVoiceClip
					{
						SetPath = setPath,
						ClipId = clip.ClipId,
						Entry = RaudFile.NormalizeEntryName(clip.Entry),
						DisplayName = string.IsNullOrWhiteSpace(clip.DisplayName) ? clip.Entry : clip.DisplayName,
						Transcript = clip.Transcript ?? string.Empty,
						EventTags = clip.EventTags ?? Array.Empty<string>()
					});
				}
			}
		}

		foreach (UnitSoundEvent soundEvent in UnitSoundEvents.All)
		{
			foreach (UnitVoiceClip legacy in UnitVoicePoolBuilder.Build(metadata.Sounds, soundEvent, null))
			{
				string key = UnitVoiceClipKey.Build(legacy.SetPath, legacy.Entry);
				if (!seen.Add(key)) continue;
				legacy.EventTags = new[] { UnitSoundEvents.ToTag(soundEvent) };
				result.Add(legacy);
			}
		}
		return result;
	}

	private AudioSetDocument? ResolveServerAudioSetDocument(string setPath)
	{
		if (string.IsNullOrWhiteSpace(setPath) || string.IsNullOrWhiteSpace(_paths.MapPath)) return null;
		string trimmed = setPath.Trim();
		var candidates = new List<string>
		{
			Path.Combine(_paths.MapPath, trimmed),
			Path.Combine(_paths.MapPath, "Assets", "audio", "sfx", trimmed),
			Path.Combine(_paths.MapPath, "Assets", "audio", "sfx", trimmed + ".raud")
		};
		if (!trimmed.EndsWith(".raud", StringComparison.OrdinalIgnoreCase))
		{
			candidates.Add(Path.Combine(_paths.MapPath, trimmed + ".raud"));
		}
		foreach (string candidate in candidates)
		{
			if (File.Exists(candidate) && AudioSetService.TryLoadFile(candidate, out AudioSetSnapshot snapshot, out _))
				return snapshot.Document;
		}
		return null;
	}
}
