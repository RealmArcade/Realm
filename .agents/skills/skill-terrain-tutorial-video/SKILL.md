---
name: skill-terrain-tutorial-video
description: Composite skill that runs skill-map-concept-to-requirements, skill-realm-map-terrain, and skill-realm-map-tutorial-harness in succession, records the terrain tutorial replay with Godot movie maker, adds a random Asset_Pack background music file, and outputs a finished MP4 video.
---

# Terrain Tutorial Video (Composite Skill)

Use this skill when the user wants one complete flow that turns a random analysis map into a terrain tutorial video: requirements document -> generated Realm map -> tutorial harness recording -> MP4 with background music.

This skill calls these three sibling skills in order. Read and follow each skill file:

1. `.agent/skills/skill-map-concept-to-requirements/SKILL.md`
2. `.agent/skills/skill-realm-map-terrain/SKILL.md`
3. `.agent/skills/skill-realm-map-tutorial-harness/SKILL.md`

## Prerequisites

- `D:\git\CodeAnalyzer\bin\Debug\net10.0-windows\CodeAnalyzer.exe` with local Ollama running (for skill 1).
- `D:\git\realm\Realm\Realm.Tools.Cli\bin\Debug\net10.0\win-x64\Realm.Tools.Cli.exe` and Godot 4.x .NET (for skills 2 and 3).
- `ffmpeg` on PATH.
- Asset_Pack with `Assets\audio\music\*.raud` (default search: `D:\Realm_Asset_Generation\Asset_Pack`, then the Steam workshop path; override with `-AssetPack` or `REALM_ASSET_PACK`).
- If `Realm.Client` or the CLI is stale, build once:

  ```bash
  cd D:/git/realm/Realm
  dotnet build "Realm.Tools.Cli/Realm.Tools.Cli.csproj" -c Debug -v minimal
  dotnet build "Realm.Client/Realm.Client.csproj" -c Debug -v minimal
  ```

## Step 1: Call skill-map-concept-to-requirements

Follow `skill-map-concept-to-requirements/SKILL.md`:

1. Run `CodeAnalyzer.exe extract_data --random 1 --input "D:/TriggerAnalysis"`.
2. Take `EXTRACTED_MAP_JSON` from the output and run `CodeAnalyzer.exe reverse_to_prompt "<EXTRACTED_MAP_JSON>"`.
3. Take `REQUIREMENTS_DOC` from the output and read the document. Check that it contains no proprietary names, links, or map titles.

Keep the requirements document path; it is the input for Step 2.

## Step 2: Call skill-realm-map-terrain

Follow `skill-realm-map-terrain/SKILL.md`:

1. Read the requirements document.
2. Choose a layout, style, player count, map name, seed, and size.
   - For a tutorial video, use a small map so the recording is short: `--width 32 --depth 32` (or `64x64`). The default `128x128` creates tens of thousands of edits and a very long video.
   - Record your choices in the final report.
3. Generate the map:

   ```bash
   CLI="/d/git/realm/Realm/Realm.Tools.Cli/bin/Debug/net10.0/win-x64/Realm.Tools.Cli.exe"
   "$CLI" mapgen generate \
     --style <style> --layout <layout> --seed <seed> --players 2 \
     --width 32 --depth 32 --name "<map name>" \
     -o "D:/temp/terrain_tutorial_video/<map name>/map"
   ```

4. Read the printed `GENERATED_MAP_FOLDER`, view `generated_minimap.png`, and run `"$CLI" mapgen inspect "<GENERATED_MAP_FOLDER>"`. If the layout has problems, change the seed/layout/style and regenerate.

## Step 3: Call skill-realm-map-tutorial-harness and record the video

Run the composite recorder script. It performs the skill-3 prepare, Godot movie recording, verification, random music selection and conversion, and final MP4 mux in one step:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "D:/git/Secret/TutorialGenerator/.agent/skills/skill-terrain-tutorial-video/scripts/make_terrain_tutorial_video.ps1" `
  -MapFolder "<GENERATED_MAP_FOLDER>" `
  -OutputFolder "D:/temp/terrain_tutorial_video/<map name>" `
  -Apm 240
```

Parameters:

- `-MapFolder` (required): generated map folder from Step 2.
- `-OutputFolder` (required): folder for the harness, music, report, and final video. Existing `harness` and raw AVI inside it are replaced.
- `-Apm` (default `240`): tutorial action rate passed to `tutorial-prepare` (30-400).
- `-PlaybackSpeed` (default `1`): use `1` for a human-paced tutorial video. Use values above `1` only for short tests; the video then plays faster than human pace.
- `-Fps` (default `60`): movie maker frame rate. Keep `60` to match the replay engine's pacing; lower values make cursor motion take longer in the video. The recording is always 1920x1080 (the project viewport size).
- `-MusicFile`: optional explicit Asset_Pack `.raud` or audio file. If omitted, the script picks one random `.raud` from `Asset_Pack\Assets\audio\music`.
- `-AssetPack`: override the Asset_Pack folder.
- `-Build`: rebuild `Realm.Client` before recording.
- `-GodotBin`, `-CliExe`, `-ClientProject`: override tool paths.
- `-KeepRaw`: keep the large raw AVI after encoding.

What the script does:

1. Runs `mapgen tutorial-prepare` on the map folder to create `harness/start-map` and `harness/target`.
2. Starts Godot with `--write-movie` (movie maker mode) and `--fixed-fps`, with the existing `--role=terraintutorial` harness arguments. This records the real editor window directly at 1920x1080. The camera is framed 1.5x closer than a full-map fit and auto-pans when the virtual cursor nears the terrain edge; the top-center label shows only shortcut key + tool for 5 seconds after each tool change and then fades; the cursor moves at 1.5x the previous slow speed; the cursor always moves to the nearest next change inside its group; controls without shortcut keys get a visible cursor glide to the UI control and back; block-mode passes use the optimal square cursor size (circular only for near-exact round fits that need no more clicks), move heights and paint ground/cliff textures together, and automatically use mirror symmetry when the target map is symmetric; then height and paint are fine-tuned with the largest square cursor that divides the map (up to 20 cells); props are placed before water; water is filled with one click per connected basin at the end. The prepared map has no spawn locations.
3. Runs `mapgen tutorial-verify` on `start-map` vs `target` and fails if the result is not PASS. The verify output must include `PASS spawn locations none`.
4. Picks a random `.raud` music file from Asset_Pack, converts it to OGG with `Realm.Tools.Cli.exe audio_convert`, loops it to the video length, mixes it at volume 0.7, and writes an H.264/AAC MP4 with `ffmpeg`.
5. Writes `terrain_tutorial_video_info.txt` and prints `TUTORIAL_VIDEO=<path>`, `MUSIC_USED=<path>`, `TUTORIAL_VERIFY=PASS`.

The `audio_convert` command shows the Realm UGC agreement prompt. The script answers `Y`; the CLI agreement states that Asset_Pack files cannot be used outside the Realm Platform unless you are the original author. Use the music only when you have the right to use it in the output video.

## Step 4: Report

Give the user:

- Final video path (`TUTORIAL_VIDEO`).
- Background music source path (`MUSIC_USED`).
- Generated map folder, layout, style, seed, map size, player count.
- Requirements document path.
- Verification result (PASS) and the `tutorial_report.txt` summary (actions, groups, vertex edits, final match rates).

Do not claim you watched the video or listened to the music. State the recorded file path and the checks that ran.

## Notes and limits

- Recording uses Godot movie maker mode, not OS screen capture. It needs a visible Godot window (not headless) and renders every frame, so wall-clock recording time can be longer than the final video duration.
- Video length scales with map size, `-Apm`, and `-PlaybackSpeed`. Use small maps for short videos. Large UGC maps (128-320 cells wide) have thousands of cell blocks and up to thousands of props; record them with `-Apm 400 -PlaybackSpeed 20` for fast tutorial-timelapse videos. Several recordings can run in parallel if RAM and CPU allow.
- The raw AVI is much larger than the final MP4; the script deletes it after a successful encode unless `-KeepRaw` is set.
- If music conversion fails with "Task cancelled", the CLI did not receive `Y` or no valid `.raud` file was found. Check `-AssetPack` and `-MusicFile`.
- If Godot exits before writing the AVI, read `harness/result/tutorial_report.txt` and check `camera framed=True`.
- This skill does not upload or share the video; it only writes local files.
