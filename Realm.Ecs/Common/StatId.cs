using System.Runtime.InteropServices;
using Realm.Ecs.Components.Stats;

namespace Realm.Ecs.Common;

/// <summary>
///     A type-safe wrapper for a Stat ID.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public readonly record struct StatId
{
	/// <summary>The string registry id of the stat's name.</summary>
	public int StringId { get; }

	/// <summary>Wraps a stat name that a definition or a map script authored.</summary>
	/// <param name="value">The name of the stat.</param>
	public StatId(string value)
	{
		StringId = StringRegistry.GetOrAdd(value);
	}

	/// <summary>Wraps a primary attribute under the name the engine stores it as.</summary>
	/// <param name="attribute">The attribute to name.</param>
	public StatId(AttributeType attribute)
	{
		string val = attribute switch
		{
			AttributeType.Strength => nameof(AttributeType.Strength),
			AttributeType.Agility => nameof(AttributeType.Agility),
			AttributeType.Vitality => nameof(AttributeType.Vitality),
			AttributeType.Intelligence => nameof(AttributeType.Intelligence),
			AttributeType.Wisdom => nameof(AttributeType.Wisdom),
			AttributeType.Fortune => nameof(AttributeType.Fortune),
			_ => attribute.ToString()
		};
		StringId = StringRegistry.GetOrAdd(val);
	}

	/// <summary>
	///     Wraps a combat stat under the name the engine stores it as, so a few aliases such as damage resolve to the shared
	///     stat keys instead of a second name for the same number.
	/// </summary>
	/// <param name="combatStat">The combat stat to name.</param>
	public StatId(CombatStatType combatStat)
	{
		string val = combatStat switch
		{
			CombatStatType.MaxHp => nameof(CombatStatType.MaxHp),
			CombatStatType.HpRegen => nameof(CombatStatType.HpRegen),
			CombatStatType.MaxMana => nameof(CombatStatType.MaxMana),
			CombatStatType.ManaRegen => nameof(CombatStatType.ManaRegen),
			CombatStatType.Armor => nameof(CombatStatType.Armor),
			CombatStatType.MagicResistance => nameof(CombatStatType.MagicResistance),
			CombatStatType.Damage => StatKeys.Attack,
			CombatStatType.Speed => StatKeys.MovementSpeed,
			CombatStatType.Attack => nameof(CombatStatType.Attack),
			CombatStatType.MovementSpeed => nameof(CombatStatType.MovementSpeed),
			CombatStatType.SpellPower => nameof(CombatStatType.SpellPower),
			CombatStatType.Tenacity => nameof(CombatStatType.Tenacity),
			CombatStatType.CooldownReduction => nameof(CombatStatType.CooldownReduction),
			CombatStatType.LifeSteal => nameof(CombatStatType.LifeSteal),
			CombatStatType.FlatArmorPenetration => nameof(CombatStatType.FlatArmorPenetration),
			CombatStatType.PercentArmorPenetration => nameof(CombatStatType.PercentArmorPenetration),
			CombatStatType.FlatMagicPenetration => nameof(CombatStatType.FlatMagicPenetration),
			CombatStatType.PercentMagicPenetration => nameof(CombatStatType.PercentMagicPenetration),
			CombatStatType.Evasion => nameof(CombatStatType.Evasion),
			CombatStatType.ProcRateMultiplier => nameof(CombatStatType.ProcRateMultiplier),
			CombatStatType.BountyMultiplier => nameof(CombatStatType.BountyMultiplier),
			_ => combatStat.ToString()
		};
		StringId = StringRegistry.GetOrAdd(val);
	}

	/// <summary>The stat's name, resolved through the string registry.</summary>
	public string Value => StringRegistry.Get(StringId);
}
