namespace Realm.Ecs.Components.Combat;

/// <summary>
/// Defines area-of-effect splash damage distribution patterns.
/// </summary>
[MapApiComponent]
public enum SplashType : byte
{
	/// <summary>The damage lands on the target alone, with no area around it.</summary>
	None = 0,

	/// <summary>Damage falls in steps as the distance from the impact grows, so each ring does a stated share.</summary>
	RadialStep = 1,

	/// <summary>Damage falls evenly from the impact to the edge of the area.</summary>
	RadialLinear = 2
}
