using Realm.Shared.Metadata;

namespace Realm.Shared.Audio;

public class UnitVoiceClip
{
	public string SetPath { get; set; } = string.Empty;
	public string ClipId { get; set; } = string.Empty;
	public string Entry { get; set; } = string.Empty;
	public string DisplayName { get; set; } = string.Empty;
	public string Transcript { get; set; } = string.Empty;
	public string[] EventTags { get; set; } = Array.Empty<string>();
	public string Key => UnitVoiceClipKey.Build(SetPath, Entry);
}

public static class UnitVoiceClipKey
{
	public static string Build(string? setPath, string? entry)
	{
		string normalizedEntry = RaudFile.NormalizeEntryName(entry);
		if (string.IsNullOrWhiteSpace(setPath)) return normalizedEntry;
		return $"{setPath.Trim()}#{normalizedEntry}";
	}

	public static bool Matches(string key, string? setPath, string? entry)
	{
		return string.Equals(key, Build(setPath, entry), StringComparison.OrdinalIgnoreCase);
	}
}

public static class UnitVoicePoolBuilder
{
	public static List<UnitVoiceClip> Build(UnitSoundsMetadata? sounds, UnitSoundEvent soundEvent, Func<string, AudioSetDocument?>? resolveSet)
	{
		var result = new List<UnitVoiceClip>();
		var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		if (sounds == null) return result;

		string eventTag = UnitSoundEvents.ToTag(soundEvent);
		if (sounds.VoiceSets != null && resolveSet != null)
		{
			foreach (string rawSetPath in sounds.VoiceSets)
			{
				if (string.IsNullOrWhiteSpace(rawSetPath)) continue;
				string setPath = rawSetPath.Trim();
				AudioSetDocument? document = resolveSet(setPath);
				if (document?.Clips == null) continue;
				foreach (AudioClipRecord clip in document.Clips)
				{
					if (clip == null) continue;
					if (!HasEventTag(clip.EventTags, eventTag)) continue;
					AddClip(result, seen, setPath, clip.ClipId, clip.Entry, clip.DisplayName, clip.Transcript, clip.EventTags);
				}
			}
		}

		string[]? legacyEntries = GetLegacyEventEntries(sounds, soundEvent);
		if (legacyEntries != null)
		{
			string? voiceAsset = sounds.VoiceAsset;
			foreach (string rawClip in legacyEntries)
			{
				if (string.IsNullOrWhiteSpace(rawClip)) continue;
				string clipText = rawClip.Trim();
				string setPath;
				string entry;
				if (string.IsNullOrWhiteSpace(voiceAsset))
				{
					setPath = string.Empty;
					entry = clipText;
				}
				else
				{
					setPath = voiceAsset.Trim();
					entry = clipText;
				}
				AddClip(result, seen, setPath, string.Empty, entry, RaudFile.NormalizeEntryName(entry), string.Empty, new[] { eventTag });
			}
		}

		return result;
	}

	public static bool HasEventTag(IEnumerable<string>? tags, string eventTag)
	{
		if (tags == null) return false;
		foreach (string tag in tags)
		{
			if (string.Equals(tag?.Trim(), eventTag, StringComparison.OrdinalIgnoreCase)) return true;
		}
		return false;
	}

	public static string[]? GetLegacyEventEntries(UnitSoundsMetadata sounds, UnitSoundEvent soundEvent)
	{
		return soundEvent switch
		{
			UnitSoundEvent.Select => sounds.OnSelect,
			UnitSoundEvent.MoveOrder => sounds.OnMoveOrder,
			UnitSoundEvent.AttackOrder => sounds.OnAttackOrder,
			UnitSoundEvent.Wounded => sounds.OnWounded,
			UnitSoundEvent.Death => sounds.OnDeath,
			UnitSoundEvent.Ready => sounds.OnReady,
			UnitSoundEvent.SpellCast => sounds.OnSpellCast,
			_ => null
		};
	}

	private static void AddClip(List<UnitVoiceClip> result, HashSet<string> seen, string setPath, string clipId, string entry, string displayName, string transcript, IEnumerable<string>? tags)
	{
		string normalizedEntry = RaudFile.NormalizeEntryName(entry);
		if (normalizedEntry.Length == 0) return;
		string key = UnitVoiceClipKey.Build(setPath, normalizedEntry);
		if (!seen.Add(key)) return;
		result.Add(new UnitVoiceClip
		{
			SetPath = setPath,
			ClipId = clipId ?? string.Empty,
			Entry = normalizedEntry,
			DisplayName = string.IsNullOrWhiteSpace(displayName) ? normalizedEntry : displayName,
			Transcript = transcript ?? string.Empty,
			EventTags = tags?.Select(tag => tag?.Trim() ?? string.Empty).Where(tag => tag.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToArray() ?? Array.Empty<string>()
		});
	}
}

public class UnitVoiceSelectionTuning
{
	public float SelectionSettleSeconds { get; set; } = 0.12f;
	public float DefaultClipDurationSeconds { get; set; } = 2.5f;
	public float PerUnitVoiceGapSeconds { get; set; } = 0.35f;
	public float SelectCooldownSeconds { get; set; } = 1.0f;
	public float MoveOrderCooldownSeconds { get; set; } = 2.0f;
	public float AttackOrderCooldownSeconds { get; set; } = 2.0f;
	public float AttackImpactCooldownSeconds { get; set; } = 1.5f;
	public float WoundedCooldownSeconds { get; set; } = 1.5f;
	public float DeathCooldownSeconds { get; set; } = 0.25f;
	public float ReadyCooldownSeconds { get; set; } = 1.0f;
	public float SpellCastCooldownSeconds { get; set; } = 1.0f;
	public float AcknowledgementBurstWindowSeconds { get; set; } = 1.25f;
	public int MaxAutomaticAcknowledgementsPerBurst { get; set; } = 1;
	public int MaxSimultaneousVoices { get; set; } = 6;
	public int MaxSimultaneousLowPriorityVoices { get; set; } = 4;

	public static UnitVoiceSelectionTuning Default { get; } = new();

	public float GetCooldownSeconds(UnitSoundEvent value)
	{
		return value switch
		{
			UnitSoundEvent.Select => SelectCooldownSeconds,
			UnitSoundEvent.MoveOrder => MoveOrderCooldownSeconds,
			UnitSoundEvent.AttackOrder => AttackOrderCooldownSeconds,
			UnitSoundEvent.AttackImpact => AttackImpactCooldownSeconds,
			UnitSoundEvent.Wounded => WoundedCooldownSeconds,
			UnitSoundEvent.Death => DeathCooldownSeconds,
			UnitSoundEvent.Ready => ReadyCooldownSeconds,
			UnitSoundEvent.SpellCast => SpellCastCooldownSeconds,
			_ => 1.0f
		};
	}
}

public enum VoiceSelectionFailure
{
	None,
	EmptyPool,
	RateLimited,
	UnitGap,
	UnitBusy,
	VoiceLimit,
	AcknowledgementLimit
}

public class VoiceSelectionDecision
{
	public bool Selected { get; set; }
	public VoiceSelectionFailure Failure { get; set; }
	public string Reason { get; set; } = string.Empty;
	public UnitVoiceClip? Clip { get; set; }
	public string ClipKey { get; set; } = string.Empty;
	public long VoiceHandle { get; set; }
	public bool IsAutomatic { get; set; }
}

public class ActiveUnitVoice
{
	public long Handle { get; set; }
	public string UnitKey { get; set; } = string.Empty;
	public UnitSoundEvent Event { get; set; }
	public string ClipKey { get; set; } = string.Empty;
	public int Priority { get; set; }
	public double StartedSeconds { get; set; }
	public double EndsSeconds { get; set; }
	public bool IsAutomatic { get; set; }
	public bool IsAcknowledgement { get; set; }
}

public class UnitVoiceSelectionRequest
{
	public string UnitKey { get; set; } = string.Empty;
	public UnitSoundEvent Event { get; set; }
	public IReadOnlyList<UnitVoiceClip> Pool { get; set; } = Array.Empty<UnitVoiceClip>();
	public double NowSeconds { get; set; }
	public double? ClipDurationSeconds { get; set; }
	public bool IsAcknowledgement { get; set; }
	public bool AllowImportantOverride { get; set; } = true;
}

public class UnitVoiceSelectionService
{
	private readonly UnitVoiceSelectionTuning _tuning;
	private readonly Random _random;
	private readonly Dictionary<string, Dictionary<UnitSoundEvent, ShuffleBag>> _bags = new(StringComparer.OrdinalIgnoreCase);
	private readonly Dictionary<string, Dictionary<UnitSoundEvent, double>> _lastEventSeconds = new(StringComparer.OrdinalIgnoreCase);
	private readonly Dictionary<string, double> _lastUnitSeconds = new(StringComparer.OrdinalIgnoreCase);
	private readonly List<ActiveUnitVoice> _activeVoices = new();
	private readonly List<(double Time, string UnitKey)> _acknowledgementTimes = new();
	private long _nextHandle = 1;

	public UnitVoiceSelectionService(UnitVoiceSelectionTuning? tuning = null, int? randomSeed = null)
	{
		_tuning = tuning ?? UnitVoiceSelectionTuning.Default;
		_random = randomSeed.HasValue ? new Random(randomSeed.Value) : new Random();
	}

	public UnitVoiceSelectionTuning Tuning => _tuning;

	public IReadOnlyList<ActiveUnitVoice> ActiveVoices
	{
		get
		{
			PruneActive(_lastNowSeconds);
			return _activeVoices.ToList();
		}
	}

	private double _lastNowSeconds = double.MinValue;

	public void Reset()
	{
		_bags.Clear();
		_lastEventSeconds.Clear();
		_lastUnitSeconds.Clear();
		_activeVoices.Clear();
		_acknowledgementTimes.Clear();
		_lastNowSeconds = double.MinValue;
	}

	public void ResetUnit(string unitKey)
	{
		if (string.IsNullOrWhiteSpace(unitKey)) return;
		_bags.Remove(unitKey);
		_lastEventSeconds.Remove(unitKey);
		_lastUnitSeconds.Remove(unitKey);
		_activeVoices.RemoveAll(v => string.Equals(v.UnitKey, unitKey, StringComparison.OrdinalIgnoreCase));
	}

	public VoiceSelectionDecision SelectAutomatic(UnitVoiceSelectionRequest request)
	{
		if (request == null || string.IsNullOrWhiteSpace(request.UnitKey))
			return Fail(VoiceSelectionFailure.EmptyPool, "A unit key is required.");
		if (request.Pool == null || request.Pool.Count == 0)
			return Fail(VoiceSelectionFailure.EmptyPool, "No clips are tagged for this event.");

		double now = request.NowSeconds;
		_lastNowSeconds = now;
		PruneActive(now);
		PruneAcknowledgements(now);

		UnitSoundEvent soundEvent = request.Event;
		bool important = UnitSoundEvents.IsImportant(soundEvent);
		int priority = UnitSoundEvents.Priority(soundEvent);
		string unitKey = request.UnitKey;

		if (request.IsAcknowledgement && !HasAcknowledgementSlot(now))
			return Fail(VoiceSelectionFailure.AcknowledgementLimit, "The acknowledgement burst limit is active.");

		double lastEvent;
		if (_lastEventSeconds.TryGetValue(unitKey, out var perUnitEvents) && perUnitEvents.TryGetValue(soundEvent, out lastEvent))
		{
			float cooldown = _tuning.GetCooldownSeconds(soundEvent);
			if (cooldown > 0f && now - lastEvent < cooldown)
				return Fail(VoiceSelectionFailure.RateLimited, "The per-unit event cooldown is active.");
		}

		List<ActiveUnitVoice> unitVoices = _activeVoices.Where(v => string.Equals(v.UnitKey, unitKey, StringComparison.OrdinalIgnoreCase)).ToList();
		if (unitVoices.Count > 0)
		{
			bool canOverride = important && request.AllowImportantOverride && unitVoices.All(v => v.Priority < priority);
			if (!canOverride)
				return Fail(VoiceSelectionFailure.UnitBusy, "The unit already has an active voice line.");
		}
		else if (!important)
		{
			double lastUnit;
			if (_lastUnitSeconds.TryGetValue(unitKey, out lastUnit) && now - lastUnit < _tuning.PerUnitVoiceGapSeconds)
				return Fail(VoiceSelectionFailure.UnitGap, "The per-unit voice gap is active.");
		}

		int lowPriorityActive = _activeVoices.Count(v => !UnitSoundEvents.IsImportant(v.Event));
		int totalActive = _activeVoices.Count;
		if (!important)
		{
			if (lowPriorityActive >= _tuning.MaxSimultaneousLowPriorityVoices || totalActive >= _tuning.MaxSimultaneousVoices)
				return Fail(VoiceSelectionFailure.VoiceLimit, "The simultaneous voice limit is active.");
		}
		else if (totalActive >= _tuning.MaxSimultaneousVoices)
		{
			ActiveUnitVoice? evictable = _activeVoices
				.Where(v => !UnitSoundEvents.IsImportant(v.Event) && v.IsAutomatic)
				.OrderBy(v => v.Priority)
				.ThenBy(v => v.StartedSeconds)
				.FirstOrDefault();
			if (evictable == null)
				return Fail(VoiceSelectionFailure.VoiceLimit, "The simultaneous voice limit is active.");
			_activeVoices.Remove(evictable);
		}

		string clipKey = TakeFromBag(unitKey, soundEvent, request.Pool);
		if (string.IsNullOrEmpty(clipKey))
			return Fail(VoiceSelectionFailure.EmptyPool, "No clips are tagged for this event.");
		UnitVoiceClip clip = request.Pool.First(c => string.Equals(c.Key, clipKey, StringComparison.OrdinalIgnoreCase));

		if (unitVoices.Count > 0)
			_activeVoices.RemoveAll(v => string.Equals(v.UnitKey, unitKey, StringComparison.OrdinalIgnoreCase));

		long handle = _nextHandle++;
		double duration = request.ClipDurationSeconds.HasValue && request.ClipDurationSeconds.Value > 0
			? request.ClipDurationSeconds.Value
			: Math.Max(0.25, _tuning.DefaultClipDurationSeconds);
		_activeVoices.Add(new ActiveUnitVoice
		{
			Handle = handle,
			UnitKey = unitKey,
			Event = soundEvent,
			ClipKey = clipKey,
			Priority = priority,
			StartedSeconds = now,
			EndsSeconds = now + duration,
			IsAutomatic = true,
			IsAcknowledgement = request.IsAcknowledgement
		});
		_lastUnitSeconds[unitKey] = now;
		Dictionary<UnitSoundEvent, double> events = GetOrCreate(_lastEventSeconds, unitKey);
		events[soundEvent] = now;
		if (request.IsAcknowledgement) _acknowledgementTimes.Add((now, unitKey));

		return new VoiceSelectionDecision
		{
			Selected = true,
			Clip = clip,
			ClipKey = clipKey,
			VoiceHandle = handle,
			IsAutomatic = true,
			Reason = "Selected."
		};
	}

	public VoiceSelectionDecision SelectPreview(string unitKey, UnitSoundEvent soundEvent, IReadOnlyList<UnitVoiceClip> pool)
	{
		if (pool == null || pool.Count == 0)
			return Fail(VoiceSelectionFailure.EmptyPool, "No clips are tagged for this event.");
		UnitVoiceClip clip = pool[0];
		return new VoiceSelectionDecision
		{
			Selected = true,
			Clip = clip,
			ClipKey = clip.Key,
			VoiceHandle = 0,
			IsAutomatic = false,
			Reason = "Preview selection."
		};
	}

	public VoiceSelectionDecision SelectExplicit(string unitKey, UnitSoundEvent soundEvent, UnitVoiceClip clip, double nowSeconds, double? durationSeconds = null, bool bypassAutomaticPolicy = true)
	{
		if (clip == null) return Fail(VoiceSelectionFailure.EmptyPool, "A clip is required.");
		_lastNowSeconds = nowSeconds;
		PruneActive(nowSeconds);
		long handle = 0;
		if (bypassAutomaticPolicy)
		{
			if (!string.IsNullOrWhiteSpace(unitKey))
				_activeVoices.RemoveAll(v => string.Equals(v.UnitKey, unitKey, StringComparison.OrdinalIgnoreCase));
			handle = _nextHandle++;
			double duration = durationSeconds.HasValue && durationSeconds.Value > 0
				? durationSeconds.Value
				: Math.Max(0.25, _tuning.DefaultClipDurationSeconds);
			if (!string.IsNullOrWhiteSpace(unitKey))
			{
				_activeVoices.Add(new ActiveUnitVoice
				{
					Handle = handle,
					UnitKey = unitKey,
					Event = soundEvent,
					ClipKey = clip.Key,
					Priority = 0,
					StartedSeconds = nowSeconds,
					EndsSeconds = nowSeconds + duration,
					IsAutomatic = false
				});
			}
		}
		return new VoiceSelectionDecision
		{
			Selected = true,
			Clip = clip,
			ClipKey = clip.Key,
			VoiceHandle = handle,
			IsAutomatic = false,
			Reason = "Explicit selection."
		};
	}

	public void FinishVoice(long voiceHandle)
	{
		if (voiceHandle <= 0) return;
		_activeVoices.RemoveAll(v => v.Handle == voiceHandle);
	}

	public bool IsUnitBusy(string unitKey, double nowSeconds)
	{
		_lastNowSeconds = nowSeconds;
		PruneActive(nowSeconds);
		return _activeVoices.Any(v => string.Equals(v.UnitKey, unitKey, StringComparison.OrdinalIgnoreCase));
	}

	private string TakeFromBag(string unitKey, UnitSoundEvent soundEvent, IReadOnlyList<UnitVoiceClip> pool)
	{
		var keys = pool.Select(c => c.Key).Where(k => !string.IsNullOrWhiteSpace(k)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
		if (keys.Count == 0) return string.Empty;
		Dictionary<UnitSoundEvent, ShuffleBag> unitBags = GetOrCreate(_bags, unitKey);
		if (!unitBags.TryGetValue(soundEvent, out ShuffleBag? bag))
		{
			bag = new ShuffleBag();
			unitBags[soundEvent] = bag;
		}
		string signature = string.Join("|", keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase));
		if (!string.Equals(signature, bag.Signature, StringComparison.OrdinalIgnoreCase))
		{
			bag.Signature = signature;
			bag.Remaining.Clear();
			bag.Remaining.AddRange(keys);
			Shuffle(bag.Remaining);
			bag.Last = null;
		}
		if (bag.Remaining.Count == 0)
		{
			bag.Remaining.AddRange(keys);
			Shuffle(bag.Remaining);
			if (bag.Remaining.Count > 1 && bag.Last != null && string.Equals(bag.Remaining[^1], bag.Last, StringComparison.OrdinalIgnoreCase))
			{
				int swapIndex = _random.Next(bag.Remaining.Count - 1);
				(bag.Remaining[swapIndex], bag.Remaining[^1]) = (bag.Remaining[^1], bag.Remaining[swapIndex]);
			}
		}
		string picked = bag.Remaining[^1];
		bag.Remaining.RemoveAt(bag.Remaining.Count - 1);
		bag.Last = picked;
		return picked;
	}

	private void Shuffle(List<string> items)
	{
		for (int i = items.Count - 1; i > 0; i--)
		{
			int j = _random.Next(i + 1);
			(items[i], items[j]) = (items[j], items[i]);
		}
	}

	private bool HasAcknowledgementSlot(double now)
	{
		if (_tuning.MaxAutomaticAcknowledgementsPerBurst <= 0) return false;
		PruneAcknowledgements(now);
		return _acknowledgementTimes.Count < _tuning.MaxAutomaticAcknowledgementsPerBurst;
	}

	private void PruneAcknowledgements(double now)
	{
		_acknowledgementTimes.RemoveAll(entry => now - entry.Time >= _tuning.AcknowledgementBurstWindowSeconds || now < entry.Time);
	}

	private void PruneActive(double now)
	{
		if (now == double.MinValue) return;
		_activeVoices.RemoveAll(v => now >= v.EndsSeconds || now < v.StartedSeconds);
	}

	private static Dictionary<UnitSoundEvent, T> GetOrCreate<T>(Dictionary<string, Dictionary<UnitSoundEvent, T>> map, string key)
	{
		if (!map.TryGetValue(key, out Dictionary<UnitSoundEvent, T>? value))
		{
			value = new Dictionary<UnitSoundEvent, T>();
			map[key] = value;
		}
		return value;
	}

	private static VoiceSelectionDecision Fail(VoiceSelectionFailure failure, string reason)
	{
		return new VoiceSelectionDecision { Selected = false, Failure = failure, Reason = reason };
	}

	private class ShuffleBag
	{
		public string Signature { get; set; } = string.Empty;
		public List<string> Remaining { get; } = new();
		public string? Last { get; set; }
	}
}
