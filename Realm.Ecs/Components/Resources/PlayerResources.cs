using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Realm.Ecs.Common;

namespace Realm.Ecs.Components.Resources;

/// <summary>
/// A component holding all resource stockpile amounts for a player slot directly in unmanaged memory.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
[MapApiComponent]
public unsafe struct PlayerResources
{
	public const int MaxCustomSlots = 8;

	/// <summary>The gold this player holds.</summary>
	public int Gold;

	/// <summary>The wood this player holds.</summary>
	public int Wood;

	/// <summary>The stone this player holds.</summary>
	public int Stone;

	/// <summary>The ore this player holds.</summary>
	public int Ore;

	/// <summary>
	///     The stockpiles of the resources a map declared itself, each one filed at the slot its resource id hashes to.
	///     Two custom resources that hash to the same slot share a stockpile, which is why the count stays small.
	/// </summary>
	public fixed int CustomSlots[MaxCustomSlots];

	/// <summary>States the stockpile of every resource this player starts a match with.</summary>
	/// <param name="gold">The gold the player starts with.</param>
	/// <param name="wood">The wood the player starts with.</param>
	/// <param name="stone">The stone the player starts with.</param>
	/// <param name="ore">The ore the player starts with.</param>
	public PlayerResources(int gold, int wood = 0, int stone = 0, int ore = 0)
	{
		Gold = gold;
		Wood = wood;
		Stone = stone;
		Ore = ore;
	}

	/// <summary>States the starting stockpile of every resource a map declared, by the resource's own id.</summary>
	/// <param name="initial">The starting amount of each resource, or null for an empty stockpile.</param>
	public PlayerResources(IDictionary<ResourceId, int> initial)
	{
		Gold = 0;
		Wood = 0;
		Stone = 0;
		Ore = 0;
		if (initial != null)
		{
			foreach (var (k, v) in initial)
			{
				Set(k, v);
			}
		}
	}

	/// <summary>Reads how much of one resource the player holds.</summary>
	/// <param name="id">The resource to read; gold, wood, stone and ore have their own fields, any other resource its slot.</param>
	/// <returns>The amount held, which is zero for a resource the player has never been given.</returns>
	public int Get(ResourceId id)
	{
		string name = id.Value;
		if (string.Equals(name, "gold", StringComparison.OrdinalIgnoreCase)) return Gold;
		if (string.Equals(name, "wood", StringComparison.OrdinalIgnoreCase)) return Wood;
		if (string.Equals(name, "stone", StringComparison.OrdinalIgnoreCase)) return Stone;
		if (string.Equals(name, "ore", StringComparison.OrdinalIgnoreCase)) return Ore;
		int slot = Math.Abs(name.GetHashCode()) % MaxCustomSlots;
		return CustomSlots[slot];
	}

	/// <summary>Sets how much of one resource the player holds.</summary>
	/// <param name="id">The resource to write; gold, wood, stone and ore have their own fields, any other resource its slot.</param>
	/// <param name="value">The amount to hold.</param>
	public void Set(ResourceId id, int value)
	{
		string name = id.Value;
		if (string.Equals(name, "gold", StringComparison.OrdinalIgnoreCase)) { Gold = value; return; }
		if (string.Equals(name, "wood", StringComparison.OrdinalIgnoreCase)) { Wood = value; return; }
		if (string.Equals(name, "stone", StringComparison.OrdinalIgnoreCase)) { Stone = value; return; }
		if (string.Equals(name, "ore", StringComparison.OrdinalIgnoreCase)) { Ore = value; return; }
		int slot = Math.Abs(name.GetHashCode()) % MaxCustomSlots;
		CustomSlots[slot] = value;
	}

	/// <summary>Reads one resource, always successfully, so a caller can treat the stockpile as a map with no misses.</summary>
	/// <param name="id">The resource to read.</param>
	/// <param name="value">The amount held, which is zero for a resource the player has never been given.</param>
	/// <returns>Always true, because every resource id has a slot.</returns>
	public bool TryGetValue(ResourceId id, out int value)
	{
		value = Get(id);
		return true;
	}

	/// <summary>Reports that every resource id has a slot, so iterating a stockpile never skips a resource.</summary>
	/// <param name="id">The resource to test.</param>
	/// <returns>Always true.</returns>
	public bool ContainsKey(ResourceId id) => true;

	/// <summary>Reads and writes one resource by its id, so a stockpile can be used wherever a resource map is expected.</summary>
	/// <param name="id">The resource to read or write.</param>
	/// <returns>The amount the player holds.</returns>
	public int this[ResourceId id]
	{
		get => Get(id);
		set => Set(id, value);
	}

	/// <summary>
	///     A copy of this stockpile, for a caller that wants the numbers it read to stay valid after the component is
	///     written again.
	/// </summary>
	public PlayerResources Value => this;
}
