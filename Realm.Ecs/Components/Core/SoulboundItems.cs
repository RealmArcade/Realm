using System;
using System.Runtime.InteropServices;

namespace Realm.Ecs.Components.Core;

/// <summary>
///     Holds the items a unit holds that are bound to it, so they stay with that unit instead of being put down or
///     handed to another unit.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct SoulboundItems
{
	/// <summary>How many entries of <see cref="ItemStringIds" /> hold a bound item; the entries after it are empty.</summary>
	public int Count;

	/// <summary>The content ids of the items bound to this unit.</summary>
	public SoulboundItemIdArray ItemStringIds;

	/// <summary>Answers whether one item is bound to this unit.</summary>
	/// <param name="itemId">The item definition id, matched without regard to case.</param>
	/// <returns>True when the item is bound.</returns>
	public bool Contains(string? itemId)
	{
		if (string.IsNullOrEmpty(itemId)) return false;

		for (int index = 0; index < Count; index++)
		{
			if (string.Equals(StringRegistry.Get(ItemStringIds[index]), itemId, StringComparison.OrdinalIgnoreCase)) return true;
		}

		return false;
	}

	/// <summary>Binds one item to this unit, so it can no longer be put down or handed over.</summary>
	/// <param name="itemId">The item definition id.</param>
	/// <returns>True when the item was bound; false when it was already bound or the storage is full.</returns>
	public bool Add(string? itemId)
	{
		if (string.IsNullOrEmpty(itemId)) return false;
		if (Contains(itemId)) return false;
		if (Count >= SoulboundItemIdArray.Capacity) return false;

		int wanted = StringRegistry.GetOrAdd(itemId);
		if (wanted == 0) return false;

		ItemStringIds[Count] = wanted;
		Count++;
		return true;
	}

	/// <summary>Unbinds one item from this unit and closes the gap it leaves.</summary>
	/// <param name="itemId">The item definition id, matched without regard to case.</param>
	public void Remove(string? itemId)
	{
		if (string.IsNullOrEmpty(itemId)) return;

		for (int index = Count - 1; index >= 0; index--)
		{
			if (!string.Equals(StringRegistry.Get(ItemStringIds[index]), itemId, StringComparison.OrdinalIgnoreCase)) continue;

			for (int move = index; move < Count - 1; move++)
			{
				ItemStringIds[move] = ItemStringIds[move + 1];
			}

			Count--;
			ItemStringIds[Count] = 0;
			return;
		}
	}
}
