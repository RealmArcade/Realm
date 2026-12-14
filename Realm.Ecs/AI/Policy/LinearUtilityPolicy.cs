using Realm.Ecs.AI.Affordances;

namespace Realm.Ecs.AI.Policy;

/// <summary>
///     Scores every affordance a bot could take by the dot product of its feature vector and the bot's weights, then
///     picks one. It is linear on purpose: a bot's choice stays explainable from the features and the weights alone.
/// </summary>
public class LinearUtilityPolicy
{
	/// <summary>
	///     Picks one affordance to take, either the highest scoring one or a weighted draw among them. A small epsilon keeps
	///     a bot from settling into one plan forever, and a temperature above zero spreads its choices.
	/// </summary>
	/// <param name="affordances">The affordances the genre offered, or null for a bot with nothing to do.</param>
	/// <param name="weights">One weight per feature, in the order the genre states its features.</param>
	/// <param name="epsilon">The chance of taking a random affordance instead of scoring them, from zero to one.</param>
	/// <param name="temperature">How much the draw is spread; zero picks the best score outright.</param>
	/// <param name="aggressionMultiplier">Scales the lane pressure feature, so a bot can be made more or less aggressive.</param>
	/// <param name="random">The stream to draw from, or null to draw from the shared one.</param>
	/// <returns>The affordance the bot takes, or null when it was offered none.</returns>
	public GenericAffordance? SelectAction(IReadOnlyList<GenericAffordance> affordances, float[] weights, float epsilon = 0.0f, float temperature = 0.0f, float aggressionMultiplier = 1.0f, SeededRandom? random = null)
	{
		if (affordances == null || affordances.Count == 0 || weights == null || weights.Length == 0)
		{
			return null;
		}

		SeededRandom stream = random ?? SeededRandom.Shared;
		int count = affordances.Count;
		if (epsilon > 0.0f && stream.NextDouble() < epsilon)
		{
			return affordances[stream.Next(count)];
		}

		if (temperature <= 0.0001f)
		{
			return SelectGreedyAction(affordances, weights, aggressionMultiplier);
		}

		return SelectSoftmaxAction(affordances, weights, temperature, aggressionMultiplier, stream);
	}

	private GenericAffordance SelectGreedyAction(IReadOnlyList<GenericAffordance> affordances, float[] weights, float aggressionMultiplier)
	{
		int count = affordances.Count;
		int bestIdx = 0;
		float highestScore = ComputeUtility(affordances[0].FeatureVector, weights, aggressionMultiplier);

		for (int i = 1; i < count; i++)
		{
			float score = ComputeUtility(affordances[i].FeatureVector, weights, aggressionMultiplier);
			if (score > highestScore)
			{
				highestScore = score;
				bestIdx = i;
			}
		}

		return affordances[bestIdx];
	}

	private GenericAffordance SelectSoftmaxAction(IReadOnlyList<GenericAffordance> affordances, float[] weights, float temperature, float aggressionMultiplier, SeededRandom stream)
	{
		int count = affordances.Count;
		Span<float> scores = count <= 128 ? stackalloc float[count] : new float[count];
		float maxScore = float.MinValue;

		for (int i = 0; i < count; i++)
		{
			float score = ComputeUtility(affordances[i].FeatureVector, weights, aggressionMultiplier);
			scores[i] = score;
			if (score > maxScore)
			{
				maxScore = score;
			}
		}

		float sumExp = 0.0f;
		Span<float> expScores = count <= 128 ? stackalloc float[count] : new float[count];
		float invTemperature = 1.0f / MathF.Max(0.01f, temperature);

		for (int i = 0; i < count; i++)
		{
			expScores[i] = MathF.Exp((scores[i] - maxScore) * invTemperature);
			sumExp += expScores[i];
		}

		if (sumExp <= 0.0001f)
		{
			return affordances[0];
		}

		float randVal = (float)stream.NextDouble() * sumExp;
		float cumulative = 0.0f;

		for (int i = 0; i < count; i++)
		{
			cumulative += expScores[i];
			if (randVal <= cumulative)
			{
				return affordances[i];
			}
		}

		return affordances[count - 1];
	}

	/// <summary>
	///     Scores one affordance: the dot product of its features and the weights, with the lane pressure feature scaled by
	///     the aggression multiplier. Features past the shorter of the two arrays are ignored.
	/// </summary>
	/// <param name="featureVector">The affordance's features, in the genre's order.</param>
	/// <param name="weights">One weight per feature.</param>
	/// <param name="aggressionMultiplier">Scales the lane pressure feature.</param>
	/// <returns>The score, which is zero when either array is missing.</returns>
	public float ComputeUtility(float[] featureVector, float[] weights, float aggressionMultiplier = 1.0f)
	{
		if (featureVector == null || weights == null)
		{
			return 0.0f;
		}

		float dotProduct = 0.0f;
		int len = Math.Min(featureVector.Length, weights.Length);

		for (int i = 0; i < len; i++)
		{
			float weight = weights[i];
			if (i == 1 && aggressionMultiplier != 1.0f)
			{
				weight *= aggressionMultiplier;
			}

			dotProduct += featureVector[i] * weight;
		}

		return dotProduct;
	}
}