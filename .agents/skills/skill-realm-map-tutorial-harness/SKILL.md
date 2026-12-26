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
  - Heights: large square block-step Raise/Lower strokes, then medium circular block-step strokes, then progressively smaller non-block Raise/Lower fine passes.
  - Ground and cliff paint: coarse, medium and fine PaintTexture strokes using a single selected swatch, followed by base-color and detail touch-up passes. Ground verification allows the small residual splat approximation within its 97% threshold.
  - Water basins are painted per connected basin, props are placed individually, and pathing is painted after terrain.
  - All independent edits in a pass are ordered by a greedy weighted cognitive-load score. Tool family changes have the highest cost, cursor distance scales nonlinearly with map size, and tool settings (shape, block mode, brush size/strength, block step, swatch, ground/cliff channel, prop template/rotation/scale) are tie-breaking costs below position. The current cursor and tool state carry across passes.
  - Each emitted event records the resulting before/after patch from the simulated tool step, plus the cursor target and the exact tool settings used for that step.
- `Realm.MapGeneration/TerrainTutorialReplay.cs`: replay file model. Events carry timestamps, pointer targets, tool/swatch hints, brush strength/shape, block mode and block level height, and patch arrays for heights, ground/cliff splat, water and pathing, plus prop placements.
- `Realm.Client/Testing/TerrainTutorialReplay.cs` and `TerrainTutorialReplay.tscn`: test-only playback scene. Loads the prepared start map in the real editor, accepts the Realm Creator Agreement through its existing Accept button, renders a virtual mouse cursor and shortcut label overlay, selects tools and swatches through the existing editor UI paths, updates brush/block settings on the host, and applies recorded patches through existing public terrain APIs (`GameContext.Host.GroundTerrain`, `EditorService.Surface`, `EditorService.PlaceProp`). Full flood-fill and terrain-edit rules do not run during playback.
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
3. Moves the virtual cursor along the recorded pointer path to each event's world target, converted to screen space through the editor camera.
4. Selects tools through the existing editor hotkey path and texture swatches through the existing swatch selection method.
5. Applies each recorded step patch (block-mode height, fine height, single-swatch texture paint, water or pathing) to the terrain arrays, updates only the affected terrain chunks through the existing public runtime terrain API, places props through `EditorService.PlaceProp`, and saves the result back to `start-map` when playback finishes. Tool settings such as block mode, block step, brush size, strength and shape are applied before each step so the visible brush and editor panels match the recorded operation.
6. Writes `result/tutorial_report.txt`.

For an automated smoke test only, set environment variable `REALM_TUTORIAL_SPEED=8` (clamped 0.25-20) to speed up playback. Leave it unset for recording so the replay runs at human pace.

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
- Replay authoring simulates multi-step human-like tool passes rather than one exact write per block. Height output matches the target exactly; ground texture output approximates the final splat within the verifier's 97% match threshold because paint steps use single-swatch brush strokes instead of per-vertex exact splat writes.
- Recreated axes: terrain heights, ground and cliff splat textures, water, props and pathing. Units, decals, VFX, items and non-spawn coordinates are not replayed.
- The engine needs a visible Godot window (not headless) so the editor renders and can be recorded.
- Live playback requires Godot .NET; without it only build, prepare and verify can be checked.
