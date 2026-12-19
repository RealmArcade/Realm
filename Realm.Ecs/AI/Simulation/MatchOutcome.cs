using System;
using System.Buffers;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;
using Realm.Ecs.AI.Affordances;

namespace Realm.Ecs.AI.Simulation;

/// <summary>
///     What one seat did in a simulated match: what it spent, what it drafted and how much damage it dealt. A balance
///     run reads these numbers per seat, so every quantity a run is meant to judge is recorded here rather than guessed
///     from the final score.
/// </summary>
public class MatchSeatOutcome
{
	/// <summary>The seat number this report belongs to, counted from zero like the lobby's player slots.</summary>
	public int Seat { get; set; }

	/// <summary>Every resource the seat spent on units, upgrades and buildings over the match.</summary>
	public float GoldSpent { get; set; }

	/// <summary>The damage the seat's units and abilities dealt to other seats, before any resistance is applied.</summary>
	public float DamageDealt { get; set; }

	/// <summary>How many units the seat took while drafting.</summary>
	public int UnitsDrafted { get; set; }

	/// <summary>How many heroes the seat picked, which a map that has no heroes leaves at zero.</summary>
	public int HeroesPicked { get; set; }

	/// <summary>How many upgrades the seat bought.</summary>
	public int UpgradesBought { get; set; }

	/// <summary>The identifier of the first hero the seat picked, or empty when it picked none.</summary>
	public string FirstDraftHeroId { get; set; } = string.Empty;

	/// <summary>The X of the board tile the seat drafted its first hero on, in tile coordinates rather than world units.</summary>
	public float FirstDraftTileX { get; set; }

	/// <summary>The Z of the board tile the seat drafted its first hero on, in tile coordinates rather than world units.</summary>
	public float FirstDraftTileZ { get; set; }

	/// <summary>Every hero the seat picked, in the order it picked them.</summary>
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

	/// <summary>
	/// The map-defined candidates this seat's bot chose, as the map named them. A map that drafts through
	/// <c>RegisterCustomBotDecision</c> (tower and creep cards, for instance) lands here, so a report can count
	/// every piece a seat took and pair it with whether the seat won.
	/// </summary>
	public List<string> MapChoices { get; set; } = new();
}

/// <summary>
///     The result of one simulated match, written as a single JSON line so a run of many matches is a file of lines that
///     a reader can stream and compare without loading all of them.
/// </summary>
public class MatchOutcome
{
	/// <summary>The map the match was played on, so a report stays readable once it is folded into a larger run.</summary>
	public string MapName { get; set; } = string.Empty;

	/// <summary>The seed the match ran with, which is what makes a surprising result worth running again.</summary>
	public int Seed { get; set; }

	/// <summary>The longest the match was allowed to run, in simulation seconds.</summary>
	public float MaxSeconds { get; set; }

	/// <summary>Whether the match reached an end condition rather than being stopped when its time ran out.</summary>
	public bool Completed { get; set; }

	/// <summary>Why the match ended, as the map stated it, or empty when it never reached an end condition.</summary>
	public string EndReason { get; set; } = string.Empty;

	/// <summary>The seat that won, or minus one when the match ended without a winner.</summary>
	public int WinnerSeat { get; set; } = -1;

	/// <summary>How long the match ran before it ended, in simulation seconds.</summary>
	public float DurationSeconds { get; set; }

	/// <summary>One report per seat, in seat order.</summary>
	public MatchSeatOutcome[] PerSeat { get; set; } = Array.Empty<MatchSeatOutcome>();

	/// <summary>
	///     Renders this outcome as one JSON line: the match fields first, then an array of the per-seat reports. Values that
	///     are not finite are written as zero, because JSON has no way to state an infinity and a reader would refuse it.
	/// </summary>
	/// <returns>One line holding this outcome as JSON, with no line break at the end.</returns>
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
				writer.WriteStartArray("mapChoices");
				for (int choiceIndex = 0; choiceIndex < seat.MapChoices.Count; choiceIndex++)
					writer.WriteStringValue(seat.MapChoices[choiceIndex]);
				writer.WriteEndArray();
				writer.WriteEndObject();
			}
			writer.WriteEndArray();
			writer.WriteEndObject();
		}

		return Encoding.UTF8.GetString(buffer.WrittenSpan);
	}

	/// <summary>Keeps a value JSON can state, replacing anything that is not finite with zero.</summary>
	/// <param name="value">The value as the simulation computed it.</param>
	/// <returns>The value itself when it is finite, otherwise zero.</returns>
	private static float Sanitize(float value) => float.IsFinite(value) ? value : 0f;
}
