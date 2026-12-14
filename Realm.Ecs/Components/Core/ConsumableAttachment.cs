using System.Runtime.InteropServices;

namespace Realm.Ecs.Components.Core;

/// <summary>
/// The consumable a unit is carrying, in the slot group it was bought for. Identifiers are content ids
/// text ids so the component stays blittable while still naming a map-authored definition.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct ConsumableAttachment
{
	/// <summary>The content id of the consumable definition this unit carries.</summary>
	public int DefinitionStringId;

	/// <summary>The content id of the slot group the consumable was bought for, which decides which slot it fills.</summary>
	public int SlotGroupStringId;

	/// <summary>The player slot that paid for the consumable, which a refund or a score screen reads.</summary>
	public int PurchasedByPlayer;

	/// <summary>Attaches a consumable to the unit that bought it.</summary>
	/// <param name="definitionId">The consumable definition the unit carries.</param>
	/// <param name="slotGroup">The slot group the consumable fills.</param>
	/// <param name="purchasedByPlayer">The player slot that paid for it.</param>
	public ConsumableAttachment(string definitionId, string slotGroup, int purchasedByPlayer)
	{
		DefinitionStringId = StringRegistry.GetOrAdd(definitionId);
		SlotGroupStringId = StringRegistry.GetOrAdd(slotGroup);
		PurchasedByPlayer = purchasedByPlayer;
	}

	/// <summary>Whether an attachment names a consumable at all, which an empty slot does not.</summary>
	public readonly bool HasDefinition => DefinitionStringId != 0;

	/// <summary>Reads the consumable definition this unit carries.</summary>
	/// <returns>The definition id, or empty when the attachment names none.</returns>
	public readonly string GetDefinitionId() => StringRegistry.Get(DefinitionStringId);

	/// <summary>Reads the slot group the consumable was bought for.</summary>
	/// <returns>The slot group id, or empty when the attachment names none.</returns>
	public readonly string GetSlotGroup() => StringRegistry.Get(SlotGroupStringId);

	/// <summary>Answers whether the attachment fills one named slot group.</summary>
	/// <param name="group">The slot group to test.</param>
	/// <returns>True when the consumable was bought for that group.</returns>
	public readonly bool IsInGroup(string group) => StringRegistry.GetOrAdd(group) == SlotGroupStringId;
}
