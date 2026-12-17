namespace Realm.Ecs.Components.Stats;

/// <summary>
///     The 6 core RPG attribute types.
/// </summary>
public enum AttributeType
{
	/// <summary>Feeds attack damage, tenacity, and the armor that reduces physical damage.</summary>
	Strength,

	/// <summary>Feeds attack speed, movement speed, and cooldown reduction.</summary>
	Agility,

	/// <summary>Feeds maximum health, maximum mana, and life steal.</summary>
	Vitality,

	/// <summary>Feeds ability damage, mana regeneration, and magic resistance.</summary>
	Intelligence,

	/// <summary>Feeds magic penetration, healing power and health regeneration, and the critical multiplier.</summary>
	Wisdom,

	/// <summary>Feeds critical chance, evasion, on-hit proc rates, and the experience the unit pays as a bounty.</summary>
	Fortune
}
