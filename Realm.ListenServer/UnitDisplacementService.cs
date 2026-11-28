using System;
using System.Collections.Generic;
using System.Numerics;
using Realm.Ecs;
using Realm.Ecs.Components.Combat;
using Realm.Ecs.Components.Core;
using Realm.Ecs.Components.Movement;
using Realm.Ecs.Components.Tags;
using Realm.Ecs.Services;

namespace Realm.ListenServer;

/// <summary>
///     Moves a pushed or pulled unit along its displacement instead of placing it at the end in one tick. A knockback
///     that teleports reads as a unit blinking across the arena: nothing is seen to travel, nothing is seen to stop, and
///     the hit that caused it has no weight. The displacement keeps the same end point the old step placed the unit at,
///     so no balance changes; only the moment it takes to arrive does.
/// </summary>
public class UnitDisplacementService
{
	private readonly List<Entity> _finished = new(32);

	/// <summary>
	///     Starts a displacement for a unit and takes the unit's position away from its orders for as long as it lasts. A
	///     second push while one is running replaces it from wherever the unit has reached, so a unit struck twice is not
	///     dragged backwards to the first push's origin.
	/// </summary>
	/// <param name="world">The world the unit lives in.</param>
	/// <param name="entity">The unit to move.</param>
	/// <param name="destination">Where the displacement ends.</param>
	/// <param name="durationSeconds">How long the movement takes.</param>
	public static void Begin(EcsWorld world, Entity entity, Vector3 destination, float durationSeconds)
	{
		if (!world.IsAlive(entity)) return;
		if (!world.Has<Position>(entity)) return;

		Vector3 origin = world.Get<Position>(entity).Value;
		if (Vector3.DistanceSquared(origin, destination) <= 0.0001f) return;

		// A unit walking somewhere of its own accord and a unit being thrown somewhere are two writers of one position.
		// The throw wins while it lasts: the order is dropped, movement stops planning the unit, and the displacement is
		// the only thing writing where it stands until it lands.
		CancelOrders(world, entity);

		world.SetOrAdd(entity, new UnitDisplacement
		{
			From = origin,
			To = destination,
			Elapsed = 0f,
			Duration = MathF.Max(0.05f, durationSeconds)
		});
	}

	private static void CancelOrders(EcsWorld world, Entity entity)
	{
		if (world.Has<MoveTo>(entity)) world.Remove<MoveTo>(entity);
		if (world.Has<PathFollow>(entity)) world.Remove<PathFollow>(entity);
		if (world.Has<HoldPosition>(entity)) world.Remove<HoldPosition>(entity);
		if (world.Has<WaypointQueue>(entity)) world.Remove<WaypointQueue>(entity);
		if (world.Has<Follow>(entity)) world.Remove<Follow>(entity);
		if (world.Has<AttackTarget>(entity)) world.Remove<AttackTarget>(entity);
		if (world.Has<AttackMove>(entity)) world.Remove<AttackMove>(entity);
		if (world.Has<Patrol>(entity)) world.Remove<Patrol>(entity);
		if (world.Has<Velocity>(entity)) world.SetOrAdd(entity, new Velocity(Vector3.Zero));
	}

	/// <summary>
	///     Advances every displacement in the world and retires the ones that have arrived. It runs on the authority's own
	///     tick, with no randomness and no allocation beyond the list of units it has just finished with.
	/// </summary>
	/// <param name="world">The world to advance.</param>
	/// <param name="deltaSeconds">The seconds this tick covers.</param>
	public void Step(EcsWorld world, float deltaSeconds)
	{
		if (_finished.Count > 0) _finished.Clear();

		foreach (Entity entity in world.Query<UnitDisplacement, Position>())
		{
			ref UnitDisplacement displacement = ref world.Get<UnitDisplacement>(entity);

			displacement.Elapsed += deltaSeconds;
			float progress = Math.Clamp(displacement.Elapsed / displacement.Duration, 0f, 1f);

			// A cubic ease-out starts at the speed the hit gave and settles as the unit stops, which is what a body
			// sliding over ground does; a linear slide reads as a conveyor belt.
			float inverse = 1f - progress;
			float eased = 1f - inverse * inverse * inverse;

			ref Position position = ref world.Get<Position>(entity);
			position.Value = Vector3.Lerp(displacement.From, displacement.To, eased);

			if (progress < 1f) continue;

			_finished.Add(entity);
		}

		for (int index = 0; index < _finished.Count; index++) world.Remove<UnitDisplacement>(_finished[index]);
	}
}
