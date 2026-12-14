using System.Runtime.InteropServices;
using System.Numerics;

namespace Realm.Ecs.Components.Movement;

/// <summary>
/// Stores a queue of pending waypoints for sequential pathing.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct WaypointQueue
{
	/// <summary>The pending waypoints, stored inline so the component stays blittable.</summary>
	public WaypointBuffer Waypoints;
	/// <summary>How many waypoints are pending.</summary>
	public int Count;

	/// <summary>Starts the queue with the one waypoint a plain move order names.</summary>
	/// <param name="target">The destination of the first waypoint.</param>
	public WaypointQueue(Vector3 target)
	{
		Count = 1;
		Waypoints[0] = target;
	}

	/// <summary>Queues one more waypoint, which is what a queued shift-click order appends.</summary>
	/// <param name="wp">The waypoint to append.</param>
	public void Add(Vector3 wp)
	{
		if (Count < 16)
		{
			Waypoints[Count] = wp;
			Count++;
		}
	}

	/// <summary>Takes the next waypoint and shifts the rest down.</summary>
	/// <returns>The waypoint that was first in the queue.</returns>
	public Vector3 Dequeue()
	{
		if (Count == 0)
		{
			throw new InvalidOperationException("Queue is empty");
		}

		Vector3 first = Waypoints[0];
		for (int i = 1; i < Count; i++)
		{
			Waypoints[i - 1] = Waypoints[i];
		}

		Count--;
		return first;
	}
}