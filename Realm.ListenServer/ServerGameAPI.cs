using System.Numerics;
using Realm.Ecs;
using Realm.Ecs.Common;
using Realm.Ecs.Components.Combat;
using Realm.Ecs.Components.Core;
using Realm.Ecs.Components.Meta;
using Realm.Ecs.Components.Movement;
using Realm.Ecs.Components.Resources;
using Realm.Ecs.Components.Stats;
using Realm.Ecs.Components.Tags;
using Realm.Ecs.Services;
using Realm.Shared.Maps;
using Realm.Shared.Metadata;
using Realm.Shared.Network;
using Realm.Shared.Simulation;
using Realm.MapAPI;

namespace Realm.ListenServer;

public partial class ServerGameAPI : IGameAPI, IDisposable
{
	private readonly SimulationContext _context;
	private readonly LoadedMap _map;
	private readonly ServerLog _log;
	private readonly ServerPresentationQueue _presentation;
	private readonly ServerMatchPaths _paths;
	private readonly ServerLocalization _localization;
	private readonly ServerSavedData _savedData;
	private readonly ServerTechLevels _techLevels;
	private readonly ServerBots _bots;
	private readonly AbilityEffectRunner _effects;
	private readonly MatchPlacementService _placements;

	/// <summary>
	///     The board coordinate each team begins inside, as the lobby's map seated them. It outranks the board's own
	///     per-slot anchors for a team it names, so a side that shares ground needs nothing from the slot anchors.
	/// </summary>
	private readonly string?[] _teamSpawnCoordinates;
	private readonly PlayerId[] _activePlayersBuffer = new PlayerId[ScriptPlayersState.SlotCount];
	private int _countingScratch;

	public ServerGameAPI(LoadedMap map, ServerLog log, ServerPresentationQueue presentation, ItemGrantService items, GroundLootService loot, ServerMatchPaths paths, IReadOnlyList<string?>? teamSpawnCoordinates = null)
	{
		_map = map;
		_teamSpawnCoordinates = teamSpawnCoordinates == null ? Array.Empty<string?>() : CopyTeamSpawnCoordinates(teamSpawnCoordinates);
		_context = map.Simulation;
		_log = log;
		_presentation = presentation;
		_paths = paths;
		_localization = new ServerLocalization(paths, log);
		_savedData = new ServerSavedData(paths.DataDirectory, log);
		_steamCloud = new ServerSteamCloud(log);
		_techLevels = new ServerTechLevels(_context, map);
		_abilities = new ScriptAbilityRegistry(map.Catalog);
		_bots = new ServerBots(_context, paths.MapName, paths.DataDirectory, log);
		_bots.CustomActionExecuted = ForwardBotCustomAction;
		_placements = new MatchPlacementService(_context);
		_effects = new AbilityEffectRunner(_context, ArePlayersAllied, SpawnAbilitySummon);
		_effects.GatherRequested = RequestGatherAround;
		Items = items;
		Loot = loot;
		_countResourceNodes = CountResourceNodes;
		_countOwnedUnits = CountOwnedUnits;
		_collectOwnedUnits = CollectOwnedUnits;
		_collectIdleUnits = CollectIdleUnits;
		_collectResourceNodes = CollectResourceNodes;
	}

	public void Dispose() => _savedData.Dispose();

	private static string?[] CopyTeamSpawnCoordinates(IReadOnlyList<string?> teamSpawnCoordinates)
	{
		int length = Math.Min(teamSpawnCoordinates.Count, EcsSharedMemory.MAX_PLAYERS);
		var copy = new string?[length];
		for (int index = 0; index < length; index++) copy[index] = teamSpawnCoordinates[index];

		return copy;
	}

	public EcsWorld World => _context.World;

	public ServerLocalization Localization => _localization;

	public ServerTechLevels TechLevels => _techLevels;

	public ServerBots Bots => _bots;

	public ItemGrantService Items { get; }

	public GroundLootService Loot { get; }

	public MatchMetrics? Metrics { get; set; }

	public float GameElapsedTime
	{
		get
		{
			Entity worldEntity = _context.WorldEntity;
			if (worldEntity == Entity.Null || !_context.World.IsAlive(worldEntity)) return 0f;
			if (!_context.World.Has<WorldState>(worldEntity)) return 0f;

			return _context.World.Get<WorldState>(worldEntity).GameElapsedTime;
		}
	}

	public bool CheatsEnabled => _context.CheatsEnabled;

	public bool IsHost(int playerIndex) => playerIndex > 0 && playerIndex == _context.HostPlayerSlot;

	public int PlayerCount
	{
		get
		{
			if (!TryReadPlayersState(out ScriptPlayersState playersState)) return 1;

			int count = 0;
			for (int playerIndex = 0; playerIndex < ScriptPlayersState.SlotCount; playerIndex++)
			{
				if (playersState.Get(playerIndex).Active) count++;
			}

			return Math.Max(1, count);
		}
	}

	public int ResourceNodeCount
	{
		get
		{
			_countingScratch = 0;
			_context.World.Query(in ResourceNodeQuery, _countResourceNodes);
			return _countingScratch;
		}
	}

	public ReadOnlySpan<PlayerId> GetActivePlayers()
	{
		if (!TryReadPlayersState(out ScriptPlayersState playersState))
		{
			_activePlayersBuffer[0] = new PlayerId(0);
			return new ReadOnlySpan<PlayerId>(_activePlayersBuffer, 0, 1);
		}

		int count = 0;
		for (int playerIndex = 0; playerIndex < ScriptPlayersState.SlotCount; playerIndex++)
		{
			if (playersState.Get(playerIndex).Active) _activePlayersBuffer[count++] = new PlayerId(playerIndex);
		}

		return new ReadOnlySpan<PlayerId>(_activePlayersBuffer, 0, count);
	}

	public string GetPlayerName(int playerIndex)
	{
		if (TryReadPlayersState(out ScriptPlayersState playersState) && playersState.IsValidSlot(playerIndex))
		{
			string name = playersState.Get(playerIndex).Name;
			if (!string.IsNullOrEmpty(name)) return name;
		}

		return playerIndex == 0 ? "Neutral" : $"Player {playerIndex}";
	}

	/// <summary>
	///     Answers the faction the lobby seated this player as. A map that offers hero choices through its lobby script
	///     reads it to decide which hero that player enters the match with; a slot that holds no faction answers empty.
	/// </summary>
	public string GetPlayerFaction(int playerIndex)
	{
		if (!TryReadPlayersState(out ScriptPlayersState playersState) || !playersState.IsValidSlot(playerIndex)) return string.Empty;

		return playersState.Get(playerIndex).Faction ?? string.Empty;
	}

	/// <summary>
	///     Counts the buildings a player owns, including construction sites and buildings that were destroyed but are still
	///     standing, so a map can describe how much of its building supply a player has spent.
	/// </summary>
	public int GetPlayerBuildingCount(int playerIndex)
	{
		Entity playerEntity = _context.GetPlayerEntity(playerIndex);
		if (playerEntity == Entity.Null) return 0;

		return BuildingPlacementService.CountBuildingsOwnedBy(_context.World, new PlayerEntity(playerEntity));
	}

	/// <summary>
	///     Caps how many buildings a player may hold at once. A limit of zero leaves the slot unlimited, which is the
	///     default, and a placement that would exceed the cap is refused before its cost is charged.
	/// </summary>
	public void SetPlayerBuildingLimit(int playerIndex, int limit)
	{
		Entity playerEntity = _context.GetPlayerEntity(playerIndex);
		if (playerEntity == Entity.Null) return;

		if (limit <= 0)
		{
			_context.World.Remove<PlayerBuildingLimit>(playerEntity);
			return;
		}

		_context.World.SetOrAdd(playerEntity, new PlayerBuildingLimit(limit));
	}

	public Vector3 GetPlayerStartLocation(int playerIndex)
	{
		Entity playerEntity = _context.GetPlayerEntity(playerIndex);
		if (playerEntity == Entity.Null) return Vector3.Zero;
		if (!_context.World.TryGet<Position>(playerEntity, out Position position)) return Vector3.Zero;

		return position.Value;
	}

	public int GetPlayerTeam(int playerIndex)
	{
		if (!TryReadPlayersState(out ScriptPlayersState playersState) || !playersState.IsValidSlot(playerIndex)) return 0;
		return playersState.Get(playerIndex).Team;
	}

	public float GetPlayerGold(int playerIndex) => ReadPlayerResource(playerIndex, PlayerResourceKind.Gold);

	public float GetPlayerWood(int playerIndex) => ReadPlayerResource(playerIndex, PlayerResourceKind.Wood);

	public float GetPlayerStone(int playerIndex) => ReadPlayerResource(playerIndex, PlayerResourceKind.Stone);

	public void SetPlayerGold(int playerIndex, float amount)
	{
		ClearResourceRemainder(playerIndex, PlayerResourceKind.Gold);
		WritePlayerResource(playerIndex, PlayerResourceKind.Gold, amount);
	}

	public void SetPlayerWood(int playerIndex, float amount)
	{
		ClearResourceRemainder(playerIndex, PlayerResourceKind.Wood);
		WritePlayerResource(playerIndex, PlayerResourceKind.Wood, amount);
	}

	public void SetPlayerStone(int playerIndex, float amount)
	{
		ClearResourceRemainder(playerIndex, PlayerResourceKind.Stone);
		WritePlayerResource(playerIndex, PlayerResourceKind.Stone, amount);
	}

	public void AdjustPlayerGold(int playerIndex, float delta) => AdjustPlayerResource(playerIndex, PlayerResourceKind.Gold, delta);

	public void AdjustPlayerWood(int playerIndex, float delta) => AdjustPlayerResource(playerIndex, PlayerResourceKind.Wood, delta);

	public void AdjustPlayerStone(int playerIndex, float delta) => AdjustPlayerResource(playerIndex, PlayerResourceKind.Stone, delta);

	public void SetPlayerMaxPopulation(int playerIndex, int max) => _context.ResourceEconomyService.SetPlayerMaxPopulation(playerIndex, max);

	public void SetPlayerKills(int playerIndex, int kills)
	{
		MutatePlayersState(playerIndex, (ref ScriptPlayersState playersState, int slot) => playersState.SetKills(slot, kills));
	}

	public void SetPlayerActive(int playerIndex, bool active)
	{
		MutatePlayersState(playerIndex, (ref ScriptPlayersState playersState, int slot) => playersState.SetActive(slot, active));
	}

	public void SetPlayerTeam(int playerIndex, int teamIndex)
	{
		int teamNameStringId = StringRegistry.GetOrAdd(teamIndex == 0 ? "Neutral" : $"Team {teamIndex}");
		MutatePlayersState(playerIndex, (ref ScriptPlayersState playersState, int slot) => playersState.SetTeam(slot, teamIndex, teamNameStringId));

		Entity playerEntity = _context.GetPlayerEntity(playerIndex);
		if (playerEntity == Entity.Null) return;

		if (_context.World.Has<PlayerTeam>(playerEntity))
		{
			ref PlayerTeam playerTeam = ref _context.World.Get<PlayerTeam>(playerEntity);
			playerTeam.TeamIndex = teamIndex;
			playerTeam.TeamNameStringId = teamNameStringId;
			return;
		}

		_context.World.Add(playerEntity, new PlayerTeam(teamIndex, teamNameStringId));
	}

	public bool ArePlayersAllied(int playerIndex, int otherPlayerIndex)
	{
		if (playerIndex == otherPlayerIndex) return true;

		Entity worldEntity = _context.WorldEntity;
		if (worldEntity != Entity.Null && _context.World.IsAlive(worldEntity) && _context.World.Has<PlayerRelationshipMatrix>(worldEntity))
		{
			return _context.World.Get<PlayerRelationshipMatrix>(worldEntity).AreAllied(playerIndex, otherPlayerIndex);
		}

		int firstTeam = GetPlayerTeam(playerIndex);
		int secondTeam = GetPlayerTeam(otherPlayerIndex);
		return firstTeam != 0 && firstTeam == secondTeam;
	}

	public void SetPlayersAllied(int playerIndex, int otherPlayerIndex, bool allied)
	{
		Entity worldEntity = _context.WorldEntity;
		if (worldEntity == Entity.Null || !_context.World.IsAlive(worldEntity) || !_context.World.Has<PlayerRelationshipMatrix>(worldEntity)) return;

		ref PlayerRelationshipMatrix relationships = ref _context.World.Get<PlayerRelationshipMatrix>(worldEntity);
		PlayerRelationship relationship = allied ? PlayerRelationship.Ally : PlayerRelationship.Neutral;
		relationships.SetRelationship(playerIndex, otherPlayerIndex, relationship);
		relationships.SetRelationship(otherPlayerIndex, playerIndex, relationship);
	}

	public int CountUnitsOwnedByPlayer(int playerIndex)
	{
		Entity playerEntity = _context.GetPlayerEntity(playerIndex);
		if (playerEntity == Entity.Null) return 0;

		_countingScratch = 0;
		_countedOwner = playerEntity;
		_context.World.Query(in PlayerUnitsQuery, _countOwnedUnits);
		return _countingScratch;
	}

	public string GetUnitTemplateId(UnitId unit)
	{
		Entity entity = ResolveUnit(unit);
		if (entity == Entity.Null) return string.Empty;
		if (!_context.World.TryGet<DefinitionId>(entity, out DefinitionId definitionId)) return string.Empty;

		return definitionId.Value;
	}

	public string GetUnitInstanceName(UnitId unit)
	{
		Entity entity = ResolveUnit(unit);
		if (entity == Entity.Null) return string.Empty;
		if (!_context.World.TryGet<Name>(entity, out Name name)) return string.Empty;

		return name.Value;
	}

	public UnitId GetUnitById(int uniqueId)
	{
		if (uniqueId <= 0) return UnitId.Invalid;

		var entity = new Entity(uniqueId);
		return _context.World.IsAlive(entity) ? new UnitId(uniqueId) : UnitId.Invalid;
	}

	public void SetUnitHealth(UnitId unit, float value)
	{
		Entity entity = ResolveUnit(unit);
		if (entity == Entity.Null) return;
		if (!_context.World.TryGet<Health>(entity, out Health health)) return;

		health.Current = Math.Clamp(value, 0f, health.Max);
		_context.World.Set(entity, health);

		if (health.Current > 0f) return;
		DestroyUnit(unit);
	}

	public void SetUnitMaxHealth(UnitId unit, float value)
	{
		Entity entity = ResolveUnit(unit);
		if (entity == Entity.Null) return;
		if (!_context.World.TryGet<Health>(entity, out Health health)) return;

		health.Max = Math.Max(1f, value);
		health.Current = Math.Min(health.Current, health.Max);
		_context.World.Set(entity, health);
	}

	public void SetUnitMana(UnitId unit, float value)
	{
		Entity entity = ResolveUnit(unit);
		if (entity == Entity.Null) return;
		if (!_context.World.TryGet<Mana>(entity, out Mana mana)) return;

		mana.Current = Math.Clamp(value, 0f, mana.Max);
		_context.World.Set(entity, mana);
	}

	public void SetUnitMaxMana(UnitId unit, float value)
	{
		Entity entity = ResolveUnit(unit);
		if (entity == Entity.Null) return;
		if (!_context.World.TryGet<Mana>(entity, out Mana mana)) return;

		mana.Max = Math.Max(0f, value);
		mana.Current = Math.Min(mana.Current, mana.Max);
		_context.World.Set(entity, mana);
	}

	public void SetUnitManaRegen(UnitId unit, float value)
	{
		Entity entity = ResolveUnit(unit);
		if (entity == Entity.Null) return;

		if (_context.World.TryGet<Mana>(entity, out Mana mana))
		{
			mana.ManaRegen = value;
			_context.World.Set(entity, mana);
		}

		if (_context.World.Has<ManaRegen>(entity))
		{
			_context.World.Set(entity, new ManaRegen(value));
		}
	}

	public void SetUnitDamage(UnitId unit, float value)
	{
		Entity entity = ResolveUnit(unit);
		if (entity == Entity.Null) return;
		if (!_context.World.TryGet<Attack>(entity, out Attack attack)) return;

		attack.Damage = value;
		_context.World.Set(entity, attack);
	}

	public void SetUnitRange(UnitId unit, float value)
	{
		Entity entity = ResolveUnit(unit);
		if (entity == Entity.Null) return;
		if (!_context.World.TryGet<Attack>(entity, out Attack attack)) return;

		attack.Range = value;
		_context.World.Set(entity, attack);
	}

	public void SetUnitAttackSpeed(UnitId unit, float value)
	{
		Entity entity = ResolveUnit(unit);
		if (entity == Entity.Null) return;
		if (!_context.World.TryGet<Attack>(entity, out Attack attack)) return;

		attack.Cooldown = Math.Max(0.01f, value);
		_context.World.Set(entity, attack);
	}

	public void SetUnitArmor(UnitId unit, float value)
	{
		Entity entity = ResolveUnit(unit);
		if (entity == Entity.Null) return;
		if (!_context.World.TryGet<Resistances>(entity, out Resistances resistances)) return;

		resistances.Physical = value;
		_context.World.Set(entity, resistances);
	}

	public void SetUnitSpeed(UnitId unit, float value)
	{
		Entity entity = ResolveUnit(unit);
		if (entity == Entity.Null) return;
		if (!_context.World.TryGet<MovementStats>(entity, out MovementStats movement)) return;

		movement.Speed = value;
		_context.World.Set(entity, movement);
	}

	public void TeleportUnit(UnitId unit, Vector3 position)
	{
		Entity entity = ResolveUnit(unit);
		if (entity == Entity.Null) return;

		_context.World.Set(entity, new Position(position));
		_context.World.Set(entity, new PreviousPosition(position));
		_context.World.Remove<PathFollow>(entity);
	}

	public void SetUnitFacing(UnitId unit, float facingRadians)
	{
		Entity entity = ResolveUnit(unit);
		if (entity == Entity.Null) return;

		_context.World.SetOrAdd(entity, new RotationY(facingRadians));
	}

	public void SetUnitScale(UnitId unit, float value)
	{
		Entity entity = ResolveUnit(unit);
		if (entity == Entity.Null) return;

		_context.World.SetOrAdd(entity, new ModelScale(value));
		_context.World.SetOrAdd(entity, new CollisionScale(value));
	}

	public void SetPlayerDamageEffectiveness(int attackingPlayerIndex, int defendingPlayerIndex, float multiplier)
	{
		Entity playerEntity = _context.GetPlayerEntity(attackingPlayerIndex);
		if (playerEntity == Entity.Null || defendingPlayerIndex < 0 || defendingPlayerIndex >= EcsWorld.MAX_PLAYERS) return;

		PlayerDamageEffectiveness table = _context.World.TryGet(playerEntity, out PlayerDamageEffectiveness existing)
			? existing
			: PlayerDamageEffectiveness.AtFullEffectiveness();

		table.SetAgainst(defendingPlayerIndex, multiplier);
		_context.World.SetOrAdd(playerEntity, table);
	}

	public void SetUnitExperience(UnitId unit, float value)
	{
		Entity entity = ResolveUnit(unit);
		if (entity == Entity.Null) return;

		int experience = value <= 0f || float.IsNaN(value) ? 0
			: value >= int.MaxValue ? int.MaxValue
			: (int)MathF.Round(value, MidpointRounding.AwayFromZero);
		_context.World.SetOrAdd(entity, new Experience(experience));
		AdvanceLevelsFromExperience(entity);
	}

	/// <summary>
	///     Spends a unit's accumulated experience on every level its template allows, applying that template's own growth
	///     curve as each level is reached. Each level-up costs the template's first-level requirement grown by its
	///     per-level percentage. A template that states no first-level requirement never advances, and one that states
	///     no maximum level is not capped.
	/// </summary>
	/// <param name="entity">The unit whose experience is being spent.</param>
	private void AdvanceLevelsFromExperience(Entity entity)
	{
		if (!_context.World.TryGet<DefinitionId>(entity, out DefinitionId definitionId)) return;
		if (!_context.World.TryGet<Experience>(entity, out Experience experience)) return;

		// Experience can be granted to a unit that was never placed at a level - a building revealed from a site, a prop
		// a map levels by hand - and such a unit stands at level one rather than nowhere: skipping it here meant its
		// experience was stored and never spent.
		int currentLevel = _context.World.TryGet<Level>(entity, out Level level) ? Math.Max(1, level.Value) : 1;

		UnitMetadata? metadata = _map.Catalog.FindUnitOrBuilding(definitionId.Value);
		if (metadata == null) return;

		int firstLevelExperience = metadata.XPRequiredFirstLevel;
		if (firstLevelExperience <= 0) return;

		float increasePercentPerLevel = metadata.XPRequiredIncreasePercentPerLevel;
		int maximumLevel = metadata.MaxLevel > 0 ? metadata.MaxLevel : int.MaxValue;
		int gainedLevels = 0;
		while (currentLevel < maximumLevel)
		{
			int required = LevelService.XPRequiredForLevel(firstLevelExperience, increasePercentPerLevel, currentLevel);
			if (required <= 0 || experience.Current < required) break;

			experience.Current -= required;
			currentLevel++;
			gainedLevels++;
		}

		if (gainedLevels == 0) return;

		_context.World.Set(entity, experience);
		_context.World.SetOrAdd(entity, new Level(currentLevel));
		LevelService.Apply(_context.World, entity, currentLevel, ResolveLevelGrowth(entity));
	}

	/// <summary>
	///     Reports the completed fraction of a building site's construction time. Anything that is not a site under
	///     construction answers one, so an ability may ask about any unit before it knows what state it is in.
	/// </summary>
	public float GetUnitConstructionProgress(UnitId unit)
	{
		Entity entity = ResolveUnit(unit);
		if (entity == Entity.Null) return 1f;
		if (!_context.World.TryGet<ConstructionState>(entity, out ConstructionState construction)) return 1f;
		if (construction.TotalBuildTime <= 0f) return 1f;

		return Math.Clamp(construction.Progress / construction.TotalBuildTime, 0f, 1f);
	}

	/// <summary>
	///     Adds construction work to a building site. The site completes on the next construction tick, which is where a
	///     placement's completion is announced, so a map never has to finish a construction itself.
	/// </summary>
	public void AdvanceUnitConstruction(UnitId unit, float seconds)
	{
		Entity entity = ResolveUnit(unit);
		if (entity == Entity.Null || seconds <= 0f) return;
		if (!_context.World.TryGet<ConstructionState>(entity, out ConstructionState construction)) return;

		construction.Progress = MathF.Min(construction.Progress + seconds, construction.ProgressCeiling);
		_context.World.Set(entity, construction);
	}

	public void SetUnitLevel(UnitId unit, int level)
	{
		Entity entity = ResolveUnit(unit);
		if (entity == Entity.Null) return;

		level = Math.Max(1, level);
		_context.World.SetOrAdd(entity, new Level(level));
		LevelService.Apply(_context.World, entity, level, ResolveLevelGrowth(entity));
	}

	/// <summary>
	///     Growth is a property of the unit's own template, so assigning a level applies that template's attribute
	///     curve — a script moving a level between two heroes moves each hero's growth with it.
	/// </summary>
	private LevelGrowth ResolveLevelGrowth(Entity entity)
	{
		if (!_context.World.TryGet<DefinitionId>(entity, out DefinitionId definitionId)) return LevelGrowth.None;

		// Growth is optional per template, and the templates a map moves levels onto - circles, draft slots - often
		// define none, so the curve itself has to be null-checked and not just the lookup that finds it.
		return _map.Catalog.FindUnitOrBuilding(definitionId.Value)?.LevelGrowth?.ToLevelGrowth() ?? LevelGrowth.None;
	}

	public void SetUnitSpellImmune(UnitId unit, bool immune) => SetUnitFlag<SpellImmune>(unit, immune);

	public void SetUnitInvulnerable(UnitId unit, bool value) => SetUnitFlag<Invulnerable>(unit, value);

	public void SetUnitFrozen(UnitId unit, bool value)
	{
		Entity entity = ResolveUnit(unit);
		if (entity == Entity.Null) return;

		SetFrozenFlags(entity, value);
		if (value) _context.World.Remove<PathFollow>(entity);
	}

	public void SetUnitCommandsFrozen(UnitId unit, bool value) => SetUnitFlag<CommandsFrozen>(unit, value);

	public void SetUnitPlayerOrdersLocked(UnitId unit, bool value) => SetUnitFlag<PlayerOrdersLocked>(unit, value);

	public void SetUnitGatherInterval(UnitId unit, float swingSeconds)
	{
		Entity entity = ResolveUnit(unit);
		if (entity == Entity.Null) return;
		if (!_context.World.TryGet<Gatherer>(entity, out Gatherer gather)) return;

		gather.SwingSeconds = MathF.Max(0f, swingSeconds);
		_context.World.Set(entity, gather);
	}

	public void SetUnitGatherTaxRate(UnitId unit, float taxRate)
	{
		Entity entity = ResolveUnit(unit);
		if (entity == Entity.Null) return;
		if (!_context.World.TryGet<Gatherer>(entity, out Gatherer gather)) return;

		gather.GatherTaxRate = Math.Clamp(taxRate, 0f, 0.99f);
		_context.World.Set(entity, gather);
	}

	public void SetUnitRepairRate(UnitId unit, float healthPercentPerSecond)
	{
		Entity entity = ResolveUnit(unit);
		if (entity == Entity.Null) return;

		if (healthPercentPerSecond <= 0f)
		{
			if (_context.World.Has<RepairWorker>(entity)) _context.World.Remove<RepairWorker>(entity);
			if (_context.World.Has<RepairTask>(entity)) _context.World.Remove<RepairTask>(entity);
			return;
		}

		_context.World.SetOrAdd(entity, new RepairWorker { HealthPercentPerSecond = healthPercentPerSecond });
	}

	public float GetUnitRepairRate(UnitId unit)
	{
		Entity entity = ResolveUnit(unit);
		if (entity == Entity.Null) return 0f;

		return _context.World.TryGet<RepairWorker>(entity, out RepairWorker repairWorker) ? repairWorker.HealthPercentPerSecond : 0f;
	}

	public float GetUnitSpellPower(UnitId unit)
	{
		Entity entity = ResolveUnit(unit);
		if (entity == Entity.Null) return 0f;
		if (!_context.World.TryGet<Stats>(entity, out Stats stats)) return 0f;

		return stats.TryGetValue(new StatId(StatKeys.SpellPower), out float spellPower) ? spellPower : 0f;
	}

	public void SetUnitRepairable(UnitId unit, bool repairable)
	{
		Entity entity = ResolveUnit(unit);
		if (entity == Entity.Null) return;

		if (repairable)
		{
			_context.World.SetOrAdd(entity, new RepairableBuilding());
			return;
		}

		if (_context.World.Has<RepairableBuilding>(entity)) _context.World.Remove<RepairableBuilding>(entity);
	}

	public void SetUnitWorker(UnitId unit, bool worker)
	{
		Entity entity = ResolveUnit(unit);
		if (entity == Entity.Null) return;

		if (worker)
		{
			_context.World.SetOrAdd(entity, new Worker());
			return;
		}

		if (_context.World.Has<Worker>(entity)) _context.World.Remove<Worker>(entity);
	}

	public void SetUnitWorkerAssignment(UnitId unit, string resourceType)
	{
		Entity entity = ResolveUnit(unit);
		if (entity == Entity.Null) return;

		if (string.IsNullOrEmpty(resourceType))
		{
			if (_context.World.Has<WorkerAssignment>(entity)) _context.World.Remove<WorkerAssignment>(entity);
			return;
		}

		_context.World.SetOrAdd(entity, new WorkerAssignment(resourceType));
	}

	public string GetUnitWorkerAssignment(UnitId unit)
	{
		Entity entity = ResolveUnit(unit);
		if (entity == Entity.Null) return string.Empty;

		return _context.World.TryGet<WorkerAssignment>(entity, out WorkerAssignment assignment) ? assignment.ResourceType : string.Empty;
	}

	public void EnableUnitAutoCombat(UnitId unit, bool enabled)
	{
		Entity entity = ResolveUnit(unit);
		if (entity == Entity.Null) return;

		if (_context.World.TryGet<AutoCombatState>(entity, out AutoCombatState autoCombat))
		{
			autoCombat.Enabled = enabled;
			_context.World.Set(entity, autoCombat);
			return;
		}

		var state = new AutoCombatState();
		state.Enabled = enabled;
		_context.World.Add(entity, state);
	}

	public void SetUnitOwner(UnitId unit, int playerIndex)
	{
		Entity entity = ResolveUnit(unit);
		if (entity == Entity.Null) return;

		Entity playerEntity = _context.GetPlayerEntity(playerIndex);
		if (playerEntity == Entity.Null) return;

		_context.World.SetOrAdd(entity, new Owner(new PlayerEntity(playerEntity)));

		if (_context.World.TryGet<UnitOwnerPlayer>(entity, out UnitOwnerPlayer owner))
		{
			owner.Value = playerIndex;
			_context.World.Set(entity, owner);
			return;
		}

		_context.World.Add(entity, new UnitOwnerPlayer(playerIndex));
	}

	public void DestroyUnit(UnitId unit, bool executeDespawnShader = true, bool playDeathAnimation = true)
	{
		Entity entity = ResolveUnit(unit);
		if (entity == Entity.Null) return;

		_context.World.Destroy(entity);
		Abilities.ForgetUnit(entity.Id);
	}

	public void KillUnit(UnitId unit, bool executeDespawnShader = true, bool playDeathAnimation = true)
	{
		Entity entity = ResolveUnit(unit);
		if (entity == Entity.Null) return;

		if (_context.World.TryGet<Health>(entity, out Health health))
		{
			health.Current = 0f;
			_context.World.Set(entity, health);
		}

		_context.World.Destroy(entity);
		Abilities.ForgetUnit(entity.Id);
	}

	public void SendMessageToPlayer(int playerIndex, string message)
	{
		if (string.IsNullOrEmpty(message)) return;

		_presentation.WriteText(PresentationKind.PlayerMessage, playerIndex, message, Vector3.Zero);
		_log.Write($"script message to player {playerIndex}: {message}");
	}

	public void BroadcastMessage(string message)
	{
		if (string.IsNullOrEmpty(message)) return;

		_presentation.WriteText(PresentationKind.BroadcastMessage, -1, message, Vector3.Zero);
		_log.Write($"script message: {message}");
	}

	public void ShowPlayerFeedbackText(int playerIndex, string text, Vector3 color)
	{
		_presentation.WriteText(PresentationKind.PlayerFeedbackText, playerIndex, text, color);
	}

	public void ShowFeedbackText(string text, Vector3 color)
	{
		_presentation.WriteText(PresentationKind.FeedbackText, -1, text, color);
	}

	public void CreateFloatingText(string text, Vector3 position, Vector3 color, float duration)
	{
		if (string.IsNullOrEmpty(text)) return;

		_presentation.Write(PresentationKind.FloatingText, -1, 0, string.Empty, text, string.Empty, string.Empty, null,
			position, Vector3.Zero, color, 0, 0, 0f, 0f, duration, false);
	}

	public void PingPlayerMinimap(int playerIndex, Vector3 position)
	{
		_presentation.Write(PresentationKind.MinimapPing, playerIndex, position);
	}

	public void SpawnTargetIndicator(Vector3 position, Vector3 color)
	{
		_presentation.Write(PresentationKind.TargetIndicator, -1, 0, string.Empty, string.Empty, string.Empty, string.Empty, null,
			position, Vector3.Zero, color, 0, 0, 0f, 0f, 0f, false);
	}

	public void TriggerVictory()
	{
		_context.IsGameOver = true;
		_placements.WritePlacements();
		Metrics?.RecordMatchEnded();
		_log.Write("the map declared victory");
	}

	public void TriggerDefeat()
	{
		_context.IsGameOver = true;
		_placements.WritePlacements();
		Metrics?.RecordMatchEnded();
		_log.Write("the map declared defeat");
	}

	public void TriggerPlayerDefeat(int playerIndex, string reason = "")
	{
		SetPlayerActive(playerIndex, false);
		_placements.RecordPlayerDefeat(playerIndex);
		_presentation.WriteText(PresentationKind.PlayerDefeated, playerIndex, reason, Vector3.Zero);
		_log.Write(string.IsNullOrEmpty(reason) ? $"player {playerIndex} defeated" : $"player {playerIndex} defeated ({reason})");
	}

	public void TriggerPlayerVictory(int playerIndex)
	{
		_context.IsGameOver = true;
		_placements.WritePlacements();
		Metrics?.RecordVictory(playerIndex);
		_presentation.Write(PresentationKind.PlayerVictory, playerIndex, Vector3.Zero);
		_log.Write($"player {playerIndex} victorious");
	}

	private UnitId SpawnAbilitySummon(string unitTypeId, Vector3 position, int playerIndex)
	{
		var spawnPosition = new Vector2(position.X, position.Z);
		return SpawnUnitForPlayer(unitTypeId, spawnPosition, playerIndex, executeSpawnShader: false, bypassPopulation: true);
	}

	private void ForwardBotCustomAction(int playerIndex, string actionId, string intent, Vector3 position, string payload) =>
		OnBotCustomActionExecuted?.Invoke(playerIndex, actionId, intent, position, payload);

	public int RandomInt(int min, int max)
	{
		if (max <= min) return min;
		return SeededRandom.Shared.NextInt(min, max);
	}

	public float RandomFloat(float min, float max)
	{
		if (max <= min) return min;
		return min + SeededRandom.Shared.NextSingle() * (max - min);
	}
}
