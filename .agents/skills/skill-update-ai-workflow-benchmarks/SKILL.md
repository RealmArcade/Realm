---
name: skill-update-ai-workflow-benchmarks
description: Measures real wall time and peak VRAM for every unique local AI asset workflow step through the AiAssetWorkflowDialog pipeline, converts the timings to estimated AI TFLOPs using the local GPU benchmark, calibrates the hard-coded TFLOPs and VRAM values in AssetWorkflowEstimates and the model classes, and calibrates the low-VRAM penalty formula with a 50 percent VRAM reservation stress test. CPU-only steps use their instrumented wall time converted by the same GPU benchmark and get no VRAM penalty.
---

# Update AI Workflow Benchmarks

Use this skill to replace guessed step TFLOPs/VRAM values with measured values and to calibrate the VRAM shortage penalty.

## Relevant code

- `Realm.Shared/Generation/Workflows/AssetWorkflowEstimates.cs`: hard-coded step TFLOPs, VRAM selection, resolution scaling, `GetPenaltyMultiplier`.
- `Realm.Shared/Generation/Workflows/AssetWorkflowDefinitions.cs`: workflow resolutions and step lists.
- `Realm.Shared/Generation/Workflows/AssetWorkflowService.cs`: exact parameters passed to each model.
- Model classes with `RecommendedVramMegabytes`: `GemmaModel.cs`, `StableDiffusionModel.cs`, `Ben3Model.cs`, `Trellis2MeshModel.cs`, `SuperMatModel.cs`, `GameAssetTexModel.cs`, `AudioCppModels.cs`, `ChimeraAnimationModel.cs`, `Realm.Shared/Animation/SkinTokensSetup.cs`.
- `Realm.Shared/Animation/GlbAutoRigger.cs`: exact SkinTokens process arguments, environment and `transfer_target` used by the rigging step.
- `Realm.Shared/Generation/Scripts/comfyui_generate.py`: ComfyUI graphs and task arguments.
- `Realm.Shared/Generation/ComfyUiRuntime.cs`: how the ComfyUI server is started.
- `Realm.Shared/Generation/GpuFlopsBenchmarkService.cs` and `Realm.Shared/Generation/Scripts/fp4_flops_benchmark.py`: GPU benchmark and cache format.
- `Realm.Shared/Generation/WorkflowTiming.cs` and workflow item `timings.log`: existing step timing output.

Read these files before testing. The parameters in this skill are the current baseline; confirm them in code if the workflows changed.

## Inputs and paths

- Repository root: `D:\git\Realm\Realm`.
- Enabled Python: `%APPDATA%\Realm.Tools.Cli\GenerationEnvs\ultratex\venv\Scripts\python.exe`.
- ComfyUI directory: `%APPDATA%\Realm.Tools.Cli\GenerationEnvs\ultratex\comfyui`.
- ComfyUI runtime directory: `%APPDATA%\Realm.Tools.Cli\GenerationEnvs\ultratex\comfyui_runtime`.
- ComfyUI extra model paths file: `%APPDATA%\Realm.Tools.Cli\GenerationEnvs\ultratex\comfyui_runtime\extra_model_paths.yaml` (created on first C# run; if missing, run any CLI generation command once to create it).
- Model root: `%APPDATA%\Realm.Tools.Cli\Models` (see `ModelStore.Root`).
- GPU benchmark cache: `%APPDATA%\Godot\app_userdata\Realm\generation\gpu_benchmark.json`.
- Put all temporary test scripts, fixtures and results in the system temp folder (for example `%TEMP%\realm_benchmarks`), never in the repository. Delete them at the end.

## Step 0: Read the GPU benchmark

Get the local benchmark TFLOPS and total GPU VRAM:

```bash
"$APPDATA/Realm.Tools.Cli/GenerationEnvs/ultratex/venv/Scripts/python.exe" "$APPDATA/Realm.Tools.Cli/benchmark/fp4_flops_benchmark.py"
```

If the extracted script is missing, run `Realm.Shared/Generation/Scripts/fp4_flops_benchmark.py` directly, or start the client so `GpuFlopsBenchmarkService` extracts it. Record `tflops` as `B` (TFLOPS) and `vram_mb` as total GPU VRAM. Use the same value for every step conversion. Do not use a different benchmark run per step.

Require the benchmark result to use native FP4: `ok` must be true and `dtype` must be `float4_e2m1fn_x2`. If the result has `ok` false, another dtype such as `float8_e4m3fn` or `float16`, or an error, the local machine does not support native FP4 optimizations. Refuse to run the benchmark update procedure in that case. Stop, do not measure any workflow step, and tell the user that this machine does not support native FP4 operations, so the calibration test cannot run here.

## Step 1: List unique steps and deduplicate

Load the step list from `AssetWorkflowEstimates` builders and `AssetWorkflowService`. A step is unique when the model/task or a major parameter (resolution, steps, duration, image vs text, input size) differs. Do not run shared steps twice unless parameters differ.

Current unique step set:

| Measure id | Estimate constant / step | Backend task or script | Major parameters |
| --- | --- | --- | --- |
| `gemma_text` | `PromptEnhanceTeraflops`, `PromptTranslateTeraflops` | `gemma` | text prompt; prompt enhance, prompt translate and voice-line prompt share this step |
| `flux_t2i_256` | `ImageGenerationTeraflops` at 256x256 | `flux2` | 256x256, 4 steps, cfg 1.0 |
| `flux_t2i_512` | `ImageGenerationTeraflops` at 512x512 | `flux2` | 512x512 (tilesheets, icons raw, ribbons, VFX variants) |
| `flux_t2i_1024` | `ImageGenerationTeraflops` at 1024x1024 | `flux2` | 1024x1024 (reference 3D raw image) |
| `flux_t2i_2048x1024` | `ImageGenerationTeraflops` at 2048x1024 | `flux2` | skyboxes |
| `flux_t2i_2048` | `ImageGenerationTeraflops` at 2048x2048 | `flux2` | spell spritesheets |
| `flux_edit` | `RemoveTextTeraflops`, `ReposeTeraflops` | `flux2_edit` | 1 MP latent edit; remove text and re-pose share this step |
| `flux_photoreal` | `PhotorealReferenceTeraflops` | `flux2_photoreal` | 512x512, 8 steps, denoise 0.65 |
| `seamless_inpaint` | `SeamlessTeraflops`, `SeamlessVramMegabytes` | `flux2_inpaint` | 512x512 masked PNG from `SeamlessTextureProcessor.CreateMaskedSeamlessInput`, 4 steps, cfg 1.0, denoise 0.8 |
| `ben3` | `RemoveBackgroundTeraflops` | `ben3` | resolution 1024; same image step for all image workflows and 3D source input |
| `supermat` | `PbrEstimationTeraflops` | `supermat_infer.py` via `PythonModelEnvironment` (not ComfyUI) | size 512 |
| `trellis2_mesh` | `MeshGenerationTeraflops` | `trellis2` | target resolution 1024, structure steps 12, guidance 7.5, shape steps 4 |
| `mesh_postprocess` | `MeshPostprocessTeraflops` | `mesh_postprocess` | target face count from `ReferenceAssetRules.GetTargetFaceCount(kind)`; rerun only if face counts differ materially |
| `gameasset_tex` | `PaintTextureTeraflops` | `gameasset_tex` | steps 4, resolution 1024, texture size 1024, PBR resolution 512, albedo and MR passes |
| `stable_audio_sfx` | `SoundEffectTeraflops` | `stable_audio` | kind sfx, duration 3 s, steps 8, cfg 1.0 |
| `stable_audio_music` | `MusicTeraflops` | `stable_audio` | kind music, duration 60 s, steps 8, cfg 1.0 |
| `qwen3_tts` | `VoiceTeraflops` | `qwen3_tts` | kind voicedesign, English, 1.7B bf16 |
| `rigging_humanoid` | `RiggingTeraflops`, `SkinTokensSetup.RecommendedVramMegabytes` | `SkinTokens/server.py` run by `GlbAutoRigger.RunRiggingProcess` (not ComfyUI) | humanoid character GLB, `creature_mode:false`, seed 0, num_beams 10, top_k 5, top_p 0.95, temperature 1.0, repetition_penalty 2.0, transfer_target set to the input GLB |
| `rigging_creature` | `CreatureRiggingTeraflops`, `SkinTokensSetup.RecommendedVramMegabytes` | `SkinTokens/server.py` run by `GlbAutoRigger.RunRiggingProcess` (not ComfyUI) | unrigged creature GLB, `creature_mode:true`, seed 0, num_beams 10, top_k 5, top_p 0.95, temperature 1.0, repetition_penalty 2.0, transfer_target set to the input GLB |
| `animation` | `AnimationGenerationTeraflops`, `ChimeraAnimationModel.RecommendedVramMegabytes` | `chimera_animate` | rigged creature GLB, Wan 2.2 TI2V-5B NVFP4, 121 frames, 4 steps, cfg 1.0, fixed prompt and seed 42; omit `--auto-rig` when the fixture has a skeleton |
| `finalize_3d` | `Finalize3DTeraflops` | `AssetFinalizeService` finalize (`ModelConverter` to `.rmesh`, reference image encode) | prop/building without auto-rig, and the finalize step after rigging; CPU only |
| `finalize_pbr_texture` | `FinalizePbrTextureTeraflops` | `AssetFinalizeService` generic finalize (`TextureConverter.ConvertTextureFile` two-layer PBR) | decals 256x256 with columns 1 rows 1 and tilesheets 512x512 terrain; CPU only; verify with timing logs or CLI fallback |
| `finalize_animation` | `FinalizeAnimationTeraflops` | `AssetFinalizeService` animation finalize (`MixamoAnimationImporter.ExtractAnimationsFromGlb`, `RealmAnimationSerializer.SaveToFile`, BLAKE3 hash) | generated animation GLB with a clip; CPU only; verify with timing logs or Godot headless measurement |
| `finalize_generic` | `FinalizeGenericTeraflops` | local finalize for audio and unmeasured single-layer/skybox image workflows | local CPU only; verify with timing logs or CLI fallback |

Local I/O steps with 0 TFLOPs (PBR albedo downscale, prompt file copies) stay at 0. Each image resolution is its own step because the estimates scale by resolution; keep the resolution curve consistent with the measurements.

Steps that run only on the CPU (for example `finalize_3d`, `finalize_pbr_texture`, `finalize_animation` and `finalize_generic`) do not get a separate CPU benchmark. Measure their wall time with the workflow's instrumented timings (`WorkflowTiming` lines in the workflow item `timings.log`, or the matching CLI command) and convert it with the same local GPU benchmark value `B`: `Teraflops = wall_seconds * B`. They use 0 GPU VRAM and are excluded from the insufficient-VRAM speed penalty. This is only an estimate: it assumes a machine with a high-end GPU also has a high-end CPU and the other way around, so the value is a reasonable estimate for most users even when it is not exact.

## Step 2: Prepare fixtures

Create fixtures once in `%TEMP%\realm_benchmarks\fixtures` and reuse outputs between steps:

1. A 1024x1024 reference image for `flux_edit`, `flux_photoreal`, `ben3` and `supermat`. Generate it with `flux_t2i_1024` or use an existing generated PNG.
2. A 512x512 input image for `flux_edit` size checks if needed; the edit graph rescales to 1 MP internally.
3. A raw GLB mesh for `mesh_postprocess` and a postprocessed GLB mesh for `gameasset_tex`. Generate them with `trellis2_mesh` and `mesh_postprocess` tests.
4. A PBR reference PNG from `supermat` for `gameasset_tex` with `--pbr-reference-image`.
5. A textured character GLB for `finalize_3d` (the `gameasset_tex` output) and a humanoid character GLB for `rigging_humanoid` (for example a character `.rmesh` extracted to `.glb` with `mesh_convert`).
6. A 512x512 source PNG converted to a masked seamless input with `SeamlessTextureProcessor.CreateMaskedSeamlessInput` for `seamless_inpaint`.
7. An unrigged creature GLB for `rigging_creature` and a rigged creature GLB for `animation` (for example a creature `.rmesh` extracted to `.glb` with `mesh_convert`; strip `skins` and each node `skin` reference for the unrigged fixture).
8. A 256x256 RGBA PNG for the decal `finalize_pbr_texture` and a 512x512 RGB PNG for the tilesheet `finalize_pbr_texture`; the generated animation GLB from the `animation` run is the `finalize_animation` fixture.

Use fixed seeds (for example `--seed 42`) and the same prompts across baseline and stress runs.

## Step 3: Measure baseline wall time and peak VRAM per unique step

Write a temporary Python measurement script in `%TEMP%\realm_benchmarks` that does the following for each step:

1. Kill any running ComfyUI process from this environment. Start one fresh ComfyUI server with the same launch as `ComfyUiRuntime.EnsureServer`:
   - Working directory: ComfyUI directory above.
   - Command: `venv python main.py --listen 127.0.0.1 --port <free port> --input-directory <runtime>/input --output-directory <runtime>/output --temp-directory <runtime>/temp --user-directory <runtime>/user --extra-model-paths-config <runtime>/extra_model_paths.yaml --disable-auto-launch --dont-print-server`.
   - Environment variable `USE_HUB_KERNELS=NO`.
2. Wait for `GET http://127.0.0.1:<port>/api/system_stats` to return 200. Wait a few more seconds so initialization is idle. Do not run any model warmup request. ComfyUI loads models lazily per graph, so a fresh server with no prior request has no pre-warmed model.
3. Before starting the step, check that the GPU is approximately idle. Query `nvidia-smi --query-gpu=memory.used,memory.total --format=csv,noheader,nounits --id=<gpu index>` and `nvidia-smi --query-compute-apps=pid,process_name,used_memory --format=csv,noheader --id=<gpu index>`. The GPU is usable only when used memory is close to zero and no other process holds a large amount of VRAM. ComfyUI itself is allowed after it becomes ready. If another process uses significant VRAM or the GPU is busy, abort the whole test immediately and tell the user that another process is using the GPU, so they should close it and try again later when the machine is idle. Do not run the step on a busy GPU and do not continue to later steps.
4. Measure baseline GPU memory with `nvidia-smi --query-gpu=memory.used --format=csv,noheader,nounits --id=<gpu index>` after ComfyUI is ready.
5. Start a background sampler polling the same command every 50 to 100 ms. Record maximum used memory.
6. Start the timer and run exactly one step through `comfyui_generate.py` with the matching task and arguments from `AssetWorkflowService` (or the CLI command when it does not start its own server). Run the task from `Realm.Shared/Generation/Scripts/comfyui_generate.py` with the ultratex Python. Stop the timer when the process exits with success.
7. Stop the sampler. Peak VRAM for the step = `max_used_mb - baseline_used_mb`. Round up. Repeat once and use the median or the second run if the first run is clearly an outlier from model download or disk cache.
8. Stop the fresh ComfyUI server and kill its process tree before the next step.

For `supermat`, stop ComfyUI and run `supermat_infer.py` directly with the arguments built in `SuperMatModel.EstimatePbrMaterials` (needs `--supermat-root`, `--base-model`, `--checkpoint`, input and output paths). Measure the same way. For `seamless_inpaint`, pass the 512x512 masked PNG to `flux2_inpaint` with `--steps 4 --cfg 1.0 --denoise 0.8 --seed 42` and a fixed representative tilesheet prompt. For `rigging_humanoid` and `rigging_creature`, run the SkinTokens server directly (not ComfyUI): `SkinTokens/venv/Scripts/python.exe -u SkinTokens/repo/server.py --input <mesh.glb> --output <rigged.glb> --kwargs "<json>"` with working directory `SkinTokens/repo`, `PYTHONPATH=<SkinTokens/shim>;<SkinTokens/repo>` and `PYTHONUNBUFFERED=1`. Pass valid JSON kwargs with `seed:0`, `num_beams:10`, `top_k:5`, `top_p:0.95`, `temperature:1.0`, `repetition_penalty:2.0`, `use_skeleton:false`, `postprocess:false`, `transfer_target` set to the input GLB, and `creature_mode:false` for humanoid or `creature_mode:true` for creature; measure wall time and peak VRAM the same way as the other steps, including the 50 percent VRAM stress run, because SkinTokens is GPU-backed. The rigging wall time varies with the sampled skeleton length. For `animation`, run `comfyui_generate.py --task chimera_animate --mesh <rigged_creature.glb> --prompt <fixed_prompt> --output <out.glb> --clip-name <name> --seed 42` and require the motion check to pass. For `finalize_3d`, read the instrumented `WorkflowTiming` output from the workflow item `timings.log` of a real reference-3D finalize run: sum the always-run finalize lines (`finalize.prepare_copy`, `finalize.encode_reference_webp`, `finalize.convert_to_rmesh`, `finalize.write_and_manifest`); the rigging-only extras (`finalize.base_mesh_prepare`, `finalize.optimize_rigged_base` inside `finalize.auto_rig`, `finalize.player_color_mask`) are not part of the base finalize value. If no real finalize log is available, fall back to the matching CLI (`mesh_convert -i <glb> -o <out> -t <AssetType> --source_image <png> --eula-accept`) on the fixture and measure its wall time the same way. For `finalize_pbr_texture`, read the instrumented `WorkflowTiming` `item.step` line with `stage=finalize_asset` from the `timings.log` of a real decal and tilesheet finalize run, or fall back to the matching CLI (`texture_convert -i <png> -o <rtex> -t Decal --columns 1 --rows 1 --eula-accept` on the 256x256 decal fixture and `texture_convert -i <png> -o <rtex> -t Terrain --eula-accept` on the 512x512 tilesheet fixture); this covers the two-layer PBR path. For `finalize_animation`, read the matching finalize timing log or measure the animation conversion path (`MixamoAnimationImporter.ExtractAnimationsFromGlb`, `RealmAnimationSerializer.SaveToFile`, BLAKE3 hash) on the generated animation GLB with a Godot headless harness; repeat fresh runs, use the median, convert with `B`, and record 0 GPU VRAM. For `finalize_generic` (audio and unmeasured single-layer/skybox image workflows), read the instrumented `WorkflowTiming` `item.step` line with `stage=finalize_asset` from the `timings.log` of the matching finalized workflow, or fall back to the matching CLI import command; convert with the same `B`. All these finalize steps are local CPU work: record 0 GPU VRAM and convert wall time with `B`.

Important: restart ComfyUI before every step, including steps that use the same model as the previous step, so no model is resident when timing starts.

Convert each result to AI TFLOPs:

```
Teraflops = wall_seconds * B
```

where `B` is the local benchmark TFLOPS from Step 0. This reverses the estimate formula (`seconds = Teraflops / B * penalty`) at penalty 1. For image generation at different resolutions, record a `(width, height, wall_seconds, peak_vram_mb, teraflops)` row per resolution and update the resolution scaling in `AssetWorkflowEstimates.cs` so the 256x256, 512x512, 1024x1024, 2048x1024 and 2048x2048 values match the measured curve. Keep the 1024x1024 constants as the reference if the helper functions still scale from base 1024.

## Step 4: Update hard-coded step values

Update `AssetWorkflowEstimates.cs`:

- Set each step TFLOPs constant to the measured value from Step 3. Split constants when one constant covered steps with different measured values (for example resolution-specific image scaling, or remove text vs re-pose if their measurements differ materially).
- Update the VRAM megabytes used per step and per model so they match measured peak VRAM. Update `RecommendedVramMegabytes` in the model class when that step uses the model constant (including `SkinTokensSetup.RecommendedVramMegabytes` for the rigging step); update `AssetWorkflowEstimates` step VRAM when the step needs explicit values (for example the edit step or photoreal pre-pass).
- Keep the rigging (SkinTokens) step separate from the finalize step: `BuildReference3DSteps` adds a rigging step when `rigKind` is set (`Humanoid` or `Creature`) and a finalize step for every reference-3D workflow.
- For CPU-only steps, keep the instrumented wall time converted with `B` and set the step VRAM to 0 so `GetPenaltyMultiplier` returns 1 and no VRAM shortage penalty is applied.
- Update resolution scaling factors from the measured resolution rows.
- Keep constants only for steps that genuinely share a value; do not leave guessed values beside measured ones.

## Step 5: 50 percent VRAM shortage stress test

Run this once per unique GPU-backed step from Step 3. Skip CPU-only steps, because they use 0 GPU VRAM and get no VRAM shortage penalty. Do not update step TFLOPs from these results.

1. Restart ComfyUI fresh as in Step 3 and wait until idle. Before each stress run, repeat the Step 3 GPU idle check. If another process is using large amounts of VRAM, abort the whole test and tell the user to close it and try again when the machine is idle.
2. Let `P` be the step peak requirement from Step 3 (MB) and `F` be current free GPU memory after ComfyUI is ready (MB). Start a temporary reservation process that allocates GPU memory with PyTorch (`torch.cuda` tensor allocation) and sleeps. Allocate `R = F - 0.5 * P` MB so the step runs with only 50 percent of its required peak VRAM available, forcing ComfyUI to overflow into system RAM. If `R <= 0`, the step cannot be tested at this level on this GPU; record it as skipped.
3. Hold the reservation, run the same step with the same fixture and seed, and measure wall time `T_stress`. Release the reservation process immediately after the step ends.
4. Compute the apparent FLOPs `T_stress * B` for the record, and the penalty multiplier `P_step = T_stress / T_baseline`. If the step fails or crashes under the shortage, record that and exclude it from the average (or treat it as the maximum penalty per the observed behavior).
5. Average the multipliers across the tested unique steps to get `P_avg`.

Update `AssetWorkflowEstimates.GetPenaltyMultiplier`:

- Current formula: `exp(PenaltyCurveScale * deficit^PenaltyCurveExponent)`, using the fitted constants in `AssetWorkflowEstimates.cs`.
- Fit a smooth monotonic formula that keeps penalty 1 at 0 deficit, equals `P_avg` at 0.5 deficit, and keeps the 16x anchor at 0.75 deficit when `P_avg < 16`:

```
p = ln(ln(16) / ln(P_avg)) / ln(1.5)
k = ln(16) / 0.75^p
penalty = exp(k * deficit^p)
```

- Replace the constants in `AssetWorkflowEstimates.cs` accordingly and keep the deficit definition unchanged: `deficit = (stepVram - gpuVram) / stepVram`. If `P_avg` is not above 1, keep the existing formula and report the finding. If `P_avg >= 16`, anchor at `P_avg` at 0.5 and fit a steeper curve.

## Step 6: Build and report

- Build: `dotnet build Realm.Client/Realm.Client.csproj -v q -nologo`. Must pass with 0 errors.
- Delete all temporary scripts, fixtures and result files from `%TEMP%`.
- Report per-step table: step id, resolution/params, baseline wall seconds, peak VRAM MB, resulting TFLOPs, stress wall seconds, stress penalty multiplier, and skipped steps. Show CPU-only steps with 0 MB VRAM and no stress run, and say whether their wall time came from instrumented timings or a CLI run. Report `P_avg`, the old and new penalty values at 50 percent, and the files changed. State that UI estimates and editor behavior were not visually verified unless you opened them.
- Do not commit unless asked. Follow the project rules: no comments, no `sealed`, no `internal`, keep literal `TranslationServer.Translate` call sites if any UI text changes.
