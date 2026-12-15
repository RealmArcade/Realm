using System.Numerics;


namespace Realm.MapAPI;


/// <summary>
/// Defines the safe, public API exposed to map scripts to interact with the game engine.
/// </summary>
public partial interface IGameAPI
{
	/// <summary>
	/// Adds an item archetype to the specified unit's inventory. An item granted this way is bound to the unit that
	/// received it: it stays with that unit and cannot be put down, unlike an item collected from the ground.
	/// </summary>
	/// <param name="unit">The unit identifier.</param>
	/// <param name="itemId">The item definition identifier.</param>
	/// <returns>True if added successfully; otherwise, false.</returns>
	bool AddItemToUnit(UnitId unit, string itemId);

	/// <summary>
	/// Adds an item archetype to the specified unit's inventory with a stack of the given charge count. The granted
	/// pieces are bound to the unit that received them, so they cannot be put down.
	/// </summary>
	/// <param name="unit">The unit identifier.</param>
	/// <param name="itemId">The item definition identifier.</param>
	/// <param name="charges">The number of stacked charges to grant; values below one are treated as one.</param>
	/// <returns>True if added successfully; otherwise, false.</returns>
	bool AddItemToUnitWithCharges(UnitId unit, string itemId, int charges);

	/// <summary>
	/// Removes an item archetype from the specified unit's inventory.
	/// </summary>
	/// <param name="unit">The unit identifier.</param>
	/// <param name="itemId">The item definition identifier.</param>
	/// <returns>True if removed successfully; otherwise, false.</returns>
	bool RemoveItemFromUnit(UnitId unit, string itemId);

	/// <summary>
	/// Returns true if the specified unit's inventory carries the item.
	/// </summary>
	/// <param name="unit">The unit identifier.</param>
	/// <param name="itemId">The item definition identifier.</param>
	/// <returns>True if carried; otherwise, false.</returns>
	bool UnitHasItem(UnitId unit, string itemId);

	/// <summary>
	/// Retrieves the item archetype identifiers currently held in the unit's inventory, naming each item once even when
	/// its charges spill across several slots.
	/// </summary>
	/// <param name="unit">The unit identifier.</param>
	/// <returns>A read-only collection of the distinct item archetype identifiers, in the order they were first carried.</returns>
	/// <remarks>
	/// Read the number of charges of a named item with <see cref="GetUnitItemCharges" />: the total it holds, not what one
	/// slot of it holds, so copying a unit's items is a walk over this list and one charge read per entry.
	/// </remarks>
	IReadOnlyList<string> GetUnitItems(UnitId unit);

	/// <summary>
	/// Returns the stacked charge count of an item in the specified unit's inventory.
	/// </summary>
	/// <param name="unit">The unit identifier.</param>
	/// <param name="itemId">The item definition identifier.</param>
	/// <returns>The charge count, or zero when the unit does not carry the item.</returns>
	int GetUnitItemCharges(UnitId unit, string itemId);

	/// <summary>
	/// Sets the stacked charge count of an item in the specified unit's inventory and reapplies its grants.
	/// </summary>
	/// <param name="unit">The unit identifier.</param>
	/// <param name="itemId">The item definition identifier.</param>
	/// <param name="charges">The new charge count; zero removes the item's grants.</param>
	void SetUnitItemCharges(UnitId unit, string itemId, int charges);

	/// <summary>
	/// States whether units of one type may be given a consumable, which is how a map keeps the potions or elixirs it
	/// sells off the units that only look like the ones they are meant for. A purchase aims at the nearest unit of the
	/// buyer's within the item's purchase range: when that unit's type refuses consumables the order is refused rather
	/// than handed to some other unit the player did not point at. Every type accepts consumables unless its map says
	/// otherwise, so a map that never calls this sells its consumables exactly as it did before.
	/// </summary>
	/// <param name="unitTypeId">The unit definition identifier the rule applies to, matched exactly and case-insensitively.</param>
	/// <param name="receives">Whether units of that type accept a consumable.</param>
	void SetUnitTypeReceivesConsumables(string unitTypeId, bool receives);

	/// <summary>
	/// Returns the inventory slot index an item-targeted ability was aimed at when the cast being handled was made.
	/// </summary>
	/// <remarks>
	/// Read this inside the <see cref="OnSpellCast" /> handler of an ability whose metadata sets its target type to
	/// <c>item</c>. The index counts from zero in the order the inventory lists its items, which is the order the
	/// inventory slots are drawn in, and matches <see cref="GetUnitItems" /> while each carried item fills one slot.
	/// The answer is <c>-1</c> when the cast was not aimed at an inventory slot, including every cast of an ability
	/// that aims elsewhere.
	/// </remarks>
	/// <param name="caster">The unit that is casting the ability.</param>
	/// <returns>The zero-based inventory slot index, or <c>-1</c> when the cast named no slot.</returns>
	int GetSpellTargetInventorySlot(UnitId caster);

	/// <summary>
	/// Returns true if the specified unit currently has an active buff with the given identifier.
	/// </summary>
	/// <param name="unit">The unit identifier.</param>
	/// <param name="buffId">The buff identifier.</param>
	/// <returns>True if active; otherwise, false.</returns>
	bool UnitHasBuff(UnitId unit, string buffId);

	/// <summary>
	/// Sets how many of the unit's inventory slots are unlocked, which is how a map grows a unit's carrying room as the
	/// unit grows in rank.
	/// </summary>
	/// <remarks>
	/// An unlocked slot is one the unit may fill. Slots above the number are drawn locked on the unit's inventory plate
	/// and refuse an item, so a unit with two unlocked slots of six carries two item kinds and shows that the rest are
	/// not yet earned. The match's inventory slot rule is the ceiling, and the storage the inventory owns caps the number
	/// as well. A value of zero locks every slot, so the unit carries nothing and the lock shows on every slot. A unit
	/// that carries no inventory gains one, so a map may state the count before it hands over an item. The count lives on
	/// the unit entity, so it follows the unit through level changes and element swaps and is gone when the entity is
	/// destroyed.
	/// </remarks>
	/// <param name="unit">The unit whose slots are unlocked.</param>
	/// <param name="slots">The number of slots to unlock, from zero to the storage the inventory owns.</param>
	void SetUnitInventorySlots(UnitId unit, int slots);
}
