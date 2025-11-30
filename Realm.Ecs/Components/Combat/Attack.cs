using System.Runtime.InteropServices;
using Realm.Ecs.Common;

namespace Realm.Ecs.Components.Combat;

/// <summary>
/// Defines combat attack parameters including damage, range, cooldowns, and area-of-effect splash.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
[MapApiComponent]
public struct Attack
{
	/// <summary>The damage one hit deals before armor, resistance and the type matrix apply.</summary>
	public float Damage;

	/// <summary>How far the attack reaches, in world units.</summary>
	public float Range;

	/// <summary>Seconds between two attacks.</summary>
	public float Cooldown;

	/// <summary>Seconds left before the attack may fire again.</summary>
	public float CurrentCooldown;

	/// <summary>How far a hit may differ from <see cref="Damage" />, as a fraction of it.</summary>
	public float DamageVariance;

	/// <summary>The damage type by string identifier, so a hit is mitigated as physical, magic or pure.</summary>
	public int DamageTypeId;

	/// <summary>Armor ignored on every hit.</summary>
	public float FlatArmorPenetration;

	/// <summary>The share of armor ignored on every hit, from 0 to 1.</summary>
	public float PercentArmorPenetration;

	/// <summary>The chance that a hit crits, from 0 to 1.</summary>
	public float CritChance;

	/// <summary>What a critical hit multiplies the damage by.</summary>
	public float CritMultiplier;

	/// <summary>The shape of the area a hit covers around its target.</summary>
	public SplashType SplashType;

	/// <summary>The radius of the innermost splash band, which takes the largest share of the damage.</summary>
	public float SplashInnerRadius;

	/// <summary>The radius of the middle splash band, measured from the center of the hit.</summary>
	public float SplashMediumRadius;

	/// <summary>The radius of the outermost splash band, measured from the center of the hit.</summary>
	public float SplashOuterRadius;

	/// <summary>The share of the damage a unit inside the inner band takes.</summary>
	public float SplashInnerRatio;

	/// <summary>The share of the damage a unit inside the middle band takes.</summary>
	public float SplashMediumRatio;

	/// <summary>The share of the damage a unit inside the outer band takes.</summary>
	public float SplashOuterRatio;

	/// <summary>The byte behind <see cref="FriendlyFire" />, so the struct stays blittable.</summary>
	public byte FriendlyFireByte;

	/// <summary>Whether the area of a hit also damages units on the attacker's own side.</summary>
	public bool FriendlyFire
	{
		get => FriendlyFireByte != 0;
		set => FriendlyFireByte = value ? (byte)1 : (byte)0;
	}

	/// <summary>
	///     Builds an attack in one call. The damage type arrives by name and is stored by identifier, and every optional
	///     argument defaults to a plain single-target hit, so a caller only states the values it cares about.
	/// </summary>
	/// <param name="damage">The damage one hit deals before mitigation.</param>
	/// <param name="range">How far the attack reaches, in world units.</param>
	/// <param name="cooldown">Seconds between two attacks.</param>
	/// <param name="currentCooldown">Seconds left before the first attack may fire.</param>
	/// <param name="damageVariance">How far a hit may differ from <paramref name="damage" />, as a fraction of it.</param>
	/// <param name="damageType">The damage type by name, such as physical, magic or pure.</param>
	/// <param name="flatArmorPenetration">Armor ignored on every hit.</param>
	/// <param name="percentArmorPenetration">The share of armor ignored on every hit.</param>
	/// <param name="critChance">The chance that a hit crits.</param>
	/// <param name="critMultiplier">What a critical hit multiplies the damage by.</param>
	/// <param name="splashType">The shape of the area a hit covers.</param>
	/// <param name="splashInnerRadius">The radius of the innermost splash band.</param>
	/// <param name="splashMediumRadius">The radius of the middle splash band.</param>
	/// <param name="splashOuterRadius">The radius of the outermost splash band.</param>
	/// <param name="splashInnerRatio">The share of the damage the inner band takes.</param>
	/// <param name="splashMediumRatio">The share of the damage the middle band takes.</param>
	/// <param name="splashOuterRatio">The share of the damage the outer band takes.</param>
	/// <param name="friendlyFire">Whether the area also damages the attacker's own side.</param>
	public Attack(
		float damage,
		float range,
		float cooldown,
		float currentCooldown = 0,
		float damageVariance = 0f,
		string damageType = "physical",
		float flatArmorPenetration = 0f,
		float percentArmorPenetration = 0f,
		float critChance = 0f,
		float critMultiplier = 1f,
		SplashType splashType = SplashType.None,
		float splashInnerRadius = 0f,
		float splashMediumRadius = 0f,
		float splashOuterRadius = 0f,
		float splashInnerRatio = 1f,
		float splashMediumRatio = 0.5f,
		float splashOuterRatio = 0.25f,
		bool friendlyFire = false)
	{
		Damage = damage;
		Range = range;
		Cooldown = cooldown;
		CurrentCooldown = currentCooldown;
		DamageVariance = damageVariance;
		DamageTypeId = StringRegistry.GetOrAdd(damageType);
		FlatArmorPenetration = flatArmorPenetration;
		PercentArmorPenetration = percentArmorPenetration;
		CritChance = critChance;
		CritMultiplier = critMultiplier;
		SplashType = splashType;
		SplashInnerRadius = splashInnerRadius;
		SplashMediumRadius = splashMediumRadius;
		SplashOuterRadius = splashOuterRadius;
		SplashInnerRatio = splashInnerRatio;
		SplashMediumRatio = splashMediumRatio;
		SplashOuterRatio = splashOuterRatio;
		FriendlyFireByte = friendlyFire ? (byte)1 : (byte)0;
	}

	/// <summary>The damage type by name, which reads and writes the identifier the simulation uses.</summary>
	public string DamageType
	{
		get => StringRegistry.Get(DamageTypeId);
		set => DamageTypeId = StringRegistry.GetOrAdd(value);
	}
}
