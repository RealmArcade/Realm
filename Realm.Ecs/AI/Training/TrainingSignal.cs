using Realm.Ecs.AI.Affordances;
using Realm.Ecs.AI.Policy;

namespace Realm.Ecs.AI.Training;

/// <summary>
/// The per-seat measurements a training reward is computed from. Publication is still judged on win rate by the
/// publish gate; this record only exists so a trainer can shape what it learns from.
/// </summary>
public readonly record struct TrainingMatchMetrics(
	int WinnerSeat,
	int Seat,
	float DamageDealt,
	float GoldSpent,
	int UnitsDrafted,
	int UpgradesBought,
	float DurationSeconds,
	float MaxSeconds)
{
	public bool IsWinner => WinnerSeat == Seat;

	public bool IsDraw => WinnerSeat <= 0;
}

/// <summary>
/// Training reward, kept separate from the evaluation metric. Win-only scoring reproduces the previous behaviour
/// exactly; shaping adds damage, economy, draft and survival so a candidate that trades well without closing a match
/// is not scored the same as one that does nothing.
/// </summary>
public class TrainingRewardShaping
{
	public const float OutcomeWeight = 0.35f;
	public const float DamageWeight = 0.30f;
	public const float EconomyWeight = 0.15f;
	public const float DraftWeight = 0.10f;
	public const float UpgradeWeight = 0.05f;
	public const float SurvivalWeight = 0.05f;
	public const float DamageReference = 100000.0f;
	public const float GoldReference = 50000.0f;
	public const int UnitReference = 15;
	public const int UpgradeReference = 10;

	public bool Enabled { get; init; }

	public string Description => Enabled ? "shaped: outcome, damage, economy, draft, upgrades, survival" : "wins only";

	public float Score(in TrainingMatchMetrics metrics)
	{
		float outcome = metrics.IsWinner ? 1.0f : metrics.IsDraw ? 0.5f : 0.0f;
		if (!Enabled) return outcome;

		float damage = Math.Clamp(metrics.DamageDealt / DamageReference, 0.0f, 1.0f);
		float economy = Math.Clamp(metrics.GoldSpent / GoldReference, 0.0f, 1.0f);
		float draft = Math.Clamp(metrics.UnitsDrafted / (float)UnitReference, 0.0f, 1.0f);
		float upgrades = Math.Clamp(metrics.UpgradesBought / (float)UpgradeReference, 0.0f, 1.0f);
		float survival = metrics.MaxSeconds > 0.0f ? Math.Clamp(metrics.DurationSeconds / metrics.MaxSeconds, 0.0f, 1.0f) : 0.0f;

		float score = OutcomeWeight * outcome
			+ DamageWeight * damage
			+ EconomyWeight * economy
			+ DraftWeight * draft
			+ UpgradeWeight * upgrades
			+ SurvivalWeight * survival;

		return Math.Clamp(score, 0.0f, 1.0f);
	}
}

/// <summary>
/// The reduced scope a generation trains on before the full match is attempted. Shortening the match length is the
/// generic reduction every map supports; the plan never changes the artifact, only how long an evaluation plays.
/// </summary>
public class TrainingCurriculum
{
	public const float FirstGenerationFraction = 0.25f;

	public TrainingCurriculum(int generations, float fullMatchSeconds)
	{
		Generations = Math.Max(1, generations);
		FullMatchSeconds = fullMatchSeconds;
	}

	public int Generations { get; }

	public float FullMatchSeconds { get; }

	public float SecondsForGeneration(int generation)
	{
		if (Generations <= 1) return FullMatchSeconds;

		float fraction = FirstGenerationFraction + (1.0f - FirstGenerationFraction) * (generation / (float)(Generations - 1));
		return MathF.Max(1.0f, FullMatchSeconds * fraction);
	}

	public string Describe()
	{
		return $"curriculum over {Generations} generation(s): {SecondsForGeneration(0):F0}s starting length rising to {FullMatchSeconds:F0}s";
	}
}

/// <summary>
/// Biases candidate choice toward one payload family while a training harness is driving the match. It lives in the
/// training namespace on purpose: no gameplay path constructs it, and nothing it holds is written into a profile.
/// </summary>
public class TeacherDecisionPolicy : IBotDecisionPolicy
{
	private readonly string _preferredPayloadPrefix;
	private readonly IBotDecisionPolicy _fallbackPolicy;
	private readonly float _biasChance;

	public TeacherDecisionPolicy(string preferredPayloadPrefix, IBotDecisionPolicy fallbackPolicy, float biasChance = 0.5f)
	{
		_preferredPayloadPrefix = preferredPayloadPrefix ?? string.Empty;
		_fallbackPolicy = fallbackPolicy ?? new LinearUtilityDecisionPolicy();
		_biasChance = Math.Clamp(biasChance, 0.0f, 1.0f);
	}

	public GenericAffordance? SelectAction(
		IReadOnlyList<GenericAffordance> affordances,
		float[] weights,
		float temperature,
		float aggressionMultiplier,
		SeededRandom random)
	{
		if (affordances == null || affordances.Count == 0) return null;
		if (_preferredPayloadPrefix.Length == 0) return _fallbackPolicy.SelectAction(affordances, weights, temperature, aggressionMultiplier, random);

		SeededRandom stream = random ?? SeededRandom.Shared;
		if (stream.NextDouble() >= _biasChance) return _fallbackPolicy.SelectAction(affordances, weights, temperature, aggressionMultiplier, random);

		for (int index = 0; index < affordances.Count; index++)
		{
			GenericAffordance candidate = affordances[index];
			string key = DecisionTelemetry.KeyOf(candidate);
			if (key.StartsWith(_preferredPayloadPrefix, StringComparison.OrdinalIgnoreCase)) return candidate;
			if (candidate.PayloadId != null && candidate.PayloadId.StartsWith(_preferredPayloadPrefix, StringComparison.OrdinalIgnoreCase)) return candidate;
		}

		return _fallbackPolicy.SelectAction(affordances, weights, temperature, aggressionMultiplier, random);
	}
}
