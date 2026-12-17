using Realm.Ecs;
using Realm.Ecs.Common;
using Realm.Ecs.Components.Combat;
using Realm.Ecs.Components.Movement;
using Realm.Ecs.Components.Resources;
using Realm.Ecs.Components.Tags;


namespace Realm.Ecs.Utils;

/// <summary>
/// Answers whether a unit has anything to do, so a caller that must not disturb a busy unit reads one answer instead of
/// testing every order component itself.
/// </summary>
public static class UnitActivityHelper
{
	/// <summary>
	/// Reports whether the unit holds an order that still runs: a move, a build, an attack, a follow, a patrol, a gather
	/// trip, a queued waypoint or a build queue with work left.
	/// </summary>
	/// <param name="world">The world the unit lives in.</param>
	/// <param name="entity">The unit to inspect.</param>
	/// <returns>Whether the unit is busy with an order.</returns>
	public static bool IsUnitActive(EcsWorld world, Entity entity)
	{
		return world.Has<MoveTo>(entity) ||
			   world.Has<BuildTask>(entity) ||
			   world.Has<AttackTarget>(entity) ||
			   world.Has<AttackMove>(entity) ||
			   world.Has<Follow>(entity) ||
			   world.Has<Patrol>(entity) ||
			   world.Has<Gatherer>(entity) ||
			   world.Has<WaypointQueue>(entity) ||
			   (world.Has<BuildQueue>(entity) && world.Get<BuildQueue>(entity).Count > 0);
	}
}
