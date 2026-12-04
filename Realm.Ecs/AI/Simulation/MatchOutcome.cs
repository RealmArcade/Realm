using System;
using System.Buffers;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;
using Realm.Ecs.AI.Affordances;

namespace Realm.Ecs.AI.Simulation;

public class MatchSeatOutcome
{
	public int Seat { get; set; }
	public float GoldSpent { get; set; }
	public float DamageDealt { get; set; }
	public int UnitsDrafted { get; set; }
	public int HeroesPicked { get; set; }
	public int UpgradesBought { get; set; }
	public string FirstDraftHeroId { get; set; } = string.Empty;
	public float FirstDraftTileX { get; set; }
	public float FirstDraftTileZ { get; set; }
	public List<string> HeroPickIds { get; set; } = new();
	public List<DecisionCount> Decisions { get; set; } = new();
	public int DecisionScans { get; set; }
	public float MeanCandidates { get; set; }
	public float MeanDecisionMicroseconds { get; set; }
	public int MaxDecisionMicroseconds { get; set; }
	public int EngineScans { get; set; }
	public float EngineMeanScanMilliseconds { get; set; }
	public float EngineMaxScanMilliseconds { get; set; }
	public float EngineMeanCandidates { get; set; }
	public int EnginePrunedCandidates { get; set; }
}

public class MatchOutcome
{
	public string MapName { get; set; } = string.Empty;
	public int Seed { get; set; }
	public float MaxSeconds { get; set; }
	public bool Completed { get; set; }
	public string EndReason { get; set; } = string.Empty;
	public int WinnerSeat { get; set; } = -1;
	public float DurationSeconds { get; set; }
	public MatchSeatOutcome[] PerSeat { get; set; } = Array.Empty<MatchSeatOutcome>();

	public string ToJsonLine()
	{
		ArrayBufferWriter<byte> buffer = new(512);
		using (Utf8JsonWriter writer = new(buffer, new JsonWriterOptions { Indented = false }))
		{
			writer.WriteStartObject();
			writer.WriteString("mapName", MapName);
			writer.WriteNumber("seed", Seed);
			writer.WriteNumber("maxSeconds", Sanitize(MaxSeconds));
			writer.WriteBoolean("completed", Completed);
			writer.WriteString("endReason", EndReason);
			writer.WriteNumber("winnerSeat", WinnerSeat);
			writer.WriteNumber("durationSeconds", Sanitize(DurationSeconds));
			writer.WriteStartArray("perSeat");
			for (int index = 0; index < PerSeat.Length; index++)
			{
				MatchSeatOutcome seat = PerSeat[index];
				writer.WriteStartObject();
				writer.WriteNumber("seat", seat.Seat);
				writer.WriteNumber("goldSpent", Sanitize(seat.GoldSpent));
				writer.WriteNumber("damageDealt", Sanitize(seat.DamageDealt));
				writer.WriteNumber("unitsDrafted", seat.UnitsDrafted);
				writer.WriteNumber("heroesPicked", seat.HeroesPicked);
				writer.WriteNumber("upgradesBought", seat.UpgradesBought);
				writer.WriteString("firstDraftHeroId", seat.FirstDraftHeroId);
				writer.WriteNumber("firstDraftTileX", Sanitize(seat.FirstDraftTileX));
				writer.WriteNumber("firstDraftTileZ", Sanitize(seat.FirstDraftTileZ));
				writer.WriteStartArray("heroPickIds");
				for (int pickIndex = 0; pickIndex < seat.HeroPickIds.Count; pickIndex++)
					writer.WriteStringValue(seat.HeroPickIds[pickIndex]);
				writer.WriteEndArray();
				writer.WriteStartArray("decisions");
				for (int decisionIndex = 0; decisionIndex < seat.Decisions.Count; decisionIndex++)
				{
					DecisionCount decision = seat.Decisions[decisionIndex];
					writer.WriteStartObject();
					writer.WriteString("key", decision.GroupingKey);
					writer.WriteNumber("opportunities", decision.Opportunities);
					writer.WriteNumber("chosen", decision.Chosen);
					writer.WriteEndObject();
				}
				writer.WriteEndArray();
				writer.WriteNumber("decisionScans", seat.DecisionScans);
				writer.WriteNumber("meanCandidates", Sanitize(seat.MeanCandidates));
				writer.WriteNumber("meanDecisionMicroseconds", Sanitize(seat.MeanDecisionMicroseconds));
				writer.WriteNumber("maxDecisionMicroseconds", seat.MaxDecisionMicroseconds);
				writer.WriteNumber("engineScans", seat.EngineScans);
				writer.WriteNumber("engineMeanScanMilliseconds", Sanitize(seat.EngineMeanScanMilliseconds));
				writer.WriteNumber("engineMaxScanMilliseconds", Sanitize(seat.EngineMaxScanMilliseconds));
				writer.WriteNumber("engineMeanCandidates", Sanitize(seat.EngineMeanCandidates));
				writer.WriteNumber("enginePrunedCandidates", seat.EnginePrunedCandidates);
				writer.WriteEndObject();
			}
			writer.WriteEndArray();
			writer.WriteEndObject();
		}

		return Encoding.UTF8.GetString(buffer.WrittenSpan);
	}

	private static float Sanitize(float value) => float.IsFinite(value) ? value : 0f;
}
