using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Realm.Ecs.Components.Combat;

/// <summary>One absorb pool: what granted it, how much is left, and when it expires.</summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct AbsorbShieldSlot
{
	/// <summary>The identifier of what granted the pool, which decides which grant a later shield refreshes.</summary>
	public int SourceStringId;

	/// <summary>How much damage the pool can still absorb.</summary>
	public float Amount;

	/// <summary>How many seconds the pool has left before it expires.</summary>
	public float Remaining;

	/// <summary>The lifetime the pool was granted with, where zero states a pool that lasts until it is used up.</summary>
	public float Duration;
}

/// <summary>Fixed inline room for an entity's absorb pools, so every shield it carries lives inside the component instead of behind a heap allocation.</summary>
[InlineArray(Capacity)]
public struct AbsorbShieldSlotArray
{
	public const int Capacity = 8;

	private AbsorbShieldSlot _first;
}

/// <summary>
///     Absorb pools standing in front of an entity's health. Damage is taken from the oldest pool
///     first, so a shield applied later never shields damage that an earlier one should have eaten.
///     A pool with no duration lasts until it is used up.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct AbsorbShield
{
	/// <summary>How many pools the entity currently carries.</summary>
	public int Count;

	/// <summary>The pools themselves, in the order damage is taken from them.</summary>
	public AbsorbShieldSlotArray Slots;

	/// <summary>
	///     Adds an absorb pool, or refreshes the pool an earlier grant from the same source left behind, so a second
	///     cast of one shield strengthens the first instead of stacking beside it. When every slot is used, the pool
	///     closest to expiring makes room for the new one.
	/// </summary>
	/// <param name="sourceId">What grants the pool, which identifies the grant.</param>
	/// <param name="amount">How much damage the pool absorbs.</param>
	/// <param name="duration">How long the pool lasts, where zero means until it is used up.</param>
	public void Add(string? sourceId, float amount, float duration)
	{
		if (amount <= 0f) return;

		int sourceStringId = StringRegistry.GetOrAdd(sourceId);
		if (sourceStringId == 0) return;

		for (int index = 0; index < Count; index++)
		{
			if (Slots[index].SourceStringId != sourceStringId) continue;

			Slots[index].Amount = MathF.Max(Slots[index].Amount, amount);
			Slots[index].Remaining = MathF.Max(Slots[index].Remaining, duration);
			Slots[index].Duration = MathF.Max(Slots[index].Duration, duration);
			return;
		}

		if (Count >= AbsorbShieldSlotArray.Capacity)
		{
			int soonestIndex = 0;
			for (int index = 1; index < Count; index++)
			{
				if (Slots[index].Remaining >= Slots[soonestIndex].Remaining) continue;
				soonestIndex = index;
			}

			Slots[soonestIndex] = default;
			Count--;
		}

		Slots[Count] = new AbsorbShieldSlot
		{
			SourceStringId = sourceStringId,
			Amount = amount,
			Remaining = duration,
			Duration = duration
		};
		Count++;
	}

	/// <summary>Consumes as much of the incoming damage as the pools can take and returns the rest.</summary>
	public float Consume(float damage)
	{
		if (damage <= 0f || Count == 0) return damage;

		float remaining = damage;
		for (int index = 0; index < Count && remaining > 0f; index++)
		{
			float absorbed = MathF.Min(Slots[index].Amount, remaining);
			Slots[index].Amount -= absorbed;
			remaining -= absorbed;

			if (Slots[index].Amount > 0.0001f) continue;

			Count--;
			Slots[index] = Slots[Count];
			Slots[Count] = default;
			index--;
		}

		return remaining;
	}

	/// <summary>Ages every timed pool by the elapsed time and drops the pools that have run out.</summary>
	/// <param name="delta">The elapsed time, in seconds.</param>
	public void Advance(float delta)
	{
		if (Count == 0) return;

		for (int index = Count - 1; index >= 0; index--)
		{
			if (Slots[index].Duration <= 0f) continue;

			Slots[index].Remaining -= delta;
			if (Slots[index].Remaining > 0f) continue;

			Count--;
			Slots[index] = Slots[Count];
			Slots[Count] = default;
		}
	}

	/// <summary>Sums what the pools can still absorb.</summary>
	/// <returns>The damage the pools still take before it reaches the entity's health.</returns>
	public readonly float Total()
	{
		float total = 0f;
		for (int index = 0; index < Count; index++)
		{
			total += Slots[index].Amount;
		}

		return total;
	}

	/// <summary>Drops every pool at once, which is what clearing an entity's shields means.</summary>
	public void Clear()
	{
		Count = 0;
		Slots = default;
	}
}
