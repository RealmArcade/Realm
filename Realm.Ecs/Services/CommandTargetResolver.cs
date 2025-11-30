using System;
using System.Numerics;
using Realm.Ecs.Common;
using Realm.Ecs.Components.Core;
using Realm.Ecs.Components.Meta;
using Realm.Ecs.Components.Tags;

namespace Realm.Ecs.Services;

/// <summary>
///     The resources and the time one production order costs, as the map authored them.
/// </summary>
public readonly struct ProductionCosts
{
	/// <summary>The gold one order costs.</summary>
	public readonly float Gold;

	/// <summary>The wood one order costs.</summary>
	public readonly float Wood;

	/// <summary>The stone one order costs.</summary>
	public readonly float Stone;

	/// <summary>How long one order takes to build, in seconds.</summary>
	public readonly float ProductionTime;

	/// <summary>States everything one order of a unit, building or upgrade costs.</summary>
	/// <param name="gold">The gold one order costs.</param>
	/// <param name="wood">The wood one order costs.</param>
	/// <param name="stone">The stone one order costs.</param>
	/// <param name="productionTime">How long one order takes to build, in seconds.</param>
	public ProductionCosts(float gold, float wood, float stone, float productionTime)
	{
		Gold = gold;
		Wood = wood;
		Stone = stone;
		ProductionTime = productionTime;
	}
}

/// <summary>
///     What one ability costs its caster and how far it reaches, as the map authored it.
/// </summary>
public readonly struct AbilityRules
{
	/// <summary>The mana the cast spends, which a cheat can waive.</summary>
	public readonly float ManaCost;

	/// <summary>How long the ability stays on cooldown after a cast, in seconds.</summary>
	public readonly float Cooldown;

	/// <summary>How far a target may be from the caster, in world units.</summary>
	public readonly float TargetRange;

	/// <summary>States everything one ability costs and how far it reaches.</summary>
	/// <param name="manaCost">The mana the cast spends.</param>
	/// <param name="cooldown">How long the ability stays on cooldown after a cast, in seconds.</param>
	/// <param name="targetRange">How far a target may be from the caster, in world units.</param>
	public AbilityRules(float manaCost, float cooldown, float targetRange)
	{
		ManaCost = manaCost;
		Cooldown = cooldown;
		TargetRange = targetRange;
	}
}

/// <summary>
///     What one tech track costs and how far it goes, as the map authored it. The canonical id is the template's own
///     name rather than whatever alias an order used, so the level a player is on is keyed the same way by every
///     process that reads it.
/// </summary>
public readonly struct UpgradeRules
{
	/// <summary>The template's own identifier, which every process keys the player's level by.</summary>
	public readonly string CanonicalId;

	/// <summary>The highest level the track goes to.</summary>
	public readonly int MaxLevel;

	/// <summary>The gold each level costs.</summary>
	public readonly float Gold;

	/// <summary>The wood each level costs.</summary>
	public readonly float Wood;

	/// <summary>The stone each level costs.</summary>
	public readonly float Stone;

	/// <summary>States what one tech track costs and how far it goes.</summary>
	/// <param name="canonicalId">The template's own identifier.</param>
	/// <param name="maxLevel">The highest level the track goes to.</param>
	/// <param name="gold">The gold each level costs.</param>
	/// <param name="wood">The wood each level costs.</param>
	/// <param name="stone">The stone each level costs.</param>
	public UpgradeRules(string canonicalId, int maxLevel, float gold, float wood, float stone)
	{
		CanonicalId = canonicalId;
		MaxLevel = maxLevel;
		Gold = gold;
		Wood = wood;
		Stone = stone;
	}
}

/// <summary>
///     Turns the entity ids a client names in a command into entities in this process's world, and finds the prop a
///     gather order points at. The process that owns the world carved those ids out of it, so a wire id is the entity
///     id there; a peer holds local entities the snapshot mapped from the authority's ids, so it translates through the
///     match's mapping. Either way a command is resolved without a scene node.
/// </summary>
public class CommandTargetResolver
{
	private static readonly QueryDescription PropQuery = QueryCache.AllPropIdentityAndPositionNoneDeadQuery;

	private readonly SimulationContext _context;
	private readonly EntityCallback<Position> _collectClosestProp;

	private Entity _closestProp = Entity.Null;
	private float _closestPropDistance = float.MaxValue;
	private Vector3 _closestPropOrigin;
	private string? _closestPropFilter;

	/// <summary>Creates the resolver for one simulation context, whose world and mapping it reads.</summary>
	/// <param name="context">The context that owns the world the resolver reads.</param>
	public CommandTargetResolver(SimulationContext context)
	{
		_context = context;
		_collectClosestProp = CollectClosestProp;
	}

	/// <summary>
	///     True on the process that owns the world, where a wire id is the entity id it was carved from. A peer that
	///     received its entities over the snapshot sets this false and resolves through the mapping instead.
	/// </summary>
	public bool OwnsEntityIds { get; set; } = true;

	/// <summary>The entity a command names, or <see cref="Entity.Null" /> when the id names nothing that is alive here.</summary>
	public Entity Resolve(int wireEntityId)
	{
		return TryResolve(wireEntityId, out Entity entity) ? entity : Entity.Null;
	}

	/// <summary>Resolves a wire id without throwing when it names nothing alive, for a caller that can carry on.</summary>
	/// <param name="wireEntityId">The id the command arrived with.</param>
	/// <param name="entity">The entity the id names here, or <see cref="Entity.Null" /> when it names nothing alive.</param>
	/// <returns>True when the id names a living entity in this process.</returns>
	public bool TryResolve(int wireEntityId, out Entity entity)
	{
		entity = Entity.Null;
		if (wireEntityId <= 0) return false;

		if (OwnsEntityIds)
		{
			var candidate = new Entity(wireEntityId);
			if (!_context.World.IsAlive(candidate)) return false;

			entity = candidate;
			return true;
		}

		Entity worldEntity = _context.WorldEntity;
		if (worldEntity == Entity.Null || !_context.World.IsAlive(worldEntity)) return false;
		if (!_context.World.Has<NetworkMappingState>(worldEntity)) return false;

		if (!_context.World.Get<NetworkMappingState>(worldEntity).ServerToClientEntityMap.TryGetValue(wireEntityId, out Entity localEntity)) return false;
		if (localEntity == Entity.Null || !_context.World.IsAlive(localEntity)) return false;

		entity = localEntity;
		return true;
	}

	/// <summary>The id a command has to name this entity by, so an order round-trips through the same id it arrived on.</summary>
	public int ToWireEntityId(Entity entity)
	{
		if (entity == Entity.Null) return 0;
		if (OwnsEntityIds) return entity.Id;

		Entity worldEntity = _context.WorldEntity;
		if (worldEntity == Entity.Null || !_context.World.Has<NetworkMappingState>(worldEntity)) return 0;

		return _context.World.Get<NetworkMappingState>(worldEntity).ClientToServerEntityMap.TryGetValue(entity.Id, out int serverEntityId) ? serverEntityId : 0;
	}

	/// <summary>
	///     Finds the prop nearest a position, which is how a gather order that names an area rather than an entity picks its
	///     target. An empty template id accepts any prop.
	/// </summary>
	/// <param name="position">The world position to search from.</param>
	/// <param name="propId">The template id to restrict the search to, or empty to accept any prop.</param>
	/// <param name="propEntity">The prop found, or <see cref="Entity.Null" /> when none matched.</param>
	/// <param name="resolvedPropId">The template id of the prop found, or empty when none matched.</param>
	/// <param name="propPosition">Where the prop found stands, or zero when none matched.</param>
	/// <returns>True when a prop matched.</returns>
	public bool TryFindClosestProp(Vector3 position, string propId, out Entity propEntity, out string resolvedPropId, out Vector3 propPosition)
	{
		_closestProp = Entity.Null;
		_closestPropDistance = float.MaxValue;
		_closestPropOrigin = position;
		_closestPropFilter = string.IsNullOrEmpty(propId) ? null : propId;

		EcsWorld world = _context.World;
		if (world != null) world.Query(in PropQuery, _collectClosestProp);

		propEntity = _closestProp;
		if (propEntity == Entity.Null)
		{
			resolvedPropId = string.Empty;
			propPosition = Vector3.Zero;
			return false;
		}

		resolvedPropId = world!.Has<PropIdentity>(propEntity) ? world.Get<PropIdentity>(propEntity).PropId : string.Empty;
		propPosition = world.Has<Position>(propEntity) ? world.Get<Position>(propEntity).Value : Vector3.Zero;
		return true;
	}

	private void CollectClosestProp(Entity entity, ref Position position)
	{
		EcsWorld world = _context.World;
		if (world.Has<Dead>(entity)) return;

		if (_closestPropFilter != null)
		{
			if (!world.Has<PropIdentity>(entity)) return;
			if (!string.Equals(world.Get<PropIdentity>(entity).PropId, _closestPropFilter, StringComparison.Ordinal)) return;
		}

		float distance = Vector3.Distance(position.Value, _closestPropOrigin);
		if (distance >= _closestPropDistance) return;

		_closestPropDistance = distance;
		_closestProp = entity;
	}
}
