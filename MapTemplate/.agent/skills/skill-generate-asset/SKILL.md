---
name: skill-generate-asset
description: Runs the local AI asset generators (procedural noise textures, reference images, 3D meshes with Humanoid or Creature rigging, skeletal animations, and each 2D/audio asset workflow) through the Map Editor IPC HTTP bridge using the IEditorAPI generation methods.
---

# Skill: Generate Asset (skill-generate-asset)

## Purpose
Runs local asset generation for the open map workspace without using the editor dialogs. The local generator exposes these `IEditorAPI` methods:

- `GenerateNoiseTexture` generates and saves a procedural noise texture into `Assets/noise` and registers it in `manifest.json` and `metadata.json`.
- `GenerateAiAssetImages` builds prompts from the subject and style options, enhances them with local Gemma, and queues local FLUX.2 reference image generation with BEN3 background removal and Gemma auto-tagging. For Characters, `rigMode` selects the rig preset (`None`, `Humanoid`, or `Creature`); both rigged modes add a reference re-pose pass with a humanoid or creature-specific pose repair prompt.
- `GenerateAiAssetMesh` queues the local 3D pipeline (TRELLIS.2 Turbo mesh, GameAsset-Tex 4B texturing) for a reference image version.
- `FinalizeAiAssetMesh` turns a textured `.glb` session intermediate into a `.rmesh` asset, auto-rigs Characters with the selected rig preset (Humanoid or Creature) before player-color masking, masks player color for Characters and Buildings, and registers the result with metadata, tags and a manifest entry in the open map workspace.
- `GenerateAiAssetAnimation` queues a skeletal animation workflow for a rigged `.rmesh`: Gemma enhances the motion prompt, Chimera generates the animation clip against the reference skeleton, and the workflow finalizes it as a `.ranim` asset in `Assets/animations`.
- `GenerateAiAsset` queues any 2D or audio asset workflow by workflow kind in a workflow session.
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
- `FinalizeAiAsset` converts a selected generated non-3D workflow output into its canonical `.rtex`, `.raud` or `.ranim` asset, imports it into the open map workspace, and registers it in `manifest.json` and `metadata.json`. Finalization runs asynchronously; poll `GetAiAssetGenerationStatus` for the imported path in `FinalizedAssets`.
- `GetAiAssetGenerationStatus` reports session jobs and generated output paths so image, mesh, workflow, animation and finalization work can be polled until finished.

Every per-workflow launch method accepts the same `subject` and `sessionId` arguments and returns the same `AiAssetGenerationLaunchResult` as `GenerateAiAsset`. `GenerateAiAssetAnimation` also requires `referenceMeshPath` and accepts `assetName`. The workflow kind is implied by the method name, so pass the matching `workflowKind` to `GetAiAssetGenerationStatus` when polling with an empty `sessionId`. Sessions are scoped per workflow kind, so a `reference_3d` session id is valid for the 3D mesh workflow only, an animation session id is valid for `animation` only, a VFX session id is valid for `vfx` only and a decal session id is valid for `decals` only.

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
    "teamColorMask": true,
    "rigMode": ""
  }
}
```

- `assetKind`: `Prop`, `Character`, `Building`, `Weapon` or `Projectile`. It selects the category prompt prefix and mesh face target (Characters 60,000; Buildings 40,000; Props 10,000; Weapons 1,200; Projectiles 600).
- `rigMode`: rig preset for `Character` assets: `None`, `Humanoid` (used when omitted or empty) or `Creature`. `Creature` selects the creature skeleton preset for auto-rigging and adds the reference re-pose pass before 3D generation. The mode is stored in the session and reused by `FinalizeAiAssetMesh` when `autoRig` is true. Ignored for non-Character asset kinds.
- `styleValues`: any of `Sci-Fi`, `Medieval_Fantasy`, `Anime`, `Gothic`. Omit `styleValues` to use the editor's saved per-user style selections; pass `[]` to select no styles.
- `genderValues`: for Characters, any of `Male`, `Female`; omit or pass `[]` to pick one gender at random. Ignored for non-Character asset kinds.
- `teamColorMask`: defaults to `true`, adding the explicit neon magenta (`#FF00FF`) team-color accent instruction for Characters and Buildings.
- `sessionId`: empty starts a new `reference_3d` session; pass an id returned by an earlier call to add to that session.
- Multiple selected values expand into one prompt per combination and one image per prompt.
- Gemma enhancement runs a category-specific contradiction-removal pass after each prompt is enhanced.
- If Gemma enhancement fails, the unenhanced built prompts are still queued for image generation.
- Reference images are 1024x1024.

To generate and rig a creature (dragon, beast, monster or other non-humanoid character), use `assetKind: "Character"` with `rigMode: "Creature"`:

```json
{
  "action": "invokeEditorApi",
  "method": "GenerateAiAssetImages",
  "requestId": "req-creature-images-1",
  "args": {
    "subject": "a fierce red dragon, full body, spread wings, side view",
    "assetKind": "Character",
    "styleValues": ["Medieval_Fantasy"],
    "genderValues": [],
    "teamColorMask": false,
    "rigMode": "Creature"
  }
}
```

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
Queue the mesh and texture pipeline for a reference image in a session.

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

- `sessionId`: empty uses the latest 3D workflow session.
- `referenceVersionId`: empty selects the latest existing reference image in the session.
- `result` is an `EditorOperationResult` with `Success` and `Error`.
- The pipeline stops at `TexturedModels` in the session. Wait until the status is `Succeeded`, then run `FinalizeAiAssetMesh` to import a game-ready `.rmesh` into the map. For creatures, pass `rigMode: "Creature"` to finalization or rely on the rig mode stored in the session.

## 4. Generate a 2D or Audio Asset Workflow
Queue any 2D or audio asset workflow through the shared workflow session system. Each call runs Gemma prompt enhancement before image or audio generation and appends a finalize step that imports the result into the open map workspace.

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
- `sessionId`: empty starts a new session for that workflow kind; pass an id returned by an earlier call to add to that session.
- `variant` (only `GenerateAiAssetVfx`): `Radial` (default) or `Vertical`.
- `result` is an `AiAssetGenerationLaunchResult` with `Success`, `Error`, `SessionId`, `JobId`, and `Prompts`.
- Each queued workflow includes a finalize step, so the imported asset appears in `FinalizedAssets` when the session finishes. Use `FinalizeAiAsset` when you want to import a selected generated version under a different asset name.

The generic method `GenerateAiAsset(workflowKind, subject, variant, sessionId)` remains available for callers that pick the workflow kind dynamically. Its `workflowKind` values are `decals`, `tilesheets`, `icons`, `sound_effects`, `music`, `voice_lines`, `spell_spritesheets`, `skyboxes`, `ribbons` and `vfx`; `variant` applies to `vfx` only. The 3D mesh workflow uses `GenerateAiAssetImages`, `GenerateAiAssetMesh` and `FinalizeAiAssetMesh`; the animation workflow uses `GenerateAiAssetAnimation`.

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

## 5. Finalize or Re-finalize a 2D, Audio or Animation Workflow Asset
Convert a selected generated workflow output into `.rtex` (images), `.raud` (audio) or `.ranim` (animation), import it into the open map workspace, and register it in the manifest and metadata. The 2D, audio and animation workflows already queue a finalize step automatically, so use this method to re-finalize a selected version under a different asset name or when finalizing a clip manually.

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

- `sessionId`: the session id returned by the workflow launch method (`GenerateAiAssetDecals`, `GenerateAiAssetAnimation`, `GenerateAiAssetVfxVertical`, `GenerateAiAsset`, and so on).
- `versionId`: empty selects the latest generated output in the session (for animation, the latest animation motion clip).
- `assetName`: base name for the imported asset; empty uses the session's generated version id.
- Output placement follows the workflow manifest category and workspace subfolder: `Decal`/`decals`, `Terrain`/`textures`, `Icon`/`icons`, `SoundEffect`/`audio/sfx`, `Music`/`audio/music`, `Spritesheet`/`vfx_spritesheets`, `Skybox`/`skyboxes`, `Ribbon`/`ribbons`, `Animation`/`animations`, and `vfx_radial`/`vfx_vertical` under `Assets`.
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
    "applyPlayerColor": true,
    "rigMode": ""
  }
}
```

- `sessionId`: empty uses the latest 3D workflow session.
- `texturedVersionId`: empty selects the latest textured model in the session.
- `assetName`: file and template base name for the imported asset; empty derives one from the textured version id.
- `assetKind`: `Prop`, `Character`, `Building`, `Weapon` or `Projectile`; empty inherits the asset kind stored on the source reference image. Weapons and Projectiles import as `Item` assets under `Assets/models/items`.
- `maskColor`: player color chroma key; the default `#FF00FF` is the magenta accent key.
- `autoRig`: Characters are auto-rigged before player-color masking when true; false disables rigging. Ignored when `rigMode` is set or for non-Character asset kinds.
- `rigMode`: `None`, `Humanoid` or `Creature` for Character assets. When set, it overrides `autoRig`. When empty and `autoRig` is true, the rig mode stored by `GenerateAiAssetImages` is used (default `Humanoid`). `Creature` uses the creature auto-rig skeleton preset. Ignored for other asset kinds.
- `applyPlayerColor`: Characters and Buildings are masked when true; ignored for Props.
- `result` is an `EditorOperationResult` with `Success` and `Error`. Finalization runs asynchronously in the workflow queue.
- The source session `.glb` is preserved as the editable intermediate. The imported `.rmesh` is written into `Assets/models/units` for Characters, `Assets/models/buildings` for Buildings or `Assets/models/props` for Props, and is registered in `manifest.json` and the workspace `metadata.json`, including the reference image's tags. The rig preset used for the imported model is reported by `FinalizedModels[].RigMode` and recorded in the workflow version metadata.
- `assetKind` overrides the asset kind stored on the source reference image when set; leave it empty to inherit the session's asset kind.
- To finalize a creature, use `"assetKind": "Character"` and either `"rigMode": "Creature"` or an empty `rigMode` with `"autoRig": true` after generating the session with `rigMode: "Creature"`. Read the imported path from `FinalizedModels[last].OutputPath` and confirm the rig preset from `FinalizedModels[last].RigMode`.

```json
{
  "action": "invokeEditorApi",
  "method": "FinalizeAiAssetMesh",
  "requestId": "req-finalize-creature-1",
  "args": {
    "sessionId": "20260101_120000_abcdef12",
    "texturedVersionId": "",
    "assetName": "red_dragon",
    "assetKind": "Character",
    "autoRig": true,
    "applyPlayerColor": false,
    "rigMode": "Creature"
  }
}
```

## 7. Generate an Animation Clip
Queue skeletal animation generation for a rigged `.rmesh` in one call. Gemma enhances the motion prompt, Chimera animates the reference skeleton, and the workflow finalizes the clip into `.ranim`.

```json
{
  "action": "invokeEditorApi",
  "method": "GenerateAiAssetAnimation",
  "requestId": "req-animation-1",
  "args": {
    "subject": "aggressive roar with head raised and jaw open, then a heavy stomp",
    "referenceMeshPath": "Assets/models/units/red_dragon.rmesh",
    "assetName": "dragon_roar",
    "sessionId": ""
  }
}
```

- `subject`: description of the motion clip the creature or character performs. Gemma enhances it into the animation prompt.
- `referenceMeshPath`: existing rigged `.rmesh` to animate, absolute or relative to the open map workspace (`Assets/...` is also accepted). Use `FinalizedModels[last].OutputPath` from a rigged 3D session, such as a creature finalized with `rigMode: "Creature"`, or an existing `.rmesh` asset. If the mesh has no embedded skeleton, Chimera attempts automatic rigging before animation.
- `assetName`: output clip and file base name; empty derives one from the subject. The name is normalized to lowercase with underscores and becomes the `.ranim` file name and clip name.
- `sessionId`: empty starts a new `animation` session; pass an existing animation session id to add another clip to that session. A session id from another workflow kind is rejected.
- The workflow runs `prompt_enhance`, `animation_motion` (raw `.glb` in `GeneratedOutputs`) and `finalize_asset` (`.ranim` in `FinalizedAssets`), then auto-tags the asset. No separate `FinalizeAiAsset` call is needed.
- The imported clip is written to `Assets/animations/<assetName>.ranim` and registered under manifest category `Animation`.
- The Chimera motion quality gate checks that the skeleton follows the generated motion. If the rig cannot follow the clip, the job fails with a clear error and does not import a `.ranim`; check `Jobs[].Error` or the aggregate `Error`, then retry with a different motion prompt or a better-rigged reference mesh.
- `result` is an `AiAssetGenerationLaunchResult` with `Success`, `Error`, `SessionId`, `JobId`, and `Prompts`.

## 8. Poll Generation Status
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
- `WorkflowKind`: workflow kind the session belongs to, for example `reference_3d`, `animation`, `decals` or `vfx`.
- `Jobs`: each job's `JobId`, `Title`, `Stage`, `State`, `Error`, and `StatusText`.
- `ReferenceImages`: generated reference image versions with `VersionId`, `Stage`, `ParentVersionId`, `OutputPath`, `Prompt`, `Tags`, `CreatedUtc`, and `RigMode` (empty except finalized 3D models).
- `TexturedModels`: generated textured 3D model versions with the same fields.
- `FinalizedModels`: finalized `.rmesh` versions imported into map workspaces with the same fields; `OutputPath` is the imported workspace `.rmesh` path and `RigMode` is the rig preset (`None`, `Humanoid` or `Creature`).
- `GeneratedOutputs`: generated output versions for the session's workflow in creation order. For animation sessions this holds the raw `.glb` clips with stage `animation_motion`.
- `FinalizedAssets`: finalized `.rmesh`, `.rtex`, `.raud` or `.ranim` versions imported into map workspaces for any workflow in creation order. For animation sessions this holds the `.ranim` clips with stage `finalize_asset`.

When `sessionId` is empty, pass `workflowKind` to select the latest session for that workflow (`reference_3d`, `animation`, and so on); when both are empty the 3D mesh workflow is used. Use the latest `ReferenceImages[].VersionId` with `GenerateAiAssetMesh` when choosing a specific reference image. Use `TexturedModels[last].OutputPath` as the editable textured `.glb` intermediate and `FinalizedModels[last].OutputPath` as the imported asset, including the rigged creature `.rmesh` path to pass to `GenerateAiAssetAnimation`. For 2D, audio and animation workflows read the imported asset from `FinalizedAssets[last].OutputPath`; use `GeneratedOutputs[last].VersionId` with `FinalizeAiAsset` only when re-finalizing under another name. A failed job reports its error in both `Jobs[].Error` and the aggregate `Error`.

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

function Wait-RealmWorkflow {
    param([string]$SessionId, [string]$RequestPrefix)
    do {
        Start-Sleep -Seconds 5
        $status = Invoke-RealmEditorApi -Method "GetAiAssetGenerationStatus" -RequestId "$RequestPrefix-status" -Args @{ sessionId = $SessionId }
    } while ($status.result.State -eq "Running")

    if ($status.result.State -eq "Failed") { throw $status.result.Error }
    return $status
}

$launch = Invoke-RealmEditorApi -Method "GenerateAiAssetImages" -RequestId "req-images-1" -Args @{
    subject = "round wooden shield with iron rim"
    assetKind = "Prop"
    styleValues = @("Medieval_Fantasy")
}
$sessionId = $launch.result.SessionId
Wait-RealmWorkflow -SessionId $sessionId -RequestPrefix "req-images" | Out-Null

Invoke-RealmEditorApi -Method "GenerateAiAssetMesh" -RequestId "req-mesh-1" -Args @{ sessionId = $sessionId; referenceVersionId = "" } | Out-Null
Wait-RealmWorkflow -SessionId $sessionId -RequestPrefix "req-mesh" | Out-Null

Invoke-RealmEditorApi -Method "FinalizeAiAssetMesh" -RequestId "req-finalize-1" -Args @{ sessionId = $sessionId; texturedVersionId = ""; assetName = "ironbound_shield" } | Out-Null
Wait-RealmWorkflow -SessionId $sessionId -RequestPrefix "req-finalize" | Out-Null

$creatureLaunch = Invoke-RealmEditorApi -Method "GenerateAiAssetImages" -RequestId "req-creature-images-1" -Args @{
    subject = "a fierce red dragon, full body, spread wings, side view"
    assetKind = "Character"
    styleValues = @("Medieval_Fantasy")
    genderValues = @()
    teamColorMask = $false
    rigMode = "Creature"
}
$creatureSessionId = $creatureLaunch.result.SessionId
Wait-RealmWorkflow -SessionId $creatureSessionId -RequestPrefix "req-creature-images" | Out-Null

Invoke-RealmEditorApi -Method "GenerateAiAssetMesh" -RequestId "req-creature-mesh-1" -Args @{ sessionId = $creatureSessionId; referenceVersionId = "" } | Out-Null
Wait-RealmWorkflow -SessionId $creatureSessionId -RequestPrefix "req-creature-mesh" | Out-Null

Invoke-RealmEditorApi -Method "FinalizeAiAssetMesh" -RequestId "req-creature-finalize-1" -Args @{
    sessionId = $creatureSessionId
    texturedVersionId = ""
    assetName = "red_dragon"
    assetKind = "Character"
    autoRig = $true
    applyPlayerColor = $false
    rigMode = "Creature"
} | Out-Null
$creatureStatus = Wait-RealmWorkflow -SessionId $creatureSessionId -RequestPrefix "req-creature-finalize"
$dragonMeshPath = $creatureStatus.result.FinalizedModels[-1].OutputPath

$animationLaunch = Invoke-RealmEditorApi -Method "GenerateAiAssetAnimation" -RequestId "req-animation-1" -Args @{
    subject = "aggressive roar with head raised and jaw open"
    referenceMeshPath = $dragonMeshPath
    assetName = "dragon_roar"
    sessionId = ""
}
$animationStatus = Wait-RealmWorkflow -SessionId $animationLaunch.result.SessionId -RequestPrefix "req-animation"
$animationPath = $animationStatus.result.FinalizedAssets[-1].OutputPath

$decalLaunch = Invoke-RealmEditorApi -Method "GenerateAiAssetDecals" -RequestId "req-decal-1" -Args @{
    subject = "cracked stone arrow pointing forward"
}
$decalSessionId = $decalLaunch.result.SessionId
Wait-RealmWorkflow -SessionId $decalSessionId -RequestPrefix "req-decal" | Out-Null
```

## Notes
- The open map workspace must be active for `GenerateNoiseTexture` and `GenerateAiAssetAnimation`; they return a failure result when no workspace is open. Use workspace-relative `referenceMeshPath` values or absolute `FinalizedModels[].OutputPath` paths for animation.
- All workflow intermediates (reference images, 3D meshes, generated 2D images, audio and animation GLBs) are stored in the workflow session directory managed by `AssetWorkflowSessionStore` (`%APPDATA%\Realm.Tools.Cli\Workflows\<sessionId>` unless `REALM_WORKFLOW_DIR` is set). Finalized assets are copied into the open map workspace under `Assets` according to the workflow's manifest category and subfolder. Use the paths reported by `GetAiAssetGenerationStatus`.
- Sessions are scoped per workflow kind, so `sessionId` values from one workflow are not valid for another. For a creature, generate and finalize the 3D session as `Character` with `rigMode: "Creature"`, then start a separate `animation` session with `GenerateAiAssetAnimation`.
- Local models run on the GPU through the workflow queue and are processed one job at a time, so poll rather than re-queuing the same request while `State` is `Running`.
