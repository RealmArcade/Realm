using Realm.Ecs.AI.Affordances;

namespace Realm.Ecs.AI.Policy;

/// <summary>
///     Chooses an action from a flat utility score instead of the tuned weights, which is what a bot plays with while it
///     has no profile to rank actions by. It reuses the linear policy with a temperature that flattens every score.
/// </summary>
public class UniformRandomDecisionPolicy : IBotDecisionPolicy
{
	private readonly LinearUtilityPolicy _policy = new();

	/// <summary>Chooses one action to take from the affordances a genre scanned, leaning on chance rather than weights.</summary>
	/// <param name="affordances">The actions the genre offered.</param>
	/// <param name="weights">The feature weights, flattened here so they do not bias the choice.</param>
	/// <param name="temperature">How far the choice may stray from the best score.</param>
	/// <param name="aggressionMultiplier">How much the policy favours hostile actions.</param>
	/// <param name="random">The seeded source of chance, so a replay makes the same choices.</param>
	/// <returns>The action to take, or null when the genre offered none.</returns>
	public GenericAffordance? SelectAction(
		IReadOnlyList<GenericAffordance> affordances,
		float[] weights,
		float temperature,
		float aggressionMultiplier,
		SeededRandom random)
	{
		return _policy.SelectAction(affordances, weights, 1.0f, temperature, aggressionMultiplier, random);
	}
}
