using System.Runtime.InteropServices;

namespace Realm.Ecs.Components.Core;

/// <summary>
/// Represents ground loot item entity state and pickup properties.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct GroundLoot
{
	/// <summary>Identifier that stays unique for the lifetime of the item, so a saved item can be found again.</summary>
	public int UniqueId { get; set; }
	/// <summary>Registry id of the item type, so a per-tick check reads a number instead of a string.</summary>
	public int StringId;
	/// <summary>How many times the item may be picked up before it is spent.</summary>
	public int Charges { get; set; }
	/// <summary>Seconds the item lies on the ground before it disappears.</summary>
	public float Lifetime { get; set; }
	/// <summary>Seconds the item still has on that lifetime.</summary>
	public float RemainingLifetime { get; set; }
	/// <summary>Distance from which a unit may pick the item up.</summary>
	public float PickupRadius { get; set; }
	/// <summary>Backing byte of <see cref="AutoPickup" />, so the struct stays blittable.</summary>
	public byte AutoPickupByte;

	/// <summary>Whether a unit walking past takes the item without an order.</summary>
	public bool AutoPickup
	{
		get => AutoPickupByte != 0;
		set => AutoPickupByte = value ? (byte)1 : (byte)0;
	}

	/// <summary>Seat that receives the item, or -1 when anyone may pick it up.</summary>
	public int OwnerPlayerIndex { get; set; }

	/// <summary>Creates an item on the ground with its full lifetime still ahead of it.</summary>
	/// <param name="uniqueId">Identifier that stays unique for the item's lifetime.</param>
	/// <param name="itemTypeId">The authored item type.</param>
	/// <param name="charges">How many times the item may be picked up.</param>
	/// <param name="lifetime">Seconds the item lies on the ground.</param>
	/// <param name="pickupRadius">Distance from which a unit may take it.</param>
	/// <param name="autoPickup">Whether a unit walking past takes it without an order.</param>
	/// <param name="ownerPlayerIndex">Seat that receives the item, or -1 for anyone.</param>
	public GroundLoot(int uniqueId, string itemTypeId, int charges, float lifetime, float pickupRadius = 2.0f, bool autoPickup = false, int ownerPlayerIndex = -1)
	{
		UniqueId = uniqueId;
		StringId = StringRegistry.GetOrAdd(itemTypeId);
		Charges = charges;
		Lifetime = lifetime;
		RemainingLifetime = lifetime;
		PickupRadius = pickupRadius;
		AutoPickupByte = autoPickup ? (byte)1 : (byte)0;
		OwnerPlayerIndex = ownerPlayerIndex;
	}

	/// <summary>Item type as it was authored, resolved through the string registry on each read.</summary>
	public string ItemTypeId
	{
		get => StringRegistry.Get(StringId);
		set => StringId = StringRegistry.GetOrAdd(value);
	}
}
