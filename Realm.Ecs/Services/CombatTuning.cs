namespace Realm.Ecs.Services;

/// <summary>
///     Every coefficient, cap, floor and conversion constant the stat pipeline uses. One instance
///     is active per match; a map overrides individual values through its metadata's
///     <c>CombatTuning</c> block, and anything the map leaves out keeps the default below, which
///     is the behaviour the engine had when these were compile-time constants.
/// </summary>
public class CombatTuning
{
	/// <summary>The defaults every field falls back to. Never mutated.</summary>
	public static CombatTuning Default { get; } = new();

	/// <summary>
	///     Copies this tuning, so a match adopts the defaults and then changes the values its map overrides without
	///     writing into the shared <see cref="Default" /> instance.
	/// </summary>
	/// <returns>A new instance carrying the same values.</returns>
	public CombatTuning Clone() => (CombatTuning)MemberwiseClone();

	/// <summary>Attack damage granted by each point of Strength.</summary>
	public float StrengthAttackPerPoint { get; set; } = 1.5f;

	/// <summary>Armor points granted by each point of Strength.</summary>
	public float StrengthArmorPerPoint { get; set; } = 0.15f;

	/// <summary>The constant of the curve that turns Strength into tenacity, so more points yield less tenacity each.</summary>
	public float StrengthTenacityK { get; set; } = 100.0f;

	/// <summary>The highest tenacity Strength can reach, as a fraction of damage it can remove.</summary>
	public float MaxTenacity { get; set; } = 0.75f;

	/// <summary>Attack speed percent granted by each point of Agility.</summary>
	public float AgilityHastePerPoint { get; set; } = 1.0f;

	/// <summary>The divisor that turns an attack speed percent into a multiplier, so 100 percent is one whole extra attack rate.</summary>
	public float HastePercentDivisor { get; set; } = 100.0f;

	/// <summary>Movement speed granted by each point of Agility, before the soft caps taper it.</summary>
	public float AgilityMovementPerPoint { get; set; } = 0.4f;

	/// <summary>The movement speed at which the first taper starts to reduce further speed gained.</summary>
	public float MovementSoftCap1 { get; set; } = 450.0f;

	/// <summary>The movement speed at which the second, harder taper starts.</summary>
	public float MovementSoftCap2 { get; set; } = 550.0f;

	/// <summary>The share of speed above <see cref="MovementSoftCap1" /> that still counts.</summary>
	public float MovementSoftCap1Taper { get; set; } = 0.8f;

	/// <summary>The share of speed above <see cref="MovementSoftCap2" /> that still counts.</summary>
	public float MovementSoftCap2Taper { get; set; } = 0.5f;

	/// <summary>Cooldown reduction percent granted by each point of Agility.</summary>
	public float AgilityCooldownHastePerPoint { get; set; } = 1.0f;

	/// <summary>The divisor that turns a cooldown reduction percent into a fraction.</summary>
	public float CooldownHasteDivisor { get; set; } = 100.0f;

	/// <summary>The most cooldown reduction a unit can reach, so an ability never loses its whole cooldown.</summary>
	public float MaxCooldownReduction { get; set; } = 0.60f;

	/// <summary>Maximum life granted by each point of Vitality.</summary>
	public float VitalityHpPerPoint { get; set; } = 18.0f;

	/// <summary>Maximum mana granted by each point of Vitality.</summary>
	public float VitalityManaPerPoint { get; set; } = 8.0f;

	/// <summary>The constant of the curve that turns Vitality into life steal.</summary>
	public float VitalityLifeStealK { get; set; } = 150.0f;

	/// <summary>The highest share of the damage dealt that life steal can return as health.</summary>
	public float MaxLifeSteal { get; set; } = 0.40f;

	/// <summary>Spell power granted by each point of Intelligence, before the exponent shapes the curve.</summary>
	public float IntelligenceSpellAmpPerPoint { get; set; } = 0.0075f;

	/// <summary>The exponent the spell power curve uses, so the gain per point grows slightly as Intelligence grows.</summary>
	public float IntelligenceSpellAmpExponent { get; set; } = 1.05f;

	/// <summary>Mana regeneration per second granted by each point of Intelligence.</summary>
	public float IntelligenceManaRegenPerPoint { get; set; } = 0.05f;

	/// <summary>
	///     Magic resistance points granted per point of Intelligence. The points are turned into a
	///     damage reduction fraction by the resolver's curve, exactly like armor.
	/// </summary>
	public float IntelligenceMagicResistancePerPoint { get; set; } = 0.15f;

	/// <summary>The constant of the curve that turns Wisdom into magic penetration points.</summary>
	public float WisdomMagicPenetrationK { get; set; } = 120.0f;

	/// <summary>The highest share of a target's magic resistance that penetration can ignore.</summary>
	public float MaxPercentMagicPenetration { get; set; } = 0.50f;

	/// <summary>Healing and spell power amplification granted by each point of Wisdom.</summary>
	public float WisdomHealingAmpPerPoint { get; set; } = 0.008f;

	/// <summary>Health regeneration per second granted by each point of Wisdom.</summary>
	public float WisdomHpRegenPerPoint { get; set; } = 0.04f;

	/// <summary>Critical strike damage multiplier granted by each point of Wisdom.</summary>
	public float WisdomCritMultiplierPerPoint { get; set; } = 0.006f;

	/// <summary>The constant of the curve that turns Fortune into critical strike chance.</summary>
	public float FortuneCritChanceK { get; set; } = 100.0f;

	/// <summary>The highest critical strike chance a unit can reach.</summary>
	public float MaxCritChance { get; set; } = 0.80f;

	/// <summary>The constant of the curve that turns Fortune into evasion.</summary>
	public float FortuneEvasionK { get; set; } = 150.0f;

	/// <summary>The highest evasion a unit can reach, as the share of incoming attacks it avoids.</summary>
	public float MaxEvasion { get; set; } = 0.50f;

	/// <summary>The constant of the curve that turns Fortune into a proc rate bonus.</summary>
	public float FortuneProcRateK { get; set; } = 200.0f;

	/// <summary>The most proc rate bonus Fortune can add, as a fraction of the authored rate.</summary>
	public float MaxProcRateBonus { get; set; } = 0.50f;

	/// <summary>The share of a killed unit's bounty granted as a bonus by each point of Fortune.</summary>
	public float FortuneBountyPerPoint { get; set; } = 0.005f;

	/// <summary>The highest attack speed multiplier a unit can reach, so haste has a ceiling.</summary>
	public float MaxAttackSpeed { get; set; } = 5.0f;

	/// <summary>The lowest attack speed multiplier a unit can fall to, so a slow cannot stop it attacking.</summary>
	public float MinAttackSpeed { get; set; } = 0.1f;

	/// <summary>The shortest time between two attacks, which keeps a very fast attacker from attacking every tick.</summary>
	public float MinAttackInterval { get; set; } = 0.01f;

	/// <summary>The cast point a unit uses when its ability authors none, in seconds before the cast takes effect.</summary>
	public float BaseCastPoint { get; set; } = 0.3f;

	/// <summary>The damage multiplier a critical strike applies when the unit authors none.</summary>
	public float BaseCritMultiplier { get; set; } = 1.5f;
}
