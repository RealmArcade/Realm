---
name: skill-generate-asset
description: Runs the local AI asset generators (procedural noise textures, reference images, and 3D meshes) through the Map Editor IPC HTTP bridge using the IEditorAPI generation methods.
---

# Skill: Generate Asset (skill-generate-asset)

## Purpose
Runs local asset generation for the open map workspace without using the editor dialogs. The local generator exposes four `IEditorAPI` methods:

- `GenerateNoiseTexture` generates and saves a procedural noise texture into `Assets/noise` and registers it in `manifest.json` and `metadata.json`.
- `GenerateAiAssetImages` builds prompts from the subject and style options, enhances them with local Gemma, and queues local FLUX.2 reference image generation with BEN3 background removal and Gemma auto-tagging.
- `GenerateAiAssetMesh` queues the local 3D pipeline (Qwen-Image relight, Hunyuan3D mesh, UltraTex texturing) for a reference image version.
- `GetAiAssetGenerationStatus` reports session jobs and generated output paths so image and mesh generation can be polled until finished.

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
    "sessionId": ""
  }
}
```

- `assetKind`: `Prop` or `Character`.
- `styleValues`: any of `Sci-Fi`, `Medieval_Fantasy`, `Anime`, `Gothic`. Omit `styleValues` to use the editor's saved per-user style selections; pass `[]` to select no styles.
- `sessionId`: empty reuses the latest workflow session (or starts one); pass an id returned by an earlier call to add to that session.
- Multiple selected values expand into one prompt per combination and one image per prompt.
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

## 4. Poll Generation Status
Poll until `state` is no longer `Running` and read the generated output paths.

```json
{
  "action": "invokeEditorApi",
  "method": "GetAiAssetGenerationStatus",
  "requestId": "req-status-1",
  "args": {
    "sessionId": "20260101_120000_abcdef12"
  }
}
```

The `result` contains:

- `SessionId`, `State` (`Idle`, `Running`, `Succeeded`, `Failed`, or `NotFound`), and `Error`.
- `Jobs`: each job's `JobId`, `Title`, `Stage`, `State`, `Error`, and `StatusText`.
- `ReferenceImages`: generated reference image versions with `VersionId`, `Stage`, `ParentVersionId`, `OutputPath`, `Prompt`, `Tags`, and `CreatedUtc`.
- `TexturedModels`: generated textured 3D model versions with the same fields.

Use the latest `ReferenceImages[].VersionId` with `GenerateAiAssetMesh` when choosing a specific reference image. Use `TexturedModels[last].OutputPath` as the final textured `.glb` output. A failed job reports its error in both `Jobs[].Error` and the aggregate `Error`.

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
```

## Notes
- The open map workspace must be active for `GenerateNoiseTexture`; it returns `result.Success: false` with `result.Error` when no workspace is open.
- Image and mesh outputs are stored in the workflow session directory managed by `AssetWorkflowSessionStore` (`%APPDATA%\Realm.Tools.Cli\Workflows\<sessionId>` unless `REALM_WORKFLOW_DIR` is set). Use the paths reported by `GetAiAssetGenerationStatus`.
- Local models run on the GPU through the workflow queue and are processed one job at a time, so poll rather than re-queuing the same request while `State` is `Running`.
