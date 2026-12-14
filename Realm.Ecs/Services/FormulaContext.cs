
namespace Realm.Ecs.Services;

/// <summary>
/// Evaluation context for dynamic formula resolution against units, spell metadata, and dynamic properties.
/// </summary>
public struct FormulaContext
{
	/// <summary>The world the formula reads, or null when it needs only the two entities below.</summary>
	public EcsWorld? World;

	/// <summary>The unit the formula is evaluated for.</summary>
	public Entity Caster;

	/// <summary>The unit the formula is evaluated against, or <see cref="Entity.Null" /> when it has no target.</summary>
	public Entity Target;

	/// <summary>The map script function the formula calls, or empty when the map named none.</summary>
	public string WASMFunctionName;

	/// <summary>States what a formula is evaluated against.</summary>
	/// <param name="world">The world the formula reads.</param>
	/// <param name="caster">The unit the formula is evaluated for.</param>
	/// <param name="target">The unit the formula is evaluated against.</param>
	/// <param name="wasmFunctionName">The map script function the formula calls.</param>
	public FormulaContext(EcsWorld? world, Entity caster = default, Entity target = default, string wasmFunctionName = "")
	{
		World = world;
		Caster = caster;
		Target = target;
		WASMFunctionName = wasmFunctionName;
	}
}