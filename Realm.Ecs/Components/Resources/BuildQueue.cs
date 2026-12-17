using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Numerics;
using Realm.Ecs.Common;

namespace Realm.Ecs.Components.Resources;

/// <summary>
///     Holds a queue of pending construction tasks for a worker unit, to be executed sequentially after the current task completes.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct BuildQueue
{
	private int _count;
	private BuildQueueSlots _slots;

	/// <summary>How many construction orders wait in the queue.</summary>
	public readonly int Count => _count;

	public const int Capacity = GameplayConstants.BuildQueueCapacity;

	/// <summary>
	///     Adds a construction order to the end of the queue, and refuses it when the queue is full so the caller can report
	///     the refusal instead of dropping the order silently.
	/// </summary>
	/// <param name="type">The building type to construct.</param>
	/// <param name="position">Where the building is to be placed.</param>
	/// <param name="target">The entity the order was issued against, when it was issued on a unit or a resource.</param>
	/// <returns>Whether the queue had room for the order.</returns>
	public bool TryEnqueue(string type, Vector3 position, Entity target = default)
	{
		if (_count >= Capacity) return false;
		SetSlot(_count, type, position, target);
		_count++;
		return true;
	}

	/// <summary>Reads one queued order without taking it out of the queue.</summary>
	/// <param name="index">The position in the queue, from zero for the next order.</param>
	/// <param name="type">Receives the building type, or null when the index is outside the queue.</param>
	/// <param name="position">Receives the placement position.</param>
	public readonly void PeekAt(int index, out string? type, out Vector3 position)
	{
		if (index < 0 || index >= _count)
		{
			type = null;
			position = default;
			return;
		}

		GetSlot(index, out type, out position, out _);
	}

	/// <summary>Reads one queued order together with the entity it was issued against, without taking it out.</summary>
	/// <param name="index">The position in the queue, from zero for the next order.</param>
	/// <param name="type">Receives the building type, or null when the index is outside the queue.</param>
	/// <param name="position">Receives the placement position.</param>
	/// <param name="target">Receives the entity the order was issued against.</param>
	public readonly void PeekAt(int index, out string? type, out Vector3 position, out Entity target)
	{
		if (index < 0 || index >= _count)
		{
			type = null;
			position = default;
			target = default;
			return;
		}

		GetSlot(index, out type, out position, out target);
	}

	/// <summary>Takes the next order off the front of the queue, discarding the entity it was issued against.</summary>
	/// <param name="type">Receives the building type, or null when the queue was empty.</param>
	/// <param name="position">Receives the placement position.</param>
	/// <returns>Whether an order was waiting.</returns>
	public bool TryDequeue(out string? type, out Vector3 position)
	{
		return TryDequeue(out type, out position, out _);
	}

	/// <summary>
	///     Takes the next order off the front of the queue and shifts the rest forward, so the queue keeps its order after
	///     one construction starts.
	/// </summary>
	/// <param name="type">Receives the building type, or null when the queue was empty.</param>
	/// <param name="position">Receives the placement position.</param>
	/// <param name="target">Receives the entity the order was issued against.</param>
	/// <returns>Whether an order was waiting.</returns>
	public bool TryDequeue(out string? type, out Vector3 position, out Entity target)
	{
		if (_count == 0)
		{
			type = null;
			position = default;
			target = default;
			return false;
		}

		GetSlot(0, out type, out position, out target);
		for (int slotIndex = 0; slotIndex < _count - 1; slotIndex++)
		{
			_slots[slotIndex] = _slots[slotIndex + 1];
		}

		_slots[_count - 1] = default;
		_count--;
		return true;
	}

	private void SetSlot(int index, string? type, Vector3 position, Entity target)
	{
		_slots[index] = new BuildQueueSlot
		{
			TypeStringId = StringRegistry.GetOrAdd(type),
			Position = position,
			Target = target
		};
	}

	private readonly void GetSlot(int index, out string? type, out Vector3 position, out Entity target)
	{
		BuildQueueSlot slot = _slots[index];
		type = slot.TypeStringId != 0 ? StringRegistry.Get(slot.TypeStringId) : null;
		position = slot.Position;
		target = slot.Target;
	}
}

/// <summary>One queued construction order: the building's type, where it is to be placed, and the entity it was issued against.</summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct BuildQueueSlot
{
	/// <summary>The building type by string identifier, so one slot stays blittable.</summary>
	public int TypeStringId;

	/// <summary>Where the building is to be placed.</summary>
	public Vector3 Position;

	/// <summary>The entity the order was issued against, when it was issued on a unit or a resource.</summary>
	public Entity Target;
}

/// <summary>Inline room for a worker's whole build queue, keeping its pending orders inside the component rather than in a pooled list.</summary>
[InlineArray(GameplayConstants.BuildQueueCapacity)]
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct BuildQueueSlots
{
	/// <summary>The first slot; the inline array reaches the others by index.</summary>
	public BuildQueueSlot Element0;
}
