using System.Runtime.InteropServices;

namespace Realm.Ecs.Components.Core;

/// <summary>
/// Describes one carried item: which item it is and how many charges of it remain.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct InventorySlot
{
	/// <summary>The string registry id of the item the slot holds.</summary>
	public int ItemStringId;
	/// <summary>How many charges of the item remain.</summary>
	public int Count;
}
