using System;
using System.Collections.Generic;
using Realm.Ecs.AI.Affordances;
using Realm.Ecs.AI.Simulation;

namespace Realm.ListenServer;

public class MatchMetrics
{
	public const int MaxSeats = 25;

	private readonly SeatCounters[] _seats = new SeatCounters[MaxSeats];

	public int WinnerSeat { get; private set; } = -1;
	public bool VictoryObserved { get; private set; }
	public bool MatchEnded { get; private set; }

	public void Reset()
	{
		Array.Clear(_seats, 0, _seats.Length);
		WinnerSeat = -1;
		VictoryObserved = false;
		MatchEnded = false;
	}

	public void RecordGoldSpent(int seat, float amount)
	{
		if (!IsTrackedSeat(seat) || amount <= 0f) return;
		_seats[seat].GoldSpent += amount;
	}

	public void RecordDamageDealt(int seat, float amount)
	{
		if (!IsTrackedSeat(seat) || amount <= 0f) return;
		_seats[seat].DamageDealt += amount;
	}

	public void RecordUnitSpawned(int seat)
	{
		if (!IsTrackedSeat(seat)) return;
		_seats[seat].UnitsDrafted++;
	}

	public void RecordMapChoice(int seat, string actionId)
	{
		if (!IsTrackedSeat(seat) || string.IsNullOrEmpty(actionId)) return;
		ref SeatCounters counters = ref _seats[seat];
		counters.MapChoices ??= new List<string>();
		counters.MapChoices.Add(actionId);
	}

	public void RecordHeroPick(int seat, string heroId, float tileX, float tileZ)
	{
		if (!IsTrackedSeat(seat)) return;
		ref SeatCounters counters = ref _seats[seat];
		counters.HeroesPicked++;
		counters.HeroPickIds ??= new List<string>();
		counters.HeroPickIds.Add(heroId);

		if (counters.FirstDraftHeroId == null && !heroId.EndsWith("builder", StringComparison.OrdinalIgnoreCase))
		{
			counters.FirstDraftHeroId = heroId;
			counters.FirstDraftTileX = tileX;
			counters.FirstDraftTileZ = tileZ;
		}
	}

	public void RecordUpgradeBought(int seat)
	{
		if (!IsTrackedSeat(seat)) return;
		_seats[seat].UpgradesBought++;
	}

	public void RecordDecisionCounts(int seat, IReadOnlyList<DecisionCount>? counts)
	{
		if (!IsTrackedSeat(seat) || counts == null || counts.Count == 0) return;

		ref SeatCounters counters = ref _seats[seat];
		counters.Decisions ??= new List<DecisionCount>(counts.Count);
		for (int index = 0; index < counts.Count; index++) counters.Decisions.Add(counts[index]);
	}

	public void RecordDecisionCosts(int seat, DecisionCostSnapshot costs)
	{
		if (!IsTrackedSeat(seat) || costs.Scans <= 0) return;
		_seats[seat].Costs = costs;
	}

	public void RecordVictory(int seat)
	{
		VictoryObserved = true;
		MatchEnded = true;
		if (!IsTrackedSeat(seat) || WinnerSeat >= 0) return;
		WinnerSeat = seat;
	}

	public void RecordMatchEnded()
	{
		MatchEnded = true;
	}

	public MatchOutcome BuildOutcome(
		string mapName,
		int seed,
		float maxSeconds,
		bool completed,
		string endReason,
		float durationSeconds,
		int seatCount)
	{
		int resolvedSeatCount = Math.Clamp(seatCount, 0, MaxSeats - 1);
		MatchSeatOutcome[] perSeat = new MatchSeatOutcome[resolvedSeatCount];
		for (int seat = 1; seat <= resolvedSeatCount; seat++)
		{
			ref SeatCounters counters = ref _seats[seat];
			float damage = counters.DamageDealt;
			if (seat + 12 < MaxSeats)
			{
				damage += _seats[seat + 12].DamageDealt;
			}

			perSeat[seat - 1] = new MatchSeatOutcome
			{
				Seat = seat,
				GoldSpent = counters.GoldSpent,
				DamageDealt = damage,
				UnitsDrafted = counters.UnitsDrafted,
				HeroesPicked = counters.HeroesPicked,
				UpgradesBought = counters.UpgradesBought,
				FirstDraftHeroId = counters.FirstDraftHeroId ?? string.Empty,
				FirstDraftTileX = counters.FirstDraftTileX,
				FirstDraftTileZ = counters.FirstDraftTileZ,
				HeroPickIds = counters.HeroPickIds != null ? new List<string>(counters.HeroPickIds) : new List<string>(),
				Decisions = counters.Decisions != null ? new List<DecisionCount>(counters.Decisions) : new List<DecisionCount>(),
				DecisionScans = counters.Costs.Scans,
				MeanCandidates = counters.Costs.MeanCandidates,
				MeanDecisionMicroseconds = counters.Costs.MeanDecisionMicroseconds,
				MaxDecisionMicroseconds = counters.Costs.MaxDecisionMicroseconds,
				EngineScans = counters.Costs.EngineScans,
				EngineMeanScanMilliseconds = counters.Costs.EngineMeanScanMilliseconds,
				EngineMaxScanMilliseconds = counters.Costs.EngineMaxScanMilliseconds,
				EngineMeanCandidates = counters.Costs.EngineMeanCandidates,
				EnginePrunedCandidates = counters.Costs.EnginePrunedCandidates,
				MapChoices = counters.MapChoices != null ? new List<string>(counters.MapChoices) : new List<string>()
			};
		}

		return new MatchOutcome
		{
			MapName = mapName,
			Seed = seed,
			MaxSeconds = maxSeconds,
			Completed = completed,
			EndReason = endReason,
			WinnerSeat = WinnerSeat,
			DurationSeconds = durationSeconds,
			PerSeat = perSeat
		};
	}

	private static bool IsTrackedSeat(int seat) => seat > 0 && seat < MaxSeats;

	private struct SeatCounters
	{
		public float GoldSpent;
		public float DamageDealt;
		public int UnitsDrafted;
		public int HeroesPicked;
		public int UpgradesBought;
		public string? FirstDraftHeroId;
		public float FirstDraftTileX;
		public float FirstDraftTileZ;
		public List<string>? HeroPickIds;
		public List<DecisionCount>? Decisions;
		public DecisionCostSnapshot Costs;
		public List<string>? MapChoices;
	}
}
