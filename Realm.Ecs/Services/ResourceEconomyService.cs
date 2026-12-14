using System;
using System.Collections.Generic;
using System.Numerics;
using Realm.Ecs;
using Realm.Ecs.Common;
using Realm.Ecs.Components.Core;
using Realm.Ecs.Components.Movement;
using Realm.Ecs.Components.Resources;
using Realm.Ecs.Components.Tags;
using Realm.Ecs.Services;
using static Realm.Ecs.Common.ResourceConstants;

namespace Realm.Ecs.Services;

/// <summary>
///     Runs the economy of a match: passive income, the workers that gather a resource node and carry it back to a dropoff,
///     the stockpiles a player holds, and the population its units and its production queues cost.
/// </summary>
public class ResourceEconomyService
{
	private readonly SimulationContext _context;
	private float _fDelta;

	private readonly List<(Entity Worker, Gatherer NewState, Vector3? NewDestination)> _tickGatherersToUpdate = new();
	private readonly QueryDescription _gatherQuery = QueryCache.AllPositionAndGathererNoneDeadQuery;
	private readonly QueryDescription _passiveIncomeQuery = QueryCache.AllPlayerResourcesNoneDeadQuery;

	private EntityCallback<Position, Gatherer> _gatherQueryDelegate = null!;
	private EntityCallback<PlayerResources> _passiveIncomeQueryDelegate = null!;
	private EntityCallback<Position, DefinitionId, Owner> _dropoffQueryDelegate = null!;

	private Vector3 _dropoffSearchOrigin;
	private PlayerEntity _dropoffPlayer;
	private bool _dropoffRequireDropoffBuilding;
	private Entity _dropoffFound;
	private Vector3 _dropoffFoundPosition;
	private float _dropoffFoundDistance;

	private DefinitionManager _definitionManagerRef = null!;
	private ResourceId _goldResourceId;
	private ResourceId _woodResourceId;
	private ResourceId _stoneResourceId;

	/// <summary>
	///     Raised for every deposit a worker makes, with the player, the resource and the amount. A map that scores or announces
	///     a deposit listens here instead of reading the stockpile before and after.
	/// </summary>
	public Action<int, string, float>? OnResourceDepositedForPlayer;

	/// <summary>
	///     States the number of pieces one inventory slot holds for an item. The map's catalog answers it, so the engine
	///     needs no knowledge of which items exist, and a worker with a full slot opens another before it stops gathering.
	/// </summary>
	public Func<string, int>? ItemMaxStacksProvider;
	/// <summary>Raised for a unit whose orders are cleared because the resource it was working ran out.</summary>
	public Action<Entity> OnClearUnitOrdersRequested = null!;

	/// <summary>Raised for a unit whose gathering run is cut short, so the movement lane stops it where it stands.</summary>
	public Action<Entity> OnStopGatheringMovementRequested = null!;

	/// <summary>Raised for a prop that has given up its last resource, which the host removes from the map.</summary>
	public Action<Entity> OnPropDepleted = null!;

	/// <summary>Raised for every harvest swing, whether or not the worker carried anything home.</summary>
	public Action<Entity>? OnResourceHarvested;

	/// <summary>
	///     Binds the service to one process's simulation and builds the callbacks its queries reuse, so a tick allocates no
	///     delegate of its own.
	/// </summary>
	/// <param name="context">The simulation context this service belongs to.</param>
	public ResourceEconomyService(SimulationContext context)
	{
		_context = context;
		_gatherQueryDelegate = GatherQueryAction;
		_passiveIncomeQueryDelegate = UpdatePassiveIncomeQueryAction;
		_dropoffQueryDelegate = FindDropoffCandidate;
		_populationUnitDelegate = PopulationUnitQueryAction;
		_populationQueueDelegate = PopulationQueueQueryAction;
	}

	/// <summary>
	///     Hands the service the definitions and the resource identifiers of the loaded map, which it needs before it can pay
	///     out a deposit or read a stockpile.
	/// </summary>
	/// <param name="definitionManager">The definitions of the loaded map.</param>
	/// <param name="goldResourceId">The identifier the map gives the gold resource.</param>
	/// <param name="woodResourceId">The identifier the map gives the wood resource.</param>
	/// <param name="stoneResourceId">The identifier the map gives the stone resource.</param>
	public void SetRuntimeReferences(
		DefinitionManager definitionManager,
		ResourceId goldResourceId,
		ResourceId woodResourceId,
		ResourceId stoneResourceId)
	{
		_definitionManagerRef = definitionManager;
		_goldResourceId = goldResourceId;
		_woodResourceId = woodResourceId;
		_stoneResourceId = stoneResourceId;
	}

	/// <summary>
	///     Advances the economy one simulation tick: it pays the passive income the map's rules enable and moves every gathering
	///     worker along its run.
	/// </summary>
	/// <param name="delta">The seconds this tick covers.</param>
	public void StepEconomy(float delta)
	{
		_fDelta = delta;

		if (_context.MapRules.PassiveResourceIncomeEnabled) _context.World.Query(in _passiveIncomeQuery, _passiveIncomeQueryDelegate);
		ProcessGatheringTicks();
	}

	private Entity FindWorldEntity()
	{
		Entity worldEntity = Entity.Null;
		var query = QueryCache.AllWorldStateQuery;
		_context.World.Query(in query, (Entity entity) => worldEntity = entity);
		return worldEntity;
	}

	private bool GetHarvestingUpgrade(Entity playerEntity)
	{
		if (playerEntity == Entity.Null || !_context.World.IsAlive(playerEntity)) return false;
		return _context.World.GetFieldOrDefault<PlayerUpgrades, bool>(playerEntity, u => u.HarvestingUpgrade);
	}

	private readonly Dictionary<Entity, Dictionary<ResourceId, float>> _accumulators = new();

	private void UpdatePassiveIncomeQueryAction(Entity ent, ref PlayerResources res)
	{
		float goldPerSec = DefaultGoldPerSec;
		float woodPerSec = DefaultWoodPerSec;
		float stonePerSec = DefaultStonePerSec;

		if (GetHarvestingUpgrade(ent))
		{
			goldPerSec *= HarvestingUpgradeMultiplier;
			woodPerSec *= HarvestingUpgradeMultiplier;
			stonePerSec *= HarvestingUpgradeMultiplier;
		}

		if (!_accumulators.TryGetValue(ent, out var acc))
		{
			acc = new Dictionary<ResourceId, float>();
			_accumulators[ent] = acc;
		}

		AddPassiveResource(ref res, acc, _goldResourceId, goldPerSec);
		AddPassiveResource(ref res, acc, _woodResourceId, woodPerSec);
		AddPassiveResource(ref res, acc, _stoneResourceId, stonePerSec);
	}

	private void AddPassiveResource(ref PlayerResources res, Dictionary<ResourceId, float> acc, ResourceId resourceId, float rate)
	{
		if (!res.ContainsKey(resourceId)) return;

		float currentAcc = acc.GetValueOrDefault(resourceId) + _fDelta * rate;
		if (currentAcc >= 1f)
		{
			int add = (int)currentAcc;
			res[resourceId] = (int)Math.Min(ResourceCap, res[resourceId] + add);
			currentAcc -= add;
		}

		acc[resourceId] = currentAcc;
	}

	private void ProcessGatheringTicks()
	{
		_tickGatherersToUpdate.Clear();
		_context.World.Query(in _gatherQuery, _gatherQueryDelegate);

		foreach (var (worker, newState, dest) in _tickGatherersToUpdate)
		{
			if (_context.World.IsAlive(worker))
			{
				_context.World.Set(worker, newState);
				if (dest.HasValue)
				{
					var moveTo = new MoveTo(dest.Value);
					_context.World.SetOrAdd(worker, moveTo);
				}
			}
		}
	}

	private Entity FindNearbyResourceNode(Vector3 pos, string type, float radius)
	{
		Entity closest = Entity.Null;
		float closestDist = radius;
		var query = QueryCache.AllPositionAndResourceNodeAndPropIdentityQuery;
		_context.World.Query(in query, (Entity entity, ref Position nodePos, ref PropIdentity identity) =>
		{
			string? pType = _context.MapRules.GetResourceTypeForNode(identity.PropId);
			if (!_context.World.Has<Harvestable>(entity)) return;

			if (pType == type && _context.World.Get<ResourceNode>(entity).Amount > 0f)
			{
				float d = Vector3.Distance(pos, nodePos.Value);
				if (d < closestDist)
				{
					closestDist = d;
					closest = entity;
				}
			}
		});
		return closest;
	}

	private void GatherQueryAction(Entity entity, ref Position pos, ref Gatherer gather)
	{
		if (gather.ReturningToBase)
		{
			HandleReturningToBase(entity, ref pos, ref gather);
		}
		else
		{
			HandleGathering(entity, ref pos, ref gather);
		}
	}

	private void HandleReturningToBase(Entity entity, ref Position pos, ref Gatherer gather)
	{
		var currentPos = pos.Value;
		var wOwner = _context.World.Get<Owner>(entity).PlayerEntity;

		FindNearestDropoff(currentPos, wOwner, out var nearestDropoff, out var nearestDropoffPos, out float dropoffRadius);

		if (nearestDropoff == Entity.Null)
		{
			ResetGathererTarget(entity, ref gather);
			return;
		}

		if (Vector3.Distance(currentPos, nearestDropoffPos) <= dropoffRadius)
		{
			SellCarriedItems(entity, ref gather);
			ReturnToNodeAfterSale(entity, ref gather);
		}
		else if (!_context.World.Has<MoveTo>(entity))
		{
			_tickGatherersToUpdate.Add((entity, gather, nearestDropoffPos));
		}
	}

	private void ResetGathererTarget(Entity entity, ref Gatherer gather)
	{
		var newState = gather;
		newState.ReturningToBase = false;
		newState.TargetEntity = Entity.Null;
		newState.ItemStringId = 0;
		newState.HarvestRemainder = 0f;
		_tickGatherersToUpdate.Add((entity, newState, null));
	}

	private void SellCarriedItems(Entity entity, ref Gatherer gather)
	{
		var ownerEntity = _context.World.Get<Owner>(entity).PlayerEntity.Value;

		string itemId = StringRegistry.Get(gather.ItemStringId);
		int sold = 0;
		if (!string.IsNullOrEmpty(itemId) && _context.World.Has<Inventory>(entity))
		{
			ref var inventory = ref _context.World.Get<Inventory>(entity);
			sold = inventory.GetItemCount(itemId);
			if (sold > 0) inventory.RemoveItem(itemId, sold);
		}

		float taxRate = Math.Clamp(gather.GatherTaxRate, 0f, 0.99f);
		float earned = sold * (1f - taxRate) + gather.PendingIncomeRemainder;
		int paid = (int)MathF.Floor(earned);
		gather.PendingIncomeRemainder = earned - paid;

		if (_context.World.Has<PlayerResources>(ownerEntity))
		{
			ref var playerRes = ref _context.World.Get<PlayerResources>(ownerEntity);
			var resId = gather.ResourceType.AsResourceId(_definitionManagerRef);
			if (playerRes.TryGetValue(resId, out var currentAmount))
			{
				float room = ResourceCap - currentAmount;
				if (paid > room)
				{
					paid = (int)MathF.Max(0f, MathF.Floor(room));
					gather.PendingIncomeRemainder = 0f;
				}

				playerRes[resId] = currentAmount + paid;
			}
		}

		int depositPlayer = _context.World.Has<UnitOwnerPlayer>(ownerEntity)
			? _context.World.Get<UnitOwnerPlayer>(ownerEntity).PlayerIndex
			: 0;
		OnResourceDepositedForPlayer?.Invoke(depositPlayer, gather.ResourceType, paid);
	}

	private void ReturnToNodeAfterSale(Entity entity, ref Gatherer gather)
	{
		Entity targetNode = gather.TargetEntity;
		bool nodeAlive = _context.World.IsAlive(targetNode)
		                && _context.World.Has<Position>(targetNode)
		                && (!_context.World.TryGet<ResourceNode>(targetNode, out ResourceNode node) || node.Amount > 0f);

		var newState = gather;
		newState.ReturningToBase = false;

		if (nodeAlive)
		{
			var dest = _context.World.Get<Position>(targetNode).Value;
			_tickGatherersToUpdate.Add((entity, newState, dest));
		}
		else
		{
			newState.TargetEntity = Entity.Null;
			newState.ItemStringId = 0;
			_tickGatherersToUpdate.Add((entity, newState, null));
		}
	}

	private void HandleGathering(Entity entity, ref Position pos, ref Gatherer gather)
	{
		var currentPos = pos.Value;
		Entity targetNode = gather.TargetEntity;
		bool nodeAlive = _context.World.IsAlive(targetNode) && _context.World.Has<Position>(targetNode) && _context.World.Has<ResourceNode>(targetNode) && _context.World.Has<Harvestable>(targetNode);

		if (!nodeAlive)
		{
			FindAlternateNodeOrClearOrders(entity, ref gather, currentPos);
			return;
		}

		var targetPos = _context.World.Get<Position>(targetNode).Value;
		float dist = Vector3.Distance(currentPos, targetPos);
		float gatherRange = GatherReach;
		if (_context.World.TryGet(targetNode, out CollisionRadius nodeCollision)) gatherRange = Math.Max(gatherRange, nodeCollision.Value + 2.5f);

		if (dist <= gatherRange)
		{
			MineResource(entity, ref gather, targetNode, currentPos);
		}
		else if (!_context.World.Has<MoveTo>(entity))
		{
			_tickGatherersToUpdate.Add((entity, gather, targetPos));
		}
	}

	private void FindAlternateNodeOrClearOrders(Entity entity, ref Gatherer gather, Vector3 currentPos)
	{
		Entity alternate = FindNearbyResourceNode(currentPos, gather.ResourceType, 25.0f);
		if (alternate != Entity.Null)
		{
			var newState = gather;
			newState.TargetEntity = alternate;
			var dest = _context.World.Get<Position>(alternate).Value;
			_tickGatherersToUpdate.Add((entity, newState, dest));
		}
		else
		{
			OnClearUnitOrdersRequested?.Invoke(entity);
		}
	}

	/// <summary>
	///     Works the node the worker is standing at, one hit at a time. The hit is the unit's own attack, resolved against
	///     the node's resistances, so the resource a node loses is the damage the worker would have dealt in combat and the
	///     pieces it yields are the items the worker acquires into its inventory. A worker that cannot hold another piece
	///     takes what it has to a drop-off and sells it, which is what makes the walk, the hit rate and the damage all
	///     show up in income.
	/// </summary>
	private void MineResource(Entity entity, ref Gatherer gather, Entity targetNode, Vector3 currentPos)
	{
		if (_context.World.Has<MoveTo>(entity))
		{
			OnStopGatheringMovementRequested?.Invoke(entity);
		}

		if (!_context.World.Has<Inventory>(entity)) return;
		if (!_context.World.TryGet<Harvestable>(targetNode, out Harvestable harvestable)) return;

		string itemId = harvestable.ItemId;
		int maxStacks = MaxStacksOf(itemId);
		int slotLimit = _context.World.Get<Inventory>(entity).UsableSlotLimit(_context.MapRules.InventorySlotLimit);

		var newState = gather;
		newState.ItemStringId = harvestable.ItemStringId;
		if (newState.SwingSeconds <= 0f) newState.SwingSeconds = _context.CombatDamageService.GetGatherInterval(entity);
		newState.SwingProgress += _fDelta;
		bool acquiredAnything = false;

		while (newState.SwingProgress >= newState.SwingSeconds)
		{
			float nodeAmount = _context.World.Get<ResourceNode>(targetNode).Amount;
			if (nodeAmount <= 0f) break;

			int room = _context.World.Get<Inventory>(entity).AvailableRoom(itemId, maxStacks, slotLimit);
			if (room <= 0) break;

			float taken = _context.CombatDamageService.HarvestFromNode(entity, targetNode, ref newState.HarvestRemainder, room);
			newState.SwingProgress -= newState.SwingSeconds;
			if (taken <= 0f) continue;

			int pieces = Math.Min((int)MathF.Floor(taken), room);
			if (pieces <= 0) continue;

			ref var inventory = ref _context.World.Get<Inventory>(entity);
			inventory.AddItem(itemId, pieces, maxStacks, slotLimit);
			acquiredAnything = true;
		}

		float remaining = _context.World.TryGet<ResourceNode>(targetNode, out ResourceNode node) ? node.Amount : 0f;
		if (acquiredAnything) OnResourceHarvested?.Invoke(targetNode);
		if (remaining <= 0f) OnPropDepleted?.Invoke(targetNode);

		bool inventoryFull = !CanHoldMore(entity, itemId, maxStacks, slotLimit);

		if (inventoryFull || remaining <= 0f)
		{
			newState.ReturningToBase = true;
			FindNearestDropoffAndReturn(entity, ref newState, currentPos);
		}
		else
		{
			_tickGatherersToUpdate.Add((entity, newState, null));
		}
	}

	private int MaxStacksOf(string itemId)
	{
		return ItemMaxStacksProvider != null ? ItemMaxStacksProvider(itemId) : 1;
	}

	private bool CanHoldMore(Entity entity, string itemId, int maxStacks, int slotLimit)
	{
		if (!_context.World.Has<Inventory>(entity)) return false;

		return _context.World.Get<Inventory>(entity).AvailableRoom(itemId, maxStacks, slotLimit) > 0;
	}

	private void FindNearestDropoff(Vector3 currentPos, PlayerEntity wOwner, out Entity nearestDropoff, out Vector3 nearestDropoffPos, out float dropoffRadius)
	{
		_dropoffSearchOrigin = currentPos;
		_dropoffPlayer = wOwner;
		_dropoffFound = Entity.Null;
		_dropoffFoundPosition = Vector3.Zero;
		_dropoffFoundDistance = float.MaxValue;
		float foundRadius = 6.0f;

		var buildingQuery = QueryCache.AllPositionAndDefinitionIdAndOwnerNoneDeadQuery;
		_dropoffRequireDropoffBuilding = true;
		_context.World.Query(in buildingQuery, _dropoffQueryDelegate);

		if (_dropoffFound == Entity.Null)
		{
			_dropoffRequireDropoffBuilding = false;
			_context.World.Query(in buildingQuery, _dropoffQueryDelegate);
		}

		if (_dropoffFound != Entity.Null && _context.World.Has<CollisionRadius>(_dropoffFound))
		{
			foundRadius = Math.Max(4f, _context.World.Get<CollisionRadius>(_dropoffFound).Value + 2.0f);
		}

		nearestDropoff = _dropoffFound;
		nearestDropoffPos = _dropoffFoundPosition;
		dropoffRadius = foundRadius;
	}

	private void FindDropoffCandidate(Entity buildingEntity, ref Position buildingPos, ref DefinitionId definitionId, ref Owner owner)
	{
		if (owner.PlayerEntity != _dropoffPlayer) return;

		bool candidate = _dropoffRequireDropoffBuilding
			? _context.MapRules.IsResourceDropoffBuilding(definitionId.Value)
			: _context.World.Has<Building>(buildingEntity) && !_context.World.Has<ConstructionState>(buildingEntity);
		if (candidate && _context.World.Has<Dormant>(buildingEntity)) candidate = false;
		if (!candidate) return;

		float distance = Vector3.Distance(_dropoffSearchOrigin, buildingPos.Value);
		if (distance >= _dropoffFoundDistance) return;

		_dropoffFoundDistance = distance;
		_dropoffFound = buildingEntity;
		_dropoffFoundPosition = buildingPos.Value;
	}

	private void FindNearestDropoffAndReturn(Entity entity, ref Gatherer gather, Vector3 currentPos)
	{
		var wOwner = _context.World.Get<Owner>(entity).PlayerEntity;
		FindNearestDropoff(currentPos, wOwner, out var nearestDropoff, out var nearestDropoffPos, out _);

		if (nearestDropoff != Entity.Null)
		{
			_tickGatherersToUpdate.Add((entity, gather, nearestDropoffPos));
		}
		else
		{
			_tickGatherersToUpdate.Add((entity, gather, null));
		}
	}

	/// <summary>Reads how much wood a player holds.</summary>
	/// <param name="playerIndex">The player to read.</param>
	/// <returns>The wood the player holds, or zero for a slot that holds no player.</returns>
	public float GetPlayerWood(int playerIndex)
	{
		return GetPlayerStockpile(playerIndex, wood: true);
	}

	private float GetPlayerStockpile(int playerIndex, bool wood)
	{
		var playerEntity = _context.GetPlayerEntity(playerIndex);
		if (playerEntity != Entity.Null && _context.World != null && _context.World.IsAlive(playerEntity) && _context.World.Has<PlayerResources>(playerEntity))
		{
			ref var resources = ref _context.World.Get<PlayerResources>(playerEntity);
			return resources[wood ? _context.PlayerResourceService.WoodResourceId : _context.PlayerResourceService.StoneResourceId];
		}

		var worldEntity = _context.WorldEntity;
		if (_context.World != null && _context.World.IsAlive(worldEntity) && _context.World.Has<ScriptPlayersState>(worldEntity))
		{
			ref var playersState = ref _context.World.Get<ScriptPlayersState>(worldEntity);
			if (playersState.IsValidSlot(playerIndex)) return wood ? playersState.Get(playerIndex).Wood : playersState.Get(playerIndex).Stone;
		}

		return 0f;
	}

	private void UpdatePlayerResourceECS(int playerIndex, float amount, bool isWood)
	{
		var worldEntity = _context.WorldEntity;
		if (_context.World != null && _context.World.IsAlive(worldEntity) && _context.World.Has<ScriptPlayersState>(worldEntity))
		{
			ref var playersState = ref _context.World.Get<ScriptPlayersState>(worldEntity);
			if (playersState.IsValidSlot(playerIndex))
			{
				if (isWood)
					playersState.SetWood(playerIndex, amount);
				else
					playersState.SetStone(playerIndex, amount);

				var player = playersState.Get(playerIndex);
				_context.World.GetBuffer<ScriptPlayer>().Set(playerIndex, in player);
			}
		}

		if (_context.WorldEntity != Entity.Null)
		{
			var pe = _context.GetPlayerEntity(playerIndex);
			if (pe != Entity.Null && _context.World != null && _context.World.IsAlive(pe) && _context.World.Has<PlayerResources>(pe))
			{
				ref var res = ref _context.World.Get<PlayerResources>(pe);
				res[isWood ? _context.PlayerResourceService.WoodResourceId : _context.PlayerResourceService.StoneResourceId] = (int)amount;
			}
		}
	}

	/// <summary>Sets how much wood a player holds, never below zero.</summary>
	/// <param name="playerIndex">The player to write.</param>
	/// <param name="amount">The wood to store.</param>
	public void SetPlayerWood(int playerIndex, float amount)
	{
		float clamped = Math.Max(0f, amount);
		UpdatePlayerResourceECS(playerIndex, clamped, true);
	}

	/// <summary>Adds to or takes from a player's wood, and stops at zero when the amount asked for is more than it holds.</summary>
	/// <param name="playerIndex">The player to write.</param>
	/// <param name="delta">The wood to add, or a negative amount to take.</param>
	public void AdjustPlayerWood(int playerIndex, float delta)
	{
		SetPlayerWood(playerIndex, GetPlayerStockpile(playerIndex, wood: true) + delta);
	}

	/// <summary>Reads how much stone a player holds.</summary>
	/// <param name="playerIndex">The player to read.</param>
	/// <returns>The stone the player holds, or zero for a slot that holds no player.</returns>
	public float GetPlayerStone(int playerIndex)
	{
		return GetPlayerStockpile(playerIndex, wood: false);
	}

	/// <summary>Sets how much stone a player holds, never below zero.</summary>
	/// <param name="playerIndex">The player to write.</param>
	/// <param name="amount">The stone to store.</param>
	public void SetPlayerStone(int playerIndex, float amount)
	{
		float clamped = Math.Max(0f, amount);
		UpdatePlayerResourceECS(playerIndex, clamped, false);
	}

	/// <summary>Adds to or takes from a player's stone, and stops at zero when the amount asked for is more than it holds.</summary>
	/// <param name="playerIndex">The player to write.</param>
	/// <param name="delta">The stone to add, or a negative amount to take.</param>
	public void AdjustPlayerStone(int playerIndex, float delta)
	{
		SetPlayerStone(playerIndex, GetPlayerStockpile(playerIndex, wood: false) + delta);
	}

	private readonly int[] _populationTotals = new int[EcsWorld.MAX_PLAYERS];

	private EntityCallback<UnitOwnerPlayer, DefinitionId> _populationUnitDelegate = null!;
	private EntityCallback<ProductionQueue, UnitOwnerPlayer> _populationQueueDelegate = null!;

	/// <summary>
	///     Recounts the population every player uses from the units it owns and the units its production queues will add, which
	///     a spawn, a death or a queue change leaves stale until the next count.
	/// </summary>
	public void RecomputeCurrentPopulation()
	{
		var world = _context.World;
		if (world == null || _populationUnitDelegate == null) return;

		Array.Clear(_populationTotals);
		world.Query(in QueryCache.AllUnitOwnerPlayerAndDefinitionIdNoneDeadQuery, _populationUnitDelegate);
		world.Query(in QueryCache.AllProductionQueueAndUnitOwnerPlayerQuery, _populationQueueDelegate);

		for (int playerIndex = 0; playerIndex < EcsWorld.MAX_PLAYERS; playerIndex++)
		{
			var playerEntity = _context.GetPlayerEntity(playerIndex);
			if (playerEntity == Entity.Null || !world.IsAlive(playerEntity)) continue;
			if (!world.Has<PlayerPopulation>(playerEntity)) continue;

			ref var population = ref world.Get<PlayerPopulation>(playerEntity);
			if (population.Current == _populationTotals[playerIndex]) continue;
			population.Current = _populationTotals[playerIndex];
		}
	}

	private void PopulationUnitQueryAction(Entity entity, ref UnitOwnerPlayer owner, ref DefinitionId definition)
	{
		if (_context.World.Has<BypassPopulationTag>(entity)) return;

		if (_context.World.Has<UnderConstruction>(entity)) return;

		AccumulatePopulationCost(owner.PlayerIndex, definition.Value);
	}

	private void PopulationQueueQueryAction(Entity entity, ref ProductionQueue queue, ref UnitOwnerPlayer owner)
	{
		for (int index = 0; index < queue.Count; index++)
		{
			string? queuedUnitId = queue.Get(index);
			if (queuedUnitId != null) AccumulatePopulationCost(owner.PlayerIndex, queuedUnitId);
		}
	}

	private void AccumulatePopulationCost(int playerIndex, string definitionId)
	{
		if (playerIndex < 0 || playerIndex >= EcsWorld.MAX_PLAYERS) return;

		int populationCost = _context.MapRules.GetPopulationCost(definitionId);
		if (populationCost <= 0) return;
		_populationTotals[playerIndex] += populationCost;
	}

	/// <summary>Reads the population a player uses now.</summary>
	/// <param name="playerIndex">The player to read.</param>
	/// <returns>The population in use, or zero for a slot that holds no player.</returns>
	public int GetPlayerCurrentPopulation(int playerIndex)
	{
		if (_context.WorldEntity != Entity.Null)
		{
			var playerEntity = _context.GetPlayerEntity(playerIndex);
			if (playerEntity != Entity.Null && _context.World != null && _context.World.IsAlive(playerEntity) && _context.World.Has<PlayerPopulation>(playerEntity))
			{
				return _context.World.Get<PlayerPopulation>(playerEntity).Current;
			}
		}

		return 0;
	}

	/// <summary>Sets the population a player uses, keeping the limit it already holds.</summary>
	/// <param name="playerIndex">The player to write.</param>
	/// <param name="current">The population to record as in use.</param>
	public void SetPlayerCurrentPopulation(int playerIndex, int current)
	{
		if (_context.WorldEntity != Entity.Null)
		{
			var playerEntity = _context.GetPlayerEntity(playerIndex);
			if (playerEntity != Entity.Null && _context.World != null && _context.World.IsAlive(playerEntity))
			{
				if (_context.World.Has<PlayerPopulation>(playerEntity))
				{
					ref var pop = ref _context.World.Get<PlayerPopulation>(playerEntity);
					_context.World.Set(playerEntity, new PlayerPopulation(current, pop.Max));
				}
				else
				{
					_context.World.Add(playerEntity, new PlayerPopulation(current, 0));
				}
			}
		}
	}

	/// <summary>Sets the population a player may field, keeping the count it already uses.</summary>
	/// <param name="playerIndex">The player to write.</param>
	/// <param name="max">The population limit to record.</param>
	public void SetPlayerMaxPopulation(int playerIndex, int max)
	{
		if (_context.WorldEntity != Entity.Null)
		{
			var playerEntity = _context.GetPlayerEntity(playerIndex);
			if (playerEntity != Entity.Null && _context.World != null && _context.World.IsAlive(playerEntity))
			{
				if (_context.World.Has<PlayerPopulation>(playerEntity))
				{
					ref var pop = ref _context.World.Get<PlayerPopulation>(playerEntity);
					_context.World.Set(playerEntity, new PlayerPopulation(pop.Current, max));
				}
				else
				{
					_context.World.Add(playerEntity, new PlayerPopulation(0, max));
				}
			}
		}
	}

	/// <summary>Reads the population a player may field.</summary>
	/// <param name="playerIndex">The player to read.</param>
	/// <returns>The population limit, or zero for a slot that holds no player.</returns>
	public int GetPlayerMaxPopulation(int playerIndex)
	{
		if (_context.WorldEntity != Entity.Null)
		{
			var playerEntity = _context.GetPlayerEntity(playerIndex);
			if (playerEntity != Entity.Null && _context.World != null && _context.World.IsAlive(playerEntity) && _context.World.Has<PlayerPopulation>(playerEntity))
			{
				return _context.World.Get<PlayerPopulation>(playerEntity).Max;
			}
		}

		return 0;
	}
}