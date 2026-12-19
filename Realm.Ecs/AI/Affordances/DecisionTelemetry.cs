namespace Realm.Ecs.AI.Affordances;

/// <summary>
/// The opportunities and choices recorded for one grouping key, which is the unit of per-decision evidence.
/// </summary>
public readonly record struct DecisionCount(string GroupingKey, int Opportunities, int Chosen)
{
	public double ShareChosen => Opportunities > 0 ? (double)Chosen / Opportunities : 0.0;
}

/// <summary>
/// What one seat's decisions cost, in the units a performance budget is stated in: candidates generated per decision,
/// the decision itself, and the engine enumeration's own scan. Carried in the match outcome so a run can report the
/// cost of the enumeration instead of leaving it observable only in-process.
/// </summary>
public readonly record struct DecisionCostSnapshot(
	int Scans,
	float MeanCandidates,
	float MeanDecisionMicroseconds,
	int MaxDecisionMicroseconds,
	int EngineScans,
	float EngineMeanScanMilliseconds,
	float EngineMaxScanMilliseconds,
	float EngineMeanCandidates,
	int EnginePrunedCandidates);

/// <summary>
/// Records how often each grouping key was offered to the bot and how often it was chosen, so a match can report a
/// per-decision effect instead of a correlation with the match outcome. Counters are keyed by the stable grouping id
/// (template, ability, building or upgrade), never by a position in a list.
/// </summary>
public class DecisionTelemetry
{
	private readonly Dictionary<string, int> _opportunities = new(StringComparer.Ordinal);
	private readonly Dictionary<string, int> _chosen = new(StringComparer.Ordinal);
	private readonly List<string> _keyOrder = new(16);

	public int Scans { get; private set; }

	public int CandidateCount { get; private set; }

	public int LastCandidateCount { get; private set; }

	public int LastDecisionMicroseconds { get; private set; }

	public int MaxDecisionMicroseconds { get; private set; }

	public long TotalDecisionMicroseconds { get; private set; }

	public double MeanDecisionMicroseconds => Scans == 0 ? 0.0 : (double)TotalDecisionMicroseconds / Scans;

	public double MeanCandidateCount => Scans == 0 ? 0.0 : (double)CandidateCount / Scans;

	public void Reset()
	{
		_opportunities.Clear();
		_chosen.Clear();
		_keyOrder.Clear();
		Scans = 0;
		CandidateCount = 0;
		LastCandidateCount = 0;
		LastDecisionMicroseconds = 0;
		MaxDecisionMicroseconds = 0;
		TotalDecisionMicroseconds = 0;
	}

	public void RecordScan(IReadOnlyList<GenericAffordance> candidates, int elapsedMicroseconds)
	{
		Scans++;
		LastCandidateCount = candidates?.Count ?? 0;
		CandidateCount += LastCandidateCount;
		LastDecisionMicroseconds = elapsedMicroseconds;
		TotalDecisionMicroseconds += elapsedMicroseconds;
		if (elapsedMicroseconds > MaxDecisionMicroseconds) MaxDecisionMicroseconds = elapsedMicroseconds;

		for (int index = 0; index < LastCandidateCount; index++)
		{
			string key = KeyOf(candidates![index]);
			if (!_opportunities.ContainsKey(key))
			{
				_opportunities[key] = 0;
				_chosen[key] = 0;
				_keyOrder.Add(key);
			}

			_opportunities[key]++;
		}
	}

	public void RecordChosen(in GenericAffordance chosen)
	{
		string key = KeyOf(chosen);
		_chosen[key] = (_chosen.TryGetValue(key, out int current) ? current : 0) + 1;
	}

	public IReadOnlyList<DecisionCount> Snapshot()
	{
		var counts = new List<DecisionCount>(_keyOrder.Count);
		for (int index = 0; index < _keyOrder.Count; index++)
		{
			string key = _keyOrder[index];
			counts.Add(new DecisionCount(key, _opportunities[key], _chosen.TryGetValue(key, out int chosen) ? chosen : 0));
		}

		return counts;
	}

	public static string KeyOf(in GenericAffordance affordance)
	{
		if (!string.IsNullOrWhiteSpace(affordance.GroupingKey)) return affordance.GroupingKey;
		if (!string.IsNullOrWhiteSpace(affordance.PayloadId)) return affordance.PayloadId;
		return string.IsNullOrWhiteSpace(affordance.ActionId) ? "unknown" : affordance.ActionId;
	}
}
