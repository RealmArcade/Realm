---
name: skill-generate-asset
description: Runs the local AI asset generators (procedural noise textures, reference images, 3D meshes, and each 2D/audio asset workflow) through the Map Editor IPC HTTP bridge using the IEditorAPI generation methods.
---

# Skill: Generate Asset (skill-generate-asset)

## Purpose
Runs local asset generation for the open map workspace without using the editor dialogs. The local generator exposes these `IEditorAPI` methods:

- `GenerateNoiseTexture` generates and saves a procedural noise texture into `Assets/noise` and registers it in `manifest.json` and `metadata.json`.
- `GenerateAiAssetImages` builds prompts from the subject and style options, enhances them with local Gemma, and queues local FLUX.2 reference image generation with BEN3 background removal and Gemma auto-tagging.
- `GenerateAiAssetMesh` queues the local 3D pipeline (Qwen-Image relight, Hunyuan3D mesh, UltraTex texturing) for a reference image version.
- `FinalizeAiAssetMesh` turns a textured `.glb` session intermediate into a `.rmesh` asset, auto-rigging Characters before player-color masking, masking player color for Characters and Buildings, and registering the result with metadata, tags and a manifest entry in the open map workspace.
- `GenerateAiAsset` queues any non-3D asset workflow by workflow kind in a workflow session.
- Per-workflow launch methods call the same workflow pipeline with the workflow kind and variant already filled in:
  - `GenerateAiAssetDecals(subject, sessionId)`
  - `GenerateAiAssetTilesheets(subject, sessionId)`
  - `GenerateAiAssetIcons(subject, sessionId)`
  - `GenerateAiAssetSoundEffects(subject, sessionId)`
  - `GenerateAiAssetMusic(subject, sessionId)`
  - `GenerateAiAssetVoiceLines(subject, sessionId)`
  - `GenerateAiAssetSpellSpritesheets(subject, sessionId)`
  - `GenerateAiAssetSkyboxes(subject, sessionId)`
  - `GenerateAiAssetRibbons(subject, sessionId)`
  - `GenerateAiAssetVfx(subject, variant, sessionId)` with `variant` defaulting to `Radial`
  - `GenerateAiAssetVfxRadial(subject, sessionId)` and `GenerateAiAssetVfxVertical(subject, sessionId)` for a fixed VFX orientation
- `FinalizeAiAsset` converts a generated workflow output into its canonical `.rtex` or `.raud` asset, imports it into the open map workspace, registers it in `manifest.json` and `metadata.json`, and returns a pollable status.
- `GetAiAssetGenerationStatus` reports session jobs and generated output paths so image, mesh, workflow and finalization work can be polled until finished.

Every per-workflow launch method accepts the same `subject` and `sessionId` arguments and returns the same `AiAssetGenerationLaunchResult` as `GenerateAiAsset`. The workflow kind is implied by the method name, so pass the matching `workflowKind` to `GetAiAssetGenerationStatus` when polling with an empty `sessionId`. Sessions are scoped per workflow kind, so a VFX session id is valid for `vfx` only and a decal session id is valid for `decals` only.

Full method signatures are documented in `lib/Realm.EditorAPI.xml`.

## HTTP IPC Endpoint
- Primary URL: `http://127.0.0.1:8092/api/`
- Fallback URL: `http://127.0.0.1:8093/api/` (used if port 8092 is occupied)

All calls use `action: "invokeEditorApi"`, `method`, `requestId`, and an `args` object. Method and argument names are matched case-insensitively.

## 1. Generate a Noise Texture
This method is synchronous: it returns after the `.rtex` file and manifest/metadata entries are written.

```json
{
  "action": "invokeEditorApi",
  "method": "GenerateNoiseTexture",
  "requestId": "req-noise-1",
  "args": {
    "assetName": "magic_swirl_noise",
    "resolution": 512,
    "noiseType": "Perlin",
    "seed": 1337,
    "frequency": 0.015,
    "fractalType": "Fbm",
    "octaves": 5,
    "lacunarity": 2.0,
    "gain": 0.5,
    "weightedStrength": 0.0,
    "invert": false,
    "normalize": true,
    "flowMap": false,
    "colorRamp": false,
    "colorA": "#000000",
    "colorB": "#FFFFFF"
  }
}
```

- `assetName` may be omitted or empty to auto-select the next unique `procedural_noise_N` name.
- `resolution` must be `128`, `256`, `512`, or `1024`.
- `noiseType`: `Perlin`, `Simplex`, `SimplexSmooth`, `Cellular`, `ValueCubic`, or `Value`.
- `fractalType`: `Fbm`, `Ridged`, `PingPong`, or `None`.
- All parameters except `assetName` have defaults; a minimal call only needs `assetName` (or an empty `args` object).
- Output file: `<map folder>/Assets/noise/<assetName>.rtex`.

## 2. Generate Reference Images
Queue prompt building, Gemma prompt enhancement, and local image generation in one call. The call returns immediately with the session id, enhancement job id, and the built prompts.

```json
{
  "action": "invokeEditorApi",
  "method": "GenerateAiAssetImages",
  "requestId": "req-images-1",
  "args": {
    "subject": "round wooden shield with iron rim",
    "assetKind": "Prop",
    "styleValues": ["Sci-Fi", "Medieval_Fantasy", "Anime", "Gothic"],
    "sessionId": "",
    "genderValues": [],
    "teamColorMask": true
  }
}
```

- `assetKind`: `Prop`, `Character`, `Building`, `Weapon` or `Projectile`. It selects the category prompt prefix and mesh face target (Characters 60,000; Buildings 40,000; Props 10,000; Weapons 1,200; Projectiles 600).
- `styleValues`: any of `Sci-Fi`, `Medieval_Fantasy`, `Anime`, `Gothic`. Omit `styleValues` to use the editor's saved per-user style selections; pass `[]` to select no styles.
- `genderValues`: for Characters, any of `Male`, `Female`; omit or pass `[]` to pick one gender at random. Ignored for non-Character asset kinds.
- `teamColorMask`: defaults to `true`, adding the explicit neon magenta (`#FF00FF`) team-color accent instruction for Characters and Buildings.
- `sessionId`: empty reuses the latest workflow session (or starts one); pass an id returned by an earlier call to add to that session.
- Multiple selected values expand into one prompt per combination and one image per prompt.
- Gemma enhancement runs a category-specific contradiction-removal pass after each prompt is enhanced.
- If Gemma enhancement fails, the unenhanced built prompts are still queued for image generation.
- Reference images are 1024x1024.

Example response:

```json
{
  "action": "invokeEditorApiResult",
  "method": "GenerateAiAssetImages",
  "requestId": "req-images-1",
  "success": true,
  "result": {
    "Success": true,
    "Error": "",
    "SessionId": "20260101_120000_abcdef12",
    "JobId": "a1b2c3d4e5f6",
    "Prompts": ["Create a single fantasy RTS game prop ..."]
  }
}
```

The `result.Success` field reports whether the workflow job was queued; `result.SessionId` is required for polling. Image generation is asynchronous and can take several minutes per image.

## 3. Generate a 3D Mesh
Queue the relight, mesh, and texture pipeline for a reference image in a session.

```json
{
  "action": "invokeEditorApi",
  "method": "GenerateAiAssetMesh",
  "requestId": "req-mesh-1",
  "args": {
    "sessionId": "20260101_120000_abcdef12",
    "referenceVersionId": ""
  }
}
```

- `sessionId`: empty uses the latest workflow session.
- `referenceVersionId`: empty selects the latest existing reference image in the session.
- `result` is an `EditorOperationResult` with `Success` and `Error`.
- The pipeline stops at `TexturedModels` in the session. Run `FinalizeAiAssetMesh` to import a game-ready `.rmesh` into the map.

## 4. Generate a 2D or Audio Asset Workflow
Queue any non-3D asset workflow through the shared workflow session system. Each call creates a version in the session and runs Gemma prompt enhancement before image or audio generation.

Use the per-workflow method for the asset type:

| Workflow | Method | Output | Finalized asset |
| --- | --- | --- | --- |
| Decals | `GenerateAiAssetDecals` | 256x256 PNG, background removed | `Decal` under `Assets/decals` |
| Tilesheets | `GenerateAiAssetTilesheets` | 512x512 PNG | `Terrain` under `Assets/textures` |
| Icons | `GenerateAiAssetIcons` | 512x512 PNG, background removed | `Icon` under `Assets/icons` |
| Sound Effects | `GenerateAiAssetSoundEffects` | WAV, up to 3 seconds | `SoundEffect` under `Assets/audio/sfx` |
| Music | `GenerateAiAssetMusic` | WAV, up to 60 seconds | `Music` under `Assets/audio/music` |
| Voice Lines | `GenerateAiAssetVoiceLines` | One WAV per generated line | `SoundEffect` under `Assets/audio/sfx` |
| Spell Spritesheets | `GenerateAiAssetSpellSpritesheets` | 2048x2048 PNG, 4x4 frames | `Spritesheet` under `Assets/vfx_spritesheets` |
| Skyboxes | `GenerateAiAssetSkyboxes` | 2048x1024 PNG panorama | `Skybox` under `Assets/skyboxes` |
| Ribbons | `GenerateAiAssetRibbons` | 512x512 PNG, background removed | `Ribbon` under `Assets/ribbons` |
| VFX (radial) | `GenerateAiAssetVfxRadial` or `GenerateAiAssetVfx` with `variant: "Radial"` | 512x512 PNG | `vfx_radial` under `Assets/vfx_radial` |
| VFX (vertical) | `GenerateAiAssetVfxVertical` or `GenerateAiAssetVfx` with `variant: "Vertical"` | 512x512 PNG | `vfx_vertical` under `Assets/vfx_vertical` |

```json
{
  "action": "invokeEditorApi",
  "method": "GenerateAiAssetDecals",
  "requestId": "req-workflow-1",
  "args": {
    "subject": "cracked stone arrow pointing forward",
    "sessionId": ""
  }
}
```

```json
{
  "action": "invokeEditorApi",
  "method": "GenerateAiAssetVfx",
  "requestId": "req-vfx-1",
  "args": {
    "subject": "rising flame burst",
    "variant": "Vertical",
    "sessionId": ""
  }
}
```

- `subject`: the description used to build the asset prompt.
- `sessionId`: empty starts or reuses the latest session for that workflow kind; pass an id returned by an earlier call to add to that session.
- `variant` (only `GenerateAiAssetVfx`): `Radial` (default) or `Vertical`.
- `result` is an `AiAssetGenerationLaunchResult` with `Success`, `Error`, `SessionId`, `JobId`, and `Prompts`.
- Generated outputs stay in the session until finalized with `FinalizeAiAsset`.

The generic method `GenerateAiAsset(workflowKind, subject, variant, sessionId)` remains available for callers that pick the workflow kind dynamically. Its `workflowKind` values are `decals`, `tilesheets`, `icons`, `sound_effects`, `music`, `voice_lines`, `spell_spritesheets`, `skyboxes`, `ribbons` and `vfx`; `variant` applies to `vfx` only.

```json
{
  "action": "invokeEditorApi",
  "method": "GenerateAiAsset",
  "requestId": "req-workflow-generic-1",
  "args": {
    "workflowKind": "decals",
    "subject": "cracked stone arrow pointing forward",
    "variant": "",
    "sessionId": ""
  }
}
```

## 5. Finalize a 2D or Audio Workflow Asset
Convert a generated workflow output into `.rtex` (images) or `.raud` (audio), import it into the open map workspace, and register it in the manifest and metadata.

```json
{
  "action": "invokeEditorApi",
  "method": "FinalizeAiAsset",
  "requestId": "req-workflow-finalize-1",
  "args": {
    "sessionId": "20260101_120000_abcdef12",
    "versionId": "",
    "assetName": "stone_arrow_decal"
  }
}
```

- `sessionId`: the session id returned by the workflow launch method (`GenerateAiAssetDecals`, `GenerateAiAssetVfxVertical`, `GenerateAiAsset`, and so on).
- `versionId`: empty selects the latest generated output in the session.
- `assetName`: base name for the imported asset; empty uses the session's generated version id.
- Output placement follows the workflow manifest category and workspace subfolder: `Decal`/`decals`, `Terrain`/`textures`, `Icon`/`icons`, `SoundEffect`/`audio/sfx`, `Music`/`audio/music`, `Spritesheet`/`vfx_spritesheets`, `Skybox`/`skyboxes`, `Ribbon`/`ribbons`, and `vfx_radial`/`vfx_vertical` under `Assets`.
- `result` is an `EditorOperationResult`; finalization runs asynchronously in the workflow queue.

## 6. Finalize and Add a 3D Asset
Convert a textured session `.glb` into a final `.rmesh`, optionally rig and player-color mask it according to asset kind, and import it into the open map workspace.

```json
{
  "action": "invokeEditorApi",
  "method": "FinalizeAiAssetMesh",
  "requestId": "req-finalize-1",
  "args": {
    "sessionId": "20260101_120000_abcdef12",
    "texturedVersionId": "",
    "assetName": "ironbound_shield",
    "assetKind": "",
    "maskColor": "#FF00FF",
    "autoRig": true,
    "applyPlayerColor": true
  }
}
```

- `sessionId`: empty uses the latest workflow session.
- `texturedVersionId`: empty selects the latest textured model in the session.
- `assetName`: file and template base name for the imported asset; empty derives one from the textured version id.
- `assetKind`: `Prop`, `Character`, `Building`, `Weapon` or `Projectile`; empty inherits the asset kind stored on the source reference image. Weapons and Projectiles import as `Item` assets under `Assets/models/items`.
- `maskColor`: player color chroma key; the default `#FF00FF` is the magenta accent key.
- `autoRig`: Characters are auto-rigged before player-color masking when true; ignored for other asset kinds.
- `applyPlayerColor`: Characters and Buildings are masked when true; ignored for Props.
- `result` is an `EditorOperationResult` with `Success` and `Error`. Finalization runs asynchronously in the workflow queue.
- The source session `.glb` is preserved as the editable intermediate. The imported `.rmesh` is written into `Assets/models/units` for Characters, `Assets/models/buildings` for Buildings or `Assets/models/props` for Props, and is registered in `manifest.json` and the workspace `metadata.json`, including the reference image's tags.

## 7. Poll Generation Status
Poll until `state` is no longer `Running` and read the generated output paths.

```json
{
  "action": "invokeEditorApi",
  "method": "GetAiAssetGenerationStatus",
  "requestId": "req-status-1",
  "args": {
    "sessionId": "20260101_120000_abcdef12",
    "workflowKind": ""
  }
}
```

The `result` contains:

- `SessionId`, `State` (`Idle`, `Running`, `Succeeded`, `Failed`, or `NotFound`), and `Error`.
- `WorkflowKind`: workflow kind the session belongs to.
- `Jobs`: each job's `JobId`, `Title`, `Stage`, `State`, `Error`, and `StatusText`.
- `ReferenceImages`: generated reference image versions with `VersionId`, `Stage`, `ParentVersionId`, `OutputPath`, `Prompt`, `Tags`, and `CreatedUtc`.
- `TexturedModels`: generated textured 3D model versions with the same fields.
- `FinalizedModels`: finalized `.rmesh` versions imported into map workspaces with the same fields; `OutputPath` is the imported workspace `.rmesh` path.
- `GeneratedOutputs`: generated output versions for the session's workflow in creation order.
- `FinalizedAssets`: finalized `.rmesh`, `.rtex` or `.raud` versions imported into map workspaces for any workflow in creation order.

When `sessionId` is empty, pass `workflowKind` to select the latest session for that workflow; when both are empty the 3D mesh workflow is used. Use the latest `ReferenceImages[].VersionId` with `GenerateAiAssetMesh` when choosing a specific reference image. Use `TexturedModels[last].OutputPath` as the editable textured `.glb` intermediate and `FinalizedModels[last].OutputPath` as the imported asset. For other workflows use `GeneratedOutputs[last].VersionId` with `FinalizeAiAsset` and read the imported asset from `FinalizedAssets[last].OutputPath`. A failed job reports its error in both `Jobs[].Error` and the aggregate `Error`.

## Invocation Example (PowerShell)

```powershell
function Invoke-RealmEditorApi {
    param([string]$Method, [hashtable]$Args, [string]$RequestId)
    $body = @{
        action = "invokeEditorApi"
        method = $Method
        requestId = $RequestId
        args = $Args
    } | ConvertTo-Json -Depth 8

    try {
        Invoke-RestMethod -Uri "http://127.0.0.1:8092/api/" -Method Post -Body $body -ContentType "application/json"
    } catch {
        Invoke-RestMethod -Uri "http://127.0.0.1:8093/api/" -Method Post -Body $body -ContentType "application/json"
    }
}

$launch = Invoke-RealmEditorApi -Method "GenerateAiAssetImages" -RequestId "req-images-1" -Args @{
    subject = "round wooden shield with iron rim"
    assetKind = "Prop"
    styleValues = @("Medieval_Fantasy")
}

$sessionId = $launch.result.SessionId
do {
    Start-Sleep -Seconds 5
    $status = Invoke-RealmEditorApi -Method "GetAiAssetGenerationStatus" -RequestId "req-status-1" -Args @{ sessionId = $sessionId }
} while ($status.result.State -eq "Running")

if ($status.result.State -eq "Failed") { throw $status.result.Error }

Invoke-RealmEditorApi -Method "GenerateAiAssetMesh" -RequestId "req-mesh-1" -Args @{ sessionId = $sessionId; referenceVersionId = "" }
Invoke-RealmEditorApi -Method "FinalizeAiAssetMesh" -RequestId "req-finalize-1" -Args @{ sessionId = $sessionId; texturedVersionId = ""; assetName = "ironbound_shield" }

$decalLaunch = Invoke-RealmEditorApi -Method "GenerateAiAssetDecals" -RequestId "req-decal-1" -Args @{
    subject = "cracked stone arrow pointing forward"
}
$decalSessionId = $decalLaunch.result.SessionId
do {
    Start-Sleep -Seconds 5
    $decalStatus = Invoke-RealmEditorApi -Method "GetAiAssetGenerationStatus" -RequestId "req-decal-status-1" -Args @{ sessionId = $decalSessionId }
} while ($decalStatus.result.State -eq "Running")

if ($decalStatus.result.State -eq "Failed") { throw $decalStatus.result.Error }

Invoke-RealmEditorApi -Method "FinalizeAiAsset" -RequestId "req-decal-finalize-1" -Args @{
    sessionId = $decalSessionId
    versionId = ""
    assetName = "stone_arrow_decal"
}
```

## Notes
- The open map workspace must be active for `GenerateNoiseTexture`; it returns `result.Success: false` with `result.Error` when no workspace is open.
- All workflow intermediates (reference images, 3D meshes, generated 2D images and audio) are stored in the workflow session directory managed by `AssetWorkflowSessionStore` (`%APPDATA%\Realm.Tools.Cli\Workflows\<sessionId>` unless `REALM_WORKFLOW_DIR` is set). Finalized assets are copied into the open map workspace under `Assets` according to the workflow's manifest category and subfolder. Use the paths reported by `GetAiAssetGenerationStatus`.
- Sessions are scoped per workflow kind, so `sessionId` values from one workflow are not valid for another.
- Local models run on the GPU through the workflow queue and are processed one job at a time, so poll rather than re-queuing the same request while `State` is `Running`.
