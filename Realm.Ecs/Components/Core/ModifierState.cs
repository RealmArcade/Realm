using System.Collections.Generic;
using System.Runtime.InteropServices;
using Realm.Ecs.Components.Stats;

namespace Realm.Ecs.Components.Core;

/// <summary>
/// Holds the stat modifiers currently shaping an entity, each with its own value, duration and source.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct ModifierState
{
	/// <summary>How many modifiers the slots hold.</summary>
	public int Count;
	/// <summary>The modifiers, stored inline so the component stays blittable.</summary>
	public ModifierSlotArray Slots;

	/// <summary>Builds the component from the modifiers a definition starts with.</summary>
	/// <param name="modifiers">The starting modifiers, or null to start empty.</param>
	public ModifierState(IReadOnlyList<StatModifier>? modifiers)
	{
		this = default;
		if (modifiers == null) return;

		for (int index = 0; index < modifiers.Count; index++)
		{
			Add(modifiers[index]);
		}
	}

	/// <summary>Reads the modifier at a slot index, or the default modifier when the index is out of range.</summary>
	/// <param name="index">The slot to read.</param>
	/// <returns>The modifier in that slot.</returns>
	public StatModifier Get(int index)
	{
		return index < 0 || index >= Count ? default : Slots[index];
	}

	/// <summary>Replaces the modifier in one slot, which a map does when it re-applies an aura.</summary>
	/// <param name="index">The slot to write.</param>
	/// <param name="modifier">The modifier that replaces what the slot held.</param>
	public void Set(int index, in StatModifier modifier)
	{
		if (index < 0 || index >= Count) return;

		Slots[index] = modifier;
	}

	/// <summary>Adds a modifier, overwriting the one that expires soonest once every slot is taken.</summary>
	/// <param name="modifier">The modifier to add.</param>
	public void Add(in StatModifier modifier)
	{
		int slotIndex = Count;
		if (slotIndex >= ModifierSlotArray.Capacity)
		{
			slotIndex = IndexOfSoonestExpiring();
		}
		else
		{
			Count++;
		}

		Slots[slotIndex] = modifier;
	}

	/// <summary>Removes the modifier in one slot and shifts the rest down, so the slots stay packed.</summary>
	/// <param name="index">The slot to remove.</param>
	public void RemoveAt(int index)
	{
		if (index < 0 || index >= Count) return;

		for (int move = index; move < Count - 1; move++)
		{
			Slots[move] = Slots[move + 1];
		}

		Count--;
		Slots[Count] = default;
	}

	/// <summary>Runs every timed modifier down by one tick and drops the ones that expire.</summary>
	/// <param name="delta">The seconds the tick covers.</param>
	/// <returns>Whether a modifier expired, which means the stats have to be recomputed.</returns>
	public bool Advance(float delta)
	{
		bool removedAny = false;
		for (int index = Count - 1; index >= 0; index--)
		{
			float duration = Slots[index].Duration;
			if (duration <= 0f) continue;

			float remaining = duration - delta;
			if (remaining > 0f)
			{
				Slots[index].Duration = remaining;
				continue;
			}

			RemoveAt(index);
			removedAny = true;
		}

		return removedAny;
	}

	/// <summary>Drops every modifier.</summary>
	public void Clear()
	{
		Count = 0;
		Slots = default;
	}

	/// <summary>Copies the modifiers into a new list, which a definition or a save needs because the slots live inline.</summary>
	/// <returns>A list holding every live modifier.</returns>
	public List<StatModifier> ToList()
	{
		var modifiers = new List<StatModifier>(Count);
		for (int index = 0; index < Count; index++)
		{
			modifiers.Add(Slots[index]);
		}

		return modifiers;
	}

	private int IndexOfSoonestExpiring()
	{
		int soonestIndex = 0;
		float soonestDuration = float.MaxValue;
		for (int index = 0; index < Count; index++)
		{
			float duration = Slots[index].Duration;
			if (duration <= 0f) continue;
			if (duration >= soonestDuration) continue;

			soonestIndex = index;
			soonestDuration = duration;
		}

		return soonestIndex;
	}
}
