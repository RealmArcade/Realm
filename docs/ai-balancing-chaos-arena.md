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

## Result: the instrument refuses a verdict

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

## What it would take to decide anything

Per key, not per match: a key is decisive only in the matches where it was both offered and chosen. From 240 matches the
decided counts ran from 19 (`kiting_retreat`) to 156, so 2,000 decided samples in an arm means:

- 2,000 matches for a key that is decisive in every match (~2.0 hours at `--parallel 12`);
- ~3,100 matches for the most frequent keys measured here (~156/240);
- ~25,000 matches for the sparsest key measured here (`kiting_retreat`, 19/240) — about 25 hours of wall clock.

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
