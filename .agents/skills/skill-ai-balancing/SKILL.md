---
name: skill-ai-balancing
description: Runs the headless match harness on a map, reads the per-decision A/B JSON, proposes metadata edits for that map, re-runs the same seed windows, and reports whether balance improved with enough n. Proposes edits; never applies them.
metadata:
  opencode/slash: "true"
---

# Skill: AI balancing from measured decisions (`skill-ai-balancing`)

## Purpose

Turn `Realm.Tools.MatchRunner` into evidence a map author can act on. The harness is a black box: this skill runs its
documented CLI, reads the JSON it writes, and proposes changes to a map's `metadata.json`. It never edits map content
itself and never compares a single pair of matches.

## Inputs

- A map folder (`--map <folder>`) with a built script in `bin/script`.
- A seed window **disjoint from every window used to train the profile you are measuring**.
- A decision family to study (a grouping-key prefix such as `ability/`, `unit/`, `building/`).
- The number of matches per arm. Use at least 2000 for a claim; below 2000 the report itself says `insufficientSamples`.

## Workflow

### 1. Pick a disjoint seed window

Never measure on seeds the trainer played. A trained run writes every seed it played into its manifest
(`<profile>.run.json`, `trainingSeeds`) and the publish gate refuses an overlapping duel window. For a profile trained on
a scratch output, keep a convention: training on `1-999`, measuring on `1001-3000`.

### 2. Run the decision A/B

```bash
dotnet Realm.Tools.MatchRunner/bin/Debug/net10.0/Realm.Tools.MatchRunner.dll \
  --map <map> --seats 2 --policy uniform --max-seconds 1800 \
  --seed-range 1001-3000 \
  --decision-ab --decision-family ability/ --decision-family unit/ \
  --decision-ab-matches 2000 --parallel 20 \
  --output out/chaos-arena.jsonl
```

This plays the same seed window twice: an arm where the family is available and an arm where every candidate whose
grouping key starts with a measured prefix is dropped. Every cast is keyed `ability/<id>` whether the genre or the engine
produced it, so `ability/` really removes the ability family; a family that only matches part of its own candidates would
leave both seats with the decision and measure nothing (that is what the `notComparable` check below catches). It writes:

- `out/chaos-arena.jsonl.decisions.md` — the human table;
- `out/chaos-arena.jsonl.decisions.json` — the machine record.

### 3. Read the JSON correctly

For each entry in `decisions`:

| field | meaning |
|---|---|
| `key` | stable grouping id: ability id, unit/building template id, or an `engine/*` verb |
| `opportunitiesAvailable` / `opportunitiesDisabled` | times a candidate with that key was offered in each arm |
| `chosenAvailable` / `chosenDisabled` | times it was chosen |
| `shareChosenAvailable` | `chosen / opportunities`; a high share means the weights like it |
| `holderMatchesAvailable` | seat-matches in which the seat chose that key at least once |
| `winRateAvailable` / `winRateDisabled` | holder win rate per arm, in percent |
| `effectPoints` | `winRateAvailable − winRateDisabled` in points |
| `intervalLow` / `intervalHigh` | 95% Wald interval on that difference |
| `zScore` | effect / standard error |
| `blockMin` / `blockMax` | spread of the effect over eight seed blocks |
| `insufficientSamples` | true below 2000 decisive holder matches per arm |

Rules for reading it:

- An interval that crosses zero does not distinguish the two arms, whatever its centre says.
- A large `blockMin`–`blockMax` spread with a small interval means the effect is unevenly distributed; investigate before
  changing anything.
- `opportunitiesDisabled > 0` for a measured family means the filter missed candidates; fix the prefix, not the map.
- A family key that is offered in only one arm is `notComparable`, and that is the correct result once the filter is
  complete: the seat without the family cannot choose the key, so there is no denominator. Read the family's effect from
  `overall.differencePoints` (measured on every match), not from a family row.
- For a per-key effect, make that key the family: `--decision-family ability/sun_priest_radiant_chorus` seats that one
  ability against its absence, and `overall` is its marginal effect. Pick the key with the most holder matches, because a
  rarely chosen ability dilutes its own effect toward zero.
- A family with near-zero `shareChosen` is not the one deciding anything; study the family that is chosen.

### 4. Propose, do not apply

Map content belongs to the map author. Translate a measurement into a proposal against that map's `metadata.json`:

- a template whose effect is negative and whose interval excludes zero → lower its `CostGold` / `Damage` / `MaxHp`, or
  raise its `ProductionTime`;
- a template offered often but chosen almost never → it is either overpriced or poorly understood; propose the cost
  change with the measured share beside it;
- an ability with a large negative effect → check its `Cooldown`/`ManaCost` before its damage.

Write the proposal as a diff description and the evidence that justifies it (`key`, `effectPoints`, interval, n). Do not
write the file. If the author asks for a patch, produce it separately and say it is unverified until re-measured.

### 5. Verify on the same windows

Re-run step 2 with the proposed metadata applied **on the same seed window and the same match count**. The change is an
improvement only when:

1. the effect for the changed key moves toward zero or positive;
2. its interval excludes the old effect;
3. no other measured key's interval moves against the change beyond its own interval;
4. the arm's decisive match count is still at least 2000.

Report the before/after table with n, the interval and the block spread. If the sample is short, say so instead of
rounding to a verdict.

## Guardrails

- The report compares arms in aggregate; a single-match comparison is not evidence.
- Never measure on seeds the trainer played, and never claim an effect below the minimum sample.
- Never auto-apply a metadata edit. Map content is authored, reviewed and published by its author.
- Do not add determinism machinery or replay checks to make a result "repeatable". Sample size is the tool.
- The harness must stay a black box: do not reference engine assemblies from a balancing script.

## Dry run on Chaos Arena

See `docs/ai-balancing-chaos-arena.md` for the run that was actually executed, its wall clock, its n, and the concrete
recommendation it produced. That document is the worked example of this skill.
