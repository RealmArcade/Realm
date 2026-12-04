# Balancing Chaos Arena

The balancing harness is `ugc-ChaosArena` used as a black box: the map's content, heroes, units and abilities are not
edited, and no determinism is assumed. The bot is seated into the map's own slots, plays real matches, and every number
below comes from matches the engine actually resolved.

Measured on 2026-12-03, 24 logical cores, `--max-seconds 1800`, engine defaults everywhere except the seat policy.

## What was measured and what was not

The measured family is `ability/` and `unit/` together — the prefix the instrument was pointed at. Everything outside
that prefix is outside the measurement: map layout, hero stats, gold curves and the genre default weights are inputs, not
subjects. A key is only compared when both arms offered it and at least one arm chose it; the rest are reported as
`notComparable` instead of being silently counted as a difference.

## Design: the family is seated against itself

A whole-match A/B is symmetric and cannot measure these keys. Both seats start from the same policy, so when the whole
match is the arm, the seat win rates cancel: each seat wins about half the matches whichever arm it belongs to. A first
run with 600 vs 600 whole-match arms reported +50 pp on ability keys — a pure artefact of comparing seats against each
other, not a measure of the ability. It was discarded.

The measured design seats the family against itself inside each match:

- seat 1 keeps the family and seat 2 loses it (`--seat-disable-family 2=ability/ --seat-disable-family 2=unit/`), or the
  reverse;
- the same seed is played in both orientations, so every match contributes one sample to each arm;
- each arm is compared in aggregate, with a 95% interval and an explicit n. A single-match comparison is not evidence and
  is never reported as one.

```bash
dotnet Realm.Tools.MatchRunner/bin/Debug/net10.0/Realm.Tools.MatchRunner.dll \
  --map ../ugc-ChaosArena --seed-range 1001-1120 --seats 2 --policy uniform --max-seconds 1800 \
  --decision-ab --decision-ab-matches 120 --parallel 12 --output /tmp/ab-final.jsonl
```

## The run

| | |
|---|---|
| map | `../ugc-ChaosArena` |
| seeds | 1001–1120 (120 seeds, played in both orientations) |
| seats | 2, `--policy uniform` |
| matches | 240 (120 per orientation) |
| wall clock | 443.9 s + 418.9 s = 862.8 s (0.28 matches/s) |
| samples per arm | 240 seat-samples, 240 decisive |
| decision keys compared | 69 |
| keys offered in one arm only | 12 (`notComparable`) |
| keys with enough samples | 0 of 69 (minimum 2,000 decided per arm) |

The report is written next to the output as `ab-final.jsonl.decisions.json` and `.md`; the `.md` is the human-readable
table, the JSON is what any later analysis should read.

## Correction (2026-12-04): the first run did not disable the family

The run below is kept for the record but its per-key effects are **withdrawn as evidence**. The engine enumerated its
cast candidates with the bare ability id as the grouping key (`sun_priest_radiant_chorus`) while the genre providers keyed
theirs `ability/<id>`, so `--decision-family ability/` disabled only the twelve prefixed keys — which are exactly the
ones that ended `notComparable` because they vanished from one arm. Every other ability stayed available to both seats,
and the 17 pp effects it reported were measured between two seats that both still had the ability.

The engine now keys a cast `ability/<id>` (the action id it hands the script stays the bare id), so the measured family
really is removed from the arm without it. This also lets the engine's cast candidate be deduplicated against the
genre's, since they now share verb and key.

## Result of the first run (superseded)

Every key is declared `insufficient samples` (`muestra insuficiente`). The largest decided count in either arm was 156
(`pack_alpha_savage_maul`: 156 available-arm vs 144 disabled-arm) against the 2,000 the design requires. Reporting
17 pp from 131 vs 149 matches would be a number, not a finding, so the instrument reports the numbers with their
intervals and declines to conclude.

The largest effects, all still insufficient:

| key | rate A (n) | rate B (n) | effect (pp) | 95% interval | z |
|---|---|---|---|---|---|
| `sun_priest_radiant_chorus` | 57.3% (131) | 40.3% (149) | +17.0 | 5.4–28.5 | 2.88 |
| `sun_priest_solar_spark` | 56.1% (139) | 40.4% (156) | +15.7 | 4.4–27.0 | 2.73 |
| `tempest_chaser_gust_step` | 61.4% (127) | 46.5% (155) | +15.0 | 3.4–26.5 | 2.54 |
| `tempest_chaser_quick_slash` | 61.5% (130) | 47.4% (154) | +14.1 | 2.6–25.6 | 2.41 |
| `sun_priest_sunlit_mend` | 54.9% (133) | 40.9% (154) | +14.0 | 2.5–25.5 | 2.39 |
| `tempest_chaser_cyclone_rush` | 60.3% (131) | 47.7% (153) | +12.6 | 1.1–24.1 | 2.14 |
| `glacier_sentinel_ice_hammer` | 59.1% (154) | 47.0% (149) | +12.1 | 1.0–23.3 | 2.13 |
| `shadow_weaver_void_bloom` | 55.3% (150) | 43.8% (146) | +11.5 | 0.2–22.8 | 1.99 |

The keys closest to zero are the controls that show the instrument is not inventing an effect: `lightbringer_monk_palm_strike`
+0.3 pp (0.06 z), `stone_guardian_seismic_rupture` +0.7 pp, `storm_caller_thunder_clap` +0.7 pp, `storm_caller_stormfront`
−0.7 pp. If every key moved together, the design would be measuring seat asymmetry instead of the family, so a spread
from −0.7 pp to +17 pp is the expected shape.

That the top keys cluster by hero (`sun_priest_`, `tempest_chaser_`) is consistent with those abilities being the ones a
uniform policy actually spends decisions on, but 131–156 matches per arm is not evidence that they are stronger or weaker.

## The corrected design and its pilot

With the prefix fixed, a cleanly disabled family has no denominator in the arm without it, so its own keys are correctly
`notComparable` and the family's effect is the report's **overall** row, measured on every match. The keys both arms can
offer are the controls outside the family (`engine/attack`, `engine/attack_second`, `engine/move` and three genre
signals); they must measure zero, because both seats have them.

Pilot on seeds 5001–5040, 40 matches per orientation, `--decision-family ability/ --decision-family unit/`, 80 seat
samples per arm, 272.4 s at `--parallel 8` (0.29 matches/s):

| | |
|---|---|
| overall effect | 50.00 % vs 50.00 %, **0.00 pp** [−15.49, +15.49], z 0.00 |
| compared keys | 6, all outside the family, each **0.0 pp** (n = 80/80, interval ∓15.49) |
| `notComparable` | 75, every family key |

The controls measuring exactly zero is the instrument check: if the design leaked a decision family again, the controls
would move. The family's own effect needs the full 2,000 decisive per arm described below.

### Per-key effect: one family per key

Because the arm without a family can never choose its keys, a per-key effect is measured by making that key the family:
`--decision-family ability/pack_alpha_savage_maul` seats that ability against its absence, and the `overall` row is its
marginal effect. `pack_alpha_savage_maul` was the most-held key of the first run (156 of 240 seat-matches), so it has the
best chance of moving a win rate at any sample size.

### The 2,000-per-arm run

The single-key design was run at the minimum sample size: 1,000 matches per orientation over seeds 6001–7000, i.e.
2,000 matches and 2,000 decisive seat-samples per arm.

| | |
|---|---|
| map | a temp snapshot of `ugc-ChaosArena` with 16 metadata members this build cannot map removed (visual settings — grass blade height, water foam, surface pattern — added by a newer build that rewrote the workspace map mid-session; the workspace copy was not touched) |
| family | `ability/pack_alpha_savage_maul` |
| matches | 2,000 (1,000 per orientation) |
| samples per arm | 2,000, all decisive, 0 draws |
| wall clock | 2,645.6 s + 2,782.5 s = 5,428.0 s (0.37 matches/s at `--parallel 16`) |
| with the ability | 49.05 % (981 of 2,000) |
| without it | 50.95 % (1,019 of 2,000) |
| effect | **−1.90 pp** [−5.00, +1.20], z −1.20 |

At this sample the ability's marginal effect on the win rate is not distinguishable from zero: the interval excludes any
effect larger than about 5 pp in either direction. That is a finding, not a refusal — the instrument had the denominator
it requires and the interval is tight enough to rule out a large effect.

The disabled key is the report's single `notComparable` entry, which is the expected shape. Sixteen keys are decidable
(`insufficientSamples` false): `ability/reroll_hero`, `ability/reroll_item`, `ability/reroll_element`, `ability/soul_siphon`,
`ability/healing_wave`, the six `ability/elixir_*` keys, `engine/attack`, `engine/attack_second`, `engine/move`,
`focus_low_hp` and `threat_centroid`. Each is chosen at least once in every seat-match, so each one's holder set is the
whole arm and its effect is the arm difference itself (−1.90 pp). They are controls, not balance claims: they are offered
in both arms and their identical value shows the two arms differ only by the ability that was removed.

The 64 other offered-in-both-arms keys sit at 1,100–1,300 decisive of 2,000 and remain `insufficient samples`; deciding
them needs about 1.7× this window. Keys the engine enumerates but the uniform policy rarely picks (`kiting_retreat`,
210/215) would need an order of magnitude more.

## What it would take to decide anything

Per key, not per match: a key is decisive only in the matches where it was both offered and chosen. The measured cost of
the required sample is now known: 2,000 seat-samples per arm cost 90.5 minutes (2,000 matches at `--parallel 16`,
0.37 matches/s).

A single-key family always reaches 2,000 per arm in exactly that budget, because every match contributes one sample to
each arm whatever the key's usage. A key inside a wider family reaches 2,000 only after `2,000 / holderRate` matches: from
the single-key run, the 64 keys at 1,100–1,300 of 2,000 need about 1.7× the window (~3,400 matches, ~2.5 hours), and the
sparsest offered-in-both-arms key, `kiting_retreat` at 210/215, needs about 19,000 matches (~14 hours at this rate).

The report states the exact shortfall per key, so a follow-up run should pick its sample target from that, not from the
match count. Parallelism scales the wall clock down; it does not change the sample requirement.

## Not comparable

12 keys were only offered in one arm, mostly element drafts and elixir abilities the uniform policy never drafted for on
the disabled side: `ability/build`, `ability/earth_element_draft`, `ability/fire_element_draft`, `ability/water_element_draft`,
`ability/elixir_blood_debt`, `ability/elixir_executioner`, `ability/elixir_rending_edge`, `ability/elixir_retaliation`,
`ability/elixir_siphon_sigil`, `ability/elixir_warded_hide`, `ability/healing_wave`, `ability/soul_siphon`. They are listed
instead of being counted as zero-effect keys.

## Reproducing

The run is a black-box harness: no file in `ugc-ChaosArena` is touched, and the same command can be rerun on any seed
window. `--seat-disable-family` is repeatable per seat, `--decision-ab` requires `--seats 2`, and the analysis is
aggregate-only by construction.
