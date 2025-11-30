using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Realm.Ecs.Components.Core;

/// <summary>
/// Holds the ability identifiers an entity can currently use.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct AbilityState
{
	/// <summary>The content id handle of the interned ability id list, or 0 when the entity has none.</summary>
	public int Handle;
	/// <summary>How many abilities the list holds.</summary>
	public int Count;

	/// <summary>Interns the ability ids a definition starts with.</summary>
	/// <param name="abilities">The starting ability ids, or null to start empty.</param>
	public AbilityState(IReadOnlyList<string>? abilities)
	{
		Handle = InternTextIds(abilities, out int count);
		Count = count;
	}

	/// <summary>Reads the ability id at an index, or null when the index is out of range.</summary>
	/// <param name="index">The entry to read.</param>
	/// <returns>The ability id at that entry.</returns>
	public string? Get(int index)
	{
		if (index < 0 || index >= Count) return null;

		int textId = ContentIdStore.GetTextListItemId(Handle, index);
		return textId == 0 ? null : StringRegistry.Get(textId);
	}

	/// <summary>Whether the entity already holds an ability, matched without case.</summary>
	/// <param name="abilityId">The ability to look for.</param>
	/// <returns>Whether the ability is in the list.</returns>
	public bool Contains(string? abilityId)
	{
		if (string.IsNullOrEmpty(abilityId)) return false;

		for (int index = 0; index < Count; index++)
		{
			string? existing = Get(index);
			if (existing != null && string.Equals(existing, abilityId, StringComparison.OrdinalIgnoreCase)) return true;
		}

		return false;
	}

	/// <summary>Adds an ability to the end of the list, reinterning the payload because it is immutable.</summary>
	/// <param name="abilityId">The ability to add.</param>
	/// <returns>False when the id is empty or the ability is already held.</returns>
	public bool Add(string? abilityId)
	{
		int textId = StringRegistry.GetOrAdd(abilityId);
		if (textId == 0 || Contains(abilityId)) return false;

		Span<int> textIds = stackalloc int[Count + 1];
		for (int index = 0; index < Count; index++)
		{
			textIds[index] = ContentIdStore.GetTextListItemId(Handle, index);
		}

		textIds[Count] = textId;
		Handle = ContentIdStore.GetOrAddTextList(textIds);
		Count = textIds.Length;
		return true;
	}

	/// <summary>Collects every ability id into a list, skipping entries that resolve to nothing.</summary>
	/// <param name="destination">The list the ids are added to.</param>
	public void CopyTo(List<string> destination)
	{
		for (int index = 0; index < Count; index++)
		{
			string? abilityId = Get(index);
			if (abilityId != null) destination.Add(abilityId);
		}
	}

	/// <summary>Copies the ability ids into a new array, which a save or a network message needs.</summary>
	/// <returns>Every ability id, in list order.</returns>
	public string[] ToArray()
	{
		var abilityIds = new string[Count];
		for (int index = 0; index < Count; index++)
		{
			abilityIds[index] = Get(index) ?? string.Empty;
		}

		return abilityIds;
	}

	private static int InternTextIds(IReadOnlyList<string>? abilities, out int count)
	{
		count = 0;
		if (abilities == null || abilities.Count == 0) return 0;

		Span<int> textIds = stackalloc int[abilities.Count];
		int writeIndex = 0;
		for (int index = 0; index < abilities.Count; index++)
		{
			int textId = StringRegistry.GetOrAdd(abilities[index]);
			if (textId == 0) continue;
			textIds[writeIndex++] = textId;
		}

		count = writeIndex;
		return ContentIdStore.GetOrAddTextList(textIds.Slice(0, writeIndex));
	}
}
