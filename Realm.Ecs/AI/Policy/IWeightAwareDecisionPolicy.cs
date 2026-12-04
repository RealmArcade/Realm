using Realm.Ecs.AI.Affordances;

namespace Realm.Ecs.AI.Policy;

/// <summary>
/// A decision policy that can score a list whose candidates were written against different schemas, resolving the
/// weights for each candidate instead of assuming one vector covers the whole list. Injected policies that do not
/// implement it (uniform, fixed pick, payload random) keep receiving the list unchanged, because they do not score.
/// </summary>
public interface IWeightAwareDecisionPolicy
{
	GenericAffordance? SelectAction(
		IReadOnlyList<GenericAffordance> affordances,
		Func<GenericAffordance, float[]> weightsFor,
		float temperature,
		float aggressionMultiplier,
		SeededRandom random);
}
