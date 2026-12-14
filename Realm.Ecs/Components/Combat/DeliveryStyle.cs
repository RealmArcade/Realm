namespace Realm.Ecs.Components.Combat;

/// <summary>
///     Defines delivery style options for weapons.
/// </summary>
public enum DeliveryStyle
{
	Instant,
	HomingProjectile
}

public static class ProjectileDefeatMode
{
	public const int Homing = 0;

	public const int SkillShot = 1;

	public static bool IsSkillShot(int defeatMode) => defeatMode == SkillShot;
}