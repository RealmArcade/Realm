using System;

namespace Realm.Ecs.Services;

/// <summary>
///     One match worth of simulation state: the world, its services and the tuning a map loaded. It is constructed per
///     match and owned by whoever runs the simulation, so the authoritative process and a client each get their own
///     instance instead of sharing one static world. Nothing here is static, so two contexts can exist in one process
///     without one naming the other's world.
/// </summary>
public class SimulationContext : IDisposable
{
	/// <summary>The component storage this match simulates in, and the only world these services read or write.</summary>
	public EcsWorld World { get; private set; }

	/// <summary>
	///     The entity that carries the world's shared state, such as the terrain and the player entities, or
	///     <see cref="Entity.Null" /> until a match builds one.
	/// </summary>
	public Entity WorldEntity { get; set; } = Entity.Null;

	/// <summary>Whether the match has reached its end condition, after which the world stops stepping.</summary>
	public bool IsGameOver { get; set; }

	/// <summary>The name of the map this match runs, which its scripts are logged under.</summary>
	public string ActiveMapName { get; set; } = "";

	/// <summary>The definitions the loaded map registered: units, abilities, upgrades, items and their stats.</summary>
	public DefinitionManager DefinitionManager { get; private set; }

	/// <summary>The attack and ability stepping this match's fights run through.</summary>
	public CombatService CombatService { get; private set; }

	/// <summary>The movement stepping that moves bodies and applies the orders that move them.</summary>
	public MovementService MovementService { get; private set; }

	/// <summary>The movement and pathfinding service, which plans routes against the baked navmesh.</summary>
	public MovementAndPathfindingService MovementPathfindingService { get; private set; }

	/// <summary>The pathfinder a single-threaded caller plans with, sharing no state with the parallel pathfinders.</summary>
	public NavMeshPathfinder NavMeshPathfinder { get; private set; }

	/// <summary>The harvesting and placement rules this match runs under, as its map scripts declared them.</summary>
	public MapRulesCatalog MapRules { get; private set; }
	/// <summary>The stockpile reads and writes this match's player resources go through.</summary>
	public PlayerResourceService PlayerResourceService { get; private set; }

	/// <summary>The stat values this match's units are computed by, including what a map's formulas add.</summary>
	public StatService StatService { get; private set; }

	/// <summary>The services that bake and carve the navmesh the terrain is walked on.</summary>
	public TerrainNavMeshService TerrainNavMeshService { get; private set; }

	/// <summary>The harvesting and production stepping this match's resources run through.</summary>
	public ResourceEconomyService ResourceEconomyService { get; private set; }

	/// <summary>The damage resolution and targeting this match's fights run through.</summary>
	public CombatAndDamageService CombatDamageService { get; private set; }

	/// <summary>
	///     The evaluator a map's WASM scripts are called through. Only an authoritative context has one: a client never
	///     runs map scripts, so its context leaves this null and the stat pipeline skips formula modifiers.
	/// </summary>
	public IWasmEvaluationEngine? EvaluationEngine { get; set; }

	/// <summary>
	///     The active stat tuning. Replaced when a map loads its own <c>CombatTuning</c> block, so a map that authors
	///     nothing is tuned exactly like the engine defaults.
	/// </summary>
	public CombatTuning ActiveCombatTuning { get; set; } = CombatTuning.Default;

	/// <summary>The active damage-resolution config, including the damage/armor matrix.</summary>
	public CombatConfig ActiveCombatConfig { get; set; } = new();

	/// <summary>
	///     Whether this match hides anything from anyone. A match that has been told not to shroud stops advancing
	///     visibility altogether, which is what a map wants when every player is meant to see the whole board.
	/// </summary>
	public bool ShroudDisabled { get; set; }

	/// <summary>
	///     Whether this match lets a player cheat. A development match does, so a cheat a player typed is applied by the
	///     process that owns the world rather than by the screen that asked for it.
	/// </summary>
	public bool CheatsEnabled { get; set; }

	/// <summary>
	///     The player slot that hosts this match, or zero when nobody does. A lobby names the seat it lets administer the
	///     match, and a match one person plays against the computer hosts itself; an exported server started from a roster
	///     has no host, so a script that keeps an administrative command to the host refuses it there.
	/// </summary>
	public int HostPlayerSlot { get; set; }

	/// <summary>Whether construction runs at the rate a cheat asked for rather than the map's own production times.</summary>
	public bool FastBuildEnabled { get; set; }

	/// <summary>Whether a cast still spends its mana and starts its cooldown, which a cheat can waive.</summary>
	public bool UnlimitedPowerEnabled { get; set; }

	/// <summary>
	///     Builds an empty world and every service that runs in it. A match is loaded into this context rather than by
	///     building a context around it, so a process can reset one match into another without new services.
	/// </summary>
	public SimulationContext()
	{
		World = new EcsWorld { Context = this };
		DefinitionManager = new DefinitionManager();
		CombatService = new CombatService(this);
		MovementService = new MovementService(this);
		MovementPathfindingService = new MovementAndPathfindingService(this);
		NavMeshPathfinder = new NavMeshPathfinder();
		MapRules = new MapRulesCatalog();
		StatService = new StatService(this);
		TerrainNavMeshService = new TerrainNavMeshService(this);
		ResourceEconomyService = new ResourceEconomyService(this);
		CombatDamageService = new CombatAndDamageService(this);
		PlayerResourceService = new PlayerResourceService();
	}

	/// <summary>
	///     The entity that owns a player slot this match, or <see cref="Entity.Null" /> when the slot has no live owner.
	///     Player assignment lands in the world's mapping state as the match is built, so every system that has to turn a
	///     player index into an entity asks here rather than reaching for a process-wide one.
	/// </summary>
	public Entity GetPlayerEntity(int playerSlot)
	{
		if (playerSlot < 0 || WorldEntity == Entity.Null || !World.IsAlive(WorldEntity)) return Entity.Null;
		if (!World.Has<NetworkMappingState>(WorldEntity)) return Entity.Null;

		Entity[]? playerEntities = World.Get<NetworkMappingState>(WorldEntity).PlayerEntities;
		if (playerEntities == null || playerSlot >= playerEntities.Length) return Entity.Null;

		Entity player = playerEntities[playerSlot];
		return player != Entity.Null && World.IsAlive(player) ? player : Entity.Null;
	}

	/// <summary>
	///     The player slot an entity owns a player for, or nothing when the entity is not one of this match's players.
	///     It is the reverse of <see cref="GetPlayerEntity" />, so a system holding only an owner entity can name the
	///     slot whose rules apply to it.
	/// </summary>
	public int PlayerSlotForEntity(Entity playerEntity)
	{
		if (playerEntity == Entity.Null || WorldEntity == Entity.Null) return -1;
		if (!World.IsAlive(WorldEntity) || !World.Has<NetworkMappingState>(WorldEntity)) return -1;

		Entity[]? playerEntities = World.Get<NetworkMappingState>(WorldEntity).PlayerEntities;
		if (playerEntities == null) return -1;

		for (int slot = 0; slot < playerEntities.Length; slot++)
		{
			if (playerEntities[slot] == playerEntity) return slot;
		}

		return -1;
	}

	/// <summary>
	///     Clears the match state a reload replaces while keeping the same world and services, which is what starting a
	///     second match without restarting the process needs.
	/// </summary>
	public void ResetForMatch()
	{
		WorldEntity = Entity.Null;
		MapRules = new MapRulesCatalog();
		IsGameOver = false;
		ActiveMapName = "";
		ActiveCombatTuning = CombatTuning.Default;
		ActiveCombatConfig = new CombatConfig();
		ShroudDisabled = false;
		FastBuildEnabled = false;
		UnlimitedPowerEnabled = false;
	}

	/// <summary>Releases the world this context simulated in, after which the context is no longer usable.</summary>
	public void Dispose()
	{
		WorldEntity = Entity.Null;
		IsGameOver = false;
		ActiveMapName = "";
		ActiveCombatTuning = CombatTuning.Default;
		ActiveCombatConfig = new CombatConfig();
		EvaluationEngine = null;
		World?.Dispose();
	}
}
