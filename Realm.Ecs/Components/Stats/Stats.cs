using System.Collections.Generic;
using System.Runtime.InteropServices;
using Realm.Ecs.Common;

namespace Realm.Ecs.Components.Stats;

/// <summary>
/// Holds the stats that shape an entity together with the value it has for each of them.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct Stats
{
	/// <summary>How many stats the entity holds a value for.</summary>
	public int Count;

	/// <summary>The inline slots that hold one stat identifier and its value each.</summary>
	public StatSlotArray Slots;

	/// <summary>Builds the component from a set of authored values, ignoring the stats an entity does not state.</summary>
	/// <param name="values">The values to copy, or null for an entity with no stats.</param>
	public Stats(IReadOnlyDictionary<StatId, float>? values)
	{
		this = default;
		if (values == null) return;

		foreach (var pair in values)
		{
			Set(pair.Key, pair.Value);
		}
	}

	/// <summary>Reads one stat, and reports false when the entity does not state it.</summary>
	/// <param name="statId">The stat to read.</param>
	/// <param name="value">Receives the value, or zero when the entity does not state the stat.</param>
	/// <returns>Whether the entity states the stat.</returns>
	public bool TryGetValue(StatId statId, out float value)
	{
		int index = IndexOf(statId);
		if (index < 0)
		{
			value = 0f;
			return false;
		}

		value = Slots[index].Value;
		return true;
	}

	/// <summary>Reads one stat, and answers zero for a stat the entity does not state.</summary>
	/// <param name="statId">The stat to read.</param>
	/// <returns>The value the entity holds, or zero.</returns>
	public float Get(StatId statId)
	{
		return TryGetValue(statId, out float value) ? value : 0f;
	}

	/// <summary>
	///     Writes one stat, adding a slot for it the first time. The write is dropped when the stat has no identifier or the
	///     slots are full, so a component never grows past its fixed size.
	/// </summary>
	/// <param name="statId">The stat to write.</param>
	/// <param name="value">The value to store.</param>
	public void Set(StatId statId, float value)
	{
		if (statId.StringId == 0) return;

		int index = IndexOf(statId);
		if (index < 0)
		{
			if (Count >= StatSlotArray.Capacity) return;

			index = Count;
			Count++;
			Slots[index].StatStringId = statId.StringId;
		}

		Slots[index].Value = value;
	}

	/// <summary>Drops every stat the entity states, which a full re-stat writes over.</summary>
	public void Clear()
	{
		Count = 0;
		Slots = default;
	}

	private int IndexOf(StatId statId)
	{
		if (statId.StringId == 0) return -1;

		for (int index = 0; index < Count; index++)
		{
			if (Slots[index].StatStringId == statId.StringId) return index;
		}

		return -1;
	}
}
