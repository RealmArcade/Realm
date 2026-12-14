using System.Collections.Generic;
using System.Runtime.InteropServices;
using Realm.Ecs.Common;

namespace Realm.Ecs.Components.Core;

/// <summary>
/// Holds the individual spell cooldown timers running on an entity or player.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct SpellCooldowns
{
	/// <summary>How many cooldown entries the slots hold.</summary>
	public int Count;
	/// <summary>The cooldown entries, stored inline so the component stays blittable.</summary>
	public BuffSlotArray Slots;

	/// <summary>Builds the component with the cooldowns a definition starts with, each running at full duration.</summary>
	/// <param name="initialCooldowns">The starting cooldown per spell id, or null to start empty.</param>
	public SpellCooldowns(IReadOnlyDictionary<string, float>? initialCooldowns)
	{
		this = default;
		if (initialCooldowns == null) return;

		foreach (var pair in initialCooldowns)
		{
			Set(pair.Key, pair.Value, pair.Value);
		}
	}

	/// <summary>Reads what is left of one spell's cooldown.</summary>
	/// <param name="spellId">The spell to read.</param>
	/// <param name="remaining">The seconds left, or 0 when the spell is ready or unknown.</param>
	/// <returns>Whether the spell holds a cooldown at all.</returns>
	public bool TryGetValue(string? spellId, out float remaining)
	{
		return TimedStatusSlots.TryGetValue(in Slots, Count, spellId, out remaining);
	}

	/// <summary>Reads the full length of one spell's cooldown, which a cooldown sweep draws.</summary>
	/// <param name="spellId">The spell to read.</param>
	/// <param name="duration">The seconds the cooldown started with.</param>
	/// <returns>Whether the spell holds a cooldown at all.</returns>
	public bool TryGetDuration(string? spellId, out float duration)
	{
		return TimedStatusSlots.TryGetDuration(in Slots, Count, spellId, out duration);
	}

	/// <summary>Starts or restarts a spell's cooldown.</summary>
	/// <param name="spellId">The spell the cooldown belongs to.</param>
	/// <param name="remaining">The seconds left until the spell is ready.</param>
	/// <param name="duration">The seconds the cooldown started with.</param>
	public void Set(string? spellId, float remaining, float duration)
	{
		TimedStatusSlots.Set(ref Slots, ref Count, spellId, remaining, duration);
	}

	/// <summary>Clears one spell's cooldown, which makes the spell ready at once.</summary>
	/// <param name="spellId">The spell to forget.</param>
	public void Remove(string? spellId)
	{
		TimedStatusSlots.Remove(ref Slots, ref Count, spellId);
	}

	/// <summary>Runs every cooldown down by one tick, dropping the ones that reach zero.</summary>
	/// <param name="delta">The seconds the tick covers.</param>
	public void Advance(float delta)
	{
		TimedStatusSlots.Advance(ref Slots, ref Count, delta);
	}

	/// <summary>Drops every cooldown, so every spell is ready.</summary>
	public void Clear()
	{
		Count = 0;
		Slots = default;
	}

	/// <summary>Reads the spell id at a slot index, which a sweep enumerating the slots walks.</summary>
	/// <param name="index">The slot to read.</param>
	/// <returns>The spell id at that slot, or null when the slot is unused.</returns>
	public string? GetKey(int index)
	{
		return TimedStatusSlots.GetKey(in Slots, index);
	}

	/// <summary>Reads the seconds left at a slot index.</summary>
	/// <param name="index">The slot to read.</param>
	/// <returns>The seconds left, or 0 when the slot is unused.</returns>
	public float GetRemaining(int index)
	{
		return TimedStatusSlots.GetRemaining(in Slots, index);
	}

	/// <summary>Reads the full length of the cooldown at a slot index.</summary>
	/// <param name="index">The slot to read.</param>
	/// <returns>The seconds the cooldown started with, or 0 when the slot is unused.</returns>
	public float GetDuration(int index)
	{
		return TimedStatusSlots.GetDuration(in Slots, index);
	}

	/// <summary>Collects every spell id that holds a cooldown, which a publisher walks to send them.</summary>
	/// <param name="destination">The list the ids are added to.</param>
	public void CopyKeys(List<string> destination)
	{
		TimedStatusSlots.CopyKeys(in Slots, Count, destination);
	}
}
