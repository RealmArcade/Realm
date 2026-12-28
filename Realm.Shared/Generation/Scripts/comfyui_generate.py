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

QWEN_EDIT_SIGMAS = "1.0, 0.978453, 0.95418, 0.926626, 0.89508, 0.845148, 0.704534, 0.414568, 0.0"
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
    graph = {
        "unet": {"class_type": "UNETLoader", "inputs": {"unet_name": "flux-2-klein-9b-nvfp4.safetensors", "weight_dtype": "default"}},
        "clip": {"class_type": "CLIPLoader", "inputs": {"clip_name": "qwen_3_8b_fp4mixed.safetensors", "type": "flux2", "device": "default"}},
        "vae": {"class_type": "VAELoader", "inputs": {"vae_name": "flux2-vae.safetensors"}},
        "positive": {"class_type": "CLIPTextEncode", "inputs": {"clip": ["clip", 0], "text": args.prompt}},
        "noise": {"class_type": "RandomNoise", "inputs": {"noise_seed": random_seed(args.seed)}},
        "sampler": {"class_type": "KSamplerSelect", "inputs": {"sampler_name": "euler"}},
        "sigmas": {"class_type": "Flux2Scheduler", "inputs": {"steps": args.steps, "width": width, "height": height}},
        "latent": {"class_type": "EmptyFlux2LatentImage", "inputs": {"width": width, "height": height, "batch_size": 1}},
        "sample": {"class_type": "SamplerCustomAdvanced", "inputs": {"noise": ["noise", 0], "guider": ["guider", 0], "sampler": ["sampler", 0], "sigmas": ["sigmas", 0], "latent_image": ["latent", 0]}},
        "decode": {"class_type": "VAEDecode", "inputs": {"samples": ["sample", 0], "vae": ["vae", 0]}},
        "save": {"class_type": "SaveImage", "inputs": {"images": ["decode", 0], "filename_prefix": prefix}},
    }
    if abs(cfg - 1.0) > 0.0001:
        graph["negative"] = {"class_type": "CLIPTextEncode", "inputs": {"clip": ["clip", 0], "text": args.negative or ""}}
    else:
        graph["negative"] = {"class_type": "ConditioningZeroOut", "inputs": {"conditioning": ["positive", 0]}}
    graph["guider"] = {"class_type": "CFGGuider", "inputs": {"model": ["unet", 0], "positive": ["positive", 0], "negative": ["negative", 0], "cfg": cfg}}
    entry = queue_graph(context["base_url"], graph, context["server_log"], args.timeout)
    source = find_output(entry, "save", context["output_dir"], context["run_id"], ".png")
    destination = save_output(source, Path(args.output))
    source.unlink(missing_ok=True)
    return destination


def task_flux2_edit(args, context: dict) -> Path:
    cfg = args.cfg
    prefix = f"realm_flux/edit_{context['run_id']}"
    input_name = copy_input(Path(args.input), context["input_dir"], "flux", context["run_id"])
    graph = {
        "load": {"class_type": "LoadImage", "inputs": {"image": input_name}},
        "scale": {"class_type": "ImageScaleToTotalPixels", "inputs": {"image": ["load", 0], "upscale_method": "lanczos", "megapixels": 1.0, "resolution_steps": 16}},
        "size": {"class_type": "GetImageSize", "inputs": {"image": ["scale", 0]}},
        "unet": {"class_type": "UNETLoader", "inputs": {"unet_name": "flux-2-klein-9b-nvfp4.safetensors", "weight_dtype": "default"}},
        "clip": {"class_type": "CLIPLoader", "inputs": {"clip_name": "qwen_3_8b_fp4mixed.safetensors", "type": "flux2", "device": "default"}},
        "vae": {"class_type": "VAELoader", "inputs": {"vae_name": "flux2-vae.safetensors"}},
        "encode": {"class_type": "VAEEncode", "inputs": {"pixels": ["scale", 0], "vae": ["vae", 0]}},
        "positive": {"class_type": "CLIPTextEncode", "inputs": {"clip": ["clip", 0], "text": args.prompt}},
        "noise": {"class_type": "RandomNoise", "inputs": {"noise_seed": random_seed(args.seed)}},
        "sampler": {"class_type": "KSamplerSelect", "inputs": {"sampler_name": "euler"}},
        "sigmas": {"class_type": "Flux2Scheduler", "inputs": {"steps": args.steps, "width": ["size", 0], "height": ["size", 1]}},
        "latent": {"class_type": "EmptyFlux2LatentImage", "inputs": {"width": ["size", 0], "height": ["size", 1], "batch_size": 1}},
        "sample": {"class_type": "SamplerCustomAdvanced", "inputs": {"noise": ["noise", 0], "guider": ["guider", 0], "sampler": ["sampler", 0], "sigmas": ["sigmas", 0], "latent_image": ["latent", 0]}},
        "decode": {"class_type": "VAEDecode", "inputs": {"samples": ["sample", 0], "vae": ["vae", 0]}},
        "save": {"class_type": "SaveImage", "inputs": {"images": ["decode", 0], "filename_prefix": prefix}},
    }
    if abs(cfg - 1.0) > 0.0001:
        graph["negative"] = {"class_type": "CLIPTextEncode", "inputs": {"clip": ["clip", 0], "text": args.negative or ""}}
    else:
        graph["negative"] = {"class_type": "ConditioningZeroOut", "inputs": {"conditioning": ["positive", 0]}}
    graph["positive_ref"] = {"class_type": "ReferenceLatent", "inputs": {"conditioning": ["positive", 0], "latent": ["encode", 0]}}
    graph["negative_ref"] = {"class_type": "ReferenceLatent", "inputs": {"conditioning": ["negative", 0], "latent": ["encode", 0]}}
    graph["guider"] = {"class_type": "CFGGuider", "inputs": {"model": ["unet", 0], "positive": ["positive_ref", 0], "negative": ["negative_ref", 0], "cfg": cfg}}
    try:
        entry = queue_graph(context["base_url"], graph, context["server_log"], args.timeout)
        source = find_output(entry, "save", context["output_dir"], context["run_id"], ".png")
        destination = save_output(source, Path(args.output))
        source.unlink(missing_ok=True)
        return destination
    finally:
        (context["input_dir"] / input_name).unlink(missing_ok=True)


def task_qwen_edit(args, context: dict) -> Path:
    input_name = copy_input(Path(args.input), context["input_dir"], "qwen", context["run_id"])
    prefix = f"realm_qwen/edit_{context['run_id']}"
    graph = {
        "unet": {"class_type": "UNETLoader", "inputs": {"unet_name": "qwen_image_2.1_turbo_nvfp4_BdB_SR.safetensors", "weight_dtype": "default"}},
        "clip": {"class_type": "CLIPLoader", "inputs": {"clip_name": "qwen3vl_8b_turbo_nvfp4.safetensors", "type": "qwen_image", "device": "default"}},
        "vae": {"class_type": "VAELoader", "inputs": {"vae_name": "qwen_image_2.1_vae_bf16.safetensors"}},
        "load": {"class_type": "LoadImage", "inputs": {"image": input_name}},
        "encode": {"class_type": "TextEncodeQwenImage21", "inputs": {"clip": ["clip", 0], "prompt": args.prompt, "negative_prompt": "", "vae": ["vae", 0], "resolution": args.resolution, "images.image_1": ["load", 0]}},
        "guider": {"class_type": "BasicGuider", "inputs": {"model": ["unet", 0], "conditioning": ["encode", 0]}},
        "noise": {"class_type": "RandomNoise", "inputs": {"noise_seed": random_seed(args.seed)}},
        "sampler": {"class_type": "KSamplerSelect", "inputs": {"sampler_name": "euler"}},
        "sigmas": {"class_type": "ManualSigmas", "inputs": {"sigmas": QWEN_EDIT_SIGMAS}},
        "sample": {"class_type": "SamplerCustomAdvanced", "inputs": {"noise": ["noise", 0], "guider": ["guider", 0], "sampler": ["sampler", 0], "sigmas": ["sigmas", 0], "latent_image": ["encode", 2]}},
        "decode": {"class_type": "VAEDecode", "inputs": {"samples": ["sample", 0], "vae": ["vae", 0]}},
        "save": {"class_type": "SaveImage", "inputs": {"images": ["decode", 0], "filename_prefix": prefix}},
    }
    try:
        entry = queue_graph(context["base_url"], graph, context["server_log"], args.timeout)
        source = find_output(entry, "save", context["output_dir"], context["run_id"], ".png")
        return save_output(source, Path(args.output))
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
            mask_source.unlink(missing_ok=True)
        return destination
    finally:
        (context["input_dir"] / input_name).unlink(missing_ok=True)


def task_hunyuan3d(args, context: dict) -> Path:
    input_name = copy_input(Path(args.input), context["input_dir"], "hunyuan", context["run_id"])
    prefix = f"3d/realm_mesh_{context['run_id']}"
    graph = {
        "checkpoint": {"class_type": "ImageOnlyCheckpointLoader", "inputs": {"ckpt_name": "hunyuan_3d_v2.1.safetensors"}},
        "load": {"class_type": "LoadImage", "inputs": {"image": input_name}},
        "vision": {"class_type": "CLIPVisionEncode", "inputs": {"clip_vision": ["checkpoint", 1], "image": ["load", 0], "crop": "center"}},
        "conditioning": {"class_type": "Hunyuan3Dv2Conditioning", "inputs": {"clip_vision_output": ["vision", 0]}},
        "sampling": {"class_type": "ModelSamplingAuraFlow", "inputs": {"model": ["checkpoint", 0], "shift": 1.0, "sampling": "flow"}},
        "latent": {"class_type": "EmptyLatentHunyuan3Dv2", "inputs": {"resolution": 4096, "batch_size": 1}},
        "sample": {"class_type": "KSampler", "inputs": {"model": ["sampling", 0], "positive": ["conditioning", 0], "negative": ["conditioning", 1], "latent_image": ["latent", 0], "seed": random_seed(args.seed), "steps": args.steps, "cfg": args.guidance_scale, "sampler_name": "euler", "scheduler": "normal", "denoise": 1.0}},
        "decode": {"class_type": "VAEDecodeHunyuan3D", "inputs": {"samples": ["sample", 0], "vae": ["checkpoint", 2], "num_chunks": 8000, "octree_resolution": args.octree_resolution}},
        "voxel": {"class_type": "VoxelToMesh", "inputs": {"voxel": ["decode", 0], "algorithm": "surface net", "threshold": 0.6}},
        "save": {"class_type": "SaveGLB", "inputs": {"mesh": ["voxel", 0], "filename_prefix": prefix}},
    }
    try:
        entry = queue_graph(context["base_url"], graph, context["server_log"], args.timeout)
        source = find_output(entry, "save", context["output_dir"], context["run_id"], ".glb")
        destination = save_output(source, Path(args.output))
        source.unlink(missing_ok=True)
    finally:
        (context["input_dir"] / input_name).unlink(missing_ok=True)

    if args.target_face_count > 0:
        import trimesh
        mesh = trimesh.load(str(destination), force="mesh")
        original_faces = len(mesh.faces)
        if original_faces > args.target_face_count:
            mesh = mesh.simplify_quadric_decimation(face_count=args.target_face_count)
            mesh.export(str(destination), file_type="glb")
            log(f"Decimated mesh from {original_faces} to {len(mesh.faces)} faces")
        else:
            log(f"Mesh has {original_faces} faces")
    return destination


def task_gemma(args, context: dict) -> Path:
    input_name = None
    graph = {
        "clip": {"class_type": "CLIPLoader", "inputs": {"clip_name": "gemma4_e4b_it_int8_convrot.safetensors", "type": "stable_diffusion", "device": "default"}},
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
            "sampling_mode.seed": random_seed(args.seed),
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
    graph = {
        "checkpoint": {"class_type": "CheckpointLoaderSimple", "inputs": {"ckpt_name": checkpoint}},
        "clip": {"class_type": "CLIPLoader", "inputs": {"clip_name": "t5gemma_b_b_ul2.safetensors", "type": "stable_audio", "device": "default"}},
        "positive": {"class_type": "CLIPTextEncode", "inputs": {"clip": ["clip", 0], "text": args.prompt}},
        "negative": {"class_type": "CLIPTextEncode", "inputs": {"clip": ["clip", 0], "text": args.negative or ""}},
        "latent": {"class_type": "EmptyLatentAudio", "inputs": {"seconds": seconds, "batch_size": 1}},
        "sample": {"class_type": "KSampler", "inputs": {"model": ["checkpoint", 0], "positive": ["positive", 0], "negative": ["negative", 0], "latent_image": ["latent", 0], "seed": random_seed(args.seed), "steps": args.steps, "cfg": args.cfg, "sampler_name": "lcm", "scheduler": "simple", "denoise": 1.0}},
        "decode": {"class_type": "VAEDecodeAudio", "inputs": {"samples": ["sample", 0], "vae": ["checkpoint", 2]}},
        "save": {"class_type": "SaveAudio", "inputs": {"audio": ["decode", 0], "filename_prefix": prefix}},
    }
    entry = queue_graph(context["base_url"], graph, context["server_log"], args.timeout)
    source = find_output(entry, "save", context["output_dir"], context["run_id"], ".flac")
    destination = Path(args.output)
    write_audio(source, destination)
    source.unlink(missing_ok=True)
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
        source.unlink(missing_ok=True)
        return destination.resolve()
    finally:
        if input_name:
            (context["input_dir"] / input_name).unlink(missing_ok=True)


def copy_ultratex_mesh(path: Path, input_dir: Path, run_id: str) -> str:
    if not path.exists():
        raise RuntimeError(f"Mesh file not found: {path}")
    if path.suffix.lower() not in {".glb", ".gltf", ".obj", ".fbx", ".stl"}:
        raise RuntimeError(f"Unsupported mesh format: {path.suffix}")
    mesh_input_dir = input_dir / "3d"
    mesh_input_dir.mkdir(parents=True, exist_ok=True)
    name = f"realm_ultratex_{run_id}{path.suffix.lower()}"
    shutil.copyfile(path, mesh_input_dir / name)
    return f"3d/{name}"


def prepare_ultratex_reference(reference_path: Path, resolution: int, input_dir: Path, run_id: str, label: str) -> tuple[str, str]:
    from PIL import Image
    if not reference_path.exists():
        raise RuntimeError(f"Reference image not found: {reference_path}")
    source = Image.open(reference_path).convert("RGBA")
    scale = min(resolution / max(source.width, 1), resolution / max(source.height, 1))
    target_width = max(1, int(round(source.width * scale)))
    target_height = max(1, int(round(source.height * scale)))
    resized = source.resize((target_width, target_height), Image.Resampling.LANCZOS)
    offset_x = (resolution - target_width) // 2
    offset_y = (resolution - target_height) // 2
    canvas = Image.new("RGB", (resolution, resolution), (255, 255, 255))
    canvas.paste(resized.convert("RGB"), (offset_x, offset_y))
    alpha = resized.getchannel("A")
    alpha_bytes = alpha.tobytes()
    mask_bytes = bytes(255 if value > 8 else 0 for value in alpha_bytes)
    mask_small = Image.frombytes("L", alpha.size, mask_bytes)
    mask_canvas = Image.new("L", (resolution, resolution), 0)
    mask_canvas.paste(mask_small, (offset_x, offset_y))
    rgb_name = f"realm_ultratex_{label}_{run_id}.png"
    mask_name = f"realm_ultratex_mask_{label}_{run_id}.png"
    canvas.save(input_dir / rgb_name, format="PNG")
    mask_canvas.save(input_dir / mask_name, format="PNG")
    return rgb_name, mask_name


def task_ultratex(args, context: dict) -> Path:
    if not args.mesh:
        raise RuntimeError("UltraTex needs a mesh file.")
    if not args.reference_image:
        raise RuntimeError("UltraTex needs a reference image.")
    if not args.relight_image:
        raise RuntimeError("UltraTex needs a relight reference image.")
    run_id = context["run_id"]
    input_dir = context["input_dir"]
    mesh_relative_name = copy_ultratex_mesh(Path(args.mesh), input_dir, run_id)
    reference_rgb_name, reference_mask_name = prepare_ultratex_reference(Path(args.reference_image), args.resolution, input_dir, run_id, "albedo")
    relight_rgb_name, relight_mask_name = prepare_ultratex_reference(Path(args.relight_image), args.pbr_resolution, input_dir, run_id, "pbr")
    prefix = f"realm_ultratex/texture_{run_id}"
    seed = random_seed(args.seed)
    graph = {
        "1": {"class_type": "UNETLoader", "inputs": {"unet_name": "flux-2-klein-9b-nvfp4.safetensors", "weight_dtype": "default"}},
        "2": {"class_type": "BlockSparseAttention", "inputs": {"model": ["1", 0], "selection": "sla", "selection.keep_percent": 20, "start_percent": 0.0, "end_percent": 1.0, "dense_blocks": "", "min_tokens": 12288, "extra_tokens": 256, "sink_conditioning": "exact_kv_and_rows", "verbose": False}},
        "4": {"class_type": "LoraLoaderModelOnly", "inputs": {"model": ["2", 0], "lora_name": "ultratex_flux2_klein_9b_albedo_lora_bf16.safetensors", "strength_model": 1.0}},
        "30": {"class_type": "LoraLoaderModelOnly", "inputs": {"model": ["2", 0], "lora_name": "ultratex_flux2_klein_9b_metallic_roughness_lora_bf16.safetensors", "strength_model": 1.0}},
        "5": {"class_type": "VAELoader", "inputs": {"vae_name": "ultratex_flux2_vae_fp32.safetensors"}},
        "6": {"class_type": "ConditioningLoader", "inputs": {"conditioning_name": "flux-2-klein-9b_empty_prompt.safetensors"}},
        "7": {"class_type": "Load3DAdvanced", "inputs": {"model_file": mesh_relative_name, "viewport_state": {}, "width": args.resolution, "height": args.resolution}},
        "8": {"class_type": "Get3DComponents", "inputs": {"model_3d": ["7", 0]}},
        "20": {"class_type": "UnwrapMesh", "inputs": {"mesh": ["8", 0], "segmenter": "pec", "resolution": args.texture_size, "padding": 1, "weld_distance": 0.0}},
        "9": {"class_type": "CreateCameraOrbit", "inputs": {"camera_info": ["8", 0], "count": 4, "yaw": 360.0, "pitch": 0.0, "poles": "top and bottom"}},
        "10": {"class_type": "RenderMesh", "inputs": {"mesh": ["20", 0], "mode": "world normal", "width": args.resolution, "height": args.resolution, "background": "#ffffff", "camera_info": ["9", 0]}},
        "11": {"class_type": "LoadImage", "inputs": {"image": reference_rgb_name}},
        "12": {"class_type": "LoadImage", "inputs": {"image": reference_mask_name}},
        "13": {"class_type": "ImageToMask", "inputs": {"image": ["12", 0], "channel": "red"}},
        "14": {"class_type": "UltraTexConditioning", "inputs": {"conditioning": ["6", 0], "vae": ["5", 0], "normals": ["10", 0], "masks": ["10", 1], "reference": ["11", 0], "reference_mask": ["13", 0], "extra_views": "off"}},
        "15": {"class_type": "EmptyFlux2LatentImage", "inputs": {"width": args.resolution, "height": args.resolution, "batch_size": 6}},
        "16": {"class_type": "KSampler", "inputs": {"model": ["4", 0], "positive": ["14", 0], "negative": ["14", 0], "latent_image": ["15", 0], "seed": seed, "steps": args.steps, "cfg": 1.0, "sampler_name": "euler", "scheduler": "simple", "denoise": 1.0}},
        "17": {"class_type": "VAEDecode", "inputs": {"samples": ["16", 0], "vae": ["5", 0]}},
        "31": {"class_type": "RenderMesh", "inputs": {"mesh": ["20", 0], "mode": "world normal", "width": args.pbr_resolution, "height": args.pbr_resolution, "background": "#ffffff", "camera_info": ["9", 0]}},
        "32": {"class_type": "LoadImage", "inputs": {"image": relight_rgb_name}},
        "33": {"class_type": "LoadImage", "inputs": {"image": relight_mask_name}},
        "34": {"class_type": "ImageToMask", "inputs": {"image": ["33", 0], "channel": "red"}},
        "35": {"class_type": "UltraTexConditioning", "inputs": {"conditioning": ["6", 0], "vae": ["5", 0], "normals": ["31", 0], "masks": ["31", 1], "reference": ["32", 0], "reference_mask": ["34", 0], "extra_views": "off"}},
        "36": {"class_type": "EmptyFlux2LatentImage", "inputs": {"width": args.pbr_resolution, "height": args.pbr_resolution, "batch_size": 6}},
        "37": {"class_type": "KSampler", "inputs": {"model": ["30", 0], "positive": ["35", 0], "negative": ["35", 0], "latent_image": ["36", 0], "seed": seed, "steps": args.steps, "cfg": 1.0, "sampler_name": "euler", "scheduler": "simple", "denoise": 1.0}},
        "38": {"class_type": "VAEDecode", "inputs": {"samples": ["37", 0], "vae": ["5", 0]}},
        "39": {"class_type": "ImageScale", "inputs": {"image": ["38", 0], "upscale_method": "lanczos", "width": args.texture_size, "height": args.texture_size, "crop": "disabled"}},
        "40": {"class_type": "BakeTextureFromViews", "inputs": {"mesh": ["20", 0], "images": ["39", 0], "camera_info": ["9", 0], "resolution": args.texture_size, "blend_exponent": 4.0, "fill_unseen": True}},
        "41": {"class_type": "SplitImageChannels", "inputs": {"image": ["40", 0]}},
        "18": {"class_type": "BakeTextureFromViews", "inputs": {"mesh": ["20", 0], "images": ["17", 0], "camera_info": ["9", 0], "resolution": args.texture_size, "blend_exponent": 4.0, "fill_unseen": True}},
        "19": {"class_type": "ApplyTextureToMesh", "inputs": {"mesh": ["20", 0], "base_color": ["18", 0], "metallic": ["41", 2], "roughness": ["41", 1]}},
        "90": {"class_type": "SaveGLB", "inputs": {"mesh": ["19", 0], "filename_prefix": prefix}},
    }
    try:
        entry = queue_graph(context["base_url"], graph, context["server_log"], args.timeout)
        source = find_output(entry, "90", context["output_dir"], run_id, ".glb")
        destination = save_output(source, Path(args.output))
        source.unlink(missing_ok=True)
        return destination
    finally:
        for name in (mesh_relative_name, reference_rgb_name, reference_mask_name, relight_rgb_name, relight_mask_name):
            (input_dir / name).unlink(missing_ok=True)


def build_parser() -> argparse.ArgumentParser:
    parser = argparse.ArgumentParser(description="Run Realm generation tasks through a shared ComfyUI server.")
    parser.add_argument("--task", required=True, choices=["flux2", "flux2_edit", "qwen_edit", "ben3", "hunyuan3d", "gemma", "stable_audio", "qwen3_tts", "ultratex"])
    parser.add_argument("--base-url", required=True)
    parser.add_argument("--input-dir", required=True)
    parser.add_argument("--output-dir", required=True)
    parser.add_argument("--server-log", default="")
    parser.add_argument("--timeout", type=float, default=1800.0)

    parser.add_argument("--prompt", default="")
    parser.add_argument("--negative", default="")
    parser.add_argument("--output", required=True)
    parser.add_argument("--seed", type=int, default=-1)
    parser.add_argument("--width", type=int, default=1024)
    parser.add_argument("--height", type=int, default=1024)
    parser.add_argument("--steps", type=int, default=4)
    parser.add_argument("--cfg", type=float, default=1.0)

    parser.add_argument("--input", default="")
    parser.add_argument("--mask", default="")
    parser.add_argument("--resolution", type=int, default=1024)

    parser.add_argument("--guidance-scale", type=float, default=5.0)
    parser.add_argument("--octree-resolution", type=int, default=256)
    parser.add_argument("--target-face-count", type=int, default=30000)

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
    parser.add_argument("--reference-image", default="")
    parser.add_argument("--relight-image", default="")
    parser.add_argument("--pbr-resolution", type=int, default=512)
    parser.add_argument("--texture-size", type=int, default=4096)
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
        "qwen_edit": task_qwen_edit,
        "ben3": task_ben3,
        "hunyuan3d": task_hunyuan3d,
        "gemma": task_gemma,
        "stable_audio": task_stable_audio,
        "qwen3_tts": task_qwen3_tts,
        "ultratex": task_ultratex,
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
