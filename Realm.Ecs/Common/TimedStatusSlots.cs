using System.Collections.Generic;
using Realm.Ecs.Components.Core;

namespace Realm.Ecs.Common;

/// <summary>
///     The operations a component uses to hold a handful of timed statuses in one fixed buffer, such as buffs and
///     cooldowns. Statuses are addressed by their authored id, and the buffer is searched in place so no allocation
///     happens per tick.
/// </summary>
public static class TimedStatusSlots
{
	/// <summary>Reads the seconds a status has left, without adding the status or warming the string registry.</summary>
	/// <param name="slots">The buffer holding the statuses.</param>
	/// <param name="count">How many slots of the buffer hold a status.</param>
	/// <param name="statusId">The authored id of the status, or null for a status that never applies.</param>
	/// <param name="remaining">The seconds left, or zero when the status is not held.</param>
	/// <returns>Whether the buffer holds the status.</returns>
	public static bool TryGetValue(in BuffSlotArray slots, int count, string? statusId, out float remaining)
	{
		remaining = 0f;

		int statusStringId = StringRegistry.ComputeId(statusId);
		if (statusStringId == 0) return false;

		int index = IndexOf(in slots, count, statusStringId);
		if (index < 0) return false;

		remaining = slots[index].Remaining;
		return true;
	}

	/// <summary>Reads the full duration a held status was given, which a reader divides to show a progress bar.</summary>
	/// <param name="slots">The slot array the statuses are held in.</param>
	/// <param name="count">The number of slots in use, from the start of the array.</param>
	/// <param name="statusId">The status to read, named as the map or the engine authored it.</param>
	/// <param name="duration">The duration the status was set with, or zero when the status is not held.</param>
	/// <returns>Whether the buffer holds the status.</returns>
	public static bool TryGetDuration(in BuffSlotArray slots, int count, string? statusId, out float duration)
	{
		duration = 0f;

		int statusStringId = StringRegistry.ComputeId(statusId);
		if (statusStringId == 0) return false;

		int index = IndexOf(in slots, count, statusStringId);
		if (index < 0) return false;

		duration = slots[index].Duration;
		return true;
	}

	/// <summary>
	///     Adds a status or refreshes the status it already holds. When the buffer is full the status closest to expiring
	///     is replaced, so the newest effect is never the one dropped.
	/// </summary>
	/// <param name="slots">The buffer holding the statuses.</param>
	/// <param name="count">How many slots of the buffer hold a status; grows when a slot is added.</param>
	/// <param name="statusId">The authored id of the status.</param>
	/// <param name="remaining">The seconds the status still has.</param>
	/// <param name="duration">The full duration shown to a reader.</param>
	public static void Set(ref BuffSlotArray slots, ref int count, string? statusId, float remaining, float duration)
	{
		int statusStringId = StringRegistry.GetOrAdd(statusId);
		if (statusStringId == 0) return;

		int index = IndexOf(in slots, count, statusStringId);
		if (index < 0)
		{
			if (count >= BuffSlotArray.Capacity)
			{
				index = IndexOfSoonestExpiring(in slots, count);
			}
			else
			{
				index = count;
				count++;
			}
		}

		slots[index] = new BuffSlot
		{
			StatusStringId = statusStringId,
			Remaining = remaining,
			Duration = duration
		};
	}

	/// <summary>
	///     Drops a status by moving the last status into its slot, so the buffer never keeps an empty hole and the call
	///     costs the same however many statuses are held.
	/// </summary>
	/// <param name="slots">The buffer holding the statuses.</param>
	/// <param name="count">How many slots of the buffer hold a status; shrinks when a status is dropped.</param>
	/// <param name="statusId">The authored id of the status to drop.</param>
	public static void Remove(ref BuffSlotArray slots, ref int count, string? statusId)
	{
		int statusStringId = StringRegistry.ComputeId(statusId);
		if (statusStringId == 0) return;

		int index = IndexOf(in slots, count, statusStringId);
		if (index < 0) return;

		count--;
		slots[index] = slots[count];
		slots[count] = default;
	}

	/// <summary>Counts the held statuses down by the elapsed time and drops the ones that reached zero.</summary>
	/// <param name="slots">The buffer holding the statuses.</param>
	/// <param name="count">How many slots of the buffer hold a status; shrinks as statuses expire.</param>
	/// <param name="delta">Seconds to count down by.</param>
	public static void Advance(ref BuffSlotArray slots, ref int count, float delta)
	{
		for (int index = count - 1; index >= 0; index--)
		{
			float remaining = slots[index].Remaining - delta;
			if (remaining > 0f)
			{
				slots[index].Remaining = remaining;
				continue;
			}

			count--;
			slots[index] = slots[count];
			slots[count] = default;
		}
	}

	/// <summary>Appends the authored id of every held status to a list, which is how a description lists them.</summary>
	/// <param name="slots">The buffer holding the statuses.</param>
	/// <param name="count">How many slots of the buffer hold a status.</param>
	/// <param name="destination">The list that receives the ids, left unchanged otherwise.</param>
	public static void CopyKeys(in BuffSlotArray slots, int count, List<string> destination)
	{
		for (int index = 0; index < count; index++)
		{
			string? statusId = GetKey(in slots, index);
			if (statusId != null) destination.Add(statusId);
		}
	}

	/// <summary>Resolves the authored id at one slot, or null when the slot holds no registered id.</summary>
	/// <param name="slots">The buffer holding the statuses.</param>
	/// <param name="index">The slot to read, which may lie outside the held range.</param>
	public static string? GetKey(in BuffSlotArray slots, int index)
	{
		if (index < 0) return null;
		if (!StringRegistry.TryGetText(slots[index].StatusStringId, out string statusId)) return null;

		return statusId;
	}

	/// <summary>Reads the seconds left at one slot, or zero when the index is outside the buffer.</summary>
	public static float GetRemaining(in BuffSlotArray slots, int index)
	{
		return index < 0 ? 0f : slots[index].Remaining;
	}

	/// <summary>Reads the full duration at one slot, or zero when the index is outside the buffer.</summary>
	public static float GetDuration(in BuffSlotArray slots, int index)
	{
		return index < 0 ? 0f : slots[index].Duration;
	}

	private static int IndexOf(in BuffSlotArray slots, int count, int statusStringId)
	{
		for (int index = 0; index < count; index++)
		{
			if (slots[index].StatusStringId == statusStringId) return index;
		}

		return -1;
	}

	private static int IndexOfSoonestExpiring(in BuffSlotArray slots, int count)
	{
		int soonestIndex = 0;
		float soonestRemaining = slots[0].Remaining;
		for (int index = 1; index < count; index++)
		{
			if (slots[index].Remaining >= soonestRemaining) continue;

			soonestIndex = index;
			soonestRemaining = slots[index].Remaining;
		}

		return soonestIndex;
	}
}
