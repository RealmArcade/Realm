using Realm.Ecs.AI.Affordances;

namespace Realm.Ecs.AI.Policy;

/// <summary>
/// The shipped decision policy: a linear value model behind the policy seam. It scores a list carrying one schema with
/// exactly the dot product the bot has always used, and a list that mixes schemas (genre candidates beside engine
/// candidates) by resolving each candidate's own weights before it is scored.
/// </summary>
public class LinearUtilityDecisionPolicy : IBotDecisionPolicy, IWeightAwareDecisionPolicy
{
	private readonly LinearUtilityPolicy _policy = new();

	public IAiValueModel ValueModel { get; set; } = new LinearValueModel();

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

	public GenericAffordance? SelectAction(
		IReadOnlyList<GenericAffordance> affordances,
		Func<GenericAffordance, float[]> weightsFor,
		float temperature,
		float aggressionMultiplier,
		SeededRandom random)
	{
		if (affordances == null || affordances.Count == 0 || weightsFor == null) return null;

		int count = affordances.Count;
		if (temperature <= 0.0001f) return SelectGreedy(affordances, weightsFor, aggressionMultiplier);

		Span<float> scores = count <= 128 ? stackalloc float[count] : new float[count];
		float maxScore = float.MinValue;
		for (int index = 0; index < count; index++)
		{
			GenericAffordance candidate = affordances[index];
			float score = ValueModel.Score(candidate, weightsFor(candidate), aggressionMultiplier);
			scores[index] = score;
			if (score > maxScore) maxScore = score;
		}

		SeededRandom stream = random ?? SeededRandom.Shared;
		float inverseTemperature = 1.0f / MathF.Max(0.01f, temperature);
		Span<float> exponentials = count <= 128 ? stackalloc float[count] : new float[count];
		float total = 0.0f;
		for (int index = 0; index < count; index++)
		{
			exponentials[index] = MathF.Exp((scores[index] - maxScore) * inverseTemperature);
			total += exponentials[index];
		}

		if (total <= 0.0001f) return affordances[0];

		float sample = (float)stream.NextDouble() * total;
		float cumulative = 0.0f;
		for (int index = 0; index < count; index++)
		{
			cumulative += exponentials[index];
			if (sample <= cumulative) return affordances[index];
		}

		return affordances[count - 1];
	}

	private GenericAffordance SelectGreedy(IReadOnlyList<GenericAffordance> affordances, Func<GenericAffordance, float[]> weightsFor, float aggressionMultiplier)
	{
		int bestIndex = 0;
		GenericAffordance first = affordances[0];
		float bestScore = ValueModel.Score(first, weightsFor(first), aggressionMultiplier);

		for (int index = 1; index < affordances.Count; index++)
		{
			GenericAffordance candidate = affordances[index];
			float score = ValueModel.Score(candidate, weightsFor(candidate), aggressionMultiplier);
			if (score > bestScore)
			{
				bestScore = score;
				bestIndex = index;
			}
		}

		return affordances[bestIndex];
	}
}
