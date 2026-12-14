using System.Runtime.InteropServices;
using Realm.Ecs.Common;

namespace Realm.Ecs.Components.Stats;

/// <summary>
/// Represents the 6 core RPG attributes for an entity.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public record struct UnitAttributes(
	[property: Tooltip("Attack damage, Tenacity (Crowd-control resistance), Armor (physical damage reduction).")]
	float Strength = 0f,
	[property: Tooltip("Attack Speed, Movement Speed, Cooldown reduction.")]
	float Agility = 0f,
	[property: Tooltip("Max Health, Max Mana, Life steal.")]
	float Vitality = 0f,
	[property: Tooltip("Ability damage, Mana regeneration, Magic resistance.")]
	float Intelligence = 0f,
	[property: Tooltip("Magic penetration, Healing power / HP regen rate, Critical multiplier.")]
	float Wisdom = 0f,
	[property: Tooltip("Critical chance, Evasion, Proc rates (on-hit effects), Bounty yield (XP gain ratio).")]
	float Fortune = 0f)
{
	/// <summary>Strength, under the short name a stat formula or an item's bonus reads it by.</summary>
	public readonly float STR => Strength;

	/// <summary>Agility, under the short name a stat formula or an item's bonus reads it by.</summary>
	public readonly float AGI => Agility;

	/// <summary>Vitality, under the short name a stat formula or an item's bonus reads it by.</summary>
	public readonly float VIT => Vitality;

	/// <summary>Intelligence, under the short name a stat formula or an item's bonus reads it by.</summary>
	public readonly float INT => Intelligence;

	/// <summary>Wisdom, under the short name a stat formula or an item's bonus reads it by.</summary>
	public readonly float WIS => Wisdom;

	/// <summary>Fortune, under the short name a stat formula or an item's bonus reads it by.</summary>
	public readonly float FORT => Fortune;

	/// <summary>Reads one attribute by its type, so a bonus can name the attribute it raises as data.</summary>
	/// <param name="attribute">The attribute to read.</param>
	/// <returns>The value of that attribute, or zero for a type this record does not carry.</returns>
	public readonly float Get(AttributeType attribute) => attribute switch
	{
		AttributeType.Strength => Strength,
		AttributeType.Agility => Agility,
		AttributeType.Vitality => Vitality,
		AttributeType.Intelligence => Intelligence,
		AttributeType.Wisdom => Wisdom,
		AttributeType.Fortune => Fortune,
		_ => 0f
	};
}