---
name: skill-realm-map-tutorial-harness
description: Generates a reusable terrain-tutorial integration test harness from an existing Realm map folder. The skill prepares blank start-map plus target terrain, heightmap, texture and prop data via the CLI, then launches the reusable replay framework in Realm.Client that drives the real editor with a virtual pointer, combined block-mode height and texture passes, texture swatches, prop placement, batched water-fill clicks and cell-block height/paint fine-tuning at a paced human APM, and finally verifies the cloned result against the target map.
---

# Realm Map Tutorial Harness

Turn any existing Realm map folder into a replayable, recordable terrain tutorial harness. The framework is coded once; a new map only needs its data files.

## Inputs

- A Realm map folder containing `terrain.json`, `metadata.json`, terrain EXRs (`terrain_heights.exr`, `terrain_water.exr`, `terrain_splat_*.exr`, cliff splat EXRs), `terrain_pathing.png`, plus the assets referenced by `metadata.json`.
- The harness output folder (for example `D:/temp/tutorials/<map-name>`).

## Reusable framework (do not edit per map)

- `D:/git/realm/Realm/Realm.Tools.Cli/TerrainTutorialCommands.cs`: `mapgen tutorial-prepare` and `mapgen tutorial-verify`.
- `D:/git/realm/Realm/Realm.Client/Testing/MultiplayerSimulationHarness.TerrainTutorial.cs`: replay engine, role `terraintutorial`. It opens the real editor HUD, frames the map at 1.5x closer zoom, reads target height/splat/water/prop files, moves a virtual pointer, runs combined block-mode height + ground/cliff texture passes, glides to UI controls for swatches/categories/props, fine-tunes exact heights and paint in cell blocks, places props, fills water basins, and paces actions to the requested APM.
- `D:/git/realm/Realm/Realm.Client/Core/GameHost.EditorState.cs`: `EditorVirtualMousePosition` override and `GetEditorPointerPosition()`. When set, editor hover, brush cursor and prop preview use the virtual pointer instead of the real mouse.
- `D:/git/realm/Realm/Realm.Client/Services/EditorService.TerrainTutorial.cs`: batched edit methods `TutorialSetHeightAtNode`, `TutorialSetHeightRegion`, `TutorialSetCellHeights`, `TutorialSetSplatAtNode`, `TutorialSetSplatRegion`, `TutorialSetWaterAtCell`, `TutorialFillWaterBasin`, `TutorialApplyPathing`.
- `D:/git/realm/Realm/Realm.Client/UI/MapEditorHUD.Terrain.cs`: harness hooks `SelectTextureSwatchForHarness`, `SelectTextureSwatchKeepToolForHarness`, `TryGetTextureSwatchRectForHarness`, `SelectPropForHarness`, `GetCurrentPropCategoryForHarness`, `SelectPropCategoryForHarness`, `TryGetPropPaletteRectsForHarness`, `TryGetWaterControlsForHarness`, `SelectWaterProfileForHarness`, `SelectWaterHeightForHarness`, `ConfigureWaterForHarness`.
- `D:/git/realm/Realm/scripts/run_terrain_tutorial.ps1`: launcher that starts Godot, prints the report, and runs verification.
- `D:/git/realm/Realm/Realm.MapGeneration/MapFolderTerrain.cs` / `MapFolderTerrainReader.cs`: includes water profile indices and pathing for target data.

## Step 1: Build (once)

Run the build commands from `D:/git/realm/Realm` so `global.json` selects the SDK that the repository expects:

```bash
cd D:/git/realm/Realm
dotnet build "Realm.Tools.Cli/Realm.Tools.Cli.csproj" -c Debug -v minimal
dotnet build "Realm.Client/Realm.Client.csproj" -c Debug -v minimal
```

Set `GODOT_BIN` to a Godot 4.x .NET (mono) executable, or copy it to `C:\Program Files\Godot_v4.8-stable_mono_win64\Godot_v4.8-stable_mono_win64.exe` (4.7 fallback is also searched).

## Step 2: Prepare the harness from a map folder

```bash
CLI="/d/git/realm/Realm/Realm.Tools.Cli/bin/Debug/net10.0/win-x64/Realm.Tools.Cli.exe"
"$CLI" mapgen tutorial-prepare "<map folder>" -o "<harness folder>" --apm 140
```

This writes:

- `<harness>/start-map/`: full copy of the map with blank flat terrain (heights 0, no water, no props, default land pathing). All spawn anchors are cleared and all `Spawn*` coordinate entries are removed, so the replay never creates spawn locations. Textures, models, metadata and manifest stay so the editor palette is populated.
- `<harness>/target/`: only the map's target data files (`terrain.json`, `metadata.json`, `terrain*` including heights, water, splat, pathing).
- `<harness>/tutorial.json`: APM, tolerances, counts and paths. `--apm` sets the human action rate (30-400, default 140). The engine waits at least `60/apm` seconds between discrete actions (tool changes, swatch choices, vertex edits, prop placements).
- `<harness>/result/`: output folder for the replay report.

## Step 3: Run the replay (record while it runs)

Start screen recording (OBS, Game Bar, etc.) before launching. Then:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "D:/git/realm/Realm/scripts/run_terrain_tutorial.ps1" -HarnessFolder "<harness folder>"
```

Optional switches: `-GodotBin <path>`, `-Build` (rebuild Realm.Client first), `-CliExe <path>`, `-ClientProject <path>`.

The engine uses a virtual pointer, batched tool clicks and direct edits. It does not use real mouse input:

1. Opens the real `MapEditorHUD`, loads `start-map`, frames the whole map in the central viewport and then zooms 1.5x closer than that full-map fit. It hides the OS cursor and enables `EditorVirtualMousePosition`.
2. Shows the top-center shortcut label only for 5 seconds after a tool change, then fades it out. Repeated actions with the same tool keep the timer debounced and do not redraw the label. The label shows only the shortcut key and tool name, for example `1  ·  Raise terrain`, `2  ·  Lower terrain`, `3  ·  Height`, `8  ·  Paint texture`, `0  ·  Water`, `9  ·  Place prop`. It does not show the selected swatch or a vertex count.
3. Moves the virtual pointer at 1.5x the previous slow speed (0.75x the original speed) with smooth curved, jittered paths. Before every move to the next change in the same group, it picks the change nearest to the current cursor position (always re-sorting after each move, instead of radial sorting from one random start point). Before moving to a terrain point, it checks whether that point is outside the comfortable center rectangle of the viewport (20%..80% X, 16%..84% Y). If so, it smoothly pans the camera toward the point, clamped to the map extents. This automatically scrolls the camera when editing the map border.
4. Selects tools through the editor/HUD paths (`SelectToolFromHotkey`). The shortcut keys shown match the editor: `1` Raise, `2` Lower, `3` Height, `8` Paint texture, `0` Water, `9` Place prop.
5. For controls without a keyboard shortcut (texture swatches, prop categories, prop templates, water profile/height controls), it glides the virtual pointer to the real UI control center, waits an action slot, clicks the control, and glides back to the terrain. The report counts these as `uiClicks`.
6. Symmetry detection: before terrain edits the harness compares the target heights, ground splat and cliff splat across the map center for horizontal and vertical mirror symmetry. If at least 98% of nodes match, it enables that symmetry in the editor (`Horizontal`, `Vertical`, or `Both` for quad mirroring). The block planner skips blocks already covered by mirrored clicks, and height/paint fine-tune sets all mirrored regions in one click. Symmetry is turned off again before props and water. The report shows `symmetry mode=... score=... factor=...`.
7. Height + texture block phase: starts in block mode with a texture swatch selected, at a block step based on the target height range (2-8 m). It chooses the largest block cursor size (up to 20 cells) that fits the map, then a smaller second pass if needed. Each block picks the majority target ground swatch and majority cliff swatch, then applies up to 6 block clicks that raise or lower the block toward the average target height while painting ground and cliff texture in the same click. Blocks that need only texture improvement get a paint click. Square is the default footprint. A circular cursor is used only when the circle is a near-exact fit (very low remaining height and paint error) and the square fit is much worse while using no more clicks. Clicks are grouped by height tool and swatch; inside each group the next block is always the nearest one to the current cursor. The report shows `height+texture block step`, each `height+texture block pass` with click and circular counts, `block done ... paintMismatch`, and `circularClicks`.
8. Height fine-tune: disables block mode and sets the exact target heights with the largest square cursor that divides the map size (up to 20 cells: 20x20 for 160/320 maps, 16x16 for others). A single batched click covers all vertices in that block, and surrounding blocks with the same raise/lower direction share the larger cursor. Blocks are grouped by direction and each next block is the nearest one to the current cursor. Mirrored blocks are skipped when symmetry is active. The report shows `height fine cursor=... executed=...` and `fineTuneBlocks`.
9. Texture phase: after heights, switches to the texture tool, glides to each swatch control, then sets exact target ground and cliff splat values with the same optimal square cursor size, one batched click per mismatched block, again moving to the nearest block and using mirrored regions when symmetry is active. The report shows `texture axis ... cursor=...` and `textureFineBlocks`.
10. Prop phase: glides to the prop category and template controls, then places props by template in nearest-cursor order.
11. Water phase (last editing axis, after heights and painting): finds each connected target water basin, glides to the water controls, and clicks the water fill tool once inside each basin. `EditorService.TutorialFillWaterBasin` applies all basin cells in that one click with the target mode, profile, surface height and pathing. It does not place water one vertex at a time. The report shows `basins=... fillClicks=...`.
12. Copies target pathing codes exactly, saves `start-map/terrain.json` plus heights, water, splat and pathing files, and writes `result/tutorial_report.txt` (actions, groups, vertex edits, elapsed time, actual APM, camera pans, UI clicks, block/fine-tune/texture/water click counts, final errors).

For an automated smoke test only, set environment variable `REALM_TUTORIAL_SPEED=8` (clamped 0.25-20) to speed up pointer motion and pacing. Leave it unset for recording so the replay runs at the human pace.

## Step 4: Verify

`run_terrain_tutorial.ps1` runs this automatically after replay:

```bash
"$CLI" mapgen tutorial-verify "<harness>/start-map" "<harness>/target"
```

Checks and thresholds: vertex heights max diff <= 0.35; dominant ground texture match >= 97% on interior vertices; water cells match (mode + surface height within 0.06) >= 95%; every target prop matched by TemplateId within 1.25 m X/Z, 6 degrees rotation, 0.06 scale; spawn locations must be empty (`PASS spawn locations none anchors=0 spawnCoordinates=0`); pathing is reported as INFO only. Exit code 0 means PASS. With the batched edit engine all checks normally match 100%.

If verification fails, read the FAIL lines and `result/tutorial_report.txt`:
- Camera framing: report line should show `camera framed=True zoom=1.5`. If false, check client window size in `SafeTutorialRect`/`FrameTutorialMapAsync` (framework change, not per-map). A zero `camera pans` count on a map with border edits can mean the comfort rectangle is too large.
- Spawn locations present: re-run `mapgen tutorial-prepare` so `SpawnAnchors` and `Spawn*` coordinates are removed from `start-map`.
- Height/texture/water mismatch: check `final maxHeightError`/`paintMatch`/`waterMatch`; a non-zero error means the target files or save path were changed while the harness ran.
- Props missing: check `missingTemplate` or the report placed count; a prop with no matching palette template or an invalid template ID is skipped by `SpawnPropExternalWithParams`.
- If the editor reports a load error, confirm `start-map` was produced by `tutorial-prepare` and not hand-edited.

## Reuse on a new map

Run only Step 2 with the new map folder, then Step 3. No source framework files change; the skill only adds the new map's `start-map`, `target` data files and `tutorial.json`. All existing maps in the repo work the same way, including maps produced by `mapgen generate`. The prepared `start-map` never contains spawn locations, even when the source map has them.

## Limits

- Recording itself is external; the harness provides the visible virtual cursor, brush/preview rendering, temporary shortcut label, UI glides and paced edits. It does not capture video. Use `skill-terrain-tutorial-video` to record with Godot movie maker.
- Recreated axes: terrain heights, ground and cliff splat textures, water (by one basin fill click per connected target basin, including deep water and exact water heights), props and pathing. Units, decals, VFX, items and non-spawn coordinates are not replayed. Spawn anchors are explicitly cleared and never created.
- The engine needs a visible Godot window (not headless) so the editor renders and can be recorded.
- Real mouse input is ignored while the virtual pointer override is enabled; the virtual pointer is not a physical OS cursor.
- Live replay requires Godot .NET; without it only build, prepare and verify can be checked.
