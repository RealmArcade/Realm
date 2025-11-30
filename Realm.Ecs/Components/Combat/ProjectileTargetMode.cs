using System.Text.Json.Serialization;

namespace Realm.Ecs.Components.Combat;

/// <summary>
///     How a weapon's shot reaches its target: it lands at once, a projectile follows the target to wherever it stands,
///     or a projectile flies to the point the target stood on when the shot was fired.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ProjectileTargetMode
{
	/// <summary>A projectile follows the target and lands wherever it stands, even after it moves.</summary>
	[JsonStringEnumMemberName("homing")]
	Homing = 0,

	/// <summary>
	///     A projectile flies to the target's position at the moment of firing, so it hits only a unit still standing
	///     there.
	/// </summary>
	[JsonStringEnumMemberName("skill_shot")]
	SkillShot = 1,

	/// <summary>The hit lands on the target at once, with no projectile to follow.</summary>
	[JsonStringEnumMemberName("instant")]
	Instant = 2
}
