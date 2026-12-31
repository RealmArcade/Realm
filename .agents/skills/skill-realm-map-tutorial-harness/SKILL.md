---
name: skill-realm-map-tutorial-harness
description: Generates a replay-file terrain tutorial from an existing Realm map folder. The CLI prepares a blank start-map plus target terrain data and authors a human-like replay file region by region with shared terrain tool simulation, cursor targets, tool changes and prop patches. A test-only Godot scene replays the file in the real editor with a virtual mouse cursor for movie-maker recording, without tutorial-specific hooks in the editor HUD or game logic.
---

# Realm Map Tutorial Harness

Turn any existing Realm map folder into a replayable, recordable terrain tutorial harness. The authoring step is pure data logic; playback is a small test-only renderer that applies recorded before/after patches.

## Inputs

- A Realm map folder containing `terrain.json`, `metadata.json`, terrain EXRs (`terrain_heights.exr`, `terrain_water.exr`, `terrain_splat_*.exr`, cliff splat EXRs), `terrain_pathing.png`, plus the assets referenced by `metadata.json`.
- The harness output folder (for example `D:/temp/tutorials/<map-name>`).

## Architecture

- `Realm.MapGeneration/TerrainTutorialPreparer.cs`: prepares the blank `start-map`, copies target data into `target`, and delegates replay authoring to `TerrainTutorialRegionPlanner`. Runs in the CLI with no Godot rendering.
- `Realm.MapGeneration/TerrainTutorialRegionPlanner*.cs`: pure region-first authoring logic. It morphs the blank start toward the target chapter by chapter (height, texture, water, props, pathing) and region by region inside each chapter, without row-major whole-map fallback or a second quantized target:
  - Heights use level-band monotone block cover (`TerrainTutorialRegionPlanner.HeightMonotone.cs`): blocks are emitted in ascending height bands and grouped by active tool configuration, with the 0.5 m band grid split slightly around macro-tier boundaries when the target has water so water macro tiers stay correct. `TerrainTutorialRegionPlanner.Height.cs` also prepares a valid-region block cover candidate, chooses the plan with fewer blocks, and fixes residual vertices with simulated continuous `Raise`/`Lower` ticks ordered with a scan-run guard. Each simulated operation follows the real editor rules including corner updates, solid texture writes on the exact footprint and water clearing; each emitted patch comes from that simulated state.
  - Ground and cliff paint runs as a separate phase after terrain shaping (`TerrainTutorialRegionPlanner.Texture.cs`). An exact `FloodFill` simulation pass fills connected current-material components that have a positive net target gain, using real click geometry. Remaining mismatch is painted with block `PaintTexture` stamps (brush radii up to 20 world units): ground stops at 98% match and visible cliff stops at 99%, above the verifier's 97% ground threshold. Blocks that would change only hidden vertices are not emitted.
  - Water basins are filled with real `Water` clicks (basins with a 1 second delay between clicks), props are placed individually, and pathing is painted after terrain (`TerrainTutorialRegionPlanner.WaterPropsPathing.cs`).
  - `TerrainTutorialTimeline.cs` owns tool configurations, events and schedule/predicted-video timing. `Realm.Shared/Terrain/TerrainToolKernel.cs` is the shared tool simulator and math used by the client editor session and the planner. Patch emission tracks scan runs so consecutive patch centers never form an eight-step monotone scan line, and all event order and timing are deterministic.
  - `TerrainTutorialAnalyzer.cs` simulates a replay from prepare's blank/harness start, applies patches, and reports events, tools, travel, scan runs, hidden/visible writes, verifier-equivalent checks, and predicted/recorded MP4 duration (`mapgen tutorial-analyze`).
  - Each emitted tool configuration still records a composite hash key over its sub-fields: tool, non-slider settings (brush shape, swatches, paint channel, water profile, object template), and a collapsed active/default marker per numerical slider field. Setting changes are authored as `tool_adjust` events with either an instant hotkey route or a multi-step mouse-glide UX-click route. Routing uses a global 10-second configuration debounce: the first adjustment after any configuration-adjustment gap longer than 10 seconds uses UX when the field lacks a hotkey (or when no hotkey applies), while any following adjustment within 10 seconds of the previous configuration adjustment uses hotkey when the field has one. Slider changes therefore reuse hotkeys while values keep changing; fields without hotkeys (ground/cliff swatches, water profile, prop template) always travel to their UX controls. Cross-mode UX tool changes emit a `module` event targeting `OptModule` before the tool control event. Hotkey labels are throttled to at most one change per 1 second (inserting idle time) and stay visible for 5 seconds after the last hotkey.
  - Each emitted event records the resulting before/after patch from the simulated tool step, plus the cursor target and the exact tool settings used for that step. The manifest stores the planner's estimated cost breakdown and adjustment counts.
- `Realm.MapGeneration/TerrainTutorialToolConfig.cs`: composite tool configuration model and deterministic hash key shared by replay authoring and MapEditor replay recording.
- `Realm.MapGeneration/TerrainTutorialReplay.cs`: replay file model. Events carry timestamps, pointer targets, tool/swatch hints, brush strength/shape, block mode and block level height, exact height, configuration hash and hotkey/UX route metadata, drag phase, and patch arrays for heights, ground/cliff splat, water and pathing, plus prop placements.
- `Realm.Client/Testing/TerrainTutorialReplay.cs` and `TerrainTutorialReplay.tscn`: test-only playback scene. Loads the prepared start map in the real editor, clicks the Realm Creator Agreement through its existing Accept button with a human-speed virtual cursor glide, renders a virtual mouse cursor and shortcut label overlay (label box fully contains its text), draws a yellow click pulse that stays at its largest size during a 0.5-second debounce after the last click before fading, routes `tool_adjust` events through instant hotkeys or human-speed pointer glides to the target UX control followed by a simulated click, switches modules through `OptModule` when UX mode changes require it, keeps the camera at half the original tutorial framing height for large cursor sizes (up to brush radius 20) and zooms in to 50% closer for small cursor sizes with updates when cursor size changes, and pans it with arrow-key-equivalent movement when a world event target is near or past the screen edge. It compares direct pan time at current zoom against overview zoom-out/pan/zoom-in time and chooses the faster route. It records measured playback seconds and time spent on pointer glides, camera pans and camera zoom waits in the report. It updates the visible editor tool state and applies recorded patches through existing public terrain APIs (`GameContext.Host.GroundTerrain`, `EditorService.Surface`, `EditorService.PlaceProp`). The virtual cursor always glides from its current position at human speed and never snaps or teleports. Full flood-fill and terrain-edit rules do not run during playback.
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
"$CLI" mapgen tutorial-prepare "<map folder>" -o "<harness folder>" --apm 240 --playback-speed 0.15
```

This writes:

- `<harness>/start-map/`: full copy of the map with blank flat terrain (heights 0, no water, no props, default land pathing, default ground/cliff materials). Spawn anchors, coordinates, units, props, decals, items and VFX in `terrain.json` are cleared. Textures, models, metadata and manifest stay so the editor palette is populated.
- `<harness>/target/`: only the map's target data files (`terrain.json`, `metadata.json`, `terrain*` including heights, water, splat and pathing).
- `<harness>/replay.json`: authored replay events. `--apm` sets the human action rate used for event pacing (30-400, default 240); `--playback-speed` sets the speed used to weigh authored schedule against real pointer, pan and zoom costs (0.15-20, default 1).
- `<harness>/tutorial.json`: manifest with APM, playback speed, dimensions, estimated cost breakdown, adjustment counts, replay path and start/target paths.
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
3. Moves the virtual cursor continuously at human speed from its current screen position to each event's target, pausing the timeline while it glides and never snapping. For world-space events it first ensures the target is in view: direct pans use the current cursor-size-dependent zoom (50% closer for small cursors, current framing for large cursors), while an overview pan zooms out to the map overview, pans with arrow-key-equivalent movement, then zooms back in before the cursor moves. It dynamically chooses direct or overview panning by comparing their estimated duration from the actual zoom and pan-speed formulas. For UX-route `tool_adjust` events it glides the virtual cursor to the target control's screen rect, shows the click pulse held for a 0.5-second debounce after the last click, and performs the adjustment; cross-mode UX switches glide to `OptModule` first. Hotkey-route events update settings instantly without moving the cursor and refresh the top shortcut label.
4. All tool setting changes use the recorded hotkey or UX route: tool, brush size/shape/strength, block mode/step, exact height, ground/cliff swatches, paint channel, water profile and object template/rotation/scale. The hotkey label displays the actual shortcut including modifiers (for example `Alt + MouseWheel`), has a 1 second throttle between changes and stays visible for 5 seconds after the last hotkey. Settings without a hotkey always use the UX route.
5. Applies each recorded step patch (real-tool-simulated Height block stamps, continuous Raise/Lower ticks, block texture paint and flood fills, water basin clicks with 1 second gaps, props and pathing) to the terrain arrays, updates only the affected terrain chunks through the existing public runtime terrain API, places props through `EditorService.PlaceProp`, and saves the result back to `start-map` when playback finishes.
6. Writes `result/tutorial_report.txt`, including the planner's estimated cost breakdown and measured playback time, pointer glide time, camera pan time, camera zoom wait time, and applied route/event counts.

For an automated smoke test only, set environment variable `REALM_TUTORIAL_SPEED=8` (clamped 0.15-20) to speed up playback. Leave it unset for normal recording; the composite video skill sets `REALM_TUTORIAL_SPEED=0.15` by default, which is 30% of the previous `0.5` default speed.

## Step 4: Verify

Analyze the authored replay without playing it back:

```bash
"$CLI" mapgen tutorial-analyze "<harness folder>"
```

Run after playback:

```bash
"$CLI" mapgen tutorial-verify "<harness>/start-map" "<harness>/target"
```

Checks: vertex heights max diff <= 0.35; ground texture match >= 97%; water cells match (mode + surface height within 0.06, treating a zero raw target water height as the runtime 0.9 m minimum depth) >= 95%; target props matched by TemplateId within 1.25 m X/Z/Y and 0.06 scale; spawn anchors and `Spawn*` coordinates must be absent (`PASS spawn locations none anchors=0 spawnCoordinates=0`). Exit code 0 means PASS. `tutorial-analyze` applies the replay patches in memory and reports the same height, ground, water and prop checks, plus event/time/scan/hidden-write gates.

If verification fails, read the FAIL lines and the saved `start-map` terrain data. Re-run `tutorial-prepare` if the target map changed.

## Reuse on a new map

Run only Step 2 with the new map folder, then Step 3 and Step 4. No source framework files change; a new map only produces `start-map`, `target`, `replay.json` and `tutorial.json`. The prepared `start-map` never contains spawn locations, even when the source map has them.

## Limits

- Playback renders recorded before/after terrain patches; it does not re-run the editor's flood-fill, brush, mirror or prop-collision logic at recording time. The authoring step simulates those real tools and computes their exact resulting patches into the replay file, so every emitted operation is one a user could perform manually with the editor tools.
- Replay authoring uses only real tool behavior: `Height` block stamps, continuous `Raise`/`Lower` ticks, block `PaintTexture` stamps, `FloodFill` clicks with current-material/height/click-geometry rules, and `Water` clicks with basin flood/fit/trim rules. No Smooth, HeightFill, water or paint residual pass writes target arrays directly outside a simulated tool result. Ground texture output stops at 98% match and visible cliff at 99%, above the verifier's 97% ground threshold; water output depends on real basin clicks and may leave a small fraction of unmatchable target cells within the verifier's 95% tolerance.
- Recreated axes: terrain heights, ground and cliff splat textures, water, props and pathing. Units, decals, VFX, items and non-spawn coordinates are not replayed.
- The engine needs a visible Godot window (not headless) so the editor renders and can be recorded.
- Live playback requires Godot .NET; without it only build, prepare and verify can be checked.
