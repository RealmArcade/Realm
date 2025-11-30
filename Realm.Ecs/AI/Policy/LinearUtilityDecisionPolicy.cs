using Realm.Ecs.AI.Affordances;

namespace Realm.Ecs.AI.Policy;

/// <summary>
///     The decision policy a bot uses by default: it hands the choice to <see cref="LinearUtilityPolicy" /> without the
///     exploration chance, so a bot's picks are spread only by the temperature its profile states.
/// </summary>
public class LinearUtilityDecisionPolicy : IBotDecisionPolicy
{
	private readonly LinearUtilityPolicy _policy = new();

	/// <summary>Picks one affordance to take from the ones the genre offered.</summary>
	/// <param name="affordances">The affordances to choose between.</param>
	/// <param name="weights">One weight per feature, in the genre's order.</param>
	/// <param name="temperature">How much the draw is spread; zero picks the best score outright.</param>
	/// <param name="aggressionMultiplier">Scales the lane pressure feature.</param>
	/// <param name="random">The stream the draw comes from.</param>
	/// <returns>The affordance the bot takes, or null when it was offered none.</returns>
	public GenericAffordance? SelectAction(
		IReadOnlyList<GenericAffordance> affordances,
		float[] weights,
		float temperature,
		float aggressionMultiplier,
		SeededRandom random)
	{
		return _policy.SelectAction(affordances, weights, 0.0f, temperature, aggressionMultiplier, random);
	}
}
