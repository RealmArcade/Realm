using System.Collections.Generic;
using System.Runtime.InteropServices;
using Realm.Ecs.Common;

namespace Realm.Ecs.Components.Core;

/// <summary>
/// Holds the timed buffs active on an entity, each with its remaining and original duration.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct Buffs
{
	/// <summary>How many slots of the buffer hold a buff.</summary>
	public int Count;
	/// <summary>Fixed buffer of buff slots, so the component stays blittable and allocates nothing.</summary>
	public BuffSlotArray Slots;

	/// <summary>Seeds the entity with the buffs a definition starts it with, each at its full duration.</summary>
	/// <param name="initialBuffs">Buff id to duration in seconds, or null for an entity that starts clean.</param>
	public Buffs(IReadOnlyDictionary<string, float>? initialBuffs)
	{
		this = default;
		if (initialBuffs == null) return;

		foreach (var pair in initialBuffs)
		{
			Set(pair.Key, pair.Value, pair.Value);
		}
	}

	/// <summary>Reads the seconds a buff has left, or reports that the entity does not hold it.</summary>
	/// <param name="buffId">The authored id of the buff.</param>
	/// <param name="remaining">The seconds left when the buff is held.</param>
	public bool TryGetValue(string? buffId, out float remaining)
	{
		return TimedStatusSlots.TryGetValue(in Slots, Count, buffId, out remaining);
	}

	/// <summary>Reads the full duration a held buff was given, which a progress bar divides by.</summary>
	public bool TryGetDuration(string? buffId, out float duration)
	{
		return TimedStatusSlots.TryGetDuration(in Slots, Count, buffId, out duration);
	}

	/// <summary>Adds a buff or refreshes the buff already held, replacing the one closest to expiring when full.</summary>
	public void Set(string? buffId, float remaining, float duration)
	{
		TimedStatusSlots.Set(ref Slots, ref Count, buffId, remaining, duration);
	}

	/// <summary>Drops a buff the entity holds, which an effect does when it is dispelled.</summary>
	public void Remove(string? buffId)
	{
		TimedStatusSlots.Remove(ref Slots, ref Count, buffId);
	}

	/// <summary>Counts every held buff down by the elapsed time and drops the ones that reached zero.</summary>
	public void Advance(float delta)
	{
		TimedStatusSlots.Advance(ref Slots, ref Count, delta);
	}

	/// <summary>Drops every buff, which a respawn or a reset does.</summary>
	public void Clear()
	{
		Count = 0;
		Slots = default;
	}

	/// <summary>Resolves the authored id of the buff at one slot, used to list the buffs in a description.</summary>
	public string? GetKey(int index)
	{
		return TimedStatusSlots.GetKey(in Slots, index);
	}

	/// <summary>Reads the seconds left at one slot, or zero when the index is outside the buffer.</summary>
	public float GetRemaining(int index)
	{
		return TimedStatusSlots.GetRemaining(in Slots, index);
	}

	/// <summary>Reads the full duration at one slot, or zero when the index is outside the buffer.</summary>
	public float GetDuration(int index)
	{
		return TimedStatusSlots.GetDuration(in Slots, index);
	}

	/// <summary>Appends the id of every held buff to a list.</summary>
	public void CopyKeys(List<string> destination)
	{
		TimedStatusSlots.CopyKeys(in Slots, Count, destination);
	}
}
