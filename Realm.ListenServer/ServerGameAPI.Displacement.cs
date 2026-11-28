using System;
using System.Numerics;
using Realm.Ecs;
using Realm.Ecs.Components.Core;
using Realm.MapAPI;
using Realm.Shared;

namespace Realm.ListenServer;

public partial class ServerGameAPI
{
	private const float PushSampleStepMetres = 0.5f;
	private const float DefaultPushSeconds = 0.22f;

	/// <summary>
	///     Pushes or pulls a unit over a moment instead of placing it at the end of the movement in one tick. The distance
	///     is measured away from the point the push comes from, so a negative distance pulls the unit towards it.
	/// </summary>
	/// <param name="unit">The unit to move.</param>
	/// <param name="from">The point the push comes from.</param>
	/// <param name="distance">How far to move it, or how far to pull it when negative.</param>
	/// <param name="duration">How long the movement takes, in seconds.</param>
	/// <param name="pathMode">Whether ground the unit could not walk over stops the push.</param>
	public void PushUnit(UnitId unit, Vector3 from, float distance, float duration, PushPathMode pathMode = PushPathMode.IgnorePathing)
	{
		Entity entity = ResolveUnit(unit);
		if (entity == Entity.Null) return;
		if (!World.Has<Position>(entity)) return;
		if (MathF.Abs(distance) <= 0.0001f) return;

		Vector3 origin = World.Get<Position>(entity).Value;
		Vector3 delta = origin - from;
		Vector3 direction = delta.LengthSquared() <= 0.0001f ? new Vector3(0f, 0f, 1f) : Vector3.Normalize(delta);
		if (distance < 0f) direction = -direction;

		float travelled = MathF.Abs(distance);
		Vector3 destination = origin + direction * travelled;

		if (pathMode == PushPathMode.StopAtObstacle)
		{
			Vector3 reachable = origin;
			for (float step = PushSampleStepMetres; step <= travelled; step += PushSampleStepMetres)
			{
				Vector3 candidate = origin + direction * step;
				if (!((IGameAPI)this).IsPointPassable(candidate.X, candidate.Z, PathingFlags.Ground)) break;
				reachable = candidate;
			}

			destination = reachable;
		}

		UnitDisplacementService.Begin(World, entity, destination, duration <= 0f ? DefaultPushSeconds : duration);
	}
}
