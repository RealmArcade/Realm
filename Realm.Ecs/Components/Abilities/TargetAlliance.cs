namespace Realm.Ecs.Components.Abilities;

/// <summary>
///     Specifies the valid targets for an ability.
/// </summary>
[Flags]
public enum TargetAlliance
{
	/// <summary>No target may be chosen, which an ability that only ever targets itself states instead of <see cref="Self" />.</summary>
	None = 0,

	/// <summary>The caster itself.</summary>
	Self = 1 << 0,

	/// <summary>A unit on the caster's own team, the caster included.</summary>
	Ally = 1 << 1,

	/// <summary>A unit that belongs to no player.</summary>
	Neutral = 1 << 2,

	/// <summary>A unit on another team.</summary>
	Enemy = 1 << 3,

	/// <summary>Every unit, whatever its alliance.</summary>
	All = Self | Ally | Neutral | Enemy
}