using Realm.Ecs.AI.Affordances;

namespace Realm.Ecs.AI.Policy;

/// <summary>
///     A policy that serves one preferred payload before it lets the utility policy choose, which is how a scripted opening
///     order runs before the bot plays on its own.
/// </summary>
public class FixedFirstPickDecisionPolicy : IBotDecisionPolicy
{
	private readonly string _preferredPayloadId;
	private readonly LinearUtilityPolicy _uniformPolicy = new();
	private readonly bool _onlyFirstDecision;
	private bool _preferredServed;

	/// <summary>Decides which payload is served first and whether that pick is the only one served.</summary>
	/// <param name="preferredPayloadId">The payload id served before anything else.</param>
	/// <param name="onlyFirstDecision">Whether the preferred payload is served on the first decision only.</param>
	public FixedFirstPickDecisionPolicy(string preferredPayloadId, bool onlyFirstDecision = false)
	{
		_preferredPayloadId = preferredPayloadId ?? string.Empty;
		_onlyFirstDecision = onlyFirstDecision;
	}

	/// <summary>Serves the preferred payload while it is offered, then falls back to the utility policy.</summary>
	/// <param name="affordances">The affordances the current board offers.</param>
	/// <param name="weights">The feature weights the fallback policy scores with.</param>
	/// <param name="temperature">How much the fallback policy explores instead of taking the best score.</param>
	/// <param name="aggressionMultiplier">The aggression the fallback policy applies to its scoring.</param>
	/// <param name="random">The seeded source the fallback policy draws from.</param>
	/// <returns>The affordance to carry out, or null when none were offered.</returns>
	public GenericAffordance? SelectAction(
		IReadOnlyList<GenericAffordance> affordances,
		float[] weights,
		float temperature,
		float aggressionMultiplier,
		SeededRandom random)
	{
		if (affordances == null || affordances.Count == 0)
		{
			return null;
		}

		if (!string.IsNullOrEmpty(_preferredPayloadId) && !(_onlyFirstDecision && _preferredServed))
		{
			for (int index = 0; index < affordances.Count; index++)
			{
				if (string.Equals(affordances[index].PayloadId, _preferredPayloadId, StringComparison.OrdinalIgnoreCase))
				{
					_preferredServed = true;
					return affordances[index];
				}
			}
		}

		return _uniformPolicy.SelectAction(affordances, weights, 1.0f, temperature, aggressionMultiplier, random);
	}
}
