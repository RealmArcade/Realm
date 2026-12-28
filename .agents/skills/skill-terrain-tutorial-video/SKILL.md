---
name: skill-terrain-tutorial-video
description: Composite skill that runs skill-realm-map-tutorial-harness, records the terrain tutorial replay with Godot movie maker, adds a random Asset_Pack background music file, and outputs a finished MP4 video.
---

# Terrain Tutorial Video (Composite Skill)

Use this skill when the user wants one complete flow that turns a Realm map folder into a terrain tutorial video: tutorial harness recording with Godot movie maker -> finished MP4 with random Asset_Pack background music.

This skill calls one sibling skill. Read and follow its skill file:

1. `.agents/skills/skill-realm-map-tutorial-harness/SKILL.md`

## Prerequisites

- A Realm map folder containing `terrain.json`, `metadata.json`, terrain EXRs, and `terrain_pathing.png`, plus the assets referenced by `metadata.json`.
- The repository's `Realm.Tools.Cli` build output and a Godot 4.x .NET executable.
- `ffmpeg` on PATH.
- Asset_Pack with `Assets\audio\music\*.raud` (default search: `D:\Realm_Asset_Generation\Asset_Pack`, then the Steam workshop path; override with `-AssetPack` or `REALM_ASSET_PACK`), or an explicit `-MusicFile` such as the map's own `.raud` track.
- If `Realm.Client` or the CLI is stale, build once from the repository root:

  ```bash
  dotnet build "Realm.Tools.Cli/Realm.Tools.Cli.csproj" -c Debug -v minimal
  dotnet build "Realm.Client/Realm.Client.csproj" -c Debug -v minimal
  ```

## Step 1: Run skill-realm-map-tutorial-harness and record the video

Follow `skill-realm-map-tutorial-harness/SKILL.md` for the harness behavior and verification checks. Run the composite recorder script from the repository root. It performs the harness prepare, Godot movie recording, verification, random Asset_Pack music selection and conversion, and final MP4 mux in one step.

**Run only one recording instance at a time.** Never run recordings in parallel. For multiple map folders, process them sequentially: wait for the current map's recording and MP4 encode to finish before starting the next map.

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File ".agents/skills/skill-terrain-tutorial-video/scripts/make_terrain_tutorial_video.ps1" `
  -MapFolder "<MAP_FOLDER>" `
  -OutputFolder "<OUTPUT_FOLDER>" `
  -Apm 240
```

Parameters:

- `-MapFolder` (required): Realm map folder to turn into the tutorial video.
- `-OutputFolder` (required): folder for the harness, music, report, and final video. Existing `harness` and raw AVI inside it are replaced.
- `-Apm` (default `240`): tutorial action rate passed to `tutorial-prepare` (30-400).
- `-PlaybackSpeed` (default `0.15`): playback runs at 15% speed. The value is also passed to `tutorial-prepare --playback-speed` so the action-cost sort converts authored schedule time into final video seconds while weighing real-time cursor glides, UX clicks, pans and zooms. Large UGC maps use `-Apm 400 -PlaybackSpeed 6`.
- `-Fps` (default `60`): movie maker frame rate. Keep `60` to match the replay engine's pacing; lower values make cursor motion take longer in the video. The recording is always 1920x1080 (the project viewport size).
- `-MusicFile`: optional explicit `.raud` or audio file, such as the map's own track when Asset_Pack is unavailable. If omitted, the script picks one random `.raud` from `Asset_Pack\Assets\audio\music`.
- `-AssetPack`: override the Asset_Pack folder.
- `-Build`: rebuild `Realm.Tools.Cli` and `Realm.Client` before recording.
- `-GodotBin`, `-CliExe`, `-ClientProject`: override tool paths.
- `-KeepRaw`: keep the large raw AVI after encoding.

What the script does:

1. Runs `mapgen tutorial-prepare --playback-speed` on the map folder to create `harness/start-map`, `harness/target`, `harness/replay.json`, and `harness/tutorial.json`. The replay file is authored without rendering: heights use a coarse Height block pass at the largest slider radius (up to 20) with 0.5 m rounded averages, then a Smooth circular carve pass from size 20 down to 1 choosing the highest-residual footprint each step and joining touching strokes into click-drag chains, then a residual Raise/Lower micro fallback. Height edits use only the default ground and cliff swatches and do not assign target paint. Ground and cliff texture painting runs in a separate PaintTexture phase after terrain shaping, filtering candidate strokes to positive net target gain, sorting by the estimated action-cost heuristic, and stopping each channel at 98.5% match. The sort estimates each candidate action's actual video cost from authored schedule time divided by playback speed plus cursor glide, UX control pointer travel, camera zoom and camera pan time. Water basins are filled per connected basin with a 1 second delay between basin clicks, props are placed individually, and pathing is painted after terrain.
2. Each authored tool configuration has a composite hash covering tool, non-slider settings (shape, swatches, channel, water profile, object template), and a collapsed active/default marker per numerical slider field (brush size/strength, block step, exact height, water height, prop rotation/scale). Routing uses a global 10-second configuration debounce: the first adjustment after an idle gap longer than 10 seconds uses UX, and every following adjustment within 10 seconds of the previous configuration adjustment uses hotkey when the field has one. Slider changes therefore keep reusing hotkeys even while values change, while fields without hotkeys (ground/cliff swatches, water profile, prop template) always travel to their UX controls and the sort batches them with nearby strokes. Tool setting changes use one of two routes: an instant hotkey shortcut (rendered in the top label with its actual shortcut, including modifier shortcuts such as `Alt + MouseWheel`) or a multi-step human-speed mouse glide to the UX control followed by a simulated click. Settings without a hotkey always use the UX route. Cross-module UX tool changes glide to `OptModule` before moving to the mode's tool control. The virtual cursor always glides continuously at human speed and never teleports, including over the Creator Agreement button, between events, and while panning the camera. The yellow click pulse holds at its largest size for a 0.5-second debounce after the last click before fading. The tutorial camera keeps the current half-old framing height for large cursor sizes and zooms in to 50% of that height for small cursor sizes, updating whenever the cursor size changes. When a world-space terrain or prop event is near or beyond the screen edge, the camera pans with the equivalent of arrow-key movement before the cursor moves to that target; it compares estimated direct-pan duration against overview zoom-out/pan/zoom-in duration and chooses the faster route. Hotkey labels are throttled to at most one change per second, inserting idle time before the next hotkey, and stay visible for 5 seconds after the last hotkey.
3. Starts Godot with `--write-movie` (movie maker mode) and `--fixed-fps`, loading `res://Testing/TerrainTutorialReplay.tscn` with `--map=<start-map> --replay=<replay.json> --output=<result>`. This test-only scene opens the real editor, accepts the Realm Creator Agreement through its existing Accept button with the virtual cursor, loads the start map, draws the virtual mouse cursor and shortcut label overlay, switches tools/swatches and brush/block settings through the recorded hotkey or UX route, and applies the recorded step patches to the affected runtime terrain chunks. It does not call tutorial-specific hooks in `MapEditorHUD` or run flood-fill/terrain rules during playback. The prepared map has no spawn locations.
4. Runs `mapgen tutorial-verify` on `start-map` vs `target` and fails if the result is not PASS. The verify output must include `PASS spawn locations none`.
5. Picks a random `.raud` music file from Asset_Pack, converts it to OGG with `Realm.Tools.Cli.exe audio_convert`, loops it to the video length, mixes it at volume 0.7, and writes an H.264/AAC MP4 with `ffmpeg`.
6. Writes `terrain_tutorial_video_info.txt` and prints `TUTORIAL_VIDEO=<path>`, `MUSIC_USED=<path>`, `TUTORIAL_VERIFY=PASS`.

The `audio_convert` command shows the Realm UGC agreement prompt. The script answers `Y`; the CLI agreement states that Asset_Pack files cannot be used outside the Realm Platform unless you are the original author. Use the music only when you have the right to use it in the output video.

## Step 2: Report

Give the user:

- Final video path (`TUTORIAL_VIDEO`).
- Background music source path (`MUSIC_USED`).
- Map folder and output folder.
- Verification result (PASS) and the `tutorial_report.txt` summary (events applied, props placed, APM, playback speed, camera framing, result).

Do not claim you watched the video or listened to the music. State the recorded file path and the checks that ran.

## Notes and limits

- Recording uses Godot movie maker mode, not OS screen capture. It needs a visible Godot window (not headless) and renders every frame, so wall-clock recording time can be longer than the final video duration.
- Video length scales with map size, `-Apm`, and `-PlaybackSpeed`, and with the number of authored tool steps and UX-route glides. The default `-PlaybackSpeed 0.15` intentionally slows the video to 15% of `1` (30% of the previous `0.5` default). Use small maps for short videos. Large UGC maps (128-320 cells wide) have thousands of terrain steps and up to thousands of props; use `-Apm 400 -PlaybackSpeed 6` for the 30% speed of the earlier `20` timelapse setting. The playback report records both the planner's estimated cost breakdown and measured real playback time spent on pointer glides, camera pans and camera zoom waits.
- The raw AVI is much larger than the final MP4; the script deletes it after a successful encode unless `-KeepRaw` is set.
- If music conversion fails with "Task cancelled", the CLI did not receive `Y` or no valid `.raud` file was found. Check `-AssetPack` and `-MusicFile`.
- If Godot exits before writing the AVI, read `harness/result/tutorial_report.txt` and check `result=PASS` and `camera framed=True`.
- This skill does not upload or share the video; it only writes local files.
