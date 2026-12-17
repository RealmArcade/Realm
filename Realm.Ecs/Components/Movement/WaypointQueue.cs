using System.Runtime.InteropServices;
using System.Numerics;

namespace Realm.Ecs.Components.Movement;

/// <summary>
/// Stores a queue of pending waypoints for sequential pathing, each with the ground item to collect there when it is a queued pickup.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct WaypointQueue
{
	/// <summary>The pending waypoints, stored inline so the component stays blittable.</summary>
	public WaypointBuffer Waypoints;
	/// <summary>The ground item standing at each pending waypoint, or <see cref="Entity.Null" /> for a plain move.</summary>
	public WaypointTargetBuffer Targets;
	/// <summary>How many waypoints are pending.</summary>
	public int Count;

	/// <summary>Starts the queue with the one waypoint a plain move order names.</summary>
	/// <param name="target">The destination of the first waypoint.</param>
	public WaypointQueue(Vector3 target)
	{
		Count = 1;
		Waypoints[0] = target;
		Targets[0] = Entity.Null;
	}

	/// <summary>Queues one more plain move waypoint, which is what a queued shift-click move appends.</summary>
	/// <param name="wp">The waypoint to append.</param>
	public void Add(Vector3 wp)
	{
		if (Count >= WaypointBuffer.Length) return;

		Waypoints[Count] = wp;
		Targets[Count] = Entity.Null;
		Count++;
	}

	/// <summary>Queues one more waypoint together with the ground item to collect on arrival.</summary>
	/// <param name="wp">The waypoint to append.</param>
	/// <param name="target">The ground item to collect there, or <see cref="Entity.Null" /> for a plain move.</param>
	public void Add(Vector3 wp, Entity target)
	{
		if (Count >= WaypointBuffer.Length) return;

		Waypoints[Count] = wp;
		Targets[Count] = target;
		Count++;
	}

	/// <summary>Takes the next waypoint and shifts the rest down.</summary>
	/// <returns>The waypoint that was first in the queue.</returns>
	public Vector3 Dequeue()
	{
		return Dequeue(out _);
	}

	/// <summary>Takes the next waypoint together with the ground item standing there, and shifts the rest down.</summary>
	/// <param name="target">Receives the ground item the waypoint names, or <see cref="Entity.Null" /> for a plain move.</param>
	/// <returns>The waypoint that was first in the queue.</returns>
	public Vector3 Dequeue(out Entity target)
	{
		if (Count == 0)
		{
			throw new InvalidOperationException("Queue is empty");
		}

		Vector3 first = Waypoints[0];
		target = Targets[0];
		for (int i = 1; i < Count; i++)
		{
			Waypoints[i - 1] = Waypoints[i];
			Targets[i - 1] = Targets[i];
		}

		Count--;
		return first;
	}
}
