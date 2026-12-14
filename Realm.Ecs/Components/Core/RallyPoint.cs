using System.Runtime.InteropServices;
using System.Numerics;
using Realm.Ecs.Components.Movement;

namespace Realm.Ecs.Components.Core;

/// <summary>
///     Represents a rally point with a queue of waypoints for trained units to move along upon spawning.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct RallyPoint
{
	/// <summary>Fixed buffer of waypoints, so the component stays blittable and allocates nothing.</summary>
	public WaypointBuffer Waypoints;
	/// <summary>How many waypoints of the buffer are in use.</summary>
	public int Count;

	/// <summary>Creates a rally point that sends spawned units to one place.</summary>
	/// <param name="target">The place spawned units walk to.</param>
	public RallyPoint(Vector3 target)
	{
		Count = 1;
		Waypoints[0] = target;
	}

	/// <summary>Appends a waypoint, which a player does by right-clicking a further place with shift held.</summary>
	/// <param name="wp">The waypoint to add behind the last one.</param>
	public void Add(Vector3 wp)
	{
		if (Count < 16)
		{
			Waypoints[Count] = wp;
			Count++;
		}
	}
}