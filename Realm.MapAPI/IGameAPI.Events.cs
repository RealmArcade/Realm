using System.Numerics;


namespace Realm.MapAPI;


/// <summary>
/// Defines the safe, public API exposed to map scripts to interact with the game engine.
/// </summary>
public partial interface IGameAPI
{
	/// <summary>
	/// Triggered when a unit is spawned in the game world.
	/// </summary>
	event Action<UnitId>? OnUnitCreated;

	/// <summary>
	/// Triggered when a unit dies. Passes the dying unit and the killer unit if available.
	/// </summary>
	event Action<UnitId, UnitId>? OnUnitDied;

	/// <summary>
	/// Triggered when a unit takes damage. Passes the victim unit, the attacker unit, and the damage amount.
	/// </summary>
	event Action<UnitId, UnitId, float>? OnUnitDamaged;

	/// <summary>
	/// Triggered when a unit is hit, passing the damage the blow carried before the victim's resistances reduced it.
	/// </summary>
	/// <remarks>
	/// A rule that weighs how much a side is contributing to a fight reads this rather than
	/// <see cref="OnUnitDamaged" />, because damage that lands is what the victim's armour and magic resistance decide
	/// and would let a heavily armoured target absorb participation. Both events describe the same blow, this one first.
	/// </remarks>
	event Action<UnitId, UnitId, float>? OnUnitDamagedBeforeMitigation;

	/// <summary>
	/// Triggered when a unit casts or channels a spell. Passes the caster unit, the spell ID, the target position, and the
	/// unit or building the spell was aimed at.
	/// </summary>
	/// <remarks>
	/// The last argument is the entity under the cursor when the order was given, which is <see cref="UnitId.Invalid" />
	/// for a spell aimed at open ground or fired without aiming. It is the unit itself rather than a position, so a map
	/// that acts on the click - a swap that moves the tower pointed at - reads what the player chose instead of guessing
	/// from whatever is closest to where the ground was hit.
	/// </remarks>
	event Action<UnitId, string, Vector3, UnitId>? OnSpellCast;

	/// <summary>
	/// Triggered when a projectile an ability fired as its own visual reaches the point the ability was cast at, which
	/// is when the ability's effect belongs on the ground rather than on the click. Only abilities whose template names
	/// a projectile raise this, so the shots of ordinary attacks cost nothing.
	/// </summary>
	/// <remarks>
	/// The arguments are the caster, the ability whose projectile landed, the point the ability was cast at, and the
	/// player that owned the caster when it was cast. The caster may have moved or died during the flight.
	/// </remarks>
	event Action<UnitId, string, Vector3, int>? OnSpellImpact;

	/// <summary>
	/// Triggered once for a move order that has ended, with the unit, the destination's world X, the destination's world
	/// Z, and the outcome as a <see cref="MoveOrderResult"/>: <see cref="MoveOrderResult.Arrived"/> when the unit stopped
	/// within two world units of the destination, and <see cref="MoveOrderResult.StoppedShort"/> when it stopped anywhere
	/// else, including when no route to that destination could be planned.
	/// </summary>
	/// <remarks>
	/// An order that <see cref="TryIssueMoveOrder"/> refused raises nothing, because it never replaced the order the unit
	/// already held. The Y coordinate is left out because a ground order is judged on the ground plane.
	/// </remarks>
	event Action<UnitId, float, float, int>? OnMoveOrderSettled;

	/// <summary>
	/// Triggered when a player types a chat message. Passes the message and the slot of the player who typed it, which is
	/// what a console command is judged by.
	/// </summary>
	event Action<string, int>? OnPlayerChatMessage;

	/// <summary>
	/// Triggered when the player selects a unit.
	/// </summary>
	event Action<UnitId>? OnUnitSelected;

	/// <summary>
	/// Triggered after a consumable is bound to a unit or purged from one. The engine sells the
	/// purchase; this event is where the map switches on the behaviour the consumable grants.
	/// </summary>
	/// <remarks>
	/// The arguments are the unit that now carries the consumable (or just lost it) and the attached consumable's
	/// template id, which is empty when the slot was cleared.
	/// </remarks>
	event Action<UnitId, string>? OnConsumableChanged;

	/// <summary>
	/// Retrieves the consumable attached to a unit in the given slot group.
	/// </summary>
	/// <param name="unit">The unit to inspect.</param>
	/// <param name="slotGroup">The authored slot group, for example "elixir".</param>
	/// <returns>The consumable's template id, or an empty string when the unit carries none.</returns>
	string GetUnitConsumable(UnitId unit, string slotGroup)
	{
		return string.Empty;
	}

	/// <summary>
	/// Triggered when a unit attacks another unit. Passes the attacker unit and the target unit.
	/// </summary>
	event Action<UnitId, UnitId>? OnUnitAttacked;

	/// <summary>
	/// Triggered when a ground loot item is collected by a unit. Passes the collected loot item and the collecting unit.
	/// </summary>
	event Action<LootItemId, UnitId>? OnLootItemCollected;
}
