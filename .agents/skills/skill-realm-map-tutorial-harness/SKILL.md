---
name: skill-realm-map-tutorial-harness
description: Generates a replay-file terrain tutorial from an existing Realm map folder. The CLI prepares a blank start-map plus target terrain data and authors a human-like replay file with multi-step terrain and texture tool passes, cursor targets, tool changes and prop patches ordered by a weighted cognitive-load heuristic. A test-only Godot scene replays the file in the real editor with a virtual mouse cursor for movie-maker recording, without tutorial-specific hooks in the editor HUD or game logic.
---

# Realm Map Tutorial Harness

Turn any existing Realm map folder into a replayable, recordable terrain tutorial harness. The authoring step is pure data logic; playback is a small test-only renderer that applies recorded before/after patches.

## Inputs

- A Realm map folder containing `terrain.json`, `metadata.json`, terrain EXRs (`terrain_heights.exr`, `terrain_water.exr`, `terrain_splat_*.exr`, cliff splat EXRs), `terrain_pathing.png`, plus the assets referenced by `metadata.json`.
- The harness output folder (for example `D:/temp/tutorials/<map-name>`).

## Architecture

- `Realm.MapGeneration/TerrainTutorialPreparer.cs`: prepares the blank `start-map`, copies target data into `target`, and delegates replay authoring to `TerrainTutorialPlanner`. Runs in the CLI with no Godot rendering.
- `Realm.MapGeneration/TerrainTutorialPlanner.cs`: pure authoring logic. It morphs the blank start toward the target with tool-like intermediate passes instead of assigning the final terrain in one pass:
  - Heights have two phases. Macro height uses the exact `Height` tool with a minimum 0.5 m granularity, sets the dominant ground and cliff swatches for the affected vertices during the height change so little cliff painting remains, and joins touching macro `Height` cells at the same height/config into click-drag chains. Micro height uses `Raise`/`Lower` with block mode disabled and each adjustment capped at 0.5 m to reach the exact target.
  - Ground and cliff paint use coarse, medium and fine PaintTexture strokes selected by the same greedy human-like next-adjustment search heuristic used by other tools, not a grid-order scan. Candidate ops at each scale are sorted by cursor distance and tool/config cognitive cost; coarse strokes paint the dominant target swatch and smaller passes repair the residual splat within the verifier's 97% threshold.
  - Water basins are filled per connected basin with a 1 second delay between basin clicks, props are placed individually, and pathing is painted after terrain.
  - The heuristic's per-edit cost covers cursor distance plus tool family, tool, brush shape/size/strength, block mode/step, swatches/channel, water profile and prop template/rotation/scale. The current cursor and tool state carry across passes.
  - Every full tool configuration has a composite hash key over its sub-fields: tool, non-slider settings (brush shape, swatches, paint channel, water profile, object template), and a collapsed active/default marker per numerical slider field (brush size/strength, block step, exact height, water height, prop rotation/scale). Setting changes are authored as `tool_adjust` events with either an instant hotkey route or a multi-step mouse-glide UX-click route. Settings with a hotkey use UX on first use of a config hash (including the first change of each slider field from its default) and hotkey when the same hash has been used within the last 10 seconds on either route, so changing only a slider value to another value within the debounce window is a cache hit; settings without a hotkey always use UX. Cross-mode UX tool changes emit a `module` event targeting `OptModule` before the tool control event. Hotkey labels are throttled to at most one change per 1 second (inserting idle time) and stay visible for 5 seconds after the last hotkey.
  - Each emitted event records the resulting before/after patch from the simulated tool step, plus the cursor target and the exact tool settings used for that step.
- `Realm.MapGeneration/TerrainTutorialToolConfig.cs`: composite tool configuration model and deterministic hash key shared by replay authoring and MapEditor replay recording.
- `Realm.MapGeneration/TerrainTutorialReplay.cs`: replay file model. Events carry timestamps, pointer targets, tool/swatch hints, brush strength/shape, block mode and block level height, exact height, configuration hash and hotkey/UX route metadata, drag phase, and patch arrays for heights, ground/cliff splat, water and pathing, plus prop placements.
- `Realm.Client/Testing/TerrainTutorialReplay.cs` and `TerrainTutorialReplay.tscn`: test-only playback scene. Loads the prepared start map in the real editor, clicks the Realm Creator Agreement through its existing Accept button with a human-speed virtual cursor glide, renders a virtual mouse cursor and shortcut label overlay (label box fully contains its text), draws a yellow click pulse that stays at its largest size during a 0.5-second debounce after the last click before fading, routes `tool_adjust` events through instant hotkeys or human-speed pointer glides to the target UX control followed by a simulated click, switches modules through `OptModule` when UX mode changes require it, keeps the camera at half the original tutorial framing height for large cursor sizes and zooms in to 50% closer for small cursor sizes with updates when cursor size changes, and pans it with arrow-key-equivalent movement when a world event target is near or past the screen edge (short pans at current zoom, long pans zoom out to map overview, pan, then zoom back in). It updates the visible editor tool state and applies recorded patches through existing public terrain APIs (`GameContext.Host.GroundTerrain`, `EditorService.Surface`, `EditorService.PlaceProp`). The virtual cursor always glides from its current position at human speed and never snaps or teleports. Full flood-fill and terrain-edit rules do not run during playback.
- `Realm.Client/Services/EditorPointer.cs`: the only core seam used by recording/playback. The editor reads pointer coordinates through `EditorPointer.Position` instead of `GetViewport().GetMousePosition()`; the normal source reads the real viewport mouse, and the tutorial scene swaps in a virtual pointer source.
- `Realm.MapGeneration/TerrainTutorialVerifier.cs`: pure data comparison used by `mapgen tutorial-verify`.
- No tutorial-specific methods live in `MapEditorHUD`, `EditorService` or `GameHost` beyond the existing generic editor/terrain APIs and the pointer source.

## Step 1: Build (once)

Run the build commands from the repository root so `global.json` selects the SDK that the repository expects:

```bash
dotnet build "Realm.Tools.Cli/Realm.Tools.Cli.csproj" -c Debug -v minimal
dotnet build "Realm.Client/Realm.Client.csproj" -c Debug -v minimal
```

Set `GODOT_BIN` to a Godot 4.x .NET (mono) executable.

## Step 2: Prepare the harness and replay from a map folder

```bash
CLI="Realm.Tools.Cli/bin/Debug/net10.0/win-x64/Realm.Tools.Cli.exe"
"$CLI" mapgen tutorial-prepare "<map folder>" -o "<harness folder>" --apm 240
```

This writes:

- `<harness>/start-map/`: full copy of the map with blank flat terrain (heights 0, no water, no props, default land pathing, default ground/cliff materials). Spawn anchors, coordinates, units, props, decals, items and VFX in `terrain.json` are cleared. Textures, models, metadata and manifest stay so the editor palette is populated.
- `<harness>/target/`: only the map's target data files (`terrain.json`, `metadata.json`, `terrain*` including heights, water, splat and pathing).
- `<harness>/replay.json`: authored replay events. `--apm` sets the human action rate used for event pacing (30-400, default 240).
- `<harness>/tutorial.json`: manifest with APM, dimensions, replay path and start/target paths.
- `<harness>/result/`: output folder for the playback report.

## Step 3: Play the replay with Godot movie maker

```bash
"$GODOT_BIN" --path "Realm.Client" \
  --write-movie "<harness>/terrain_tutorial_raw.avi" \
  --fixed-fps 60 \
  "res://Testing/TerrainTutorialReplay.tscn" -- \
  --map="<harness>/start-map" \
  --replay="<harness>/replay.json" \
  --output="<harness>/result"
```

The playback scene:

1. Opens the real `MapEditorHUD`, moves the virtual cursor to its Realm Creator Agreement overlay and presses the existing Accept button, then loads `start-map`.
2. Installs a virtual pointer source and draws a software cursor plus a temporary shortcut label overlay. No physical OS mouse movement is used.
3. Moves the virtual cursor continuously at human speed from its current screen position to each event's target, pausing the timeline while it glides and never snapping. For world-space events it first ensures the target is in view: short pans use the current cursor-size-dependent zoom (50% closer for small cursors, current framing for large cursors), while long pans zoom out to the map overview, pan with arrow-key-equivalent movement, then zoom back in before the cursor moves. For UX-route `tool_adjust` events it glides the virtual cursor to the target control's screen rect, shows the click pulse held for a 0.5-second debounce after the last click, and performs the adjustment; cross-mode UX switches glide to `OptModule` first. Hotkey-route events update settings instantly without moving the cursor and refresh the top shortcut label.
4. All tool setting changes use the recorded hotkey or UX route: tool, brush size/shape/strength, block mode/step, exact height, ground/cliff swatches, paint channel, water profile and object template/rotation/scale. The hotkey label displays the actual shortcut including modifiers (for example `Alt + MouseWheel`), has a 1 second throttle between changes and stays visible for 5 seconds after the last hotkey. Settings without a hotkey always use the UX route.
5. Applies each recorded step patch (macro exact Height strokes with click-drag chains, micro Raise/Lower fine strokes, single-swatch texture paint, water basins with 1 second gaps, props and pathing) to the terrain arrays, updates only the affected terrain chunks through the existing public runtime terrain API, places props through `EditorService.PlaceProp`, and saves the result back to `start-map` when playback finishes.
6. Writes `result/tutorial_report.txt`.

For an automated smoke test only, set environment variable `REALM_TUTORIAL_SPEED=8` (clamped 0.15-20) to speed up playback. Leave it unset for normal recording; the composite video skill sets `REALM_TUTORIAL_SPEED=0.15` by default, which is 30% of the previous `0.5` default speed.

## Step 4: Verify

Run after playback:

```bash
"$CLI" mapgen tutorial-verify "<harness>/start-map" "<harness>/target"
```

Checks: vertex heights max diff <= 0.35; ground texture match >= 97%; water cells match (mode + surface height within 0.06) >= 95%; target props matched by TemplateId within 1.25 m X/Z/Y and 0.06 scale; spawn anchors and `Spawn*` coordinates must be absent (`PASS spawn locations none anchors=0 spawnCoordinates=0`). Exit code 0 means PASS.

If verification fails, read the FAIL lines and the saved `start-map` terrain data. Re-run `tutorial-prepare` if the target map changed.

## Reuse on a new map

Run only Step 2 with the new map folder, then Step 3 and Step 4. No source framework files change; a new map only produces `start-map`, `target`, `replay.json` and `tutorial.json`. The prepared `start-map` never contains spawn locations, even when the source map has them.

## Limits

- Playback renders recorded before/after terrain patches; it does not re-run the editor's flood-fill, brush, mirror or prop-collision logic at recording time. The authoring step computes those results into the replay file.
- Replay authoring simulates multi-step human-like tool passes rather than one exact write per block. Height output matches the target exactly using the two-phase macro/micro split; ground texture output approximates the final splat within the verifier's 97% match threshold because paint steps use single-swatch brush strokes instead of per-vertex exact splat writes. Macro height changes apply dominant ground and cliff swatches to reduce later cliff paint work.
- Recreated axes: terrain heights, ground and cliff splat textures, water, props and pathing. Units, decals, VFX, items and non-spawn coordinates are not replayed.
- The engine needs a visible Godot window (not headless) so the editor renders and can be recorded.
- Live playback requires Godot .NET; without it only build, prepare and verify can be checked.
