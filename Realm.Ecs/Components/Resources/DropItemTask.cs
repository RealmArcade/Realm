using System.Numerics;
using System.Runtime.InteropServices;
using Realm.Ecs;

namespace Realm.Ecs.Components.Resources;

/// <summary>
///     Tracks the item a unit was told to put down: which item, how many pieces of it leave the inventory, and the spot
///     the unit walks to before it lets go. The spot may be another unit standing there, in which case the pieces are
///     handed into that unit's inventory rather than laid on the ground.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct DropItemTask
{
	/// <summary>The registered identifier of the item that leaves the inventory.</summary>
	public int ItemStringId;

	/// <summary>How many pieces of the item leave the inventory.</summary>
	public int Charges;

	/// <summary>The spot the unit walks to before it lets go of the pieces.</summary>
	public Vector3 Target;

	/// <summary>Gets or sets the unit the pieces are handed to, or <see cref="Entity.Null" /> for the ground.</summary>
	public Entity Recipient;

	/// <summary>Creates the task that lays the pieces on the ground where the unit stands.</summary>
	/// <param name="itemId">The identifier of the item that leaves the inventory.</param>
	/// <param name="charges">How many pieces leave the inventory.</param>
	/// <param name="target">The spot the unit walks to before it lets go.</param>
	public DropItemTask(string itemId, int charges, Vector3 target)
	{
		ItemStringId = StringRegistry.GetOrAdd(itemId);
		Charges = charges;
		Target = target;
		Recipient = Entity.Null;
	}

	/// <summary>Creates the task that hands the pieces to another unit instead of the ground.</summary>
	/// <param name="itemId">The identifier of the item that leaves the inventory.</param>
	/// <param name="charges">How many pieces leave the inventory.</param>
	/// <param name="target">The spot the unit walks to before it hands them over.</param>
	/// <param name="recipient">The unit that receives the pieces, or <see cref="Entity.Null" /> for the ground.</param>
	public DropItemTask(string itemId, int charges, Vector3 target, Entity recipient)
	{
		ItemStringId = StringRegistry.GetOrAdd(itemId);
		Charges = charges;
		Target = target;
		Recipient = recipient;
	}

	/// <summary>The item identifier, read and written through its registered identifier.</summary>
	public string ItemId
	{
		get => StringRegistry.Get(ItemStringId);
		set => ItemStringId = StringRegistry.GetOrAdd(value);
	}
}
