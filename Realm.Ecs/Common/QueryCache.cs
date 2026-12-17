using Realm.Ecs.Components.Abilities;
using Realm.Ecs.Components.Combat;
using Realm.Ecs.Components.Core;
using Realm.Ecs.Components.Movement;
using Realm.Ecs.Components.Resources;
using Realm.Ecs.Components.Stats;
using Realm.Ecs.Components.Tags;
using Realm.Ecs.Components.Terrain;
using Realm.Ecs.Services;

namespace Realm.Ecs.Common;

/// <summary>
///     The queries the simulation and its services repeat every tick. Each description is built once when the type is
///     loaded and then shared, so no tick pays to walk generic type arguments again.
/// </summary>
public static class QueryCache
{
	/// <summary>Every entity that carries a stat modifier.</summary>
	public static readonly QueryDescription AllStatModifierQuery = new QueryDescription().WithAll<StatModifier>();
	/// <summary>Every placed entity that has a definition, which covers units, buildings, props and resource nodes.</summary>
	public static readonly QueryDescription AllPositionAndDefinitionIdQuery = new QueryDescription().WithAll<Position, DefinitionId>();
	/// <summary>Entities whose latest description is waiting to be published to the client.</summary>
	public static readonly QueryDescription AllLatestDescriptionQuery = new QueryDescription().WithAll<LatestDescription>();
	/// <summary>Living units with a move order and the movement stats one tick of steering reads.</summary>
	public static readonly QueryDescription AllPositionAndMoveToAndMovementStatsNoneDeadQuery = new QueryDescription().WithAll<Position, MoveTo, MovementStats>().WithNone<Dead>();
	/// <summary>Living placed entities that have a definition.</summary>
	public static readonly QueryDescription AllPositionAndDefinitionIdNoneDeadQuery = new QueryDescription().WithAll<Position, DefinitionId>().WithNone<Dead>();
	/// <summary>The terrain entity of a world that is open in the editor, which carries both terrain and editor state.</summary>
	public static readonly QueryDescription AllTerrainStateAndEditorStateQuery = new QueryDescription().WithAll<TerrainState, EditorState>();
	/// <summary>Unit spawn requests that a tick still has to turn into units.</summary>
	public static readonly QueryDescription AllUnitSpawnRequestQuery = new QueryDescription().WithAll<UnitSpawnRequest>();
	/// <summary>Prop spawn requests that a tick still has to turn into props.</summary>
	public static readonly QueryDescription AllPropSpawnRequestQuery = new QueryDescription().WithAll<PropSpawnRequest>();
	/// <summary>Decal spawn requests that a tick still has to turn into decals.</summary>
	public static readonly QueryDescription AllDecalSpawnRequestQuery = new QueryDescription().WithAll<DecalSpawnRequest>();
	/// <summary>Entities that hold shroud state.</summary>
	public static readonly QueryDescription AllShroudStateQuery = new QueryDescription().WithAll<ShroudState>();
	/// <summary>Living units that reveal shroud around them, so the shroud tick knows every vision source.</summary>
	public static readonly QueryDescription AllShroudVisionSourceQuery = new QueryDescription().WithAll<Position, UnitOwnerPlayer>().WithNone<Dead>();
	/// <summary>The entity that carries the world's weather state.</summary>
	public static readonly QueryDescription AllWeatherStateQuery = new QueryDescription().WithAll<WeatherState>();
	/// <summary>Every owned entity that has health, including the dead, for totals a player's score reads.</summary>
	public static readonly QueryDescription AllHealthAndOwnerQuery = new QueryDescription().WithAll<Health, Owner>();
	/// <summary>Living owned entities with a position, whatever else they carry.</summary>
	public static readonly QueryDescription AllPositionAndOwnerNoneDeadQuery = new QueryDescription().WithAll<Position, Owner>().WithNone<Dead>();
	/// <summary>Living owned entities whose health bars are published to clients.</summary>
	public static readonly QueryDescription AllPositionAndHealthAndOwnerNoneDeadQuery = new QueryDescription().WithAll<Position, Health, Owner>().WithNone<Dead>();
	/// <summary>Living owned attackers with no target, which is the pool auto-combat picks from.</summary>
	public static readonly QueryDescription AllPositionAndAttackAndOwnerNoneAttackTargetAndDeadQuery = new QueryDescription().WithAll<Position, Attack, Owner>().WithNone<AttackTarget, Dead>();
	/// <summary>Living owned attackers that already hold an attack target.</summary>
	public static readonly QueryDescription AllPositionAndAttackAndAttackTargetAndOwnerNoneDeadQuery = new QueryDescription().WithAll<Position, Attack, AttackTarget, Owner>().WithNone<Dead>();
	/// <summary>Living owned attackers that hold a healing target instead of an attack target.</summary>
	public static readonly QueryDescription AllPositionAndAttackAndHealingTargetAndOwnerNoneDeadQuery = new QueryDescription().WithAll<Position, Attack, HealingTarget, Owner>().WithNone<Dead>();
	/// <summary>The single entity that carries the world's own state.</summary>
	public static readonly QueryDescription AllWorldStateQuery = new QueryDescription().WithAll<WorldState>();
	/// <summary>Entities that track whether they are under attack.</summary>
	public static readonly QueryDescription AllCombatAlertStateQuery = new QueryDescription().WithAll<CombatAlertState>();
	/// <summary>Living entities with health, owned or neutral, which covers every damageable body on the map.</summary>
	public static readonly QueryDescription AllPositionAndHealthNoneDeadQuery = new QueryDescription().WithAll<Position, Health>().WithNone<Dead>();
	/// <summary>Entities that carry the state that maps server-owned ids to network ids.</summary>
	public static readonly QueryDescription AllNetworkMappingStateQuery = new QueryDescription().WithAll<NetworkMappingState>();
	/// <summary>Entities that carry both replay state and a network mapping, so a replay can resolve ids.</summary>
	public static readonly QueryDescription AllReplayStateAndNetworkMappingStateQuery = new QueryDescription().WithAll<ReplayState, NetworkMappingState>();
	/// <summary>Owned entities with a definition and a position, used where ownership is needed but health is not.</summary>
	public static readonly QueryDescription AllDefinitionIdAndPositionAndOwnerQuery = new QueryDescription().WithAll<DefinitionId, Position, Owner>();
	/// <summary>The entity that carries a world's terrain.</summary>
	public static readonly QueryDescription AllTerrainStateQuery = new QueryDescription().WithAll<TerrainState>();
	/// <summary>Entities that hold replay state.</summary>
	public static readonly QueryDescription AllReplayStateQuery = new QueryDescription().WithAll<ReplayState>();
	/// <summary>The entity that carries the world's network state.</summary>
	public static readonly QueryDescription AllNetworkStateQuery = new QueryDescription().WithAll<NetworkState>();
	/// <summary>Living owned attackers that are not buildings, so units only, for order handling that buildings skip.</summary>
	public static readonly QueryDescription AllAttackAndOwnerNoneDeadAndBuildingQuery = new QueryDescription().WithAll<Attack, Owner>().WithNone<Dead, Building>();
	/// <summary>Living owned entities with resistances, which the damage pass reads to mitigate a hit.</summary>
	public static readonly QueryDescription AllResistancesAndOwnerNoneDeadQuery = new QueryDescription().WithAll<Resistances, Owner>().WithNone<Dead>();
	/// <summary>The entity that carries the local input state.</summary>
	public static readonly QueryDescription AllInputStateQuery = new QueryDescription().WithAll<InputState>();
	/// <summary>Living owned buildings with a position, which the production and construction ticks walk.</summary>
	public static readonly QueryDescription AllBuildingAndOwnerAndPositionNoneDeadQuery = new QueryDescription().WithAll<Building, Owner, Position>().WithNone<Dead>();
	/// <summary>Living owned units that can move, which excludes every building.</summary>
	public static readonly QueryDescription AllOwnerAndMovableNoneDeadAndBuildingQuery = new QueryDescription().WithAll<Owner, Movable>().WithNone<Dead, Building>();
	/// <summary>Every living owned building.</summary>
	public static readonly QueryDescription AllOwnerAndBuildingNoneDeadQuery = new QueryDescription().WithAll<Owner, Building>().WithNone<Dead>();
	/// <summary>Every living entity a player owns.</summary>
	public static readonly QueryDescription AllOwnerNoneDeadQuery = new QueryDescription().WithAll<Owner>().WithNone<Dead>();
	/// <summary>Every living entity that has a position.</summary>
	public static readonly QueryDescription AllPositionNoneDeadQuery = new QueryDescription().WithAll<Position>().WithNone<Dead>();
	/// <summary>Living owned units that carry an inventory, which excludes every building.</summary>
	public static readonly QueryDescription AllPositionAndOwnerAndInventoryNoneDeadAndBuildingQuery = new QueryDescription().WithAll<Position, Owner, Inventory>().WithNone<Dead, Building>();
	/// <summary>Living gatherers with a position, which the resource economy ticks.</summary>
	public static readonly QueryDescription AllPositionAndGathererNoneDeadQuery = new QueryDescription().WithAll<Position, Gatherer>().WithNone<Dead>();
	/// <summary>Living entities that hold a player's resources.</summary>
	public static readonly QueryDescription AllPlayerResourcesNoneDeadQuery = new QueryDescription().WithAll<PlayerResources>().WithNone<Dead>();
	/// <summary>Living props that are resource nodes a gatherer can harvest.</summary>
	public static readonly QueryDescription AllPositionAndResourceNodeAndPropIdentityQuery = new QueryDescription().WithAll<Position, ResourceNode, PropIdentity>().WithNone<Dead>();
	/// <summary>Living owned entities with a definition and a position, which the roster publishes.</summary>
	public static readonly QueryDescription AllPositionAndDefinitionIdAndOwnerNoneDeadQuery = new QueryDescription().WithAll<Position, DefinitionId, Owner>().WithNone<Dead>();
	/// <summary>Living entities that carry buffs.</summary>
	public static readonly QueryDescription AllBuffsNoneDeadQuery = new QueryDescription().WithAll<Buffs>().WithNone<Dead>();
	/// <summary>Living entities that carry buff state.</summary>
	public static readonly QueryDescription AllBuffStateNoneDeadQuery = new QueryDescription().WithAll<BuffState>().WithNone<Dead>();
	/// <summary>Living patrolling units that hold no attack target, so the patrol tick can look for one.</summary>
	public static readonly QueryDescription AllPatrolAndPositionNoneDeadAndAttackTargetQuery = new QueryDescription().WithAll<Patrol, Position>().WithNone<Dead, AttackTarget>();
	/// <summary>Living units that follow another unit.</summary>
	public static readonly QueryDescription AllFollowAndPositionNoneDeadQuery = new QueryDescription().WithAll<Follow, Position>().WithNone<Dead>();
	/// <summary>Every entity that carries attack data, dead or alive.</summary>
	public static readonly QueryDescription AllAttackQuery = new QueryDescription().WithAll<Attack>();
	/// <summary>Every living entity that has health.</summary>
	public static readonly QueryDescription AllHealthNoneDeadQuery = new QueryDescription().WithAll<Health>().WithNone<Dead>();
	/// <summary>Living entities whose mana regenerates, which the mana tick walks.</summary>
	public static readonly QueryDescription AllManaAndManaRegenNoneDeadQuery = new QueryDescription().WithAll<Mana, ManaRegen>().WithNone<Dead>();
	/// <summary>Entities with a production queue, dead or alive, so a destroyed producer still stops its queue.</summary>
	public static readonly QueryDescription AllProductionQueueQuery = new QueryDescription().WithAll<ProductionQueue>();
	/// <summary>Living units that know their player owner and their definition.</summary>
	public static readonly QueryDescription AllUnitOwnerPlayerAndDefinitionIdNoneDeadQuery = new QueryDescription().WithAll<UnitOwnerPlayer, DefinitionId>().WithNone<Dead>();
	/// <summary>Living units with a position and a player owner, which per-player views filter from.</summary>
	public static readonly QueryDescription AllPositionAndUnitOwnerPlayerNoneDeadQuery = new QueryDescription().WithAll<Position, UnitOwnerPlayer>().WithNone<Dead>();
	/// <summary>Living units with a previewed move order, which the client-side facing preview advances.</summary>
	public static readonly QueryDescription AllPositionAndPreviewMoveToAndMovementStatsNoneDeadQuery = new QueryDescription().WithAll<Position, PreviewMoveTo, MovementStats>().WithNone<Dead>();
	/// <summary>Entities that hold a previewed move order.</summary>
	public static readonly QueryDescription AllPreviewMoveToQuery = new QueryDescription().WithAll<PreviewMoveTo>();
	/// <summary>Production queues of player-owned units, which is what every queue in a match is.</summary>
	public static readonly QueryDescription AllProductionQueueAndUnitOwnerPlayerQuery = new QueryDescription().WithAll<ProductionQueue, UnitOwnerPlayer>();
	/// <summary>Entities that track a cooldown per spell.</summary>
	public static readonly QueryDescription AllSpellCooldownsQuery = new QueryDescription().WithAll<SpellCooldowns>();
	/// <summary>Entities that track cooldowns.</summary>
	public static readonly QueryDescription AllCooldownsQuery = new QueryDescription().WithAll<Cooldowns>();
	/// <summary>Every entity that has a position, dead or alive.</summary>
	public static readonly QueryDescription AllPositionQuery = new QueryDescription().WithAll<Position>();
	/// <summary>Every prop with a position, dead or alive.</summary>
	public static readonly QueryDescription AllPropIdentityAndPositionQuery = new QueryDescription().WithAll<PropIdentity, Position>();
	/// <summary>Living props with a position.</summary>
	public static readonly QueryDescription AllPropIdentityAndPositionNoneDeadQuery = new QueryDescription().WithAll<PropIdentity, Position>().WithNone<Dead>();
	/// <summary>Living buildings with a position.</summary>
	public static readonly QueryDescription AllBuildingAndPositionNoneDeadQuery = new QueryDescription().WithAll<Building, Position>().WithNone<Dead>();
	/// <summary>Every decal with a position.</summary>
	public static readonly QueryDescription AllDecalIdentityAndPositionQuery = new QueryDescription().WithAll<DecalIdentity, Position>();
	/// <summary>Every entity with a position and a collision radius, which obstacle queries walk.</summary>
	public static readonly QueryDescription AllPositionAndCollisionRadiusQuery = new QueryDescription().WithAll<Position, CollisionRadius>();
	/// <summary>Living props that occupy space, so pathing and placement treat them as obstacles.</summary>
	public static readonly QueryDescription AllPositionAndCollisionRadiusAndPropIdentityNoneDeadQuery = new QueryDescription().WithAll<Position, CollisionRadius, PropIdentity>().WithNone<Dead>();
	/// <summary>Living buildings that occupy space, so pathing and placement treat them as obstacles.</summary>
	public static readonly QueryDescription AllPositionAndCollisionRadiusAndBuildingNoneDeadQuery = new QueryDescription().WithAll<Position, CollisionRadius, Building>().WithNone<Dead>();
	/// <summary>Living units that are working on a build task.</summary>
	public static readonly QueryDescription AllPositionAndBuildTaskNoneDeadQuery = new QueryDescription().WithAll<Position, BuildTask>().WithNone<Dead>();
	/// <summary>Living owned buildings that are still under construction.</summary>
	public static readonly QueryDescription AllBuildingAndConstructionStateAndOwnerNoneDeadQuery = new QueryDescription().WithAll<Building, ConstructionState, Owner>().WithNone<Dead>();
	/// <summary>Living entities that hold a build queue of placements.</summary>
	public static readonly QueryDescription AllBuildQueueNoneDeadQuery = new QueryDescription().WithAll<BuildQueue>().WithNone<Dead>();
	/// <summary>Living owned units with no order at all, which an attack near them can wake.</summary>
	public static readonly QueryDescription AllIdleMovableQuery = new QueryDescription().WithAll<Owner, Movable>().WithNone<Dead, Building, MoveTo, AttackTarget, AttackMove, Patrol, Follow, HealingTarget>();
	/// <summary>Living units that walk a computed path towards a move order.</summary>
	public static readonly QueryDescription AllPositionAndMoveToAndPathFollowNoneDeadQuery = new QueryDescription().WithAll<Position, MoveTo, PathFollow>().WithNone<Dead>();
	/// <summary>Living owned units whose abilities may autocast, which the autocast tick drives.</summary>
	public static readonly QueryDescription AllAutoCastQuery = new QueryDescription().WithAll<AutoCastState, Position, DefinitionId, Owner>().WithNone<Dead>();
	/// <summary>Living owned units that look for targets on their own, which the auto-combat tick drives.</summary>
	public static readonly QueryDescription AllAutoCombatQuery = new QueryDescription().WithAll<AutoCombatState, Position, Owner>().WithNone<Dead>();
	/// <summary>Loot lying on the ground, which a unit can pick up.</summary>
	public static readonly QueryDescription AllGroundLootAndPositionQuery = new QueryDescription().WithAll<GroundLoot, Position>();
}