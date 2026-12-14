namespace Realm.Ecs.Components.Combat;

/// <summary>
///     Defines delivery style options for weapons.
/// </summary>
public enum DeliveryStyle
{
	/// <summary>The hit lands on the target at once, with no projectile to follow.</summary>
	Instant,

	/// <summary>A projectile travels to the target and lands when it arrives. It follows a target that moves.</summary>
	HomingProjectile
}

/// <summary>
/// What a projectile does when it reaches the end of its travel: it either follows a target, or flies to the point it was
/// aimed at and strikes whatever stands there.
/// </summary>
public static class ProjectileDefeatMode
{
	public const int Homing = 0;

	public const int SkillShot = 1;

	/// <summary>Reports whether a defeat mode is a skill shot rather than a homing projectile.</summary>
	/// <param name="defeatMode">The defeat mode a weapon or ability states.</param>
	/// <returns>Whether the projectile flies to a point instead of following a target.</returns>
	public static bool IsSkillShot(int defeatMode) => defeatMode == SkillShot;
}