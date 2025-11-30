using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Realm.Ecs.Components.Core;

/// <summary>
/// Holds the items a unit carries together with the number of charges left for each, in the order they were picked up.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct Inventory
{
	/// <summary>How many entries of <see cref="Slots" /> hold an item; the entries after it are empty.</summary>
	public int Count;

	/// <summary>The item ids and charge counts, in the order the items were picked up.</summary>
	public InventorySlotArray Slots;

	/// <summary>
	///     The number of slots this unit unlocked for itself. A unit that grows its own storage states it here rather than
	///     changing the match's rule. It counts only when <see cref="SlotLimitStated" /> is true, so a value of zero
	///     locks every slot.
	/// </summary>
	public int UnlockedSlots;

	/// <summary>
	///     True when the unit stated its own slot limit, including zero to lock every slot. False leaves the inventory on
	///     every slot the match grants.
	/// </summary>
	public bool SlotLimitStated;

	/// <summary>Fills the inventory from a set of items and counts, as a saved unit or a spawned unit states them.</summary>
	/// <param name="items">The items to carry, or null for an empty inventory.</param>
	public Inventory(IReadOnlyDictionary<string, int>? items)
	{
		this = default;
		if (items == null) return;

		foreach (var pair in items)
		{
			SetItemCount(pair.Key, pair.Value);
		}
	}

	/// <summary>Reads the item id held in one slot.</summary>
	/// <param name="index">The slot to read, counted from zero in pickup order.</param>
	/// <returns>The item definition id, or null when the slot holds nothing.</returns>
	public string? GetItemId(int index)
	{
		if (index < 0 || index >= Count) return null;

		return StringRegistry.Get(Slots[index].ItemStringId);
	}

	/// <summary>Reads how many charges are left of the item in one slot.</summary>
	/// <param name="index">The slot to read, counted from zero in pickup order.</param>
	/// <returns>The charge count, or zero when the slot holds nothing.</returns>
	public int GetCharges(int index)
	{
		return index < 0 || index >= Count ? 0 : Slots[index].Count;
	}

	/// <summary>Counts every piece of one item the inventory carries, across all the slots that hold it.</summary>
	/// <param name="itemId">The item definition id, matched without regard to case.</param>
	/// <returns>The number of pieces carried, or zero when the item is missing.</returns>
	public int GetItemCount(string? itemId)
	{
		if (string.IsNullOrEmpty(itemId)) return 0;

		int total = 0;
		for (int index = 0; index < Count; index++)
		{
			string knownItemId = StringRegistry.Get(Slots[index].ItemStringId);
			if (!string.Equals(knownItemId, itemId, StringComparison.OrdinalIgnoreCase)) continue;

			total += Slots[index].Count;
		}

		return total;
	}

	/// <summary>Answers whether the inventory carries at least one piece of an item.</summary>
	/// <param name="itemId">The item definition id, matched without regard to case.</param>
	/// <returns>True when at least one piece is carried.</returns>
	public bool HasItem(string? itemId)
	{
		return GetItemCount(itemId) > 0;
	}

	/// <summary>
	///     Answers how many more of an item the inventory could take when the match grants it the stated number of slots
	///     and each slot holds at most the stated number.
	/// </summary>
	/// <param name="itemId">The item definition identifier.</param>
	/// <param name="maxStacks">The greatest number one slot may hold.</param>
	/// <param name="slotLimit">The number of slots the unit may fill, which is the match's rule rather than the storage size.</param>
	/// <returns>The number of pieces that would fit, never negative.</returns>
	public int AvailableRoom(string? itemId, int maxStacks, int slotLimit)
	{
		if (string.IsNullOrEmpty(itemId)) return 0;

		int limit = Math.Max(1, maxStacks);
		int usableSlots = Math.Clamp(slotLimit, 0, InventorySlotArray.Capacity);
		int room = Math.Max(0, usableSlots - Count) * limit;

		for (int index = 0; index < Count && index < usableSlots; index++)
		{
			string knownItemId = StringRegistry.Get(Slots[index].ItemStringId);
			if (!string.Equals(knownItemId, itemId, StringComparison.OrdinalIgnoreCase)) continue;

			room += Math.Max(0, limit - Slots[index].Count);
		}

		return room;
	}

	/// <summary>
	///     Answers how many slots this inventory may fill under the stated match rule: its own unlocked count when it
	///     states one, otherwise every slot the match grants. A stated count of zero locks every slot.
	/// </summary>
	/// <param name="matchSlotLimit">The number of slots the match grants a unit.</param>
	/// <returns>The number of slots that may hold an item, never above the storage this inventory owns.</returns>
	public int UsableSlotLimit(int matchSlotLimit)
	{
		int matchLimit = Math.Clamp(matchSlotLimit, 0, InventorySlotArray.Capacity);
		if (!SlotLimitStated) return matchLimit;

		return Math.Min(matchLimit, Math.Clamp(UnlockedSlots, 0, InventorySlotArray.Capacity));
	}

	/// <summary>
	///     Sets how many pieces of one item the inventory carries, adding a slot for it or removing every slot that holds
	///     it. Counts above the storage this inventory owns are kept in the last slot rather than refused, because the
	///     caller is stating a fact about the unit rather than asking to pick something up.
	/// </summary>
	/// <param name="itemId">The item definition id.</param>
	/// <param name="count">The number of pieces to hold; zero or less removes the item.</param>
	public void SetItemCount(string? itemId, int count)
	{
		if (string.IsNullOrEmpty(itemId)) return;

		int index = IndexOf(itemId);
		if (count <= 0)
		{
			for (int slot = Count - 1; slot >= 0; slot--)
			{
				if (string.Equals(StringRegistry.Get(Slots[slot].ItemStringId), itemId, StringComparison.OrdinalIgnoreCase)) RemoveAt(slot);
			}

			return;
		}

		if (index < 0)
		{
			if (Count >= InventorySlotArray.Capacity) return;

			int newItemStringId = StringRegistry.GetOrAdd(itemId);
			if (newItemStringId == 0) return;

			Slots[Count] = new InventorySlot { ItemStringId = newItemStringId, Count = count };
			Count++;
			return;
		}

		Slots[index].Count = count;
		for (int slot = Count - 1; slot > index; slot--)
		{
			if (string.Equals(StringRegistry.Get(Slots[slot].ItemStringId), itemId, StringComparison.OrdinalIgnoreCase)) RemoveAt(slot);
		}
	}

	/// <summary>Picks an item up with no stack limit, filling the storage this inventory owns.</summary>
	/// <param name="itemId">The item definition id.</param>
	/// <param name="count">The number of pieces to add.</param>
	/// <returns>True when every requested piece fit.</returns>
	public bool AddItem(string? itemId, int count = 1)
	{
		return AddItem(itemId, count, int.MaxValue, InventorySlotArray.Capacity);
	}

	/// <summary>
	///     Adds an item, filling each slot only up to the stated stack limit and opening further slots for the overflow
	///     until the unit's granted slots are used up. A request the inventory cannot hold in full is refused without
	///     changing anything, so a caller that reads the result never has to undo a partial add.
	/// </summary>
	/// <param name="itemId">The item definition identifier.</param>
	/// <param name="count">The number of pieces to add; values below one are treated as one.</param>
	/// <param name="maxStacks">The greatest number one slot may hold.</param>
	/// <param name="slotLimit">The number of slots the unit may fill, which is the match's rule rather than the storage size.</param>
	/// <returns>True when every requested piece was added; otherwise false.</returns>
	public bool AddItem(string? itemId, int count, int maxStacks, int slotLimit)
	{
		if (string.IsNullOrEmpty(itemId)) return false;

		int limit = Math.Max(1, maxStacks);
		int usableSlots = Math.Clamp(slotLimit, 0, InventorySlotArray.Capacity);
		int remaining = Math.Max(1, count);
		int carriedIndex = IndexOf(itemId);
		int itemStringId = carriedIndex >= 0 ? Slots[carriedIndex].ItemStringId : StringRegistry.GetOrAdd(itemId);
		if (itemStringId == 0) return false;

		long capacity = 0;
		for (int index = 0; index < Count && index < usableSlots; index++)
		{
			if (Slots[index].ItemStringId != itemStringId) continue;

			capacity += Math.Max(0, limit - Slots[index].Count);
		}

		capacity += (long)Math.Max(0, usableSlots - Count) * limit;
		if (capacity < remaining) return false;

		for (int index = 0; index < Count && index < usableSlots && remaining > 0; index++)
		{
			if (Slots[index].ItemStringId != itemStringId) continue;

			int room = limit - Slots[index].Count;
			if (room <= 0) continue;

			int moved = Math.Min(room, remaining);
			Slots[index].Count += moved;
			remaining -= moved;
		}

		while (remaining > 0 && Count < usableSlots)
		{
			int moved = Math.Min(limit, remaining);
			Slots[Count] = new InventorySlot { ItemStringId = itemStringId, Count = moved };
			Count++;
			remaining -= moved;
		}

		return remaining == 0;
	}

	/// <summary>Removes pieces of one item, taking them from the last slot that holds it so the newest stack shrinks first.</summary>
	/// <param name="itemId">The item definition id, matched without regard to case.</param>
	/// <param name="count">The number of pieces to remove.</param>
	/// <returns>True when at least one piece was removed; a request for more than is carried removes what there is.</returns>
	public bool RemoveItem(string? itemId, int count = 1)
	{
		if (string.IsNullOrEmpty(itemId)) return false;

		int remaining = Math.Max(1, count);
		bool removedAny = false;

		for (int index = Count - 1; index >= 0 && remaining > 0; index--)
		{
			string knownItemId = StringRegistry.Get(Slots[index].ItemStringId);
			if (!string.Equals(knownItemId, itemId, StringComparison.OrdinalIgnoreCase)) continue;

			int taken = Math.Min(Slots[index].Count, remaining);
			Slots[index].Count -= taken;
			remaining -= taken;
			removedAny |= taken > 0;

			if (Slots[index].Count <= 0) RemoveAt(index);
		}

		return removedAny;
	}

	/// <summary>Drops one slot and moves the slots after it down, so the pickup order stays unbroken.</summary>
	/// <param name="index">The slot to drop, counted from zero in pickup order.</param>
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

	/// <summary>Drops every item the inventory carries, leaving its unlocked slot count alone.</summary>
	public void Clear()
	{
		Count = 0;
		Slots = default;
	}

	/// <summary>Copies the carried item ids into a list, for a caller that needs to read them after the component changed.</summary>
	/// <returns>The item ids in pickup order, holding one entry per slot rather than one per piece.</returns>
	public List<string> ToList()
	{
		var itemIds = new List<string>(Count);
		for (int index = 0; index < Count; index++)
		{
			string? itemId = GetItemId(index);
			if (itemId != null) itemIds.Add(itemId);
		}

		return itemIds;
	}

	private int IndexOf(string? itemId)
	{
		if (string.IsNullOrEmpty(itemId)) return -1;

		for (int index = 0; index < Count; index++)
		{
			string knownItemId = StringRegistry.Get(Slots[index].ItemStringId);
			if (string.Equals(knownItemId, itemId, StringComparison.OrdinalIgnoreCase)) return index;
		}

		return -1;
	}
}
