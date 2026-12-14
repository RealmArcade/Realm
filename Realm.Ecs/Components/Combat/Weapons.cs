using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Realm.Ecs.Components.Combat;

/// <summary>
/// Holds a collection of weapon slots for an entity.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct Weapons
{
	/// <summary>Handle of the payload that holds the weapon slots, kept outside the component arrays.</summary>
	public int Handle;
	/// <summary>How many weapon slots the entity has.</summary>
	public int Count;

	/// <summary>Stores the slots as one payload, so the component stays small however many weapons a unit carries.</summary>
	/// <param name="slots">The weapon slots, in slot order, or null for an entity with no weapon.</param>
	public Weapons(IReadOnlyList<Weapon>? slots)
	{
		Handle = Intern(slots, out int count);
		Count = count;
	}

	/// <summary>Reads one weapon slot by index, which fails when the slot is empty or the payload is not a weapon list.</summary>
	/// <param name="index">The slot to read, counted from zero.</param>
	/// <param name="weapon">The weapon in that slot when the slot exists.</param>
	public bool TryGet(int index, out Weapon weapon)
	{
		weapon = default;
		if (index < 0 || index >= Count) return false;
		if (!ContentIdStore.TryGetPayload(Handle, out byte kind, out ReadOnlySpan<byte> payload)) return false;
		if (kind != ContentIdStore.WeaponListKind) return false;

		ReadOnlySpan<Weapon> slots = MemoryMarshal.Cast<byte, Weapon>(payload);
		if (index >= slots.Length) return false;

		weapon = slots[index];
		return true;
	}

	/// <summary>Appends every weapon slot to a list, in slot order.</summary>
	public void CopyTo(List<Weapon> destination)
	{
		if (!ContentIdStore.TryGetPayload(Handle, out byte kind, out ReadOnlySpan<byte> payload)) return;
		if (kind != ContentIdStore.WeaponListKind) return;

		ReadOnlySpan<Weapon> slots = MemoryMarshal.Cast<byte, Weapon>(payload);
		for (int index = 0; index < slots.Length; index++)
		{
			destination.Add(slots[index]);
		}
	}

	/// <summary>Copies the weapon slots into a new array, which allocates and is meant for saving rather than for ticks.</summary>
	public Weapon[] ToArray()
	{
		if (!ContentIdStore.TryGetPayload(Handle, out byte kind, out ReadOnlySpan<byte> payload)) return Array.Empty<Weapon>();
		if (kind != ContentIdStore.WeaponListKind) return Array.Empty<Weapon>();

		return MemoryMarshal.Cast<byte, Weapon>(payload).ToArray();
	}

	private static int Intern(IReadOnlyList<Weapon>? slots, out int count)
	{
		count = 0;
		if (slots == null || slots.Count == 0) return 0;

		var copy = new Weapon[slots.Count];
		for (int index = 0; index < slots.Count; index++)
		{
			copy[index] = slots[index];
		}

		count = copy.Length;
		return ContentIdStore.GetOrAddBytes(ContentIdStore.WeaponListKind, MemoryMarshal.AsBytes(copy.AsSpan()));
	}
}
