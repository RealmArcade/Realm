using System.Numerics;
using Realm.Ecs;
using Realm.Ecs.Common;
using Realm.Ecs.Components.Combat;
using Realm.Ecs.Components.Core;
using Realm.Ecs.Components.Movement;
using Realm.Ecs.Components.Resources;
using Realm.Ecs.Components.Tags;
using Realm.Ecs.Components.Terrain;
using Realm.Ecs.Services;

namespace Realm.Shared.Simulation;

public class GroundLootService
{
	public const float DefaultPickupRadius = 2.0f;

	private const float GroundOffset = 0.1f;

	private const int LootBufferCapacity = 4096;

	private const int PickupHolderCapacity = 2048;

	private const int DropHolderCapacity = 2048;

	private readonly record struct PickupHolder(Entity Unit, int LootItemId, Vector3 Position);

	private readonly record struct DropHolder(Entity Unit, string ItemId, int Charges, Vector3 Target, Vector3 Position, Entity Recipient);

	private static readonly QueryDescription AllLootQuery = new QueryDescription().WithAll<GroundLoot, Position>();
	private static readonly QueryDescription CandidateQuery = new QueryDescription().WithAll<Position, Owner, Health>().WithNone<Dead, Building>();
	private static readonly QueryDescription PickupHolderQuery = new QueryDescription().WithAll<PickupTask, Position>();
	private static readonly QueryDescription DropHolderQuery = new QueryDescription().WithAll<DropItemTask, Position>();

	private readonly SimulationContext _context;
	private readonly ItemGrantService _items;

	private readonly LootItemId[] _lootBuffer = new LootItemId[LootBufferCapacity];
	private readonly List<Entity> _expired = new();
	private readonly List<Entity> _sweepResult = new();
	private readonly List<PickupHolder> _pickupHolders = new();
	private readonly List<DropHolder> _dropHolders = new();
	private readonly EntityCallback<GroundLoot, Position> _collectAll;
	private readonly EntityCallback<Position, Owner, Health> _pickupCandidates;
	private readonly EntityCallback<PickupTask, Position> _collectPickupHolders;
	private readonly EntityCallback<DropItemTask, Position> _collectDropHolders;

	private float _pickupRadiusSquared;
	private int _collectedCount;
	private string _pickupItemTypeId = string.Empty;
	private int _pickupOwnerPlayerIndex = -1;

	public GroundLootService(SimulationContext context, ItemGrantService items)
	{
		_context = context;
		_items = items;
		_collectAll = CollectAll;
		_pickupCandidates = CollectPickupCandidates;
		_collectPickupHolders = CollectPickupHolders;
		_collectDropHolders = CollectDropHolders;
	}

	public EcsWorld World => _context.World;

	public LootItemId Spawn(string itemTypeId, Vector3 position, int charges = 1, float lifetime = 0f, float pickupRadius = DefaultPickupRadius, bool autoPickup = false, int ownerPlayerIndex = -1)
	{
		if (string.IsNullOrWhiteSpace(itemTypeId)) return LootItemId.Invalid;

		if (_context.WorldEntity != Entity.Null && World.IsAlive(_context.WorldEntity) && World.Has<TerrainState>(_context.WorldEntity))
		{
			_context.TerrainNavMeshService.GetHeightAndNormal(World.Get<TerrainState>(_context.WorldEntity), position.X, position.Z, out float groundHeight, out _);
			position = new Vector3(position.X, groundHeight + GroundOffset, position.Z);
		}

		var loot = new GroundLoot(0, itemTypeId, Math.Max(1, charges), Math.Max(0f, lifetime), pickupRadius, autoPickup, ownerPlayerIndex);
		Entity entity = World.Create(new Position(position), loot);

		ref GroundLoot placed = ref World.Get<GroundLoot>(entity);
		placed.UniqueId = entity.Id;
		return (LootItemId)entity.Id;
	}

	public bool TryRead(int lootItemId, out GroundLoot loot, out Vector3 position)
	{
		loot = default;
		position = Vector3.Zero;
		if (lootItemId <= 0) return false;

		var entity = new Entity(lootItemId);
		if (!World.IsAlive(entity)) return false;
		if (!World.Has<GroundLoot>(entity)) return false;

		loot = World.Get<GroundLoot>(entity);
		position = World.Has<Position>(entity) ? World.Get<Position>(entity).Value : Vector3.Zero;
		return true;
	}

	public ReadOnlySpan<LootItemId> All()
	{
		_collectedCount = 0;
		World.Query(in AllLootQuery, _collectAll);
		return new ReadOnlySpan<LootItemId>(_lootBuffer, 0, _collectedCount);
	}

	public ReadOnlySpan<LootItemId> InRadius(Vector3 center, float radius)
	{
		ReadOnlySpan<LootItemId> all = All();
		_pickupRadiusSquared = radius * radius;

		int kept = 0;
		for (int index = 0; index < all.Length; index++)
		{
			if (!TryRead(all[index].Value, out _, out Vector3 position)) continue;
			if (Vector3.DistanceSquared(position, center) > _pickupRadiusSquared) continue;

			_lootBuffer[kept++] = all[index];
		}

		return new ReadOnlySpan<LootItemId>(_lootBuffer, 0, kept);
	}

	public bool Despawn(int lootItemId)
	{
		if (lootItemId <= 0) return false;

		var entity = new Entity(lootItemId);
		if (!World.IsAlive(entity) || !World.Has<GroundLoot>(entity)) return false;

		World.Destroy(entity);
		return true;
	}

	public bool Collect(int lootItemId, Entity unit)
	{
		if (!TryRead(lootItemId, out GroundLoot loot, out _)) return false;
		if (!World.IsAlive(unit) || World.Has<Dead>(unit) || World.Has<Building>(unit)) return false;

		int ownerPlayerIndex = OwnerPlayerIndex(unit);
		if (loot.OwnerPlayerIndex >= 0 && ownerPlayerIndex != loot.OwnerPlayerIndex) return false;

		if (!_items.Equip(unit, loot.ItemTypeId, loot.Charges)) return false;

		Despawn(lootItemId);
		return true;
	}

	public bool CollectForPlayer(int lootItemId, int playerIndex)
	{
		if (!TryRead(lootItemId, out GroundLoot loot, out _)) return false;
		if (loot.OwnerPlayerIndex >= 0 && loot.OwnerPlayerIndex != playerIndex) return false;

		_sweepResult.Clear();
		_pickupItemTypeId = loot.ItemTypeId;
		_pickupOwnerPlayerIndex = playerIndex;
		World.Query(in CandidateQuery, _pickupCandidates);

		for (int index = 0; index < _sweepResult.Count; index++)
		{
			if (!_items.Equip(_sweepResult[index], loot.ItemTypeId, loot.Charges)) continue;

			Despawn(lootItemId);
			return true;
		}

		return false;
	}

	/// <summary>
	///     Ages every ground item and removes the ones whose time ran out. A unit never takes an item just by standing
	///     near it: the item goes to that unit only when it was ordered to pick it up, so a drop waits on the ground
	///     until a player right-clicks it with a unit selected. The order itself is walked in <see cref="StepPickupOrders" />.
	/// </summary>
	/// <param name="deltaSeconds">The length of the simulation tick the items are aged by.</param>
	public void Step(float deltaSeconds)
	{
		StepDropOrders();
		StepPickupOrders();

		_expired.Clear();
		_collectedCount = 0;
		World.Query(in AllLootQuery, _collectAll);
		if (_collectedCount == 0) return;

		for (int index = 0; index < _collectedCount; index++)
		{
			var entity = new Entity(_lootBuffer[index].Value);
			if (!World.IsAlive(entity) || !World.Has<GroundLoot>(entity)) continue;

			GroundLoot loot = World.Get<GroundLoot>(entity);
			if (loot.Lifetime <= 0f) continue;

			loot.RemainingLifetime -= deltaSeconds;
			World.Set(entity, loot);

			if (loot.RemainingLifetime <= 0f) _expired.Add(entity);
		}

		for (int index = 0; index < _expired.Count; index++)
		{
			if (World.IsAlive(_expired[index])) World.Destroy(_expired[index]);
		}
	}

	private void StepDropOrders()
	{
		_dropHolders.Clear();
		World.Query(in DropHolderQuery, _collectDropHolders);
		if (_dropHolders.Count == 0) return;

		for (int index = 0; index < _dropHolders.Count; index++)
		{
			DropHolder holder = _dropHolders[index];
			if (!World.IsAlive(holder.Unit) || !World.Has<DropItemTask>(holder.Unit)) continue;

			if (World.Has<Dead>(holder.Unit))
			{
				World.Remove<DropItemTask>(holder.Unit);
				continue;
			}

			bool atDropSpot = Vector3.DistanceSquared(holder.Position, holder.Target) <= DefaultPickupRadius * DefaultPickupRadius;
		if (!atDropSpot && World.Has<MoveTo>(holder.Unit)) continue;

			World.Remove<DropItemTask>(holder.Unit);
			if (World.Has<MoveTo>(holder.Unit)) World.Remove<MoveTo>(holder.Unit);
			if (World.Has<PathFollow>(holder.Unit)) World.Remove<PathFollow>(holder.Unit);

			int dropped = _items.TakeCharges(holder.Unit, holder.ItemId, holder.Charges);
			if (dropped <= 0) continue;

			if (HandOver(holder, dropped)) continue;

			Spawn(holder.ItemId, holder.Position, dropped, pickupRadius: DefaultPickupRadius, autoPickup: false, ownerPlayerIndex: OwnerPlayerIndex(holder.Unit));
		}
	}

	/// <summary>
	///     Puts the pieces leaving a unit's hands straight into the inventory of the unit it walked up to. Only the room
	///     that unit has is handed over: the rest goes to the ground at the giver's feet, so a full recipient never
	///     swallows the item and a partial handover never leaves the piece in limbo between the two inventories.
	/// </summary>
	/// <param name="holder">The unit letting the pieces go.</param>
	/// <param name="dropped">How many pieces left its inventory.</param>
	/// <returns>True when the pieces went to a unit and no ground item is owed.</returns>
	private bool HandOver(DropHolder holder, int dropped)
	{
		Entity recipient = holder.Recipient;
		if (recipient == Entity.Null || !World.IsAlive(recipient) || World.Has<Dead>(recipient)) return false;
		if (recipient == holder.Unit) return false;

		int handed = 0;
		while (handed < dropped && _items.CanCarry(recipient, holder.ItemId) && _items.Equip(recipient, holder.ItemId, 1))
		{
			handed++;
		}

		if (handed <= 0) return false;
		if (handed >= dropped) return true;

		Spawn(holder.ItemId, holder.Position, dropped - handed, pickupRadius: DefaultPickupRadius, autoPickup: false, ownerPlayerIndex: OwnerPlayerIndex(holder.Unit));
		return true;
	}

	/// <summary>
	///     Walks every unit that carries a pickup order: the item is taken once the unit stands within the item's own
	///     pickup radius, and the order is dropped when the item is gone or the unit has stopped short of it, so an
	///     order never leaves a unit standing at a wall waiting for something it cannot reach.
	/// </summary>
	private void StepPickupOrders()
	{
		_pickupHolders.Clear();
		World.Query(in PickupHolderQuery, _collectPickupHolders);
		if (_pickupHolders.Count == 0) return;

		for (int index = 0; index < _pickupHolders.Count; index++)
		{
			PickupHolder holder = _pickupHolders[index];
			if (!World.IsAlive(holder.Unit) || !World.Has<PickupTask>(holder.Unit)) continue;

			if (World.Has<Dead>(holder.Unit))
			{
				World.Remove<PickupTask>(holder.Unit);
				continue;
			}

			if (!TryRead(holder.LootItemId, out GroundLoot loot, out Vector3 lootPosition))
			{
				World.Remove<PickupTask>(holder.Unit);
				continue;
			}

			if (Vector3.Distance(holder.Position, lootPosition) <= loot.PickupRadius)
			{
				Collect(holder.LootItemId, holder.Unit);
				if (World.Has<PickupTask>(holder.Unit)) World.Remove<PickupTask>(holder.Unit);
				continue;
			}

			if (!World.Has<MoveTo>(holder.Unit)) World.Remove<PickupTask>(holder.Unit);
		}
	}

	private void CollectPickupHolders(Entity entity, ref PickupTask task, ref Position position)
	{
		if (_pickupHolders.Count == PickupHolderCapacity) return;

		_pickupHolders.Add(new PickupHolder(entity, task.LootEntity.Id, position.Value));
	}

	private void CollectDropHolders(Entity entity, ref DropItemTask task, ref Position position)
	{
		if (_dropHolders.Count == DropHolderCapacity) return;

		_dropHolders.Add(new DropHolder(entity, task.ItemId, task.Charges, task.Target, position.Value, task.Recipient));
	}

	private int OwnerPlayerIndex(Entity unit)
	{
		return World.TryGet<UnitOwnerPlayer>(unit, out UnitOwnerPlayer owner) ? owner.Value : -1;
	}

	private void CollectAll(Entity entity, ref GroundLoot loot, ref Position position)
	{
		if (_collectedCount == LootBufferCapacity) return;

		_lootBuffer[_collectedCount++] = (LootItemId)entity.Id;
	}

	private void CollectPickupCandidates(Entity entity, ref Position position, ref Owner owner, ref Health health)
	{
		if (health.Current <= 0f) return;
		if (owner.PlayerEntity.Value == Entity.Null) return;

		int playerIndex = World.TryGet<UnitOwnerPlayer>(entity, out UnitOwnerPlayer unitOwner) ? unitOwner.Value : -1;
		if (_pickupOwnerPlayerIndex >= 0 && playerIndex != _pickupOwnerPlayerIndex) return;
		if (!_items.CanCarry(entity, _pickupItemTypeId)) return;

		_sweepResult.Add(entity);
	}
}
