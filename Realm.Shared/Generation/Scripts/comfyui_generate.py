# Model selection priority for every ComfyUI workflow stage:
# 1. NVFP4
# 2. INT8 ConvRot
# 3. FP8
# 4. FP16
# 5. GGUF Q8_0
# 6. FP32
# Use the highest-priority model file that passes the development test.
# Use one model file per model with no fallback, and download models only from HuggingFace.
# Switch to MXFP4 once ComfyUI has native support for it.
import argparse
import json
import os
import shutil
import sys
import time
import urllib.error
import urllib.request
import uuid
from pathlib import Path

QWEN_TTS_LANGUAGES = (
    "Auto", "Chinese", "English", "Japanese", "Korean", "French", "German",
    "Spanish", "Portuguese", "Russian", "Italian",
)


def log(message: str) -> None:
    print(f"[ComfyUI] {message}", flush=True)


def http_json(url: str, payload=None, timeout: float = 30.0):
    data = None
    headers = {}
    if payload is not None:
        data = json.dumps(payload).encode("utf-8")
        headers["Content-Type"] = "application/json"
    request = urllib.request.Request(url, data=data, headers=headers)
    with urllib.request.urlopen(request, timeout=timeout) as response:
        body = response.read().decode("utf-8", errors="replace")
        return response.status, json.loads(body) if body else {}


def tail_text(path: Path, max_chars: int = 4000) -> str:
    if not path.exists():
        return ""
    text = path.read_text(encoding="utf-8", errors="replace")
    return text[-max_chars:]


def random_seed(seed: int) -> int:
    if seed >= 0:
        return seed
    return int.from_bytes(os.urandom(8), "little") & 0x7FFFFFFFFFFFFFFF


def copy_input(path: Path, input_dir: Path, task: str, run_id: str) -> str:
    if not path.exists():
        raise RuntimeError(f"Input file not found: {path}")
    name = f"realm_{task}_{run_id}{path.suffix.lower()}"
    input_dir.mkdir(parents=True, exist_ok=True)
    shutil.copyfile(path, input_dir / name)
    return name


def copy_mesh_input(path: Path, input_dir: Path, task: str, run_id: str) -> str:
    if not path.exists():
        raise RuntimeError(f"Mesh file not found: {path}")
    if path.suffix.lower() not in {".glb", ".gltf", ".obj", ".fbx", ".stl"}:
        raise RuntimeError(f"Unsupported mesh format: {path.suffix}")
    mesh_input_dir = input_dir / "3d"
    mesh_input_dir.mkdir(parents=True, exist_ok=True)
    name = f"realm_{task}_{run_id}{path.suffix.lower()}"
    shutil.copyfile(path, mesh_input_dir / name)
    return f"3d/{name}"


def queue_graph(base_url: str, graph: dict, server_log: Path, timeout: float) -> dict:
    try:
        _, response_data = http_json(f"{base_url}/api/prompt", {"prompt": graph, "client_id": uuid.uuid4().hex})
    except urllib.error.HTTPError as error:
        body = error.read().decode("utf-8", errors="replace")
        raise RuntimeError(f"ComfyUI rejected the graph ({error.code}): {body}") from error
    except Exception as error:
        raise RuntimeError(f"Could not submit the graph to ComfyUI: {error}\n{tail_text(server_log)}") from error

    prompt_id = response_data.get("prompt_id")
    if not prompt_id:
        raise RuntimeError(f"ComfyUI returned no prompt id: {response_data}")

    deadline = time.monotonic() + timeout
    last_report = time.monotonic()
    while time.monotonic() < deadline:
        try:
            _, history = http_json(f"{base_url}/api/history/{prompt_id}", timeout=10.0)
        except Exception as error:
            raise RuntimeError(f"Lost connection to ComfyUI: {error}\n{tail_text(server_log)}") from error
        entry = history.get(prompt_id)
        if entry is not None:
            status = entry.get("status", {})
            status_str = status.get("status_str")
            if status_str == "error":
                messages = status.get("messages", [])
                details = json.dumps(messages, ensure_ascii=False)[:4000]
                raise RuntimeError(f"ComfyUI execution failed: {details}\n{tail_text(server_log)}")
            if status.get("completed") or status_str == "success":
                return entry
        now = time.monotonic()
        if now - last_report >= 30.0:
            last_report = now
            log(f"Waiting for ComfyUI result ({int(timeout - (deadline - now))}s elapsed)")
        time.sleep(0.5)

    raise RuntimeError(f"ComfyUI generation timed out after {int(timeout)}s.\n{tail_text(server_log)}")


def history_files(entry: dict, node_id: str, output_dir: Path, extension: str | None = None) -> list[Path]:
    node_output = entry.get("outputs", {}).get(str(node_id), {})
    files = []
    for value in node_output.values():
        if not isinstance(value, list):
            continue
        for item in value:
            if not isinstance(item, dict):
                continue
            filename = item.get("filename")
            if not filename:
                continue
            if extension and not str(filename).lower().endswith(extension.lower()):
                continue
            subfolder = item.get("subfolder") or ""
            candidate = output_dir / subfolder / filename
            if candidate.exists():
                files.append(candidate)
    return files


def history_file(entry: dict, node_id: str, output_dir: Path, extension: str | None = None) -> Path | None:
    files = history_files(entry, node_id, output_dir, extension)
    return files[0] if files else None


def find_output(entry: dict, node_id: str, output_dir: Path, run_id: str, extension: str) -> Path:
    candidate = history_file(entry, node_id, output_dir, extension)
    if candidate is None:
        matches = sorted(output_dir.rglob(f"*{run_id}*{extension}"), key=lambda p: p.stat().st_mtime, reverse=True)
        candidate = matches[0] if matches else None
    if candidate is None or not candidate.exists():
        raise RuntimeError(f"ComfyUI finished but no {extension} output was found for {run_id}")
    return candidate


def save_output(source: Path, destination: Path) -> Path:
    destination = destination.resolve()
    destination.parent.mkdir(parents=True, exist_ok=True)
    temporary = destination.with_name(destination.name + ".part")
    shutil.copyfile(source, temporary)
    temporary.replace(destination)
    return destination


def write_audio(source: Path, destination: Path) -> None:
    destination = destination.resolve()
    destination.parent.mkdir(parents=True, exist_ok=True)
    if destination.suffix.lower() == ".flac":
        save_output(source, destination)
        return
    import soundfile as sf
    data, sample_rate = sf.read(str(source), always_2d=False)
    subtype = "PCM_16" if destination.suffix.lower() in (".wav", ".flac") else None
    temporary = destination.with_name(destination.name + ".part")
    if subtype is not None:
        sf.write(str(temporary), data, sample_rate, format="WAV", subtype=subtype)
    else:
        sf.write(str(temporary), data, sample_rate)
    temporary.replace(destination)


def task_flux2(args, context: dict) -> Path:
    width = max(64, int(round(args.width / 16.0)) * 16)
    height = max(64, int(round(args.height / 16.0)) * 16)
    cfg = args.cfg
    prefix = f"realm_flux/flux_{context['run_id']}"
    seed = random_seed(args.seed)
    graph = {
        "unet": {"class_type": "UNETLoader", "inputs": {"unet_name": "flux-2-klein-4b-nvfp4.safetensors", "weight_dtype": "default"}},
        "clip": {"class_type": "CLIPLoader", "inputs": {"clip_name": "qwen_3_4b_fp4_flux2.safetensors", "type": "flux2", "device": "default"}},
        "vae": {"class_type": "VAELoader", "inputs": {"vae_name": "flux2-vae.safetensors"}},
        "positive": {"class_type": "CLIPTextEncode", "inputs": {"clip": ["clip", 0], "text": args.prompt}},
        "noise": {"class_type": "RandomNoise", "inputs": {"noise_seed": seed}},
        "sampler": {"class_type": "KSamplerSelect", "inputs": {"sampler_name": "euler"}},
        "sigmas": {"class_type": "Flux2Scheduler", "inputs": {"steps": args.steps, "width": width, "height": height}},
        "latent": {"class_type": "EmptyFlux2LatentImage", "inputs": {"width": width, "height": height, "batch_size": 1}},
        "sample": {"class_type": "SamplerCustomAdvanced", "inputs": {"noise": ["noise", 0], "guider": ["guider", 0], "sampler": ["sampler", 0], "sigmas": ["sigmas", 0], "latent_image": ["latent", 0]}},
        "decode": {"class_type": "VAEDecode", "inputs": {"samples": ["sample", 0], "vae": ["vae", 0]}},
        "save": {"class_type": "SaveImage", "inputs": {"images": ["decode", 0], "filename_prefix": prefix}},
    }
    graph["negative"] = {"class_type": "ConditioningZeroOut", "inputs": {"conditioning": ["positive", 0]}}
    graph["guider"] = {"class_type": "CFGGuider", "inputs": {"model": ["unet", 0], "positive": ["positive", 0], "negative": ["negative", 0], "cfg": cfg}}
    entry = queue_graph(context["base_url"], graph, context["server_log"], args.timeout)
    source = find_output(entry, "save", context["output_dir"], context["run_id"], ".png")
    destination = save_output(source, Path(args.output))
    return destination


def task_flux2_edit(args, context: dict) -> Path:
    cfg = args.cfg
    prefix = f"realm_flux/edit_{context['run_id']}"
    input_name = copy_input(Path(args.input), context["input_dir"], "flux", context["run_id"])
    seed = random_seed(args.seed)
    graph = {
        "load": {"class_type": "LoadImage", "inputs": {"image": input_name}},
        "scale": {"class_type": "ImageScaleToTotalPixels", "inputs": {"image": ["load", 0], "upscale_method": "lanczos", "megapixels": 1.0, "resolution_steps": 16}},
        "size": {"class_type": "GetImageSize", "inputs": {"image": ["scale", 0]}},
        "unet": {"class_type": "UNETLoader", "inputs": {"unet_name": "flux-2-klein-4b-nvfp4.safetensors", "weight_dtype": "default"}},
        "clip": {"class_type": "CLIPLoader", "inputs": {"clip_name": "qwen_3_4b_fp4_flux2.safetensors", "type": "flux2", "device": "default"}},
        "vae": {"class_type": "VAELoader", "inputs": {"vae_name": "flux2-vae.safetensors"}},
        "encode": {"class_type": "VAEEncode", "inputs": {"pixels": ["scale", 0], "vae": ["vae", 0]}},
        "positive": {"class_type": "CLIPTextEncode", "inputs": {"clip": ["clip", 0], "text": args.prompt}},
        "noise": {"class_type": "RandomNoise", "inputs": {"noise_seed": seed}},
        "sampler": {"class_type": "KSamplerSelect", "inputs": {"sampler_name": "euler"}},
        "sigmas": {"class_type": "Flux2Scheduler", "inputs": {"steps": args.steps, "width": ["size", 0], "height": ["size", 1]}},
        "latent": {"class_type": "EmptyFlux2LatentImage", "inputs": {"width": ["size", 0], "height": ["size", 1], "batch_size": 1}},
        "sample": {"class_type": "SamplerCustomAdvanced", "inputs": {"noise": ["noise", 0], "guider": ["guider", 0], "sampler": ["sampler", 0], "sigmas": ["sigmas", 0], "latent_image": ["latent", 0]}},
        "decode": {"class_type": "VAEDecode", "inputs": {"samples": ["sample", 0], "vae": ["vae", 0]}},
        "save": {"class_type": "SaveImage", "inputs": {"images": ["decode", 0], "filename_prefix": prefix}},
    }
    graph["negative"] = {"class_type": "ConditioningZeroOut", "inputs": {"conditioning": ["positive", 0]}}
    graph["positive_ref"] = {"class_type": "ReferenceLatent", "inputs": {"conditioning": ["positive", 0], "latent": ["encode", 0]}}
    graph["negative_ref"] = {"class_type": "ReferenceLatent", "inputs": {"conditioning": ["negative", 0], "latent": ["encode", 0]}}
    graph["guider"] = {"class_type": "CFGGuider", "inputs": {"model": ["unet", 0], "positive": ["positive_ref", 0], "negative": ["negative_ref", 0], "cfg": cfg}}
    try:
        entry = queue_graph(context["base_url"], graph, context["server_log"], args.timeout)
        source = find_output(entry, "save", context["output_dir"], context["run_id"], ".png")
        destination = save_output(source, Path(args.output))
        return destination
    finally:
        (context["input_dir"] / input_name).unlink(missing_ok=True)


def task_flux2_inpaint(args, context: dict) -> Path:
    input_name = copy_input(Path(args.input), context["input_dir"], "flux", context["run_id"])
    prefix = f"realm_flux/inpaint_{context['run_id']}"
    seed = random_seed(args.seed)
    graph = {
        "load": {"class_type": "LoadImage", "inputs": {"image": input_name}},
        "unet": {"class_type": "UNETLoader", "inputs": {"unet_name": "flux-2-klein-4b-nvfp4.safetensors", "weight_dtype": "default"}},
        "clip": {"class_type": "CLIPLoader", "inputs": {"clip_name": "qwen_3_4b_fp4_flux2.safetensors", "type": "flux2", "device": "default"}},
        "vae": {"class_type": "VAELoader", "inputs": {"vae_name": "flux2-vae.safetensors"}},
        "encode": {"class_type": "VAEEncode", "inputs": {"pixels": ["load", 0], "vae": ["vae", 0]}},
        "masked": {"class_type": "SetLatentNoiseMask", "inputs": {"samples": ["encode", 0], "mask": ["load", 1]}},
        "positive": {"class_type": "CLIPTextEncode", "inputs": {"clip": ["clip", 0], "text": args.prompt}},
        "guidance": {"class_type": "FluxGuidance", "inputs": {"conditioning": ["positive", 0], "guidance": 4.0}},
        "negative": {"class_type": "ConditioningZeroOut", "inputs": {"conditioning": ["positive", 0]}},
        "sample": {"class_type": "KSampler", "inputs": {
            "model": ["unet", 0],
            "positive": ["guidance", 0],
            "negative": ["negative", 0],
            "latent_image": ["masked", 0],
            "seed": seed,
            "steps": args.steps,
            "cfg": args.cfg,
            "sampler_name": "euler",
            "scheduler": "simple",
            "denoise": args.denoise,
        }},
        "decode": {"class_type": "VAEDecode", "inputs": {"samples": ["sample", 0], "vae": ["vae", 0]}},
        "save": {"class_type": "SaveImage", "inputs": {"images": ["decode", 0], "filename_prefix": prefix}},
    }
    try:
        entry = queue_graph(context["base_url"], graph, context["server_log"], args.timeout)
        source = find_output(entry, "save", context["output_dir"], context["run_id"], ".png")
        destination = save_output(source, Path(args.output))
        return destination
    finally:
        (context["input_dir"] / input_name).unlink(missing_ok=True)


def task_flux2_photoreal(args, context: dict) -> Path:
    width = max(64, int(round(args.width / 16.0)) * 16)
    height = max(64, int(round(args.height / 16.0)) * 16)
    prefix = f"realm_flux/photoreal_{context['run_id']}"
    input_name = copy_input(Path(args.input), context["input_dir"], "flux", context["run_id"])
    seed = random_seed(args.seed)
    graph = {
        "load": {"class_type": "LoadImage", "inputs": {"image": input_name}},
        "scale": {"class_type": "ImageScale", "inputs": {"image": ["load", 0], "upscale_method": "lanczos", "width": width, "height": height, "crop": "center"}},
        "unet": {"class_type": "UNETLoader", "inputs": {"unet_name": "flux-2-klein-4b-nvfp4.safetensors", "weight_dtype": "default"}},
        "clip": {"class_type": "CLIPLoader", "inputs": {"clip_name": "qwen_3_4b_fp4_flux2.safetensors", "type": "flux2", "device": "default"}},
        "vae": {"class_type": "VAELoader", "inputs": {"vae_name": "flux2-vae.safetensors"}},
        "encode": {"class_type": "VAEEncode", "inputs": {"pixels": ["scale", 0], "vae": ["vae", 0]}},
        "positive": {"class_type": "CLIPTextEncode", "inputs": {"clip": ["clip", 0], "text": args.prompt}},
        "negative": {"class_type": "ConditioningZeroOut", "inputs": {"conditioning": ["positive", 0]}},
        "positive_ref": {"class_type": "ReferenceLatent", "inputs": {"conditioning": ["positive", 0], "latent": ["encode", 0]}},
        "negative_ref": {"class_type": "ReferenceLatent", "inputs": {"conditioning": ["negative", 0], "latent": ["encode", 0]}},
        "guider": {"class_type": "CFGGuider", "inputs": {"model": ["unet", 0], "positive": ["positive_ref", 0], "negative": ["negative_ref", 0], "cfg": args.cfg}},
        "noise": {"class_type": "RandomNoise", "inputs": {"noise_seed": seed}},
        "sampler": {"class_type": "KSamplerSelect", "inputs": {"sampler_name": "euler"}},
        "sigmas": {"class_type": "Flux2Scheduler", "inputs": {"steps": args.steps, "width": width, "height": height}},
        "split": {"class_type": "SplitSigmasDenoise", "inputs": {"sigmas": ["sigmas", 0], "denoise": args.denoise}},
        "sample": {"class_type": "SamplerCustomAdvanced", "inputs": {"noise": ["noise", 0], "guider": ["guider", 0], "sampler": ["sampler", 0], "sigmas": ["split", 1], "latent_image": ["encode", 0]}},
        "decode": {"class_type": "VAEDecode", "inputs": {"samples": ["sample", 0], "vae": ["vae", 0]}},
        "save": {"class_type": "SaveImage", "inputs": {"images": ["decode", 0], "filename_prefix": prefix}},
    }
    try:
        entry = queue_graph(context["base_url"], graph, context["server_log"], args.timeout)
        source = find_output(entry, "save", context["output_dir"], context["run_id"], ".png")
        destination = save_output(source, Path(args.output))
        return destination
    finally:
        (context["input_dir"] / input_name).unlink(missing_ok=True)


def task_ben3(args, context: dict) -> Path:
    input_name = copy_input(Path(args.input), context["input_dir"], "ben3", context["run_id"])
    prefix = f"realm_ben3/cut_{context['run_id']}"
    graph = {
        "load": {"class_type": "LoadImage", "inputs": {"image": input_name}},
        "model": {"class_type": "BEN3ModelLoaderT8", "inputs": {"bg_removal_name": "ben3_fp16.safetensors"}},
        "remove": {"class_type": "RemoveBackground", "inputs": {"bg_removal_model": ["model", 0], "image": ["load", 0], "resolution": 1024}},
        "invert": {"class_type": "InvertMask", "inputs": {"mask": ["remove", 0]}},
        "join": {"class_type": "JoinImageWithAlpha", "inputs": {"image": ["load", 0], "alpha": ["invert", 0]}},
        "save": {"class_type": "SaveImage", "inputs": {"images": ["join", 0], "filename_prefix": prefix}},
    }
    if args.mask:
        graph["mask_image"] = {"class_type": "MaskToImage", "inputs": {"mask": ["remove", 0]}}
        graph["save_mask"] = {"class_type": "SaveImage", "inputs": {"images": ["mask_image", 0], "filename_prefix": f"realm_ben3/mask_{context['run_id']}"}}
    try:
        entry = queue_graph(context["base_url"], graph, context["server_log"], args.timeout)
        source = find_output(entry, "save", context["output_dir"], context["run_id"], ".png")
        destination = save_output(source, Path(args.output))
        if args.mask:
            mask_source = find_output(entry, "save_mask", context["output_dir"], context["run_id"], ".png")
            from PIL import Image
            mask_destination = Path(args.mask).resolve()
            mask_destination.parent.mkdir(parents=True, exist_ok=True)
            with Image.open(mask_source) as image:
                image.convert("L").save(mask_destination)
        return destination
    finally:
        (context["input_dir"] / input_name).unlink(missing_ok=True)


def task_trellis2(args, context: dict) -> Path:
    input_name = copy_input(Path(args.input), context["input_dir"], "trellis2", context["run_id"])
    prefix = f"3d/realm_mesh_{context['run_id']}"
    seed = random_seed(args.seed)
    graph = {
        "load": {"class_type": "LoadImage", "inputs": {"image": input_name}},
        "vision": {"class_type": "CLIPVisionLoader", "inputs": {"clip_name": "dino_v3_vit_l.safetensors"}},
        "unet": {"class_type": "UNETLoader", "inputs": {
            "unet_name": "trellis_2_turbo_int8_convrot.safetensors",
            "weight_dtype": "default",
        }},
        "shape_vae": {"class_type": "VAELoader", "inputs": {"vae_name": "trellis_2_shape_vae_bf16.safetensors"}},
        "conditioning": {"class_type": "Trellis2Conditioning", "inputs": {
            "clip_vision_model": ["vision", 0],
            "image": ["load", 0],
        }},
        "cfg_override": {"class_type": "CFGOverride", "inputs": {
            "model": ["unet", 0],
            "cfg": 1.0,
            "start_percent": 0.667,
            "end_percent": 1.0,
        }},
        "rescale": {"class_type": "RescaleCFG", "inputs": {"model": ["cfg_override", 0], "multiplier": 0.7}},
        "sampling": {"class_type": "ModelSamplingSD3", "inputs": {"model": ["rescale", 0], "shift": 5.0}},
        "state": {"class_type": "EmptyTrellis2LatentStructure", "inputs": {"batch_size": 1}},
        "structure": {"class_type": "KSampler", "inputs": {
            "model": ["sampling", 0],
            "seed": seed,
            "steps": args.structure_steps,
            "cfg": args.structure_guidance_scale,
            "sampler_name": "euler",
            "scheduler": "normal",
            "positive": ["conditioning", 0],
            "negative": ["conditioning", 1],
            "latent_image": ["state", 0],
            "denoise": 1.0,
        }},
        "decode_structure": {"class_type": "VaeDecodeStructureTrellis2", "inputs": {
            "samples": ["structure", 0],
            "vae": ["shape_vae", 0],
            "resolution": "32",
        }},
        "shape_stage": {"class_type": "Trellis2ShapeStage", "inputs": {
            "positive": ["conditioning", 0],
            "negative": ["conditioning", 1],
            "voxel": ["decode_structure", 0],
        }},
        "shape_512": {"class_type": "KSampler", "inputs": {
            "model": ["unet", 0],
            "seed": seed,
            "steps": args.shape_steps,
            "cfg": 1.0,
            "sampler_name": "euler",
            "scheduler": "normal",
            "positive": ["shape_stage", 0],
            "negative": ["shape_stage", 1],
            "latent_image": ["shape_stage", 2],
            "denoise": 1.0,
        }},
        "decode_shape": {"class_type": "VaeDecodeShapeTrellis", "inputs": {
            "samples": ["shape_512", 0],
            "vae": ["shape_vae", 0],
        }},
        "fill_holes": {"class_type": "FillHoles", "inputs": {
            "max_perimeter": 0.03,
            "weld_epsilon_rel": 0.00001,
            "max_vertices": 16,
            "fill_chains": False,
            "mesh": ["decode_shape", 0],
        }},
        "weld": {"class_type": "WeldVertices", "inputs": {
            "epsilon_rel": 0.00001,
            "epsilon_abs": 0.0,
            "mesh": ["fill_holes", 0],
        }},
        "remesh": {"class_type": "RemeshMesh", "inputs": {
            "resolution": 512,
            "sign_mode": "solid",
            "sign_mode.fill": 20.0,
            "sign_mode.qef": False,
            "band": 1,
            "project_back": 0.0,
            "fix_poles": True,
            "smooth_iters": 6,
            "drop_small_components": 0.01,
            "precluster_max_verts": 20000000,
            "mesh": ["weld", 0],
        }},
        "decimate": {"class_type": "DecimateMesh", "inputs": {
            "target_face_count": args.target_face_count,
            "placement_mode": "midpoint",
            "mesh": ["remesh", 0],
        }},
        "save": {"class_type": "SaveGLB", "inputs": {"mesh": ["decimate", 0], "filename_prefix": prefix}},
    }
    try:
        entry = queue_graph(context["base_url"], graph, context["server_log"], args.timeout)
        source = find_output(entry, "save", context["output_dir"], context["run_id"], ".glb")
        destination = save_output(source, Path(args.output))
        return destination
    finally:
        (context["input_dir"] / input_name).unlink(missing_ok=True)


def task_gemma(args, context: dict) -> Path:
    input_name = None
    seed = random_seed(args.seed)
    graph = {
        "clip": {"class_type": "CLIPLoader", "inputs": {"clip_name": "gemma4_e2b_it_int8_convrot.safetensors", "type": "stable_diffusion", "device": "default"}},
        "generate": {"class_type": "TextGenerateV2", "inputs": {
            "clip": ["clip", 0],
            "prompt": args.prompt,
            "max_length": 4096,
            "sampling_mode": "on",
            "sampling_mode.temperature": 1.0,
            "sampling_mode.top_k": 64,
            "sampling_mode.top_p": 0.95,
            "sampling_mode.min_p": 0.0,
            "sampling_mode.repetition_penalty": 1.0,
            "sampling_mode.presence_penalty": 0.0,
            "sampling_mode.seed": seed,
            "thinking": bool(args.think),
            "use_default_template": True,
        }},
        "preview": {"class_type": "PreviewAny", "inputs": {"source": ["generate", 0]}},
    }
    if args.image:
        input_name = copy_input(Path(args.image), context["input_dir"], "gemma", context["run_id"])
        graph["load"] = {"class_type": "LoadImage", "inputs": {"image": input_name}}
        graph["generate"]["inputs"]["images.image1"] = ["load", 0]
    try:
        entry = queue_graph(context["base_url"], graph, context["server_log"], args.timeout)
        outputs = entry.get("outputs", {}).get("preview", {})
        text = outputs.get("text")
        if isinstance(text, (list, tuple)):
            text = text[0] if text else ""
        if not isinstance(text, str):
            text = "" if text is None else str(text)
        result_path = Path(args.output)
        result_path.parent.mkdir(parents=True, exist_ok=True)
        result_path.write_text(text, encoding="utf-8")
        return result_path
    finally:
        if input_name:
            (context["input_dir"] / input_name).unlink(missing_ok=True)


def task_stable_audio(args, context: dict) -> Path:
    checkpoint = "stable_audio_3_medium.safetensors" if args.kind == "music" else "stable_audio_3_small_sfx.safetensors"
    seconds = min(max(float(args.duration), 1.0), 180.0)
    prefix = f"realm_audio/audio_{context['run_id']}"
    seed = random_seed(args.seed)
    graph = {
        "checkpoint": {"class_type": "CheckpointLoaderSimple", "inputs": {"ckpt_name": checkpoint}},
        "clip": {"class_type": "CLIPLoader", "inputs": {"clip_name": "t5gemma_b_b_ul2.safetensors", "type": "stable_audio", "device": "default"}},
        "positive": {"class_type": "CLIPTextEncode", "inputs": {"clip": ["clip", 0], "text": args.prompt}},
        "negative": {"class_type": "ConditioningZeroOut", "inputs": {"conditioning": ["positive", 0]}},
        "latent": {"class_type": "EmptyLatentAudio", "inputs": {"seconds": seconds, "batch_size": 1}},
        "sample": {"class_type": "KSampler", "inputs": {"model": ["checkpoint", 0], "positive": ["positive", 0], "negative": ["negative", 0], "latent_image": ["latent", 0], "seed": seed, "steps": args.steps, "cfg": args.cfg, "sampler_name": "lcm", "scheduler": "simple", "denoise": 1.0}},
        "decode": {"class_type": "VAEDecodeAudio", "inputs": {"samples": ["sample", 0], "vae": ["checkpoint", 2]}},
        "save": {"class_type": "SaveAudio", "inputs": {"audio": ["decode", 0], "filename_prefix": prefix}},
    }
    entry = queue_graph(context["base_url"], graph, context["server_log"], args.timeout)
    source = find_output(entry, "save", context["output_dir"], context["run_id"], ".flac")
    destination = Path(args.output)
    write_audio(source, destination)
    return destination.resolve()


def task_qwen3_tts(args, context: dict) -> Path:
    language = args.language if args.language in QWEN_TTS_LANGUAGES else "Auto"
    instruction = args.instruction or "A clear, natural voice."
    seed = random_seed(args.seed)
    prefix = f"realm_tts/speech_{context['run_id']}"
    input_name = None
    if args.kind == "base":
        if not args.voice_ref:
            raise RuntimeError("Base voice model needs a voice reference file.")
        input_name = copy_input(Path(args.voice_ref), context["input_dir"], "tts", context["run_id"])
        graph = {
            "load": {"class_type": "LoadAudio", "inputs": {"audio": input_name}},
            "tts": {"class_type": "FB_Qwen3TTSVoiceClone", "inputs": {
                "target_text": args.text,
                "model_choice": "1.7B",
                "device": "auto",
                "precision": "bf16",
                "language": language,
                "ref_audio": ["load", 0],
                "ref_text": args.reference_text or "",
                "seed": seed,
                "max_new_tokens": 2048,
                "top_p": 0.8,
                "top_k": 20,
                "temperature": 1.0,
                "repetition_penalty": 1.05,
                "x_vector_only": not bool(args.reference_text and args.reference_text.strip()),
                "attention": "auto",
                "unload_model_after_generate": False,
                "custom_model_path": "Qwen3-TTS-12Hz-1.7B-Base",
            }},
            "save": {"class_type": "SaveAudio", "inputs": {"audio": ["tts", 0], "filename_prefix": prefix}},
        }
    else:
        graph = {
            "tts": {"class_type": "FB_Qwen3TTSVoiceDesign", "inputs": {
                "text": args.text,
                "instruct": instruction,
                "model_choice": "1.7B",
                "device": "auto",
                "precision": "bf16",
                "language": language,
                "seed": seed,
                "max_new_tokens": 2048,
                "top_p": 0.8,
                "top_k": 20,
                "temperature": 1.0,
                "repetition_penalty": 1.05,
                "attention": "auto",
                "unload_model_after_generate": False,
            }},
            "save": {"class_type": "SaveAudio", "inputs": {"audio": ["tts", 0], "filename_prefix": prefix}},
        }
    try:
        entry = queue_graph(context["base_url"], graph, context["server_log"], args.timeout)
        source = find_output(entry, "save", context["output_dir"], context["run_id"], ".flac")
        destination = Path(args.output)
        write_audio(source, destination)
        return destination.resolve()
    finally:
        if input_name:
            (context["input_dir"] / input_name).unlink(missing_ok=True)


def task_gameasset_tex(args, context: dict) -> Path:
    if not args.mesh:
        raise RuntimeError("GameAsset-Tex needs a mesh file.")
    if not args.reference_image:
        raise RuntimeError("GameAsset-Tex needs a reference image.")
    run_id = context["run_id"]
    input_dir = context["input_dir"]
    mesh_relative_name = copy_mesh_input(Path(args.mesh), input_dir, "gameasset_tex", run_id)
    reference_name = copy_input(Path(args.reference_image), input_dir, "gameasset_tex_ref", run_id)
    pbr_reference_name = copy_input(Path(args.pbr_reference_image), input_dir, "gameasset_tex_pbr_ref", run_id) if args.pbr_reference_image else None
    prefix = f"realm_gameasset_tex/texture_{run_id}"
    seed = random_seed(args.seed)
    graph = {
        "load_mesh": {"class_type": "UTXLoadMeshV2", "inputs": {
            "mesh_file": "(enter a custom path)",
            "file_path": mesh_relative_name,
            "copy_uvs": False,
            "blender_path": "",
        }},
        "unwrap": {"class_type": "UTXUnwrapMeshUVV25", "inputs": {
            "mesh": ["load_mesh", 0],
            "atlas_size": 1024,
            "uv_mode": "comfy_gpu",
            "padding": 8,
        }},
        "unet": {"class_type": "UNETLoader", "inputs": {"unet_name": "flux-2-klein-4b-nvfp4.safetensors", "weight_dtype": "default"}},
        "vae": {"class_type": "VAELoader", "inputs": {"vae_name": "flux2-vae.safetensors"}},
        "positive": {"class_type": "GameAssetTex4BEmptyConditioning", "inputs": {"empty_pos_file": "empty_pos_4b.pt"}},
        "load_ref": {"class_type": "LoadImage", "inputs": {"image": reference_name}},
        "prepare": {"class_type": "UTXPrepareTextureV25", "inputs": {
            "mesh": ["unwrap", 0],
            "reference": ["load_ref", 0],
            "mask": ["load_ref", 1],
            "alignment": "front",
            "mask_polarity": "background",
            "normal_mode": "auto_smooth",
            "normal_view_resolution": 1024,
            "camera_fit": "original",
            "image_margin_percent": 2.0,
            "image_padding_pixels": 8,
            "reference_zoom": 1.0,
        }},
        "generate_albedo": {"class_type": "UTXGenerateTextureViewsV23", "inputs": {
            "source": ["prepare", 0],
            "model": ["unet", 0],
            "vae": ["vae", 0],
            "positive": ["positive", 0],
            "lora_name": "gameasset_tex_4b_lora_comfy.safetensors",
            "lora_strength": 1.0,
            "decoder_name": "gameasset_tex_4b_decoder.pt",
            "task": "albedo",
            "view_resolution": args.resolution,
            "view_count": 12,
            "seed": seed,
            "steps": args.steps,
            "guidance": 4.0,
            "denoise": 1.0,
            "sparse_retention": 0.2,
            "attention": "comfy_default",
            "extra_angle_mode": "independent",
            "extra_denoise": 0.55,
            "extra_steps": args.steps,
            "tiled_decode": True,
            "fast_decode": True,
            "refine_denoise": 0.0,
            "refine_steps": 4,
        }},
        "bake_inputs": {"class_type": "UTXUltraTexBakeBridge", "inputs": {
            "albedo_setup": ["generate_albedo", 3],
            "albedo_views": ["generate_albedo", 0],
        }},
        "bake": {"class_type": "UltraTexBake", "inputs": {
            "prep": ["bake_inputs", 0],
            "prep_2": ["bake_inputs", 1],
            "albedo_views": ["bake_inputs", 2],
            "albedo_views_2": ["bake_inputs", 3],
            "views_2_use": "all",
            "texture_size": args.texture_size,
            "filename_prefix": prefix,
            "view_weight_power": 16.0,
            "best_view_mix": 0.5,
            "edge_feather_px": 6.0,
            "fusion": "two_band",
            "detail_sharpness": 32.0,
            "exposure_match": True,
            "hole_fill": "nearest",
            "views_2_weight": 1.0,
        }},
    }
    if pbr_reference_name:
        graph["load_pbr_ref"] = {"class_type": "LoadImage", "inputs": {"image": pbr_reference_name}}
        graph["prepare_pbr"] = {"class_type": "UTXPrepareTextureV25", "inputs": {
            "mesh": ["unwrap", 0],
            "reference": ["load_pbr_ref", 0],
            "mask": ["load_pbr_ref", 1],
            "alignment": "front",
            "mask_polarity": "background",
            "normal_mode": "auto_smooth",
            "normal_view_resolution": 1024,
            "camera_fit": "original",
            "image_margin_percent": 2.0,
            "image_padding_pixels": 8,
            "reference_zoom": 1.0,
        }}
        graph["generate_pbr"] = {"class_type": "UTXGenerateTextureViewsV23", "inputs": {
            "source": ["prepare_pbr", 0],
            "model": ["unet", 0],
            "vae": ["vae", 0],
            "positive": ["positive", 0],
            "lora_name": "gameasset_tex_4b_lora_comfy.safetensors",
            "lora_strength": 1.0,
            "decoder_name": "gameasset_tex_4b_decoder.pt",
            "task": "mr",
            "view_resolution": args.pbr_resolution,
            "view_count": 6,
            "seed": seed,
            "steps": 2,
            "guidance": 4.0,
            "denoise": 1.0,
            "sparse_retention": 0.2,
            "attention": "ultratex_sparse",
            "extra_angle_mode": "guided",
            "extra_denoise": 0.55,
            "extra_steps": args.steps,
            "tiled_decode": True,
            "fast_decode": True,
            "refine_denoise": 0.0,
            "refine_steps": 4,
        }}
        graph["bake_inputs"]["inputs"]["mr_views"] = ["generate_pbr", 0]
        graph["bake"]["inputs"]["metallic_roughness_views"] = ["bake_inputs", 4]
    try:
        entry = queue_graph(context["base_url"], graph, context["server_log"], args.timeout)
        source = find_output(entry, "bake", context["output_dir"], run_id, ".glb")
        destination = save_output(source, Path(args.output))
        return destination
    finally:
        for name in (mesh_relative_name, reference_name, pbr_reference_name):
            if name:
                (input_dir / name).unlink(missing_ok=True)

def task_chimera_animate(args, context: dict) -> Path:
    if not args.mesh:
        raise RuntimeError("Chimera animation requires --mesh")
    mesh_relative_name = copy_mesh_input(Path(args.mesh), context["input_dir"], "chimera", context["run_id"])
    seed = random_seed(args.seed)
    clip_name = "".join(character if character.isalnum() or character in "_-" else "_" for character in (args.clip_name or "motion")) or "motion"
    graph = {
        "creature": {"class_type": "ChimeraLoadCreature", "inputs": {
            "model_file": mesh_relative_name,
            "start_action": "",
            "start_frame": 0,
            "grounded": False,
            "auto_rig": True,
            "split_screen": False,
        }},
        "unet": {"class_type": "UNETLoader", "inputs": {
            "unet_name": "ltx-2.5-22b-distilled-transformer-nvfp4.safetensors",
            "weight_dtype": "default",
        }},
        "vae": {"class_type": "VAELoader", "inputs": {"vae_name": "ltx-2.5-video-vae-bf16.safetensors"}},
        "avae": {"class_type": "VAELoader", "inputs": {"vae_name": "ltx-2.5-audio-vae-bf16.safetensors"}},
        "clip": {"class_type": "CLIPLoader", "inputs": {
            "clip_name": "gemma4-12b-with-proj-ltx-2.5-comfy-int8-convrot.safetensors",
            "type": "ltxv",
        }},
        "pre": {"class_type": "LTXVPreprocess", "inputs": {"image": ["creature", 1], "img_compression": 18}},
        "rw_clip": {"class_type": "CLIPLoader", "inputs": {
            "clip_name": "qwen3.8_27b_w4a8.safetensors",
            "type": "stable_diffusion",
        }},
        "rw_sys": {"class_type": "PrimitiveStringMultiline", "inputs": {
            "value": "You write action descriptions for an image-to-video model that animates a 3D character or creature. The image is the first frame of the video. Rewrite the user's action as two to four plain sentences that preserve the requested action, sequence, pace, intensity and number of repetitions; describe only visible body parts and which direction each moves; default to one clear controlled action that returns to the starting pose unless the user specifies otherwise; keep the subject in the same spot and facing the same way; do not mention cameras, views, backgrounds or style. Start with the subject's name or \"The creature\". Output only the description.",
        }},
        "rewrite": {"class_type": "TextGenerate", "inputs": {
            "clip": ["rw_clip", 0],
            "prompt": f"Action: {args.prompt}",
            "image": ["creature", 1],
            "max_length": 400,
            "sampling_mode": "off",
            "system_prompt": ["rw_sys", 0],
        }},
        "framing": {"class_type": "PrimitiveStringMultiline", "inputs": {
            "value": "{action} Side view, static locked camera, plain studio background, 3D render.",
        }},
        "prompt": {"class_type": "StringReplace", "inputs": {"string": ["framing", 0], "find": "{action}", "replace": ["rewrite", 0]}},
        "pos": {"class_type": "CLIPTextEncode", "inputs": {"text": ["prompt", 0], "clip": ["clip", 0]}},
        "neg": {"class_type": "CLIPTextEncode", "inputs": {
            "text": "blurry, low quality, camera motion, camera shake, zoom, background change, extra limbs, extra wings, extra heads, deformed anatomy, morphing, text, watermark",
            "clip": ["clip", 0],
        }},
        "cond": {"class_type": "LTXVConditioning", "inputs": {"positive": ["pos", 0], "negative": ["neg", 0], "frame_rate": 24}},
        "size": {"class_type": "GetImageSize", "inputs": {"image": ["creature", 1]}},
        "lat": {"class_type": "EmptyLTXVLatentVideo", "inputs": {"width": ["size", 0], "height": ["size", 1], "length": 97, "batch_size": 1}},
        "g0": {"class_type": "LTXVAddGuide", "inputs": {
            "positive": ["cond", 0], "negative": ["cond", 1], "vae": ["vae", 0], "latent": ["lat", 0], "image": ["pre", 0],
            "frame_idx": 0, "strength": 1.0,
        }},
        "g1": {"class_type": "LTXVAddGuide", "inputs": {
            "positive": ["g0", 0], "negative": ["g0", 1], "vae": ["vae", 0], "latent": ["g0", 2], "image": ["pre", 0],
            "frame_idx": -1, "strength": 0.3,
        }},
        "alat": {"class_type": "LTXVEmptyLatentAudio", "inputs": {"frames_number": 97, "frame_rate": 24, "batch_size": 1, "audio_vae": ["avae", 0]}},
        "av": {"class_type": "LTXVConcatAVLatent", "inputs": {"video_latent": ["g1", 2], "audio_latent": ["alat", 0]}},
        "guider": {"class_type": "LTXVDualCFGGuider", "inputs": {"model": ["unet", 0], "positive": ["g1", 0], "negative": ["g1", 1], "video_cfg": 1, "audio_cfg": 1}},
        "noise": {"class_type": "RandomNoise", "inputs": {"noise_seed": seed}},
        "sampler": {"class_type": "SamplerEulerAncestral", "inputs": {"eta": 0, "s_noise": 1}},
        "sigmas": {"class_type": "ManualSigmas", "inputs": {"sigmas": "1.0, 0.99375, 0.9875, 0.98125, 0.975, 0.909375, 0.725, 0.421875, 0.0"}},
        "sample": {"class_type": "SamplerCustomAdvanced", "inputs": {
            "noise": ["noise", 0], "guider": ["guider", 0], "sampler": ["sampler", 0], "sigmas": ["sigmas", 0], "latent_image": ["av", 0],
        }},
        "sep": {"class_type": "LTXVSeparateAVLatent", "inputs": {"av_latent": ["sample", 1]}},
        "crop": {"class_type": "LTXVCropGuides", "inputs": {"positive": ["g1", 0], "negative": ["g1", 1], "latent": ["sep", 0]}},
        "dec": {"class_type": "VAEDecodeTiled", "inputs": {
            "samples": ["crop", 2], "vae": ["vae", 0], "tile_size": 512, "overlap": 64, "temporal_size": 64, "temporal_overlap": 16,
        }},
        "video": {"class_type": "CreateVideo", "inputs": {"images": ["dec", 0], "fps": 24}},
        "capture": {"class_type": "ChimeraCaptureMotion", "inputs": {"run": ["creature", 0], "video": ["video", 0]}},
        "cleanup": {"class_type": "ChimeraCleanupMotion", "inputs": {"run": ["capture", 0], "loop": True}},
        "export": {"class_type": "ChimeraExportAnimation", "inputs": {"run": ["cleanup", 0], "clip_name": clip_name}},
    }
    try:
        entry = queue_graph(context["base_url"], graph, context["server_log"], args.timeout)
        source = history_file(entry, "export", context["output_dir"], ".glb")
        if source is None:
            matches = sorted(context["output_dir"].rglob(f"*{clip_name}*.glb"), key=lambda p: p.stat().st_mtime, reverse=True)
            source = matches[0] if matches else None
        if source is None or not source.exists():
            raise RuntimeError(f"Chimera finished but no .glb animation output was found for clip {clip_name}")
        return save_output(source, Path(args.output))
    finally:
        (context["input_dir"] / mesh_relative_name).unlink(missing_ok=True)


def build_parser() -> argparse.ArgumentParser:
    parser = argparse.ArgumentParser(description="Run Realm generation tasks through a shared ComfyUI server.")
    parser.add_argument("--task", required=True, choices=["flux2", "flux2_edit", "flux2_inpaint", "flux2_photoreal", "ben3", "trellis2", "gemma", "stable_audio", "qwen3_tts", "gameasset_tex", "chimera_animate"])
    parser.add_argument("--base-url", required=True)
    parser.add_argument("--input-dir", required=True)
    parser.add_argument("--output-dir", required=True)
    parser.add_argument("--server-log", default="")
    parser.add_argument("--timeout", type=float, default=1800.0)

    parser.add_argument("--prompt", default="")
    parser.add_argument("--output", required=True)
    parser.add_argument("--seed", type=int, default=-1)
    parser.add_argument("--width", type=int, default=1024)
    parser.add_argument("--height", type=int, default=1024)
    parser.add_argument("--steps", type=int, default=4)
    parser.add_argument("--cfg", type=float, default=1.0)
    parser.add_argument("--denoise", type=float, default=0.65)

    parser.add_argument("--input", default="")
    parser.add_argument("--mask", default="")
    parser.add_argument("--resolution", type=int, default=1024)

    parser.add_argument("--structure-steps", type=int, default=12)
    parser.add_argument("--structure-guidance-scale", type=float, default=7.5)
    parser.add_argument("--shape-steps", type=int, default=4)
    parser.add_argument("--target-resolution", type=int, default=1024)
    parser.add_argument("--target-face-count", type=int, default=10000)

    parser.add_argument("--image", default="")
    parser.add_argument("--think", action="store_true")

    parser.add_argument("--kind", default="sfx")
    parser.add_argument("--duration", type=float, default=5.0)

    parser.add_argument("--text", default="")
    parser.add_argument("--instruction", default="")
    parser.add_argument("--voice-ref", default="")
    parser.add_argument("--reference-text", default="")
    parser.add_argument("--language", default="English")
    parser.add_argument("--mesh", default="")
    parser.add_argument("--clip-name", default="motion")
    parser.add_argument("--reference-image", default="")
    parser.add_argument("--pbr-reference-image", default="")
    parser.add_argument("--pbr-resolution", type=int, default=512)
    parser.add_argument("--texture-size", type=int, default=1024)
    return parser


def main() -> int:
    parser = build_parser()
    args = parser.parse_args()
    if args.timeout <= 0:
        args.timeout = 1800.0
    input_dir = Path(args.input_dir)
    output_dir = Path(args.output_dir)
    input_dir.mkdir(parents=True, exist_ok=True)
    output_dir.mkdir(parents=True, exist_ok=True)
    server_log = Path(args.server_log) if args.server_log else output_dir / "missing_server.log"
    context = {
        "base_url": args.base_url.rstrip("/"),
        "input_dir": input_dir,
        "output_dir": output_dir,
        "server_log": server_log,
        "run_id": uuid.uuid4().hex[:12],
    }
    handlers = {
        "flux2": task_flux2,
        "flux2_edit": task_flux2_edit,
        "flux2_inpaint": task_flux2_inpaint,
        "flux2_photoreal": task_flux2_photoreal,
        "ben3": task_ben3,
        "trellis2": task_trellis2,
        "gemma": task_gemma,
        "stable_audio": task_stable_audio,
        "qwen3_tts": task_qwen3_tts,
        "gameasset_tex": task_gameasset_tex,
        "chimera_animate": task_chimera_animate,
    }
    try:
        destination = handlers[args.task](args, context)
        log(f"Saved output to {destination}")
        return 0
    except Exception as error:
        print(f"Error: {error}", file=sys.stderr, flush=True)
        return 1


if __name__ == "__main__":
    sys.exit(main())
