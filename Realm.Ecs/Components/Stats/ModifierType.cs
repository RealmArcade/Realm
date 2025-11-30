namespace Realm.Ecs.Components.Stats;

/// <summary>
///     The type of modification to apply to a stat.
/// </summary>
public enum ModifierType
{
	/// <summary>The value is added to the stat as it is.</summary>
	Flat,

	/// <summary>
	///     The value is a percentage added to every other additive percentage, and the sum scales the stat once.
	/// </summary>
	PercentAdditive,

	/// <summary>Another name for <see cref="PercentAdditive" />, kept because maps spell the type both ways.</summary>
	Percentage = PercentAdditive,

	/// <summary>
	///     The value is a percentage that scales the stat on its own, so each such modifier multiplies what the others
	///     produced rather than being summed with them.
	/// </summary>
	PercentMultiplicative,

	/// <summary>The value comes from a formula the map evaluates, which the formula context names.</summary>
	CustomFormula
}