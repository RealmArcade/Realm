using System.Collections.Generic;
using System.Runtime.InteropServices;
using Realm.Ecs.Common;

namespace Realm.Ecs.Components.Core;

/// <summary>
/// Holds the ability and action cooldown timers running on an entity.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct Cooldowns
{
	/// <summary>How many slots of the buffer hold a running cooldown.</summary>
	public int Count;
	/// <summary>Fixed buffer of cooldown slots, so the component stays blittable and allocates nothing.</summary>
	public BuffSlotArray Slots;

	/// <summary>Seeds the entity with the cooldowns a definition starts it with, each at its full duration.</summary>
	/// <param name="initialCooldowns">Action id to seconds, or null for an entity that starts with none.</param>
	public Cooldowns(IReadOnlyDictionary<string, float>? initialCooldowns)
	{
		this = default;
		if (initialCooldowns == null) return;

		foreach (var pair in initialCooldowns)
		{
			Set(pair.Key, pair.Value, pair.Value);
		}
	}

	/// <summary>Reads the seconds an action still has to wait, or reports that nothing is cooling down for it.</summary>
	/// <param name="actionId">The authored id of the action or ability.</param>
	/// <param name="remaining">The seconds left when the action is cooling down.</param>
	public bool TryGetValue(string? actionId, out float remaining)
	{
		return TimedStatusSlots.TryGetValue(in Slots, Count, actionId, out remaining);
	}

	/// <summary>Reads the full time an action waits, which a cooldown sweep divides by.</summary>
	public bool TryGetDuration(string? actionId, out float duration)
	{
		return TimedStatusSlots.TryGetDuration(in Slots, Count, actionId, out duration);
	}

	/// <summary>Starts a cooldown, or restarts the one already running for the action.</summary>
	public void Set(string? actionId, float remaining, float duration)
	{
		TimedStatusSlots.Set(ref Slots, ref Count, actionId, remaining, duration);
	}

	/// <summary>Clears a running cooldown, which a reset effect does.</summary>
	public void Remove(string? actionId)
	{
		TimedStatusSlots.Remove(ref Slots, ref Count, actionId);
	}

	/// <summary>Counts every running cooldown down by the elapsed time and drops the ones that finished.</summary>
	public void Advance(float delta)
	{
		TimedStatusSlots.Advance(ref Slots, ref Count, delta);
	}

	/// <summary>Clears every cooldown at once.</summary>
	public void Clear()
	{
		Count = 0;
		Slots = default;
	}

	/// <summary>Resolves the action id at one slot, used to list running cooldowns in a description.</summary>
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

	/// <summary>Appends the id of every running cooldown to a list.</summary>
	public void CopyKeys(List<string> destination)
	{
		TimedStatusSlots.CopyKeys(in Slots, Count, destination);
	}
}
