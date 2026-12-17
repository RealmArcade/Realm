using Realm.Ecs.Common;
using Realm.Ecs.Components.Stats;

namespace Realm.Ecs.Services;

/// <summary>
///     Reads the stat snapshot that the derived stat pipeline writes. Modifiers are already folded
///     into these values, so a read never re-applies them.
/// </summary>
public class StatService
{
	private readonly SimulationContext _context;

	/// <summary>Binds the service to one process's simulation, whose stat snapshot it reads.</summary>
	/// <param name="context">The simulation context this service belongs to.</param>
	public StatService(SimulationContext context)
	{
		_context = context;
	}

	/// <summary>
	///     Gets the current value of a stat. O(1), allocation free, and consistent with the value
	///     gameplay uses because both come from the same snapshot.
	/// </summary>
	public float GetStatValue(Entity entity, StatId statId)
	{
		EcsWorld? world = _context.World;
		if (world == null || !world.Has<Stats>(entity)) return 0f;

		ref var stats = ref world.Get<Stats>(entity);
		return stats.TryGetValue(statId, out var value) ? value : 0f;
	}
}
