using System;
using System.Collections.Generic;
using MemoryPack;

namespace Realm.Ecs.Replication;

/// <summary>
///     One change to a unit's ability state: which unit it belongs to, how the ability is addressed, and the flag byte that
///     says what changed. A slot index of -1 means the change names the ability instead of pointing at a slot.
/// </summary>
[MemoryPackable]
public partial struct AbilityStateDelta
{
	/// <summary>The unit the change is about, named by the identifier the authority gave it.</summary>
	public int ServerEntityId;

	/// <summary>The slot in the unit's own ability list, or -1 when the ability is named instead.</summary>
	public short AbilityIndex;

	/// <summary>The ability flag byte the change writes: the combination of states the authority now holds for it.</summary>
	public byte Flags;

	/// <summary>
	///     The ability a change is about, for the ones a unit does not list among its own abilities. A map hides a build
	///     option its builder offers without that option being an ability the builder can cast, so the change names it
	///     rather than pointing at a slot that does not exist.
	/// </summary>
	public string AbilityId;
}

/// <summary>
///     The set of replicated components one unit currently holds, as a bitmask over the unit slot table, so a peer can tell
///     a component it holds from one the authority has removed.
/// </summary>
[MemoryPackable]
public partial struct UnitComponentPresence
{
	/// <summary>The unit the presence belongs to, named by the identifier the authority gave it.</summary>
	public int ServerEntityId;

	/// <summary>The bit of a slot is set when the unit holds that replicated component, and clear when it does not.</summary>
	public ulong Mask;
}

/// <summary>
///     One replicated catalog row: the channel it belongs to, its key within that channel, and its value - text in
///     <see cref="Value" /> and, for rows that carry a number, the same value parsed in <see cref="Number" />.
/// </summary>
[MemoryPackable]
public partial struct CatalogEntry
{
	/// <summary>The group the row belongs to, such as the kind of catalog it came from.</summary>
	public string Channel;

	/// <summary>The name the row is looked up by inside its channel.</summary>
	public string Key;

	/// <summary>The value the row holds, kept as the text the author wrote.</summary>
	public string Value;

	/// <summary>The same value read as a number, for rows that carry one; zero otherwise.</summary>
	public float Number;
}

/// <summary>
///     A world-space text label: what it reads, where it sits, its colour and font size, and whether it is drawn.
/// </summary>
public struct StaticTextState
{
	/// <summary>The characters the label displays.</summary>
	public string Text;

	/// <summary>Where the label sits in world space.</summary>
	public System.Numerics.Vector3 Position;

	/// <summary>The colour the label is drawn in.</summary>
	public System.Numerics.Vector3 Color;

	/// <summary>The height of the drawn text, in world units.</summary>
	public float FontSize;

	/// <summary>Whether the label is drawn at all, kept apart from its text so a hidden label keeps what it reads.</summary>
	public bool Visible;
}

/// <summary>
///     One change to a world-space text label, addressed by handle: its text, placement, colour and font size, plus the
///     flags that say whether it became visible and whether it was destroyed.
/// </summary>
[MemoryPackable]
public partial struct StaticTextDelta
{
	/// <summary>The label the change is about, named by the handle the authority gave it.</summary>
	public int Handle;

	/// <summary>The characters the label now reads.</summary>
	public string Text;

	/// <summary>The world X of the label.</summary>
	public float PositionX;

	/// <summary>The world Y of the label.</summary>
	public float PositionY;

	/// <summary>The world Z of the label.</summary>
	public float PositionZ;

	/// <summary>The red channel of the label's colour.</summary>
	public float ColorX;

	/// <summary>The green channel of the label's colour.</summary>
	public float ColorY;

	/// <summary>The blue channel of the label's colour.</summary>
	public float ColorZ;

	/// <summary>The height of the drawn text, in world units.</summary>
	public float FontSize;

	/// <summary>Non-zero when the label is drawn, zero when it is hidden.</summary>
	public byte Visible;

	/// <summary>Non-zero when the label was destroyed, which tells the receiver to drop the handle instead of writing it.</summary>
	public byte Destroyed;
}

/// <summary>
///     The replicated state a process holds after applying every delta it received, keyed so a delta can overwrite the
///     entry it changes. It is what a peer renders and what a baseline is taken from, so it keeps the last written state
///     per component, ability, text label and cold payload handle rather than a list of changes.
/// </summary>
public class ReplicatedStateMirror
{
	/// <summary>
	///     The last bytes received for each replicated component, under the scope it was written in, the key it belongs to
	///     and the component type. A delta with empty bytes removed the component, so a missing entry means absent.
	/// </summary>
	public Dictionary<(byte Scope, int Key, int TypeId), byte[]> Components { get; } = new();

	/// <summary>The ability flags of each unit entry, addressed by the slot the unit numbers the ability with.</summary>
	public Dictionary<(int ServerEntityId, short AbilityIndex), byte> Abilities { get; } = new();

	/// <summary>
	///     The ability flags of each unit entry, addressed by the ability's own name. A change that names its ability lands
	///     here, so an ability the unit does not list among its slots still has a state the receiver can read.
	/// </summary>
	public Dictionary<(int ServerEntityId, string AbilityId), byte> AbilitiesById { get; } = new();

	/// <summary>The world-space text labels the receiver holds, under the handle the authority gave each one.</summary>
	public Dictionary<int, StaticTextDelta> Texts { get; } = new();

	/// <summary>
	///     The content identifier of each cold payload the receiver holds, under the scope, key, kind and role that name
	///     the payload's slot. The payload bytes themselves live in the world's payload store, not in this mirror.
	/// </summary>
	public Dictionary<(byte Scope, int Key, byte Kind, byte Role), int> ColdPayloads { get; } = new();

	/// <summary>Empties the mirror, which is what a fresh baseline starts from.</summary>
	public void Clear()
	{
		Components.Clear();
		Abilities.Clear();
		AbilitiesById.Clear();
		Texts.Clear();
		ColdPayloads.Clear();
	}

	/// <summary>
	///     Records one component delta. An empty payload is a removal, so the entry is dropped instead of stored: the mirror
	///     describes what is present now, and a zero-length component would read as one the unit still holds.
	/// </summary>
	public void RecordComponent(ComponentDelta delta)
	{
		var key = (delta.Scope, delta.Key, delta.ComponentTypeId);
		if (delta.Bytes == null || delta.Bytes.Length == 0)
		{
			Components.Remove(key);
			return;
		}

		Components[key] = delta.Bytes;
	}

	/// <summary>
	///     Records the flag byte of one ability state, under the ability's name when the change names it and under its slot
	///     otherwise, so a receiver that reads either address sees the same statement.
	/// </summary>
	public void RecordAbility(AbilityStateDelta delta)
	{
		if (!string.IsNullOrEmpty(delta.AbilityId))
		{
			AbilitiesById[(delta.ServerEntityId, AbilityCore(delta.AbilityId!))] = delta.Flags;
			return;
		}

		Abilities[(delta.ServerEntityId, delta.AbilityIndex)] = delta.Flags;
	}

	/// <summary>
	///     Records a statement about an ability whose identity the receiver worked out, whatever the statement addressed it
	///     by: a slot names an ability only against the list it was numbered in, and the name is the ability. Both are kept
	///     in one entry per ability, because two entries are two states for one thing - and a screen that replays its own
	///     record of the states, which it does whenever a unit it holds is built after the statements arrived, applies both,
	///     so the ability shows whichever of them was written last rather than what was sent last. That is how a control
	///     the map showed again stayed hidden: the change that showed it arrived by slot, its name was still recorded with
	///     the flags of the state before it, and the replay put the older one back.
	/// </summary>
	public void RecordResolvedAbilityState(int serverEntityId, short abilityIndex, string abilityId, byte flags)
	{
		if (string.IsNullOrEmpty(abilityId))
		{
			Abilities[(serverEntityId, abilityIndex)] = flags;
			return;
		}

		AbilitiesById[(serverEntityId, AbilityCore(abilityId))] = flags;
		if (abilityIndex >= 0) Abilities.Remove((serverEntityId, abilityIndex));
	}

	/// <summary>
	///     The ability a spelling names, without the kind prefix its owner wrote it with. A map, a template and a screen can
	///     all spell one ability differently - 'ability/ember', 'ember', 'unit/ember' - and a state recorded under one
	///     spelling is not a different ability from the same state recorded under another.
	/// </summary>
	private static readonly string[] AbilityKindPrefixes = ["ability/", "unit/", "building/"];

	/// <summary>
	///     The ability a spelling names, without the kind prefix its owner wrote it with, so every spelling of one ability
	///     is the same key in <see cref="AbilitiesById" />.
	/// </summary>
	/// <param name="abilityId">The ability as a map, a template or a screen spelled it.</param>
	/// <returns>The ability name with any kind prefix and surrounding space removed.</returns>
	public static string AbilityCore(string abilityId)
	{
		ReadOnlySpan<char> span = abilityId.AsSpan().Trim();
		foreach (string prefix in AbilityKindPrefixes)
		{
			if (span.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return span[prefix.Length..].ToString();
		}

		return span.ToString();
	}

	/// <summary>
	///     Drops every ability state a unit holds, by slot and by name. Called when the unit goes away, so its entries do
	///     not outlive it and a later unit reusing the identifier does not start with states nobody sent.
	/// </summary>
	/// <param name="serverEntityId">The unit whose entries are dropped.</param>
	public void RemoveAbilitiesForEntity(int serverEntityId)
	{
		_removedAbilityKeys.Clear();
		foreach (var kvp in Abilities)
		{
			if (kvp.Key.ServerEntityId == serverEntityId) _removedAbilityKeys.Add(kvp.Key);
		}

		for (int index = 0; index < _removedAbilityKeys.Count; index++)
		{
			Abilities.Remove(_removedAbilityKeys[index]);
		}

		_removedAbilityIdKeys.Clear();
		foreach (var kvp in AbilitiesById)
		{
			if (kvp.Key.ServerEntityId == serverEntityId) _removedAbilityIdKeys.Add(kvp.Key);
		}

		for (int index = 0; index < _removedAbilityIdKeys.Count; index++)
		{
			AbilitiesById.Remove(_removedAbilityIdKeys[index]);
		}
	}

	private readonly List<(int ServerEntityId, short AbilityIndex)> _removedAbilityKeys = new();
	private readonly List<(int ServerEntityId, string AbilityId)> _removedAbilityIdKeys = new();

	/// <summary>
	///     Records the latest state of one text label, replacing whatever the mirror held under that handle.
	/// </summary>
	/// <param name="delta">The label as the authority last wrote it.</param>
	public void RecordText(StaticTextDelta delta)
	{
		Texts[delta.Handle] = delta;
	}

	/// <summary>
	///     Records the content identifier of one cold payload. A destroyed payload removes the entry, because the slot no
	///     longer holds content the store can resolve.
	/// </summary>
	/// <param name="delta">The payload change the authority sent.</param>
	public void RecordColdPayload(ColdPayloadDelta delta)
	{
		var key = (delta.Scope, delta.Key, delta.Kind, delta.Role);
		if (delta.Destroyed != 0)
		{
			ColdPayloads.Remove(key);
			return;
		}

		ColdPayloads[key] = delta.ContentId;
	}

	/// <summary>
	///     Hashes the player-scoped part of the mirror, which is the part both sides must agree on, so a divergence can be
	///     reported instead of being drawn as a desync.
	/// </summary>
	/// <returns>The fingerprint of the player components the mirror holds.</returns>
	public uint ComputeFingerprint()
	{
		var records = new List<(int Key, int ComponentTypeId, byte[] Bytes)>(Components.Count);
		foreach (var kvp in Components)
		{
			if (kvp.Key.Scope != (byte)ReplicatedScope.Player) continue;
			records.Add((kvp.Key.Key, kvp.Key.TypeId, kvp.Value));
		}
		return ComputeFingerprint(records);
	}

	/// <summary>
	///     Hashes one set of component records together with the abilities, text labels and payload handles the mirror
	///     holds. The records and every other part are sorted first, so the same state hashes the same whatever order the
	///     deltas arrived in.
	/// </summary>
	/// <param name="records">The component records to hash, sorted in place.</param>
	/// <returns>The fingerprint of that state.</returns>
	public uint ComputeFingerprint(List<(int Key, int ComponentTypeId, byte[] Bytes)> records)
	{
		records.Sort(static (left, right) =>
		{
			int byKey = left.Key.CompareTo(right.Key);
			return byKey != 0 ? byKey : left.ComponentTypeId.CompareTo(right.ComponentTypeId);
		});

		uint hash = ReplicatedStateFingerprint.Seed;
		for (int i = 0; i < records.Count; i++)
		{
			var record = records[i];
			hash = ReplicatedStateFingerprint.Combine(hash, 1);
			hash = ReplicatedStateFingerprint.Combine(hash, record.Key);
			hash = ReplicatedStateFingerprint.Combine(hash, record.ComponentTypeId);
			hash = ReplicatedStateFingerprint.Combine(hash, record.Bytes);
		}

		var abilityRecords = new List<((int ServerEntityId, short AbilityIndex) Key, byte Flags)>(Abilities.Count);
		foreach (var kvp in Abilities)
		{
			abilityRecords.Add((kvp.Key, kvp.Value));
		}
		abilityRecords.Sort(static (left, right) =>
		{
			int byEntity = left.Key.ServerEntityId.CompareTo(right.Key.ServerEntityId);
			return byEntity != 0 ? byEntity : left.Key.AbilityIndex.CompareTo(right.Key.AbilityIndex);
		});
		for (int i = 0; i < abilityRecords.Count; i++)
		{
			var record = abilityRecords[i];
			hash = ReplicatedStateFingerprint.Combine(hash, 3);
			hash = ReplicatedStateFingerprint.Combine(hash, record.Key.ServerEntityId);
			hash = ReplicatedStateFingerprint.Combine(hash, record.Key.AbilityIndex);
			hash = ReplicatedStateFingerprint.Combine(hash, record.Flags);
		}

		var textHandles = new List<int>(Texts.Keys);
		textHandles.Sort();
		for (int i = 0; i < textHandles.Count; i++)
		{
			var text = Texts[textHandles[i]];
			hash = ReplicatedStateFingerprint.Combine(hash, 4);
			hash = ReplicatedStateFingerprint.Combine(hash, text.Handle);
			hash = ReplicatedStateFingerprint.Combine(hash, text.Text);
			hash = ReplicatedStateFingerprint.Combine(hash, BitConverter.SingleToInt32Bits(text.PositionX));
			hash = ReplicatedStateFingerprint.Combine(hash, BitConverter.SingleToInt32Bits(text.PositionY));
			hash = ReplicatedStateFingerprint.Combine(hash, BitConverter.SingleToInt32Bits(text.PositionZ));
			hash = ReplicatedStateFingerprint.Combine(hash, text.Visible);
		}

		var coldKeys = new List<(byte Scope, int Key, byte Kind, byte Role)>(ColdPayloads.Keys);
		coldKeys.Sort(static (left, right) =>
		{
			int byScope = left.Scope.CompareTo(right.Scope);
			if (byScope != 0) return byScope;
			int byKey = left.Key.CompareTo(right.Key);
			if (byKey != 0) return byKey;
			int byKind = left.Kind.CompareTo(right.Kind);
			return byKind != 0 ? byKind : left.Role.CompareTo(right.Role);
		});
		for (int i = 0; i < coldKeys.Count; i++)
		{
			var key = coldKeys[i];
			hash = ReplicatedStateFingerprint.CombineColdPayload(hash, key.Scope, key.Key, key.Kind, key.Role, ColdPayloads[key]);
		}

		return hash;
	}
}
