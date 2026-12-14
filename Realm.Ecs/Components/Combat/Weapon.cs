using System.Runtime.InteropServices;

namespace Realm.Ecs.Components.Combat;

/// <summary>
/// Defines combat weapon properties including damage delivery, projectile speed, bursts, and cooldowns.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct Weapon
{
	/// <summary>Damage one hit deals before variance, crit chance and mitigation apply.</summary>
	public float BaseDamage;
	/// <summary>Fraction of the base damage that each hit randomizes up or down.</summary>
	public float DamageVariance;
	/// <summary>Registry id of the damage type; combat reads the id so no string is touched per tick.</summary>
	public int DamageTypeId;
	/// <summary>Closest distance the weapon can fire from; a target inside it cannot be hit.</summary>
	public float MinRange;
	/// <summary>Furthest distance the weapon can fire at, measured edge to edge between collision radii.</summary>
	public float MaxRange;
	/// <summary>Seconds from the start of one attack to the start of the next.</summary>
	public float AttackInterval;
	/// <summary>Seconds the unit spends winding up before the hit lands, which gives the target time to react.</summary>
	public float AttackWindup;
	/// <summary>Seconds the unit stays busy after the hit lands before it may act again.</summary>
	public float AttackBackswing;
	/// <summary>Shots one attack fires; one means a single shot.</summary>
	public int BurstCount;
	/// <summary>Seconds between the shots of one burst.</summary>
	public float BurstInterval;
	/// <summary>How the damage reaches its target: instantly, or as a projectile that travels there.</summary>
	public DeliveryStyle DeliveryStyle;
	/// <summary>Travel speed of a projectile in world units per second.</summary>
	public float ProjectileSpeed;
	/// <summary>Backing byte of <see cref="IsSkillShot" />, so the struct stays blittable.</summary>
	public byte IsSkillShotByte;
	/// <summary>Flat amount removed from the target's armor before mitigation.</summary>
	public float FlatArmorPenetration;
	/// <summary>Fraction of the target's armor ignored, applied before the flat amount.</summary>
	public float PercentArmorPenetration;
	/// <summary>Chance from zero to one that a hit crits.</summary>
	public float CritChance;
	/// <summary>Damage multiplier applied when a hit crits.</summary>
	public float CritMultiplier;
	/// <summary>Shape of the splash damage a hit deals, or None when the weapon hits one target.</summary>
	public SplashType SplashType;
	/// <summary>Radius of the inner splash zone, which keeps the full splash ratio.</summary>
	public float SplashInnerRadius;
	/// <summary>Radius of the medium splash zone.</summary>
	public float SplashMediumRadius;
	/// <summary>Radius of the outer splash zone, beyond which the hit deals no splash damage.</summary>
	public float SplashOuterRadius;
	/// <summary>Damage ratio applied inside the inner splash radius.</summary>
	public float SplashInnerRatio;
	/// <summary>Damage ratio applied in the medium splash ring.</summary>
	public float SplashMediumRatio;
	/// <summary>Damage ratio applied in the outer splash ring.</summary>
	public float SplashOuterRatio;
	/// <summary>Backing byte of <see cref="FriendlyFire" />, so the struct stays blittable.</summary>
	public byte FriendlyFireByte;

	/// <summary>Whether the splash damage also reaches units of the attacker's own team.</summary>
	public bool FriendlyFire
	{
		get => FriendlyFireByte != 0;
		set => FriendlyFireByte = value ? (byte)1 : (byte)0;
	}

	/// <summary>Seconds left before the weapon may start its next attack.</summary>
	public float CurrentCooldown;
	/// <summary>Shots still to fire in the burst that is in progress.</summary>
	public int CurrentBurstRemaining;

	/// <summary>
	///     Whether the projectile is aimed at the position the target held and does not follow it, so the shot can be
	///     dodged by moving away.
	/// </summary>
	public bool IsSkillShot
	{
		get => IsSkillShotByte != 0;
		set => IsSkillShotByte = value ? (byte)1 : (byte)0;
	}
	/// <summary>Seconds left before the next shot of the burst fires.</summary>
	public float CurrentBurstTimer;
	/// <summary>Seconds left in the windup of the attack in progress.</summary>
	public float WindupTimer;
	/// <summary>Backing byte of <see cref="IsWindingUp" />, so the struct stays blittable.</summary>
	public byte IsWindingUpByte;

	/// <summary>Whether an attack is winding up now and the damage has not landed yet.</summary>
	public bool IsWindingUp
	{
		get => IsWindingUpByte != 0;
		set => IsWindingUpByte = value ? (byte)1 : (byte)0;
	}

	/// <summary>
	///     Builds a weapon from its authored values and registers the damage type string once, so every later read of the
	///     damage type is a numeric lookup.
	/// </summary>
	public Weapon(
		float baseDamage,
		float damageVariance = 0f,
		string damageType = "normal",
		float minRange = 0f,
		float maxRange = 10f,
		float attackInterval = 1.5f,
		float attackWindup = 0f,
		float attackBackswing = 0f,
		int burstCount = 1,
		float burstInterval = 0f,
		DeliveryStyle deliveryStyle = DeliveryStyle.Instant,
		float projectileSpeed = 20f,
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
		bool friendlyFire = false,
		float currentCooldown = 0f,
		int currentBurstRemaining = 0,
		float currentBurstTimer = 0f,
		float windupTimer = 0f,
		bool isWindingUp = false)
	{
		BaseDamage = baseDamage;
		DamageVariance = damageVariance;
		DamageTypeId = StringRegistry.GetOrAdd(damageType);
		MinRange = minRange;
		MaxRange = maxRange;
		AttackInterval = attackInterval;
		AttackWindup = attackWindup;
		AttackBackswing = attackBackswing;
		BurstCount = burstCount;
		BurstInterval = burstInterval;
		DeliveryStyle = deliveryStyle;
		ProjectileSpeed = projectileSpeed;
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
		CurrentCooldown = currentCooldown;
		CurrentBurstRemaining = currentBurstRemaining;
		CurrentBurstTimer = currentBurstTimer;
		WindupTimer = windupTimer;
		IsWindingUpByte = isWindingUp ? (byte)1 : (byte)0;
	}

	/// <summary>Damage type as it was authored, resolved through the string registry on each read.</summary>
	public string DamageType
	{
		get => StringRegistry.Get(DamageTypeId);
		set => DamageTypeId = StringRegistry.GetOrAdd(value);
	}
}
