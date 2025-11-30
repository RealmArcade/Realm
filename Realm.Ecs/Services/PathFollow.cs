using System.Numerics;

namespace Realm.Ecs.Services;

/// <summary>
/// Caches the pathfinding waypoints for navigation to avoid GC allocations in the tick query loop.
/// </summary>
public struct PathFollow
{
	/// <summary>The inline waypoints the current path runs through, reused on every replan.</summary>
	public WaypointBuffer Waypoints;

	/// <summary>How many waypoints of the buffer the current path uses.</summary>
	public int WaypointCount;

	/// <summary>Which waypoint the unit is walking toward.</summary>
	public int CurrentWaypointIndex;

	/// <summary>Where the path was asked to end, which may differ from the last waypoint.</summary>
	public Vector3 Target;

	/// <summary>Where the unit stood on the previous tick, which the stuck check compares against.</summary>
	public Vector3 LastPosition;

	/// <summary>How long the unit has made no useful progress, which triggers a replan once it grows.</summary>
	public float StuckTime;

	/// <summary>Seconds since the path was last computed, so a unit does not replan on every tick.</summary>
	public float TimeSinceLastReplan;

	/// <summary>The byte behind <see cref="IsJitterReplanned" />, so the struct stays blittable.</summary>
	public byte IsJitterReplannedByte;

	/// <summary>Whether the path was already replanned to shake off a crowd that held the unit in place.</summary>
	public bool IsJitterReplanned
	{
		get => IsJitterReplannedByte != 0;
		set => IsJitterReplannedByte = value ? (byte)1 : (byte)0;
	}

	/// <summary>The byte behind <see cref="HasValidCorridor" />, so the struct stays blittable.</summary>
	public byte HasValidCorridorByte;

	/// <summary>Whether the cached path was computed and still describes a route the unit can walk.</summary>
	public bool HasValidCorridor
	{
		get => HasValidCorridorByte != 0;
		set => HasValidCorridorByte = value ? (byte)1 : (byte)0;
	}
}