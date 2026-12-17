using System.Runtime.InteropServices;

namespace Realm.Ecs.Components.Core;

/// <summary>
/// Represents the mana energy capacity and regeneration rate of an entity.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
[MapApiComponent]
public struct Mana
{
	/// <summary>The mana the entity holds right now.</summary>
	public float Current;
	/// <summary>The mana the entity can hold at most.</summary>
	public float Max;
	/// <summary>The mana the entity recovers per second.</summary>
	public float ManaRegen;

	/// <summary>Builds the mana pool a definition starts with.</summary>
	/// <param name="current">The mana the entity starts with.</param>
	/// <param name="max">The mana the entity can hold at most.</param>
	/// <param name="manaRegen">The mana the entity recovers per second.</param>
	public Mana(
		float current,
		float max,
		float manaRegen = 0f)
	{
		Current = current;
		Max = max;
		ManaRegen = manaRegen;
	}

	/// <summary>The mana the entity holds right now, which a map script reads and sets.</summary>
	public float CurrentMana
	{
		get => Current;
		set => Current = value;
	}

	/// <summary>The mana the entity can hold at most, which a map script reads and sets.</summary>
	public float MaxMana
	{
		get => Max;
		set => Max = value;
	}
}
