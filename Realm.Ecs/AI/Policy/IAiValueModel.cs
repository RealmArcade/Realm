using Realm.Ecs.AI.Affordances;

namespace Realm.Ecs.AI.Policy;

/// <summary>
/// Scores a candidate action against the weights of the schema it was written for. The linear implementation is the
/// shipped default; a small forward pass can be added beside it without touching a call site.
/// </summary>
public interface IAiValueModel
{
	string ModelKind { get; }

	float Score(in GenericAffordance affordance, ReadOnlySpan<float> weights, float aggressionMultiplier);
}

/// <summary>
/// The dot product the bot has always used, kept as one implementation behind the value-model seam. Aggression scales
/// the named threat feature when the candidate carries a schema, and falls back to the second positional feature so a
/// legacy positional vector scores exactly as it did.
/// </summary>
public class LinearValueModel : IAiValueModel
{
	public const string ThreatFeatureName = "TargetThreat";

	private readonly LinearUtilityPolicy _policy = new();

	public string ModelKind => "linear";

	public float Score(in GenericAffordance affordance, ReadOnlySpan<float> weights, float aggressionMultiplier)
	{
		float[]? features = affordance.FeatureVector;
		if (features == null || features.Length == 0 || weights.Length == 0) return 0.0f;

		int aggressionIndex = affordance.Schema != null && affordance.Schema.TryIndexOf(ThreatFeatureName, out int namedIndex) ? namedIndex : 1;
		int length = Math.Min(features.Length, weights.Length);
		float total = 0.0f;
		for (int index = 0; index < length; index++)
		{
			float weight = index == aggressionIndex ? weights[index] * aggressionMultiplier : weights[index];
			total += features[index] * weight;
		}

		return total;
	}

	public float ComputeUtility(float[] featureVector, float[] weights, float aggressionMultiplier = 1.0f)
	{
		return _policy.ComputeUtility(featureVector, weights, aggressionMultiplier);
	}
}
