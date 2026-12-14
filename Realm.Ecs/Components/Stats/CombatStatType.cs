namespace Realm.Ecs.Components.Stats;

/// <summary>
///     Combat and derived stat types.
/// </summary>
public enum CombatStatType
{
	/// <summary>The most health a unit can hold.</summary>
	MaxHp,

	/// <summary>Health regained per second.</summary>
	HpRegen,

	/// <summary>The most mana a unit can hold.</summary>
	MaxMana,

	/// <summary>Mana regained per second.</summary>
	ManaRegen,

	/// <summary>The armor points that reduce incoming physical damage.</summary>
	Armor,

	/// <summary>The magic resistance points that reduce incoming magic damage.</summary>
	MagicResistance,

	/// <summary>The attack damage one hit deals before the target resists it.</summary>
	Damage,

	/// <summary>The movement speed a unit travels at, in world units per second.</summary>
	Speed,

	/// <summary>The attack speed a unit strikes at.</summary>
	Attack,

	/// <summary>The movement speed a unit holds, kept apart from <see cref="Speed" /> for stats that only change travel.</summary>
	MovementSpeed,

	/// <summary>The spell power that scales the damage and healing of abilities.</summary>
	SpellPower,

	/// <summary>The share of incoming damage a unit removes before resisting it.</summary>
	Tenacity,

	/// <summary>The fraction taken off an ability's cooldown.</summary>
	CooldownReduction,

	/// <summary>The share of the damage dealt that returns to the attacker as health.</summary>
	LifeSteal,

	/// <summary>Armor points ignored when the attacker deals physical damage.</summary>
	FlatArmorPenetration,

	/// <summary>The share of the target's armor ignored when the attacker deals physical damage.</summary>
	PercentArmorPenetration,

	/// <summary>Magic resistance points ignored when the attacker deals magic damage.</summary>
	FlatMagicPenetration,

	/// <summary>The share of the target's magic resistance ignored when the attacker deals magic damage.</summary>
	PercentMagicPenetration,

	/// <summary>The share of incoming attacks a unit avoids entirely.</summary>
	Evasion,

	/// <summary>The multiplier applied to the proc rate an ability or item authors.</summary>
	ProcRateMultiplier,

	/// <summary>The multiplier applied to the bounty a unit grants when it is killed.</summary>
	BountyMultiplier
}
