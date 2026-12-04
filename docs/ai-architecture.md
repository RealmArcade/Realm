# AI architecture: named features, engine commands, value model and evidence

This document describes how a bot decides, what a weights file means, how a matching harness measures a decision, and
how training, evaluation and publication relate. Every number quoted here was measured on `ugc-ChaosArena` with the
commands shown beside it; anything not measured is labelled as such.

## The artifact

`BotProfile` is a plain JSON weights file loaded at match start. There are no model binaries and no new runtime
package: the shipped scorer is a dot product.

```json
{
  "SchemaVersion": "1.0.0",
  "MapName": "Chaos Arena",
  "Genre": "rts",
  "FeatureSchemaVersion": "2.0.0-rts",
  "FeatureSchemaHash": "1c0f3a7e",
  "Weights": [ ... 8 floats ... ],
  "NamedWeights": { "CostToBank": -0.5, "TargetThreat": 0.8, ... },
  "EngineWeights": [],
  "MapCandidateWeights": [],
  "DecisionIntervalSeconds": 1.0,
  "ActionTemperature": 0.05
}
```

- `FeatureSchemaHash` is the FNV-1a hash of the schema's version and its ordered `name:kind:min:max` list.
- `NamedWeights` is the same weights written by name. A weight follows its feature between schemas; an unknown name is
  counted and ignored rather than silently shifted into a different meaning.
- A profile that records **no** hash is a legacy profile: it loads through the positional adapter and the log says so.
- A profile that records a **different** hash is refused. The log names both the version it was trained on and the one
  this build scores, and the seat falls back to its genre defaults. No profile is ever played against the wrong feature
  meanings.
- No teacher, hint, decision tree or world state is written into the artifact; `Artifact_CarriesNoTeacherHintOrTreeState`
  asserts it.

`SchemaVersion` (the artifact format) and `FeatureSchemaVersion` (the meaning of the vector) are separate on purpose:
a format can change without changing what a feature measures, and a feature can be renamed without changing the file
shape.

## Feature schemas

Canonical schemas live in `FeatureSchemaCatalog`:

| schema | names |
|---|---|
| `2.0.0-rts` | CostToBank, TargetThreat, RangeFactor, HealthRatio, TempoEfficiency, CooldownReady, RetreatUrgency, SynergyTag |
| `2.0.0-hero_arena` | KillThreat, SurvivalRisk, ManaEfficiency, LastHitPriority, CrowdControlOpportunity, ShopItemUrgency, PowerupProximity, FountainDistance |
| `2.0.0-tower_defense` | CostToBank, CreepWaveThreat, PositionStrategicValue, DamagePerGoldEfficiency, DamageTypeAffinity, SlowSynergy, CriticalLeakUrgency, EconomyInterestThreshold |
| `2.0.0-tug_of_war` | CostToBank, LanePressureRatio, CounterAdvantage, IncomeEfficiency, SpawnerCapacityRatio, TechTierUrgency, SpecialWaveReadiness, EmergencyDefense |
| `2.0.0-auto_battler` | CostToBank, SynergyTraitScore, UpgradeProximity, BoardPositioningBalance, EconomyInterestThreshold, ShopRerollVsLevelUtility, HpPreservationUrgency, ItemEquipSynergy |
| `2.0.0-engine` | HealthRatio, TargetThreat, RangeFactor, CostToBank, CooldownReady, ResourceReserve, TargetDistance, GroupingPriority |

The five genre providers keep producing their positional vectors unchanged; the adapter attaches the schema by
position, which is why an existing profile and an existing genre behave identically. The engine provider writes its own
vector against `2.0.0-engine`, and a seat scores it with `EngineWeights` (or the engine defaults when a profile carries
none). A candidate therefore carries the meaning of its own numbers; the two vectors are never mixed up.

## Providers, masks and the three-tier rule

1. **Map extras** (`RegisterCustomBotDecision`). While a seat holds at least one registered candidate it takes that
   seat's decision for the tick, exactly as before. A registered candidate must carry a known intent, an action id and a
   non-empty feature vector, or it is logged and dropped rather than silently idling the seat.
2. **Genre provider.** The provider a profile selected (`rts`, `hero_arena`, `tower_defense`, `tug_of_war`,
   `auto_battler`, `custom`). Its candidates keep their order and their ids, so a profile that worked keeps working.
3. **Engine defaults.** `EngineCommandDecisionProvider` enumerates, from ECS state and the map's template catalogue:
   - every ready ability on each owned unit (`AbilityState` × `SpellCooldowns` mask) as a `Cast`, grouping key =
     `ability/<ability id>`. A map's `AbilityState` carries the bare id, so the engine gives it the same family prefix
     the genre providers use; the action id stays the bare id the map script expects. Without that prefix
     `--decision-family ability/` would disable the genre's casts and leave the engine's own casts in place, and a
     balance run would compare two seats that both still had every ability;
   - every production option the map declares for a building with a `ProductionQueue` (`MapRulesCatalog.BuildOptionsProvider`)
     as a `Train` (unit option) or `Build` (building option), grouping key = template id;
   - `Attack` on the nearest and second-nearest enemy for a unit that can fight, grouping keys `engine/attack` and
     `engine/attack_second`;
   - `MoveTo` the enemy centroid, key `engine/move`, and a retreat away from it below 35% health, key `engine/retreat`.

   An engine candidate is appended only when the genre did not already offer the same verb for the same grouping key,
   which is what keeps the genre's decisions byte-for-byte where they were.

**Masking** is derived from the world, never inferred: an entity must be alive, an ability must be off cooldown, a
production queue must have room, an attack needs a live enemy. `SpellCooldowns.TryGetValue` is the cooldown mask;
`ProductionQueueLimit` is the queue mask.

**Bounding.** Order is explicit and documented: abilities, production, attacks, retreat, move. The list is truncated to
`MaximumCandidates = 48` and `LastPrunedCount` reports how many were dropped, so `units × commands × targets` cannot
explode. Candidate ids are list order, never hash order. The scan cost is measured per decision
(`LastScanMilliseconds`) and the decision interval is unchanged at one second.

Measured on Chaos Arena, 20 matches over seeds 2001–2020 at `--parallel 4` (40 seat records, 63,898 decisions): the
engine enumerated **65.4 candidates per decision** on average, its scan cost **0.066 ms** on average and **11.0 ms** at
worst — 1.1 % of the 1,000 ms decision interval. Choosing among them cost 1.19 µs on average and 1.30 ms at worst. Each
seat's outcome carries these as `decisionScans`, `meanCandidates`, `meanDecisionMicroseconds`,
`engineMeanScanMilliseconds`, `engineMaxScanMilliseconds`, `engineMeanCandidates` and `enginePrunedCandidates`, so the
budget is reported by a run rather than only observable inside the process.

**No reflection anywhere.** Discovery is enumeration over `EcsWorld` queries and `MapRulesCatalog`, which a trimmed
map script and a trimmed engine both keep.

## Shared command catalogue

`AiCommandDescriptor` is the simulation-relevant description of a command: verb, grouping key, action id, template id,
target kind (none/entity/position), range and cost. `AiCommandCatalogue` answers it from the map's metadata, and the
command card stamps the same descriptor on the card items it builds for build, train and cast
(`CommandCardItem.Descriptor`). The card keeps its icon, hotkey, tooltip and callback presentation; the descriptor is
the part both a player command and a bot candidate share.

## Value model

`IAiValueModel` sits behind `IBotDecisionPolicy`:

- `LinearValueModel` reproduces `LinearUtilityPolicy.ComputeUtility` exactly, including the aggression multiplier on the
  threat feature (by name when the candidate carries a schema, position 1 otherwise).
- `LinearUtilityDecisionPolicy` scores a single-schema list through the existing `LinearUtilityPolicy` and a mixed list
  by resolving each candidate's own weights (`IWeightAwareDecisionPolicy`).
- Temperature and mistake exploration still work: `ValueModel` scoring feeds the same softmax and the same
  `MistakeChance` uniform pick.

Equivalence is unit-level, never replay-level: `LinearPolicy_AndValueModel_ChooseTheSameCandidate` asserts both the
greedy and the softmax choice match for fixed fixtures and a fixed seed.

### No measured drift from the scoring seam

`--no-engine-defaults` seats only the genre provider, which is the candidate set the pre-refactor build produced, so one
fixed weights file played through both builds isolates the scoring seam. Measured on Chaos Arena with the same RTS
fixture (`Weights` and `NamedWeights`, the genre defaults), seeds 3001–3060, `--policy profile:<fixture>`, 60 matches
per build at `--parallel 8`, all decisive:

| build | seat 1 win rate | seat 2 win rate | seat 1 damage dealt |
|---|---|---|---|
| before (`c8c0163c`) | 46.67 % [34.63–59.11] | 53.33 % [40.89–65.37] | 221,828 ± 3,225 |
| this branch, genre candidates only | 55.00 % [42.49–66.91] | 45.00 % [33.09–57.51] | 224,077 ± 3,424 |
| difference (after − before) | +8.33 pp [−9.49, +26.16] | −8.33 pp [−26.16, +9.49] | +2,249 [−6,969, +11,468] |

Both win-rate intervals contain zero, as do the draft, hero, upgrade and gold counters (gold is recorded as spent gold
and stayed at 0 for both seats in this profile, so it says nothing here). The two seat rows are the same matches seen
from each side, which is why they mirror. At n = 60 per build this cannot exclude a drift smaller than about 18 pp; it
excludes the systematic drift the seam could have introduced, and the unit test excludes a choice-level difference.

## Statistics: what the harness reports

The match outcome carries, per seat, one entry per grouping key with `opportunities` and `chosen`.

### The decision A/B seats the family against itself

An arm per whole match cannot measure a decision family: both seats share the policy, so removing the family moves both
win rates together and every key reports a difference of zero. `--decision-ab` therefore seats the family against
itself. Each seed is played twice — seat 1 keeps the family and seat 2 loses it (`--seat-disable-family 2=ability/`),
then the reverse — so every match contributes one sample to each arm, and the comparison happens between seats that
faced the same map, seed and opponent. `--decision-ab` requires `--seats 2` for that reason.

A key that is offered in only one arm, or chosen in only one, has no denominator in the other: it is written to
`notComparable` with both opportunity counts instead of being reported as an effect.

That is the normal, correct outcome for a cleanly disabled family: the seat without it can never choose a family key, so
the family's effect is the report's **overall** row, measured on every match, and the per-key table keeps only keys both
arms could offer (the `engine/*` controls). A per-key effect is therefore measured by pointing `--decision-family` at
that single key — `--decision-family ability/pack_alpha_savage_maul` seats that one ability against its absence — not by
looking for a family key in the family-disabled table. A balance run reports:

- **opportunities** — how many times a candidate with that key was offered to a seat;
- **share chosen** — `chosen / opportunities` per arm;
- **holder match** — a seat-match in which the seat chose that key at least once (every seat is a holder for a key
  chosen at least once, which the shipped temperature makes common; the arm-level difference is then the informative
  part and the per-key split matters for rarely chosen keys);
- **win rate** — wins plus half the draws over that arm's holder matches;
- **effect** — `winRate(with family) − winRate(without family)` in percentage points, on the same matches;
- **interval** — Wald 95% interval on the difference, `effect ± 1.96 · sqrt(p₁(1−p₁)/n₁ + p₂(1−p₂)/n₂)`;
- **z** — effect divided by that standard error;
- **min/max per block** — the extremes of the effect over eight contiguous seed blocks;
- **n** — every one of those numbers carries the holder matches it was computed from.

A decision entry declares `insufficientSamples` below `MinimumDecisionAbMatches = 2000` decisive holder matches per arm,
reusing the 2,000-match precedent of `BalanceReport`. With two seats that means 1,000 matches per orientation, which the
CLI default now requests. Hero-level balance output is unchanged and still produced by `BalanceReport`; the decision
report is additive.

**The two arms are compared in aggregate only.** Single-match comparisons are not valid and the report says so in
both its JSON (`comparison`) and its markdown.

## Train, evaluate, publish

```
--train              evolve a genome by playing real matches (smoke defaults: 3 generations × 6 candidates × 4 matches)
--train-shaped       reward = outcome 0.35 + damage 0.30 + economy 0.15 + draft 0.10 + upgrades 0.05 + survival 0.05
--train-curriculum   start at 25% of --max-seconds and scale to the full length across generations
--train-teacher      bias candidate choice toward a payload prefix, in the training harness only
--train-publish      train, then duel the champion on seeds the training never played
--publish-seeds a-b  the disjoint duel window the gate measures
```

Rules that are enforced rather than documented only:

- **Reward and evaluation are separate.** Shaping changes what the evolution maximizes; publication is still judged on
  win rate by `PublishGate` (≥55%, one-sided p < 0.01, a disjoint seed window, and a smoke pass that would catch a
  candidate-weight mismatch).
- **Minimum evaluations.** Fewer than 30 evaluations per candidate is a smoke test. The run prints a notice, the manifest
  records `smokeTestOnly: true`, and the profile records `TrainingMode = smoke-test`. `--train-smoke` acknowledges it; it
  never silently claims convergence.
- **The teacher cannot reach gameplay.** `TeacherDecisionPolicy` lives in the training namespace, is only reachable from
  the runner's policy syntax (`profile-teacher:<payload>@<profile>`), and writes nothing into the artifact.
- **Warm start works.** `--train-initial-weights` starts the population around a measured prior, and
  `--train-map-features` still reserves trailing genome slots for `MapCandidateWeights`.

### Measured cost on Chaos Arena

Measured on 2026-12-03, 24 logical cores, `--max-seconds 1800`:

| run | matches | wall clock | matches/second |
|---|---|---|---|
| batch, `--parallel 4` | 4 | 9.3 s | 0.43 |
| batch, `--parallel 6` | 6 | 11.9 s | 0.51 |
| opposed A/B (`--decision-ab`), `--parallel 12` | 240 (120 per orientation) | 862.8 s | 0.28 |

A full-length match costs about 45 s of wall clock: 46 s measured for one uniform match and 43 s per match implied by
the A/B's 240 matches in 862.8 s at `--parallel 12`. At `--parallel 12` a 2,000-match arm — the minimum sample per arm —
therefore costs about 2.0 hours; `docs/ai-balancing-chaos-arena.md` has the measured run. Training cost is
`generations × population × evaluations × 2` candidate matches plus `generations × 2 × max(evaluations, 48)` validation
matches (every champion is validated on 48 seeds from both seats). The recommended run — 3 × 6 × 30 × 2 + 3 × 96 =
1,368 matches — was measured at **7,944 s (2.2 hours)** with `--train-parallel 10`, 0 failed matches; a candidate's
evaluations are sequential and `--train-parallel` only runs candidates side by side, while validation parallelizes across
the generation champions. The two 672-match signal arms took 6,017 s and 6,875 s at `--train-parallel 5` while three runs
shared the box. The 7.5 s per match seen on a 60 s-capped smoke run does not carry to full length: a full-length match
costs about 30–45 s of wall clock, which is why a recommended run is a multi-hour job on one box rather than minutes.

### Signal on vs off, measured

Both arms are the same map, the same `--train-seed`, the same 2 generations × 4 candidates × 30 evaluations (672 training
matches each), and the same disjoint duel window 910001–910050 (100 mirrored matches); the only difference is the three
signal flags.

| arm | flags | training wall clock | internal selection | duel win rate | p (one-sided) | verdict |
|---|---|---|---|---|---|---|
| signal | `--train-shaped --train-curriculum --train-teacher ability/` | 6,017 s (100 min) | 67.23 % | 43.00 % [33.73–52.78] (n = 100) | 0.9334 | DO NOT PUBLISH |
| plain | none | 6,875 s (115 min) | 65.62 % | 50.00 % [40.38–59.62] (n = 100) | 0.5398 | DO NOT PUBLISH |
| difference | | −858 s (−13 %) | | −7.00 pp [−20.8, +6.8] | | |

Neither arm reached the 55 % threshold at 672 matches, so there is no matches-to-threshold to report: at this budget
neither signal produced a champion the gate would publish, and the −7 pp difference between the arms is inside its own
interval. The curriculum is the visible saving — shorter early matches made the signal arm 13 % cheaper — and its final
duel rate is not distinguishable from the plain arm. The internal selection number is the maximum over generation
champions on 48 validation seeds, and `PublishReport` labels it as inflated by construction; the duel is the only figure
compared here.

A smoke-sized publish run was measured on Chaos Arena (`--train-generations 1 --train-population 2 --train-evaluations 4`,
duel seeds 500001-500010): the gate duelled 20 matches and measured 50.00% [29.93%–70.07%] with `p 1.0000`, all draws,
so it answered `DO NOT PUBLISH`, wrote the report and the manifest, returned exit code 3 and refused to write the profile.
A window that repeats a seed the run trained on is refused before any duel is played (49 of that run's 52 seeds fell
inside a 1–2,000,000,000 window), and `--train-publish` rejects a missing `--publish-seeds` and a seat count other than 2.

The blockers are independent, checked against synthetic duels: 9 wins of 12 is 75.00% [46.77%–91.11%] and is still
refused on `p 0.0730`, 30 wins of 30 is `p < 0.0001` and publishes, and a smoke weight warning, a repeated seed, a
duel that played nothing, a failed duel match, a map that registered a different candidate-feature count and a profile
carrying a different candidate-weight count each refuse on their own. Three real evolutions have now reached the gate and were refused on the duel, which is the refusal branch exercised end to
end on real output; the passing branch is still proven only by the synthetic 30-of-30 duel above.

| run | training matches | wall clock | internal selection | duel | p (one-sided) | verdict |
|---|---|---|---|---|---|---|
| signal arm (shaped + curriculum + teacher) | 672 | 6,017 s | 67.23 % | 43.00 % [33.73–52.78] (n = 100) | 0.9334 | DO NOT PUBLISH |
| plain arm | 672 | 6,875 s | 65.62 % | 50.00 % [40.38–59.62] (n = 100) | 0.5398 | DO NOT PUBLISH |
| recommended, 3 × 6 × 30 | 1,368 | 7,944 s | 57.29 % | 49.00 % [39.42–58.65] (n = 100) | 0.6178 | DO NOT PUBLISH |

Each duel is 50 seeds played from both seats on a window the run's own manifest proves disjoint (0 of the recorded
training seeds fall in it). The champion is the generation maximum on 48 validation seeds, which is inflated by
selection; every duel rate is well below its selection rate, which is why the gate measures the duel and not the
selection. No profile was written in any of the three runs.

### What not to claim

Unshaped, win-only evolution on a melee-sized map does not converge in a handful of generations; the smoke presets
cannot learn anything non-trivial and are documented as smoke tests. No determinism machinery was added: every
comparison in this system is an aggregate with a confidence interval and an explicit n.
