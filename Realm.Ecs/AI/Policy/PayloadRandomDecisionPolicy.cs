using Realm.Ecs.AI.Affordances;

namespace Realm.Ecs.AI.Policy;

/// <summary>
/// Picks uniformly at random among the candidate actions whose payload starts with a given prefix, and otherwise
/// hands the whole list to the policy it wraps. It exists so a match can keep one brain for everything it scores
/// while one family of decisions, such as a map's draft candidates, is played by luck instead.
/// </summary>
public class PayloadRandomDecisionPolicy : IBotDecisionPolicy
{
	private readonly string _payloadPrefix;
	private readonly IBotDecisionPolicy _fallbackPolicy;

	/// <summary>Chooses the payloads that are played by luck, and the policy that decides everything else.</summary>
	/// <param name="payloadPrefix">The payload prefix whose actions are picked at random.</param>
	/// <param name="fallbackPolicy">The policy the other actions go to, or null for the linear utility policy.</param>
	public PayloadRandomDecisionPolicy(string payloadPrefix, IBotDecisionPolicy fallbackPolicy)
	{
		_payloadPrefix = payloadPrefix ?? string.Empty;
		_fallbackPolicy = fallbackPolicy ?? new LinearUtilityDecisionPolicy();
	}

	/// <summary>
	///     Picks one action, at random among the payloads that match the prefix and through the wrapped policy when none do. The
	///     choice draws from the bot's own random stream, so a replay of the same seed decides the same way.
	/// </summary>
	/// <param name="affordances">The actions the bot may take.</param>
	/// <param name="weights">The weights the wrapped policy scores the actions with.</param>
	/// <param name="temperature">How much the wrapped policy explores rather than takes its best action.</param>
	/// <param name="aggressionMultiplier">How much the wrapped policy favours attacking.</param>
	/// <param name="random">The bot's random stream, or null for the shared one.</param>
	/// <returns>The chosen action, or null when there is nothing to choose.</returns>
	public GenericAffordance? SelectAction(
		IReadOnlyList<GenericAffordance> affordances,
		float[] weights,
		float temperature,
		float aggressionMultiplier,
		SeededRandom random)
	{
		int candidateCount = 0;
		for (int index = 0; index < affordances.Count; index++)
		{
			if (MatchesPrefix(affordances[index])) candidateCount++;
		}

		if (candidateCount == 0)
		{
			return _fallbackPolicy.SelectAction(affordances, weights, temperature, aggressionMultiplier, random);
		}

		SeededRandom stream = random ?? SeededRandom.Shared;
		int selectedCandidate = stream.Next(candidateCount);

		for (int index = 0; index < affordances.Count; index++)
		{
			if (!MatchesPrefix(affordances[index])) continue;

			if (selectedCandidate == 0) return affordances[index];
			selectedCandidate--;
		}

		return affordances[affordances.Count - 1];
	}

	private bool MatchesPrefix(in GenericAffordance affordance)
	{
		return !string.IsNullOrEmpty(affordance.PayloadId)
			&& affordance.PayloadId.StartsWith(_payloadPrefix, StringComparison.Ordinal);
	}
}
