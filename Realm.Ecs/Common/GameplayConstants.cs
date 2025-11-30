using Realm.Ecs.Components.Core;

namespace Realm.Ecs.Common;

/// <summary>
/// Shared simulation constants for gameplay.
/// </summary>
public static class GameplayConstants
{
	public const int MaxUnitsLimit = 200;
	public const int MaxProjectilesLimit = 100;
	public const float PathfindingGridSize = 10f;
	public const float UnitAnimationStepIntervalSeconds = 1f / 30f;
	public const int BuildQueueCapacity = 8;

	/// <summary>
	///     Contact radius assumed for a unit whose CollisionRadius component is absent, expressed
	///     as a fraction of its collision scale. An explicit radius at or below zero disables collision.
	/// </summary>
	public const float DefaultCollisionRadius = 1.2f;

	/// <summary>
	///     Contact radius assumed for props (trees, rocks, ...) whose CollisionRadius component is
	///     absent, expressed as a fraction of their collision scale.
	/// </summary>
	public const float DefaultPropCollisionRadius = 1.5f;

	/// <summary>
	///     Contact radius assumed for buildings whose CollisionRadius component is absent, expressed
	///     as a fraction of their collision scale.
	/// </summary>
	public const float DefaultBuildingCollisionRadius = 1.5f;

	/// <summary>
	///     Collision radius values at or below this have no collision. Movement separation, obstacle
	///     collision and navigation obstacle collection skip these bodies.
	/// </summary>
	public const float MinimumAuthoredCollisionRadius = 0f;

	/// <summary>
	///     Fraction of the combined collision radii at which units start being pushed apart.
	///     Lower values let units overlap and clump together more (and squeeze through gaps
	///     narrower than their collision diameter), higher values keep them spread out.
	///     Combat melee reach uses the same value so melee units can always close to a
	///     distance where they can attack.
	/// </summary>
	public const float CollisionSeparationFactor = 0.6f;

	/// <summary>
	///     Resolves the contact radius of a unit body from its authored CollisionRadius and
	///     CollisionScale. A value at or below zero disables collision and resolves to zero.
	/// </summary>
	public static float ResolveUnitContactRadius(float authoredRadius, float scale)
	{
		return ResolveContactRadius(authoredRadius, scale);
	}

	/// <summary>
	///     Resolves the contact radius of a body from its authored CollisionRadius and
	///     CollisionScale. A value at or below zero disables collision and resolves to zero.
	/// </summary>
	public static float ResolveContactRadius(float authoredRadius, float scale)
	{
		if (authoredRadius <= 0f) return 0f;
		float radius = authoredRadius * scale;
		return radius > 0f ? radius : 0f;
	}

	/// <summary>
	///     Resolves the world-space contact radius of an entity from the shared collision
	///     components. A CollisionRadius at or below zero disables collision; an absent component
	///     falls back to the default radius scaled by CollisionScale.
	/// </summary>
	public static float ResolveBodyRadius(EcsWorld? world, Entity entity, float defaultRadius)
	{
		if (world == null || !world.IsAlive(entity)) return 0f;

		float scale = world.Has<CollisionScale>(entity) ? world.Get<CollisionScale>(entity).Value : 1.0f;
		if (!world.Has<CollisionRadius>(entity))
		{
			float fallback = defaultRadius * scale;
			return fallback > 0f ? fallback : 0f;
		}

		return ResolveContactRadius(world.Get<CollisionRadius>(entity).Value, scale);
	}

	/// <summary>
	///     Resolves the world-space selection radius of an entity. An authored <see cref="SelectionRadius"/> above zero
	///     wins and is scaled by <see cref="CollisionScale"/>; otherwise the body's collision radius is used so the
	///     selection circle follows the collision footprint when no separate value is set.
	/// </summary>
	public static float ResolveSelectionRadius(EcsWorld? world, Entity entity, float defaultRadius)
	{
		if (world == null || !world.IsAlive(entity)) return 0f;

		float scale = world.Has<CollisionScale>(entity) ? world.Get<CollisionScale>(entity).Value : 1.0f;
		float authoredSelectionRadius = world.Has<SelectionRadius>(entity) ? world.Get<SelectionRadius>(entity).Value : 0f;
		if (authoredSelectionRadius > 0f) return ResolveContactRadius(authoredSelectionRadius, scale);

		return ResolveBodyRadius(world, entity, defaultRadius);
	}
}
