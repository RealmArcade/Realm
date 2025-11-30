using Realm.Ecs.AI.Affordances;

namespace Realm.Ecs.AI.Policy;

/// <summary>
///     Picks one candidate action from the list a bot scanned. A policy is swapped at run time, so a trainer can compare
///     a learned policy against a random one without touching the controller that calls it.
/// </summary>
public interface IBotDecisionPolicy
{
	/// <summary>Chooses the candidate to execute, or no candidate when nothing is worth doing.</summary>
	/// <param name="affordances">The candidates the scan produced.</param>
	/// <param name="weights">Weight of each feature, in the order the candidate carries them.</param>
	/// <param name="temperature">How much randomness to add to the scores; zero always takes the best candidate.</param>
	/// <param name="aggressionMultiplier">Multiplier that makes the pick favour or avoid targets.</param>
	/// <param name="random">Seeded source the policy draws from, so a match replays the same choices.</param>
	/// <returns>The chosen candidate, or null when the policy takes none.</returns>
	GenericAffordance? SelectAction(
		IReadOnlyList<GenericAffordance> affordances,
		float[] weights,
		float temperature,
		float aggressionMultiplier,
		SeededRandom random);
}
