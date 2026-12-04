using Realm.Ecs.AI.Genres;

namespace Realm.Ecs.AI.Affordances;

/// <summary>
/// Composes the three tiers a seat's option set comes from: the map's own registered candidates (which keep their
/// pinning semantics), the genre provider a profile selected, and the engine's enumeration of the command space. The
/// genre candidates keep their order and their meaning, and an engine candidate is only appended when the genre did not
/// already offer the same verb for the same grouping key, so a profile that worked keeps working.
/// </summary>
public class AiDecisionProviderSet
{
	private readonly List<GenericAffordance> _genreCandidates = new(64);
	private readonly List<GenericAffordance> _engineCandidates = new(64);
	private readonly HashSet<string> _genreKeys = new(StringComparer.Ordinal);

	public AiDecisionProviderSet(EngineCommandDecisionProvider? engineProvider = null)
	{
		Engine = engineProvider ?? new EngineCommandDecisionProvider();
	}

	public EngineCommandDecisionProvider Engine { get; }

	public bool EngineDefaultsEnabled { get; set; } = true;

	public Predicate<GenericAffordance>? CandidateFilter { get; set; }

	public int LastGenreCandidates { get; private set; }

	public int LastEngineCandidates { get; private set; }

	public int LastDeduplicated { get; private set; }

	public int LastFiltered { get; private set; }

	public void Collect(EcsWorld world, int playerIndex, IAiGenreProvider genreProvider, FeatureSchema? genreSchema, List<GenericAffordance> destination)
	{
		destination.Clear();
		_genreKeys.Clear();

		genreProvider.ScanAffordances(world, playerIndex, _genreCandidates);
		LastGenreCandidates = _genreCandidates.Count;

		for (int index = 0; index < _genreCandidates.Count; index++)
		{
			GenericAffordance candidate = _genreCandidates[index];
			if (genreSchema != null) candidate = candidate.WithSchema(genreSchema);
			if (!Allows(candidate)) continue;
			destination.Add(candidate);
			_genreKeys.Add(DeduplicationKey(candidate));
		}

		LastEngineCandidates = 0;
		LastDeduplicated = 0;
		if (EngineDefaultsEnabled)
		{
			Engine.Scan(world, playerIndex, _engineCandidates);
			LastEngineCandidates = _engineCandidates.Count;
			for (int index = 0; index < _engineCandidates.Count; index++)
			{
				GenericAffordance candidate = _engineCandidates[index];
				if (_genreKeys.Contains(DeduplicationKey(candidate)))
				{
					LastDeduplicated++;
					continue;
				}

				if (!Allows(candidate)) continue;
				destination.Add(candidate);
			}
		}
	}

	public bool Allows(in GenericAffordance candidate)
	{
		Predicate<GenericAffordance>? filter = CandidateFilter;
		if (filter == null) return true;

		GenericAffordance copy = candidate;
		bool allowed = filter(copy);
		if (!allowed) LastFiltered++;
		return allowed;
	}

	public static string DeduplicationKey(in GenericAffordance candidate)
	{
		return candidate.Intent + "|" + DecisionTelemetry.KeyOf(candidate);
	}
}
