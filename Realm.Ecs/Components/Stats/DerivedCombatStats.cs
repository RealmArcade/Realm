using System.Runtime.InteropServices;
namespace Realm.Ecs.Components.Stats;

/// <summary>
/// Holds the derived combat stats calculated from RPG attributes and baseline stats.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public record struct DerivedCombatStats(
	float MaxHp = 100f,
	float HpRegen = 0f,
	float Tenacity = 0f,
	float KnockbackResistance = 0f,
	float MovementSpeed = 5f,
	float CastPoint = 0.3f,
	float CritChance = 0f,
	float FlatArmorPenetration = 0f,
	float CritMultiplier = 1.5f,
	float MaxMana = 0f,
	float CooldownReduction = 0f,
	float SpellPower = 0f,
	float ManaRegen = 0f,
	float MagicResistance = 0f,
	float StatusEffectBuffer = 0f,
	float TotalArmor = 0f,
	float TotalAttackDamage = 10f,
	float AttackDelay = 1.5f,
	float LifeSteal = 0f,
	float PercentMagicPenetration = 0f,
	float FlatMagicPenetration = 0f,
	float PercentArmorPenetration = 0f,
	float Evasion = 0f,
	float ProcRateMultiplier = 1f,
	float BountyMultiplier = 1f,
	float HealingMultiplier = 1f)
{
	/// <summary>Armor points.</summary>
	public readonly float Armor => TotalArmor;

	/// <summary>The attack damage, under the name a definition states it by.</summary>
	public readonly float Attack => TotalAttackDamage;

	/// <summary>The attack damage, under the name a weapon states it by.</summary>
	public readonly float Damage => TotalAttackDamage;

	/// <summary>The movement speed, under the name a definition states it by.</summary>
	public readonly float Speed => MovementSpeed;

	/// <summary>Reads one derived number by the stat it is asked for, so a caller that reads a stat by kind needs no switch.</summary>
	/// <param name="statType">The stat to read.</param>
	/// <returns>The value of that stat, or zero for a kind this component does not carry.</returns>
	public readonly float Get(CombatStatType statType) => statType switch
	{
		CombatStatType.MaxHp => MaxHp,
		CombatStatType.HpRegen => HpRegen,
		CombatStatType.MaxMana => MaxMana,
		CombatStatType.ManaRegen => ManaRegen,
		CombatStatType.Armor => TotalArmor,
		CombatStatType.MagicResistance => MagicResistance,
		CombatStatType.Damage => TotalAttackDamage,
		CombatStatType.Attack => TotalAttackDamage,
		CombatStatType.Speed => MovementSpeed,
		CombatStatType.MovementSpeed => MovementSpeed,
		CombatStatType.SpellPower => SpellPower,
		CombatStatType.Tenacity => Tenacity,
		CombatStatType.CooldownReduction => CooldownReduction,
		CombatStatType.LifeSteal => LifeSteal,
		CombatStatType.FlatArmorPenetration => FlatArmorPenetration,
		CombatStatType.PercentArmorPenetration => PercentArmorPenetration,
		CombatStatType.FlatMagicPenetration => FlatMagicPenetration,
		CombatStatType.PercentMagicPenetration => PercentMagicPenetration,
		CombatStatType.Evasion => Evasion,
		CombatStatType.ProcRateMultiplier => ProcRateMultiplier,
		CombatStatType.BountyMultiplier => BountyMultiplier,
		_ => 0f
	};
}
