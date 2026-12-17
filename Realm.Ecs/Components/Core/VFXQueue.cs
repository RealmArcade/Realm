using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Realm.Ecs.Components.Core;

/// <summary>
/// Holds the visual effect spawn requests waiting to be shown, in the order they were queued.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct VFXQueue
{
	/// <summary>How many slots hold a request.</summary>
	public int Count;

	/// <summary>The request slots, in the order the requests were queued.</summary>
	public VFXSlotArray Slots;

	/// <summary>Fills the queue from a supplied list, keeping the order the list states and dropping what does not fit.</summary>
	/// <param name="requests">The requests to queue, or null for an empty queue.</param>
	public VFXQueue(IReadOnlyList<VFXRequest>? requests)
	{
		this = default;
		if (requests == null) return;

		int copyCount = requests.Count < VFXSlotArray.Capacity ? requests.Count : VFXSlotArray.Capacity;
		for (int index = 0; index < copyCount; index++)
		{
			Slots[index] = requests[index];
		}

		Count = copyCount;
	}

	/// <summary>
	///     Adds one request to the end of the queue. A full queue drops its oldest request instead of refusing the new
	///     one, so the effects a player sees are the most recent ones.
	/// </summary>
	/// <param name="request">The effect to queue.</param>
	public void Enqueue(in VFXRequest request)
	{
		if (Count >= VFXSlotArray.Capacity)
		{
			for (int move = 0; move < VFXSlotArray.Capacity - 1; move++)
			{
				Slots[move] = Slots[move + 1];
			}

			Count = VFXSlotArray.Capacity - 1;
		}

		Slots[Count] = request;
		Count++;
	}

	/// <summary>Reads one queued request.</summary>
	/// <param name="index">The position to read, from zero up to one less than <see cref="Count" />.</param>
	/// <returns>The request at that position, or a default request when the position is not queued.</returns>
	public VFXRequest Get(int index)
	{
		return index < 0 || index >= Count ? default : Slots[index];
	}

	/// <summary>Drops every queued request, which is what a consumer does once it has shown them.</summary>
	public void Clear()
	{
		Count = 0;
		Slots = default;
	}
}
