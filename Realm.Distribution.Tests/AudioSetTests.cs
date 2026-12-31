using System.Text;
using System.Text.Json;
using NUnit.Framework;
using Realm.Shared.Audio;
using Realm.Shared.Metadata;
using Realm.Shared.Network;

namespace Realm.Distribution.Tests;

[TestFixture]
public class AudioSetTests
{
	private string _testDirectory = string.Empty;

	[SetUp]
	public void Setup()
	{
		_testDirectory = Path.Combine(Path.GetTempPath(), "RealmAudioSetTest_" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(_testDirectory);
	}

	[TearDown]
	public void TearDown()
	{
		try
		{
			if (Directory.Exists(_testDirectory)) Directory.Delete(_testDirectory, true);
		}
		catch
		{
		}
	}

	private static byte[] FakeOgg(string marker) => Encoding.UTF8.GetBytes("OggS" + marker);

	private string PathFor(string name) => Path.Combine(_testDirectory, name);

	private static AudioVoiceProfile MakeProfile() => new()
	{
		ProfileId = "profile-1",
		ModelId = "qwen3-tts",
		ModelKind = "Base",
		Instruction = "low gravelly orc commander",
		ReferenceEntry = "reference",
		ReferenceText = "Yes, commander?",
		Language = "English"
	};

	private string CreateVoiceSetFile()
	{
		string path = PathFor("voice.raud");
		AudioSetOperationResult created = AudioSetService.CreateVoiceSet(path, MakeProfile(), new AudioClipInput
		{
			Entry = "reference",
			DisplayName = "Reference",
			Transcript = "Yes, commander?",
			Source = "reference",
			AudioData = FakeOgg("ref")
		});
		Assert.That(created.Success, Is.True, created.Error);
		return path;
	}

	[Test]
	public void LegacyRaud_WithoutSetMetadata_LoadsAsSoundSetOrSingleClip()
	{
		byte[] legacySingle = RaudFile.Build("{}", new List<RaudEntry> { new("hello", FakeOgg("hello")) });
		AudioSetSnapshot snapshot = AudioSetService.LoadBytes(legacySingle);
		Assert.That(snapshot.Document.ArchiveKind, Is.EqualTo(AudioArchiveKind.SingleClip));
		Assert.That(snapshot.Document.Clips.Count, Is.EqualTo(1));
		Assert.That(snapshot.Document.Clips[0].Entry, Is.EqualTo("hello"));
		Assert.That(snapshot.Document.Clips[0].ClipId, Is.Not.Empty);
		Assert.That(snapshot.Document.VoiceProfile, Is.Null);

		byte[] legacyMulti = RaudFile.Build(null, new List<RaudEntry> { new("a", FakeOgg("a")), new("b", FakeOgg("b")) });
		AudioSetSnapshot multi = AudioSetService.LoadBytes(legacyMulti);
		Assert.That(multi.Document.ArchiveKind, Is.EqualTo(AudioArchiveKind.SoundSet));
		Assert.That(multi.Document.Clips.Count, Is.EqualTo(2));
		Assert.That(multi.Document.Clips[0].ClipId, Is.Not.EqualTo(multi.Document.Clips[1].ClipId));
		Assert.That(multi.Entries.Select(entry => entry.Name).ToArray(), Is.EqualTo(new[] { "a", "b" }));
	}

	[Test]
	public void VoiceSet_RoundTrip_AddsClips_PreservesProfile_AndStableIdsOnRename()
	{
		string path = CreateVoiceSetFile();
		AudioSetSnapshot snapshot = AudioSetService.LoadFile(path);
		Assert.That(snapshot, Is.Not.Null);
		Assert.That(snapshot!.Document.ArchiveKind, Is.EqualTo(AudioArchiveKind.VoiceSet));
		Assert.That(snapshot.Document.VoiceProfile, Is.Not.Null);
		Assert.That(snapshot.Document.VoiceProfile!.Instruction, Is.EqualTo("low gravelly orc commander"));

		AudioSetOperationResult added = AudioSetService.AddClips(path, snapshot.Revision, new[]
		{
			new AudioClipInput
			{
				ClipId = "clip-select",
				Entry = "select",
				DisplayName = "Select line",
				Transcript = "What do you need?",
				EventTags = new[] { "Select", "MoveOrder" },
				Source = "generated",
				AudioData = FakeOgg("select")
			}
		});
		Assert.That(added.Success, Is.True, added.Error);
		Assert.That(added.Snapshot!.Document.Clips.Count, Is.EqualTo(2));
		Assert.That(added.Snapshot.Document.VoiceProfile!.ProfileId, Is.EqualTo("profile-1"));
		Assert.That(added.Snapshot.Document.VoiceProfile.Instruction, Is.EqualTo("low gravelly orc commander"));

		AudioSetOperationResult renamed = AudioSetService.UpdateClip(path, added.Snapshot.Revision, new AudioClipUpdate
		{
			ClipId = "clip-select",
			DisplayName = "Renamed select line",
			EventTags = new[] { "Select" }
		});
		Assert.That(renamed.Success, Is.True, renamed.Error);
		AudioClipRecord clip = renamed.Snapshot!.Document.Clips.Single(c => c.Entry == "select");
		Assert.That(clip.ClipId, Is.EqualTo("clip-select"));
		Assert.That(clip.DisplayName, Is.EqualTo("Renamed select line"));
		Assert.That(clip.EventTags, Is.EqualTo(new[] { "Select" }));

		byte[] clipBytes = AudioSetService.GetClipBytes(renamed.Snapshot, "clip-select")!;
		Assert.That(Encoding.UTF8.GetString(clipBytes), Is.EqualTo("OggSselect"));
		Assert.That(AudioSetService.GetClipBytes(renamed.Snapshot, renamed.Snapshot.Document.VoiceProfile!.ReferenceClipId), Is.Not.Null);
	}

	[Test]
	public void AtomicConflict_LeavesOldArchiveIntact()
	{
		string path = CreateVoiceSetFile();
		AudioSetSnapshot first = AudioSetService.LoadFile(path)!;
		AudioSetOperationResult add = AudioSetService.AddClips(path, first.Revision, new[]
		{
			new AudioClipInput { ClipId = "c1", Entry = "one", EventTags = new[] { "Select" }, AudioData = FakeOgg("one") }
		});
		Assert.That(add.Success, Is.True, add.Error);
		byte[] bytesAfterAdd = File.ReadAllBytes(path);

		AudioSetOperationResult conflict = AudioSetService.AddClips(path, first.Revision, new[]
		{
			new AudioClipInput { ClipId = "c2", Entry = "two", EventTags = new[] { "Death" }, AudioData = FakeOgg("two") }
		});
		Assert.That(conflict.Success, Is.False);
		Assert.That(conflict.Conflict, Is.True);
		Assert.That(File.ReadAllBytes(path), Is.EqualTo(bytesAfterAdd));
		Assert.That(AudioSetService.LoadFile(path)!.Document.Clips.Count, Is.EqualTo(2));
	}

	[Test]
	public void RemoveReferenceClip_IsRejected_OtherClipsRemoved()
	{
		string path = CreateVoiceSetFile();
		AudioSetSnapshot snapshot = AudioSetService.LoadFile(path)!;
		string referenceId = snapshot.Document.VoiceProfile!.ReferenceClipId;
		AudioSetOperationResult removeReference = AudioSetService.RemoveClips(path, snapshot.Revision, new[] { referenceId });
		Assert.That(removeReference.Success, Is.False);

		AudioSetOperationResult add = AudioSetService.AddClips(path, snapshot.Revision, new[]
		{
			new AudioClipInput { ClipId = "temp", Entry = "temp", AudioData = FakeOgg("temp") }
		});
		Assert.That(add.Success, Is.True, add.Error);
		AudioSetOperationResult removeClip = AudioSetService.RemoveClips(path, add.Snapshot!.Revision, new[] { "temp" });
		Assert.That(removeClip.Success, Is.True, removeClip.Error);
		Assert.That(removeClip.Snapshot!.Document.Clips.Any(c => c.ClipId == "temp"), Is.False);
		Assert.That(removeClip.Snapshot.Document.Clips.Any(c => c.ClipId == referenceId), Is.True);
	}

	[Test]
	public void ExportClipAsRaud_KeepsMetadataAndVoiceProfile()
	{
		string path = CreateVoiceSetFile();
		AudioSetSnapshot snapshot = AudioSetService.LoadFile(path)!;
		AudioSetOperationResult add = AudioSetService.AddClips(path, snapshot.Revision, new[]
		{
			new AudioClipInput { ClipId = "export-me", Entry = "battle_cry", DisplayName = "Battle Cry", Transcript = "For the horde!", EventTags = new[] { "AttackOrder" }, Source = "generated", AudioData = FakeOgg("cry") }
		});
		Assert.That(add.Success, Is.True, add.Error);
		string exportPath = PathFor("exported.raud");
		AudioSetOperationResult exported = AudioSetService.ExportClipAsRaud(path, "export-me", exportPath);
		Assert.That(exported.Success, Is.True, exported.Error);
		AudioSetSnapshot exportSnapshot = AudioSetService.LoadFile(exportPath)!;
		Assert.That(exportSnapshot.Document.Clips.Count, Is.EqualTo(1));
		Assert.That(exportSnapshot.Document.Clips[0].ClipId, Is.EqualTo("export-me"));
		Assert.That(exportSnapshot.Document.Clips[0].EventTags, Is.EqualTo(new[] { "AttackOrder" }));
		Assert.That(exportSnapshot.Document.Clips[0].DisplayName, Is.EqualTo("Battle Cry"));
		Assert.That(exportSnapshot.Document.VoiceProfile, Is.Not.Null);
		Assert.That(exportSnapshot.Document.VoiceProfile!.ProfileId, Is.EqualTo("profile-1"));
		Assert.That(Encoding.UTF8.GetString(AudioSetService.GetClipBytes(exportSnapshot, "export-me")!), Is.EqualTo("OggScry"));
	}

	[Test]
	public void SoundSet_IsOptional_AndSingleClipStaysSingleClip()
	{
		string singlePath = PathFor("single.raud");
		AudioSetOperationResult single = AudioSetService.CreateSoundSet(singlePath, new[]
		{
			new AudioClipInput { Entry = "hit", AudioData = FakeOgg("hit") }
		});
		Assert.That(single.Success, Is.True, single.Error);
		Assert.That(AudioSetService.LoadFile(singlePath)!.Document.ArchiveKind, Is.EqualTo(AudioArchiveKind.SingleClip));

		string setPath = PathFor("sounds.raud");
		AudioSetOperationResult set = AudioSetService.CreateSoundSet(setPath, new[]
		{
			new AudioClipInput { Entry = "hit1", EventTags = new[] { "AttackImpact" }, AudioData = FakeOgg("hit1") },
			new AudioClipInput { Entry = "hit2", AudioData = FakeOgg("hit2") }
		});
		Assert.That(set.Success, Is.True, set.Error);
		AudioSetSnapshot snapshot = AudioSetService.LoadFile(setPath)!;
		Assert.That(snapshot.Document.ArchiveKind, Is.EqualTo(AudioArchiveKind.SoundSet));
		Assert.That(snapshot.Document.VoiceProfile, Is.Null);
		Assert.That(snapshot.Document.Clips[1].EventTags, Is.Empty);
	}

	[Test]
	public void PoolBuilder_MergesMultipleVoiceSets_FiltersByEvent_AndDeduplicates()
	{
		var documents = new Dictionary<string, AudioSetDocument>
		{
			["Assets/audio/sfx/a.raud"] = new AudioSetDocument
			{
				ArchiveKind = AudioArchiveKind.VoiceSet,
				VoiceProfile = MakeProfile(),
				Clips = new List<AudioClipRecord>
				{
					new() { ClipId = "a1", Entry = "select_a1", EventTags = new[] { "Select" } },
					new() { ClipId = "a2", Entry = "death_a2", EventTags = new[] { "Death" } },
					new() { ClipId = "a3", Entry = "shared", EventTags = new[] { "Select" } }
				}
			},
			["Assets/audio/sfx/b.raud"] = new AudioSetDocument
			{
				ArchiveKind = AudioArchiveKind.VoiceSet,
				VoiceProfile = MakeProfile(),
				Clips = new List<AudioClipRecord>
				{
					new() { ClipId = "b1", Entry = "select_b1", EventTags = new[] { "select", "MoveOrder" } },
					new() { ClipId = "b2", Entry = "shared", EventTags = new[] { "Select" } }
				}
			}
		};
		var sounds = new UnitSoundsMetadata
		{
			VoiceSets = new[] { "Assets/audio/sfx/a.raud", "Assets/audio/sfx/b.raud", "Assets/audio/sfx/a.raud" },
			OnDeath = new[] { "legacy_death" },
			VoiceAsset = "Assets/audio/sfx/legacy.raud"
		};

		List<UnitVoiceClip> selectClips = UnitVoicePoolBuilder.Build(sounds, UnitSoundEvent.Select, path => documents.TryGetValue(path, out var doc) ? doc : null);
		Assert.That(selectClips.Select(c => c.Key).ToArray(), Is.EqualTo(new[]
		{
			"Assets/audio/sfx/a.raud#select_a1",
			"Assets/audio/sfx/a.raud#shared",
			"Assets/audio/sfx/b.raud#select_b1",
			"Assets/audio/sfx/b.raud#shared"
		}));

		List<UnitVoiceClip> deathClips = UnitVoicePoolBuilder.Build(sounds, UnitSoundEvent.Death, path => documents.TryGetValue(path, out var doc) ? doc : null);
		Assert.That(deathClips.Select(c => c.Key).ToArray(), Is.EqualTo(new[]
		{
			"Assets/audio/sfx/a.raud#death_a2",
			"Assets/audio/sfx/legacy.raud#legacy_death"
		}));

		List<UnitVoiceClip> attackOrderClips = UnitVoicePoolBuilder.Build(sounds, UnitSoundEvent.AttackOrder, _ => null);
		Assert.That(attackOrderClips, Is.Empty);
		Assert.That(UnitSoundEvents.All, Does.Contain(UnitSoundEvent.AttackOrder));
		Assert.That(UnitSoundEvents.All, Does.Contain(UnitSoundEvent.AttackImpact));
	}

	[Test]
	public void Selection_NoRepeatUntilPoolExhausted()
	{
		var service = new UnitVoiceSelectionService(new UnitVoiceSelectionTuning
		{
			SelectCooldownSeconds = 0.01f,
			PerUnitVoiceGapSeconds = 0.0f,
			DefaultClipDurationSeconds = 0.5f,
			MaxSimultaneousVoices = 16,
			MaxSimultaneousLowPriorityVoices = 16
		}, randomSeed: 7);
		var pool = new List<UnitVoiceClip>
		{
			new() { SetPath = "set.raud", Entry = "a" },
			new() { SetPath = "set.raud", Entry = "b" },
			new() { SetPath = "set.raud", Entry = "c" }
		};
		var picked = new List<string>();
		double now = 1.0;
		for (int index = 0; index < 3; index++)
		{
			VoiceSelectionDecision decision = service.SelectAutomatic(new UnitVoiceSelectionRequest { UnitKey = "unit#1", Event = UnitSoundEvent.Select, Pool = pool, NowSeconds = now });
			Assert.That(decision.Selected, Is.True, decision.Reason);
			picked.Add(decision.Clip!.Entry);
			service.FinishVoice(decision.VoiceHandle);
			now += 1.0;
		}
		Assert.That(picked.Distinct().Count(), Is.EqualTo(3), "Each clip must play once before any repeats.");

		VoiceSelectionDecision fourth = service.SelectAutomatic(new UnitVoiceSelectionRequest { UnitKey = "unit#1", Event = UnitSoundEvent.Select, Pool = pool, NowSeconds = now });
		Assert.That(fourth.Selected, Is.True);
		Assert.That(fourth.Clip!.Entry, Is.Not.EqualTo(picked[2]), "A new bag must not immediately repeat the last clip.");
	}

	[Test]
	public void Selection_RateLimits_Gap_And_PreviewDoesNotAffectState()
	{
		var service = new UnitVoiceSelectionService(new UnitVoiceSelectionTuning
		{
			SelectCooldownSeconds = 2.0f,
			PerUnitVoiceGapSeconds = 1.0f,
			DefaultClipDurationSeconds = 1.0f
		}, randomSeed: 1);
		var pool = new List<UnitVoiceClip> { new() { SetPath = "set.raud", Entry = "a" }, new() { SetPath = "set.raud", Entry = "b" } };

		VoiceSelectionDecision preview = service.SelectPreview("unit#1", UnitSoundEvent.Select, pool);
		Assert.That(preview.Selected, Is.True);
		VoiceSelectionDecision first = service.SelectAutomatic(new UnitVoiceSelectionRequest { UnitKey = "unit#1", Event = UnitSoundEvent.Select, Pool = pool, NowSeconds = 10.0 });
		Assert.That(first.Selected, Is.True, "Preview must not consume automatic state.");
		service.FinishVoice(first.VoiceHandle);

		VoiceSelectionDecision tooSoon = service.SelectAutomatic(new UnitVoiceSelectionRequest { UnitKey = "unit#1", Event = UnitSoundEvent.Select, Pool = pool, NowSeconds = 11.0 });
		Assert.That(tooSoon.Selected, Is.False);
		Assert.That(tooSoon.Failure, Is.EqualTo(VoiceSelectionFailure.RateLimited));

		VoiceSelectionDecision tooSoonAgain = service.SelectAutomatic(new UnitVoiceSelectionRequest { UnitKey = "unit#1", Event = UnitSoundEvent.MoveOrder, Pool = pool, NowSeconds = 10.5 });
		Assert.That(tooSoonAgain.Selected, Is.False);
		Assert.That(tooSoonAgain.Failure, Is.EqualTo(VoiceSelectionFailure.UnitGap));

		VoiceSelectionDecision allowed = service.SelectAutomatic(new UnitVoiceSelectionRequest { UnitKey = "unit#1", Event = UnitSoundEvent.Select, Pool = pool, NowSeconds = 12.5 });
		Assert.That(allowed.Selected, Is.True);

		int acceptedAcks = 0;
		for (int unit = 0; unit < 5; unit++)
		{
			VoiceSelectionDecision ack = service.SelectAutomatic(new UnitVoiceSelectionRequest
			{
				UnitKey = "unit#" + (unit + 10),
				Event = UnitSoundEvent.Select,
				Pool = pool,
				NowSeconds = 20.0,
				IsAcknowledgement = true
			});
			if (ack.Selected) acceptedAcks++;
		}
		Assert.That(acceptedAcks, Is.EqualTo(1), "A multi-unit selection must not acknowledge from every unit.");
	}

	[Test]
	public void Selection_Priority_ImportantDeathOverridesSpam_AndEvictsLowPriorityVoice()
	{
		var service = new UnitVoiceSelectionService(new UnitVoiceSelectionTuning
		{
			SelectCooldownSeconds = 0.0f,
			MoveOrderCooldownSeconds = 0.0f,
			PerUnitVoiceGapSeconds = 0.0f,
			DefaultClipDurationSeconds = 5.0f,
			MaxSimultaneousVoices = 1,
			MaxSimultaneousLowPriorityVoices = 1
		}, randomSeed: 3);
		var pool = new List<UnitVoiceClip> { new() { SetPath = "set.raud", Entry = "a" } };

		VoiceSelectionDecision order = service.SelectAutomatic(new UnitVoiceSelectionRequest { UnitKey = "unit#1", Event = UnitSoundEvent.MoveOrder, Pool = pool, NowSeconds = 1.0 });
		Assert.That(order.Selected, Is.True);
		VoiceSelectionDecision blockedSelect = service.SelectAutomatic(new UnitVoiceSelectionRequest { UnitKey = "unit#2", Event = UnitSoundEvent.Select, Pool = pool, NowSeconds = 1.1 });
		Assert.That(blockedSelect.Selected, Is.False);
		Assert.That(blockedSelect.Failure, Is.EqualTo(VoiceSelectionFailure.VoiceLimit));

		VoiceSelectionDecision death = service.SelectAutomatic(new UnitVoiceSelectionRequest { UnitKey = "unit#1", Event = UnitSoundEvent.Death, Pool = pool, NowSeconds = 1.2 });
		Assert.That(death.Selected, Is.True, death.Reason);
		Assert.That(death.Clip, Is.Not.Null);

		VoiceSelectionDecision explicitClip = service.SelectExplicit("unit#3", UnitSoundEvent.Select, pool[0], 1.3, bypassAutomaticPolicy: true);
		Assert.That(explicitClip.Selected, Is.True);
		Assert.That(explicitClip.VoiceHandle, Is.GreaterThan(0));
	}

	[Test]
	public void Presentation_VoicePlaybackKinds_AreClientLocalNonState()
	{
		Assert.That(PresentationBatch.IsState(PresentationKind.UnitVoiceEvent), Is.False);
		Assert.That(PresentationBatch.IsState(PresentationKind.UnitVoiceClip), Is.False);
		Assert.That(Enum.GetNames<PresentationKind>(), Does.Contain(nameof(PresentationKind.UnitVoiceEvent)));
		Assert.That(Enum.GetNames<PresentationKind>(), Does.Contain(nameof(PresentationKind.UnitVoiceClip)));
	}

	[Test]
	public void Metadata_VoiceSetsArray_JsonRoundTrip_AndLegacyFieldsKept()
	{
		var sounds = new UnitSoundsMetadata
		{
			VoiceSets = new[] { "Assets/audio/sfx/orc.raud", "Assets/audio/sfx/commander.raud" },
			VoiceAsset = "Assets/audio/sfx/legacy.raud",
			OnSelect = new[] { "select_1" },
			OnDeath = new[] { "death_1" }
		};
		string json = JsonSerializer.Serialize(sounds);
		UnitSoundsMetadata? parsed = JsonSerializer.Deserialize<UnitSoundsMetadata>(json);
		Assert.That(parsed, Is.Not.Null);
		Assert.That(parsed!.VoiceSets, Is.EqualTo(sounds.VoiceSets));
		Assert.That(parsed.VoiceAsset, Is.EqualTo(sounds.VoiceAsset));
		Assert.That(parsed.OnSelect, Is.EqualTo(sounds.OnSelect));
		Assert.That(parsed.OnDeath, Is.EqualTo(sounds.OnDeath));
		Assert.That(UnitSoundEvents.IsImportant(UnitSoundEvent.Death), Is.True);
		Assert.That(UnitSoundEvents.IsImportant(UnitSoundEvent.MoveOrder), Is.False);
		Assert.That(UnitSoundEvents.IsImportant(UnitSoundEvent.AttackImpact), Is.False);
	}
}
