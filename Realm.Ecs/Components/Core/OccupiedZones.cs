using System.Runtime.InteropServices;

namespace Realm.Ecs.Components.Core;

/// <summary>
/// Tracks which script zones currently contain a unit entity.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct OccupiedZones
{
	/// <summary>One bit per script zone, set while the unit stands inside that zone.</summary>
	public OccupiedZoneMask Mask;

	/// <summary>Reports whether the unit currently stands inside one zone.</summary>
	/// <param name="zoneIndex">The zone to check.</param>
	/// <returns>Whether the zone holds the unit.</returns>
	public bool Contains(int zoneIndex)
	{
		if (zoneIndex < 0 || zoneIndex >= OccupiedZoneMask.Capacity) return false;

		return (Mask[zoneIndex >> 6] & (1UL << (zoneIndex & 63))) != 0;
	}

	/// <summary>Records that the unit entered a zone, and reports false when it was already inside it.</summary>
	/// <param name="zoneIndex">The zone the unit entered.</param>
	/// <returns>Whether the zone was not recorded before.</returns>
	public bool Add(int zoneIndex)
	{
		if (zoneIndex < 0 || zoneIndex >= OccupiedZoneMask.Capacity) return false;

		ref ulong word = ref Mask[zoneIndex >> 6];
		ulong bit = 1UL << (zoneIndex & 63);
		if ((word & bit) != 0) return false;

		word |= bit;
		return true;
	}

	/// <summary>Records that the unit left a zone, and reports false when it was not inside it.</summary>
	/// <param name="zoneIndex">The zone the unit left.</param>
	/// <returns>Whether the zone was recorded before.</returns>
	public bool Remove(int zoneIndex)
	{
		if (zoneIndex < 0 || zoneIndex >= OccupiedZoneMask.Capacity) return false;

		ref ulong word = ref Mask[zoneIndex >> 6];
		ulong bit = 1UL << (zoneIndex & 63);
		if ((word & bit) == 0) return false;

		word &= ~bit;
		return true;
	}

	/// <summary>Forgets every zone, which a teleport or a respawn writes before the zones are found again.</summary>
	public void Clear()
	{
		Mask = default;
	}
}
