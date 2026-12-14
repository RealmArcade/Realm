using System.Numerics;
using DotRecast.Detour;

namespace Realm.Ecs.Services;

/// <summary>
///     A cached verdict on whether one attacker can route to one target, carrying the positions and navmesh it was judged
///     against so a moved attacker, a moved target or a rebuilt mesh can invalidate it.
/// </summary>
public readonly struct RouteReachabilityEntry
{
	/// <summary>Whether the attacker could route to the target when the verdict was made.</summary>
	public readonly bool Reachable;
	/// <summary>Position the attacker stood at when the verdict was made.</summary>
	public readonly Vector3 AttackerPos;
	/// <summary>Position of the target when the verdict was made.</summary>
	public readonly Vector3 TargetPos;
	/// <summary>Navmesh the verdict was judged on, so a rebuilt mesh invalidates it.</summary>
	public readonly DtNavMeshQuery? Query;
	/// <summary>Time the verdict was made, so a stale one can be thrown away.</summary>
	public readonly float Timestamp;

	/// <summary>Records one verdict together with everything it was judged against.</summary>
	/// <param name="reachable">Whether a route exists.</param>
	/// <param name="attackerPos">Where the attacker stood.</param>
	/// <param name="targetPos">Where the target stood.</param>
	/// <param name="query">The navmesh the route was searched on.</param>
	/// <param name="timestamp">When the search ran.</param>
	public RouteReachabilityEntry(bool reachable, Vector3 attackerPos, Vector3 targetPos, DtNavMeshQuery? query, float timestamp)
	{
		Reachable = reachable;
		AttackerPos = attackerPos;
		TargetPos = targetPos;
		Query = query;
		Timestamp = timestamp;
	}
}