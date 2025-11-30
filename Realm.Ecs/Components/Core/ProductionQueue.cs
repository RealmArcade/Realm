using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Realm.Ecs.Components.Core;

/// <summary>
/// Holds the unit production and training queue state for a production building.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct ProductionQueue
{
	/// <summary>Handle of the payload that holds the queued unit ids, kept outside the component arrays.</summary>
	public int Handle;
	/// <summary>How many units are waiting in the queue.</summary>
	public int Count;
	/// <summary>Seconds spent on the unit in production now.</summary>
	public float CurrentProgress;
	/// <summary>Seconds the unit in production takes in total.</summary>
	public float BuildTime;

	/// <summary>Creates an empty queue with the default build time of a first unit.</summary>
	public ProductionQueue()
	{
		Handle = 0;
		Count = 0;
		CurrentProgress = 0f;
		BuildTime = 10f;
	}

	/// <summary>Reads the unit id waiting at one position, or null when the position is empty.</summary>
	/// <param name="index">The position in the queue, counted from zero at the front.</param>
	public string? Get(int index)
	{
		if (index < 0 || index >= Count) return null;

		int textId = ContentIdStore.GetTextListItemId(Handle, index);
		return textId == 0 ? null : StringRegistry.Get(textId);
	}

	/// <summary>Adds a unit id to the back of the queue.</summary>
	/// <param name="unitId">The authored unit id to produce.</param>
	/// <returns>Whether the id was added, which fails for an empty id.</returns>
	public bool Enqueue(string? unitId)
	{
		int textId = StringRegistry.GetOrAdd(unitId);
		if (textId == 0) return false;

		Span<int> textIds = stackalloc int[Count + 1];
		CopyTextIds(textIds);
		textIds[Count] = textId;
		ApplyTextIds(textIds);
		return true;
	}

	/// <summary>
	///     Removes the unit at one position, which a player does to cancel an order. The queue keeps its order, so the units
	///     behind the removed one move up by one place.
	/// </summary>
	/// <param name="index">The position to remove, counted from zero at the front.</param>
	/// <returns>The id of the removed unit, or null when the position was empty.</returns>
	public string? RemoveAt(int index)
	{
		if (index < 0 || index >= Count) return null;

		int removedTextId = ContentIdStore.GetTextListItemId(Handle, index);
		Span<int> textIds = stackalloc int[Count - 1];
		int writeIndex = 0;
		for (int readIndex = 0; readIndex < Count; readIndex++)
		{
			if (readIndex == index) continue;
			textIds[writeIndex++] = ContentIdStore.GetTextListItemId(Handle, readIndex);
		}

		ApplyTextIds(textIds);
		return removedTextId == 0 ? null : StringRegistry.Get(removedTextId);
	}

	/// <summary>Empties the queue and releases its payload handle.</summary>
	public void Clear()
	{
		Handle = 0;
		Count = 0;
	}

	/// <summary>Replaces the whole queue with a list, which a load or a copy does.</summary>
	/// <param name="unitIds">The unit ids in queue order, or null to clear the queue.</param>
	public void Replace(IReadOnlyList<string>? unitIds)
	{
		if (unitIds == null || unitIds.Count == 0)
		{
			Clear();
			return;
		}

		Span<int> textIds = stackalloc int[unitIds.Count];
		for (int index = 0; index < unitIds.Count; index++)
		{
			textIds[index] = StringRegistry.GetOrAdd(unitIds[index]);
		}

		ApplyTextIds(textIds);
	}

	/// <summary>Appends the queued unit ids to a list, in queue order.</summary>
	public void CopyTo(List<string> destination)
	{
		for (int index = 0; index < Count; index++)
		{
			string? unitId = Get(index);
			if (unitId != null) destination.Add(unitId);
		}
	}

	/// <summary>Copies the queue into a new array, which allocates and is meant for saving rather than for ticks.</summary>
	public string[] ToArray()
	{
		var unitIds = new string[Count];
		for (int index = 0; index < Count; index++)
		{
			unitIds[index] = Get(index) ?? string.Empty;
		}

		return unitIds;
	}

	private void CopyTextIds(Span<int> destination)
	{
		for (int index = 0; index < Count; index++)
		{
			destination[index] = ContentIdStore.GetTextListItemId(Handle, index);
		}
	}

	private void ApplyTextIds(ReadOnlySpan<int> textIds)
	{
		Handle = ContentIdStore.GetOrAddTextList(textIds);
		Count = textIds.Length;
	}
}
