using System.Collections.Generic;
using System.Runtime.InteropServices;
using Realm.Ecs.Common;

namespace Realm.Ecs.Components.Core;

/// <summary>
/// Holds the ongoing buffs and status effects that shape an entity's derived stats, with their timers.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct BuffState
{
	/// <summary>How many of the slots hold a buff.</summary>
	public int Count;

	/// <summary>The buff slots, each holding a buff identifier and its timer.</summary>
	public BuffSlotArray Slots;

	/// <summary>Fills the slots from a starting set of buffs, each held for its whole given duration.</summary>
	/// <param name="initialBuffs">The buffs the entity starts with, keyed by buff identifier, or null for none.</param>
	public BuffState(IReadOnlyDictionary<string, float>? initialBuffs)
	{
		this = default;
		if (initialBuffs == null) return;

		foreach (var pair in initialBuffs)
		{
			Set(pair.Key, pair.Value, pair.Value);
		}
	}

	/// <summary>Reads how long one buff has left.</summary>
	/// <param name="buffId">The buff to look for.</param>
	/// <param name="remaining">The seconds the buff has left, or zero when the entity does not hold it.</param>
	/// <returns>Whether the entity holds the buff.</returns>
	public bool TryGetValue(string? buffId, out float remaining)
	{
		return TimedStatusSlots.TryGetValue(in Slots, Count, buffId, out remaining);
	}

	/// <summary>Reads the whole duration one buff was applied for, which the stat pipeline keeps so a timer can be shown.</summary>
	/// <param name="buffId">The buff to look for.</param>
	/// <param name="duration">The seconds the buff was applied for, or zero when the entity does not hold it.</param>
	/// <returns>Whether the entity holds the buff.</returns>
	public bool TryGetDuration(string? buffId, out float duration)
	{
		return TimedStatusSlots.TryGetDuration(in Slots, Count, buffId, out duration);
	}

	/// <summary>
	///     Applies a buff, or refreshes the timer of one the entity already holds. A buff that does not fit the slots is
	///     refused rather than replacing another, so a full set keeps what it has.
	/// </summary>
	/// <param name="buffId">The buff to apply.</param>
	/// <param name="remaining">The seconds it lasts from now.</param>
	/// <param name="duration">The whole duration it is applied for.</param>
	public void Set(string? buffId, float remaining, float duration)
	{
		TimedStatusSlots.Set(ref Slots, ref Count, buffId, remaining, duration);
	}

	/// <summary>Removes a buff, so its modifiers stop reaching the derived stats.</summary>
	/// <param name="buffId">The buff to remove.</param>
	public void Remove(string? buffId)
	{
		TimedStatusSlots.Remove(ref Slots, ref Count, buffId);
	}

	/// <summary>Counts the buff timers down by one tick and drops the buffs that ran out.</summary>
	/// <param name="delta">The simulated seconds since the last advance.</param>
	public void Advance(float delta)
	{
		TimedStatusSlots.Advance(ref Slots, ref Count, delta);
	}

	/// <summary>Removes every buff at once.</summary>
	public void Clear()
	{
		Count = 0;
		Slots = default;
	}

	/// <summary>Reads the identifier of the buff in one occupied slot.</summary>
	/// <param name="index">The slot to read, from zero up to one less than <see cref="Count" />.</param>
	/// <returns>The buff identifier, or null when the slot is not occupied.</returns>
	public string? GetKey(int index)
	{
		return TimedStatusSlots.GetKey(in Slots, index);
	}

	/// <summary>Reads the seconds left on the buff in one occupied slot.</summary>
	/// <param name="index">The slot to read, from zero up to one less than <see cref="Count" />.</param>
	/// <returns>The seconds the buff has left, or zero when the slot is not occupied.</returns>
	public float GetRemaining(int index)
	{
		return TimedStatusSlots.GetRemaining(in Slots, index);
	}

	/// <summary>Reads the whole duration of the buff in one occupied slot.</summary>
	/// <param name="index">The slot to read, from zero up to one less than <see cref="Count" />.</param>
	/// <returns>The seconds the buff was applied for, or zero when the slot is not occupied.</returns>
	public float GetDuration(int index)
	{
		return TimedStatusSlots.GetDuration(in Slots, index);
	}

	/// <summary>Copies the identifiers of every held buff into a list, for a HUD that lists what an entity carries.</summary>
	/// <param name="destination">The list the identifiers are appended to.</param>
	public void CopyKeys(List<string> destination)
	{
		TimedStatusSlots.CopyKeys(in Slots, Count, destination);
	}
}
