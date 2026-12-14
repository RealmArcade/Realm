using System.Runtime.InteropServices;

namespace Realm.Ecs.Components.Core;

/// <summary>
/// Represents the health point capacity and regeneration state of an entity.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
[MapApiComponent]
public struct Health
{
	/// <summary>The health the entity has now. It dies when this reaches zero.</summary>
	public float Current;

	/// <summary>The most health the entity may hold.</summary>
	public float Max;

	/// <summary>Health restored per second, which the owner's technologies and auras change.</summary>
	public float HpRegen;

	/// <summary>How long the entity must stay out of combat before <see cref="HpRegen" /> resumes.</summary>
	public float HpRegenCombatDelay;

	/// <summary>Seconds since the last hit, which the combat delay counts against.</summary>
	public float TimeSinceLastDamage;

	/// <summary>
	///     Builds a health component in one call. A unit may start at full health by passing the same value for the current
	///     and the maximum, and regeneration defaults to none.
	/// </summary>
	/// <param name="current">The health the entity starts with.</param>
	/// <param name="max">The most health the entity may hold.</param>
	/// <param name="hpRegen">Health restored per second.</param>
	/// <param name="hpRegenCombatDelay">How long after a hit regeneration resumes.</param>
	/// <param name="timeSinceLastDamage">Seconds since the last hit.</param>
	public Health(
		float current,
		float max,
		float hpRegen = 0f,
		float hpRegenCombatDelay = 0f,
		float timeSinceLastDamage = 0f)
	{
		Current = current;
		Max = max;
		HpRegen = hpRegen;
		HpRegenCombatDelay = hpRegenCombatDelay;
		TimeSinceLastDamage = timeSinceLastDamage;
	}

	/// <summary>The current health, named as map scripts address it.</summary>
	public float CurrentHp
	{
		get => Current;
		set => Current = value;
	}

	/// <summary>The maximum health, named as map scripts address it.</summary>
	public float MaxHp
	{
		get => Max;
		set => Max = value;
	}
}
