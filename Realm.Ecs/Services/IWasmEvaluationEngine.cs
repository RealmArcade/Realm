namespace Realm.Ecs.Services;

/// <summary>Evaluates a stat formula a map wrote, which is how map rules replace a fixed stat value.</summary>
public interface IWasmEvaluationEngine
{
	/// <summary>Evaluates one formula against the value it modifies.</summary>
	/// <param name="context">The values the formula reads.</param>
	/// <param name="baseValue">The stat's value before any formula runs.</param>
	/// <param name="modifierValue">The amount the formula modifies the stat by.</param>
	/// <param name="level">The level the formula scales against.</param>
	/// <returns>The value the formula produces.</returns>
	float Evaluate(in FormulaContext context, float baseValue, float modifierValue, int level);
}
