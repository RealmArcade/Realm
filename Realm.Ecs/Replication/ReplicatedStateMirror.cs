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
	public int ServerEntityId;

	/// <summary>The slot in the unit's own ability list, or -1 when the ability is named instead.</summary>
	public short AbilityIndex;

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
	public int ServerEntityId;
	public ulong Mask;
}

/// <summary>
///     One replicated catalog row: the channel it belongs to, its key within that channel, and its value - text in
///     <see cref="Value" /> and, for rows that carry a number, the same value parsed in <see cref="Number" />.
/// </summary>
[MemoryPackable]
public partial struct CatalogEntry
{
	public string Channel;
	public string Key;
	public string Value;
	public float Number;
}

/// <summary>
///     A world-space text label: what it reads, where it sits, its colour and font size, and whether it is drawn.
/// </summary>
public struct StaticTextState
{
	public string Text;
	public System.Numerics.Vector3 Position;
	public System.Numerics.Vector3 Color;
	public float FontSize;
	public bool Visible;
}

/// <summary>
///     One change to a world-space text label, addressed by handle: its text, placement, colour and font size, plus the
///     flags that say whether it became visible and whether it was destroyed.
/// </summary>
[MemoryPackable]
public partial struct StaticTextDelta
{
	public int Handle;
	public string Text;
	public float PositionX;
	public float PositionY;
	public float PositionZ;
	public float ColorX;
	public float ColorY;
	public float ColorZ;
	public float FontSize;
	public byte Visible;
	public byte Destroyed;
}

public class ReplicatedStateMirror
{
	public Dictionary<(byte Scope, int Key, int TypeId), byte[]> Components { get; } = new();
	public Dictionary<(int ServerEntityId, short AbilityIndex), byte> Abilities { get; } = new();
	public Dictionary<(int ServerEntityId, string AbilityId), byte> AbilitiesById { get; } = new();
	public Dictionary<int, StaticTextDelta> Texts { get; } = new();
	public Dictionary<(byte Scope, int Key, byte Kind, byte Role), int> ColdPayloads { get; } = new();

	public void Clear()
	{
		Components.Clear();
		Abilities.Clear();
		AbilitiesById.Clear();
		Texts.Clear();
		ColdPayloads.Clear();
	}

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

	public static string AbilityCore(string abilityId)
	{
		ReadOnlySpan<char> span = abilityId.AsSpan().Trim();
		foreach (string prefix in AbilityKindPrefixes)
		{
			if (span.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return span[prefix.Length..].ToString();
		}

		return span.ToString();
	}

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

	public void RecordText(StaticTextDelta delta)
	{
		Texts[delta.Handle] = delta;
	}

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
