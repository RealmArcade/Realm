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
	public int ItemStringId;

	public int Charges;

	public Vector3 Target;

	/// <summary>Gets or sets the unit the pieces are handed to, or <see cref="Entity.Null" /> for the ground.</summary>
	public Entity Recipient;

	public DropItemTask(string itemId, int charges, Vector3 target)
	{
		ItemStringId = StringRegistry.GetOrAdd(itemId);
		Charges = charges;
		Target = target;
		Recipient = Entity.Null;
	}

	public DropItemTask(string itemId, int charges, Vector3 target, Entity recipient)
	{
		ItemStringId = StringRegistry.GetOrAdd(itemId);
		Charges = charges;
		Target = target;
		Recipient = recipient;
	}

	public string ItemId
	{
		get => StringRegistry.Get(ItemStringId);
		set => ItemStringId = StringRegistry.GetOrAdd(value);
	}
}
