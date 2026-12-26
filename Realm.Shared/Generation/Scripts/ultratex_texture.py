import argparse
import json
import os
import shutil
import socket
import subprocess
import sys
import time
import urllib.error
import urllib.request
import uuid
from pathlib import Path

from PIL import Image

MODEL_FILES = [
    ("diffusion_models", "flux-2-klein-base-9b_int8_convrot.safetensors"),
    ("loras", "flux-2-klein-9b_distill_lora_avg_rank_345_bf16.safetensors"),
    ("loras", "ultratex_flux2_klein_9b_albedo_lora_bf16.safetensors"),
    ("vae", "ultratex_flux2_vae_fp32.safetensors"),
    ("embeddings", "flux-2-klein-9b_empty_prompt.safetensors"),
]

MESH_SUFFIXES = {".glb", ".gltf", ".obj", ".fbx", ".stl"}
SAVE_NODE_ID = "90"


def default_app_data_root() -> Path:
    override = os.environ.get("REALM_ULTRATEX_ENV_DIR")
    if override:
        return Path(override)
    app_data = os.environ.get("APPDATA")
    if app_data:
        return Path(app_data) / "Realm.Tools.Cli" / "GenerationEnvs" / "ultratex"
    return Path.home() / ".config" / "realm" / "GenerationEnvs" / "ultratex"


def default_models_root(env_root: Path) -> Path:
    override = os.environ.get("REALM_MODELS_DIR")
    if override:
        return Path(override) / "ultratex"
    return env_root.parent.parent / "Models" / "ultratex"


def find_free_port() -> int:
    with socket.socket(socket.AF_INET, socket.SOCK_STREAM) as sock:
        sock.bind(("127.0.0.1", 0))
        return int(sock.getsockname()[1])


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


def log(message: str) -> None:
    print(f"[UltraTex] {message}", flush=True)


def tail_text(path: Path, max_chars: int = 4000) -> str:
    if not path.exists():
        return ""
    text = path.read_text(encoding="utf-8", errors="replace")
    return text[-max_chars:]


def wait_for_server(base_url: str, process: subprocess.Popen, log_path: Path, timeout: float) -> None:
    deadline = time.monotonic() + timeout
    last_error = ""
    while time.monotonic() < deadline:
        if process.poll() is not None:
            raise RuntimeError(f"ComfyUI exited early with code {process.returncode}.\n{tail_text(log_path)}")
        try:
            with urllib.request.urlopen(f"{base_url}/api/system_stats", timeout=2.0) as response:
                if response.status == 200:
                    return
        except Exception as error:
            last_error = str(error)
        time.sleep(1.0)
    raise RuntimeError(f"ComfyUI did not become ready in {int(timeout)}s ({last_error}).\n{tail_text(log_path)}")


def prepare_reference(reference_path: Path, resolution: int, input_dir: Path, run_id: str):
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

    rgb_name = f"realm_ref_{run_id}.png"
    mask_name = f"realm_mask_{run_id}.png"
    canvas.save(input_dir / rgb_name, format="PNG")
    mask_canvas.save(input_dir / mask_name, format="PNG")
    return rgb_name, mask_name


def build_graph(
    mesh_relative_name: str,
    reference_rgb_name: str,
    reference_mask_name: str,
    resolution: int,
    texture_size: int,
    steps: int,
    seed: int,
) -> dict:
    return {
        "1": {
            "class_type": "UNETLoader",
            "inputs": {
                "unet_name": "flux-2-klein-base-9b_int8_convrot.safetensors",
                "weight_dtype": "default",
            },
        },
        "2": {
            "class_type": "BlockSparseAttention",
            "inputs": {
                "model": ["1", 0],
                "selection": "sla",
                "selection.keep_percent": 20,
                "start_percent": 0.0,
                "end_percent": 1.0,
                "dense_blocks": "",
                "min_tokens": 12288,
                "extra_tokens": 256,
                "sink_conditioning": "exact_kv_and_rows",
                "verbose": False,
            },
        },
        "3": {
            "class_type": "LoraLoaderModelOnly",
            "inputs": {
                "model": ["2", 0],
                "lora_name": "flux-2-klein-9b_distill_lora_avg_rank_345_bf16.safetensors",
                "strength_model": 0.5,
            },
        },
        "4": {
            "class_type": "LoraLoaderModelOnly",
            "inputs": {
                "model": ["3", 0],
                "lora_name": "ultratex_flux2_klein_9b_albedo_lora_bf16.safetensors",
                "strength_model": 1.0,
            },
        },
        "5": {
            "class_type": "VAELoader",
            "inputs": {"vae_name": "ultratex_flux2_vae_fp32.safetensors"},
        },
        "6": {
            "class_type": "ConditioningLoader",
            "inputs": {"conditioning_name": "flux-2-klein-9b_empty_prompt.safetensors"},
        },
        "7": {
            "class_type": "Load3DAdvanced",
            "inputs": {
                "model_file": mesh_relative_name,
                "viewport_state": {},
                "width": resolution,
                "height": resolution,
            },
        },
        "8": {
            "class_type": "Get3DComponents",
            "inputs": {"model_3d": ["7", 0]},
        },
        "20": {
            "class_type": "UnwrapMesh",
            "inputs": {
                "mesh": ["8", 0],
                "segmenter": "pec",
                "resolution": texture_size,
                "padding": 1,
                "weld_distance": 0.0,
            },
        },
        "9": {
            "class_type": "CreateCameraOrbit",
            "inputs": {
                "camera_info": ["8", 0],
                "count": 4,
                "yaw": 360.0,
                "pitch": 0.0,
                "poles": "top and bottom",
            },
        },
        "10": {
            "class_type": "RenderMesh",
            "inputs": {
                "mesh": ["20", 0],
                "mode": "world normal",
                "width": resolution,
                "height": resolution,
                "background": "#ffffff",
                "camera_info": ["9", 0],
            },
        },
        "11": {
            "class_type": "LoadImage",
            "inputs": {"image": reference_rgb_name},
        },
        "12": {
            "class_type": "LoadImage",
            "inputs": {"image": reference_mask_name},
        },
        "13": {
            "class_type": "ImageToMask",
            "inputs": {"image": ["12", 0], "channel": "red"},
        },
        "14": {
            "class_type": "UltraTexConditioning",
            "inputs": {
                "conditioning": ["6", 0],
                "vae": ["5", 0],
                "normals": ["10", 0],
                "masks": ["10", 1],
                "reference": ["11", 0],
                "reference_mask": ["13", 0],
                "extra_views": "off",
            },
        },
        "15": {
            "class_type": "EmptyFlux2LatentImage",
            "inputs": {"width": resolution, "height": resolution, "batch_size": 6},
        },
        "16": {
            "class_type": "KSampler",
            "inputs": {
                "model": ["4", 0],
                "positive": ["14", 0],
                "negative": ["14", 0],
                "latent_image": ["15", 0],
                "seed": seed,
                "steps": steps,
                "cfg": 1.0,
                "sampler_name": "euler",
                "scheduler": "simple",
                "denoise": 1.0,
            },
        },
        "17": {
            "class_type": "VAEDecode",
            "inputs": {"samples": ["16", 0], "vae": ["5", 0]},
        },
        "18": {
            "class_type": "BakeTextureFromViews",
            "inputs": {
                "mesh": ["20", 0],
                "images": ["17", 0],
                "camera_info": ["9", 0],
                "resolution": texture_size,
                "blend_exponent": 4.0,
                "fill_unseen": True,
            },
        },
        "19": {
            "class_type": "ApplyTextureToMesh",
            "inputs": {"mesh": ["20", 0], "base_color": ["18", 0]},
        },
        SAVE_NODE_ID: {
            "class_type": "SaveGLB",
            "inputs": {"mesh": ["19", 0], "filename_prefix": "realm_ultratex/texture"},
        },
    }


def extract_glb_from_history(history_entry: dict, output_dir: Path) -> Path:
    outputs = history_entry.get("outputs", {})
    for node_output in outputs.values():
        if not isinstance(node_output, dict):
            continue
        for value in node_output.values():
            if not isinstance(value, list):
                continue
            for item in value:
                if not isinstance(item, dict):
                    continue
                filename = item.get("filename")
                if not filename or not str(filename).lower().endswith(".glb"):
                    continue
                subfolder = item.get("subfolder") or ""
                candidate = output_dir / subfolder / filename
                if candidate.exists():
                    return candidate
    candidates = sorted(output_dir.rglob("*.glb"), key=lambda path: path.stat().st_mtime, reverse=True)
    if candidates:
        return candidates[0]
    raise RuntimeError(f"ComfyUI finished but no GLB file was found under {output_dir}")


def main() -> int:
    parser = argparse.ArgumentParser(description="Texture a mesh with UltraTex through a pinned ComfyUI runtime.")
    parser.add_argument("--mesh", required=True)
    parser.add_argument("--reference-image", required=True)
    parser.add_argument("--output", required=True)
    parser.add_argument("--seed", type=int, default=12345)
    parser.add_argument("--steps", type=int, default=4)
    parser.add_argument("--resolution", type=int, default=1024)
    parser.add_argument("--texture-size", type=int, default=4096)
    parser.add_argument("--models-root", default=None)
    parser.add_argument("--env-root", default=None)
    parser.add_argument("--timeout", type=float, default=1800.0)
    parser.add_argument("--keep-run-dir", action="store_true")
    args = parser.parse_args()

    env_root = Path(args.env_root) if args.env_root else default_app_data_root()
    models_root = Path(args.models_root) if args.models_root else default_models_root(env_root)
    comfy_root = env_root / "comfyui"
    comfy_main = comfy_root / "main.py"
    mesh_path = Path(args.mesh)
    reference_path = Path(args.reference_image)
    output_path = Path(args.output)

    if not comfy_main.exists():
        print(f"Error: ComfyUI runtime not found at {comfy_main}", file=sys.stderr)
        return 1
    if not mesh_path.exists():
        print(f"Error: mesh file not found: {mesh_path}", file=sys.stderr)
        return 1
    if mesh_path.suffix.lower() not in MESH_SUFFIXES:
        print(f"Error: unsupported mesh format: {mesh_path.suffix}", file=sys.stderr)
        return 1
    if not reference_path.exists():
        print(f"Error: reference image not found: {reference_path}", file=sys.stderr)
        return 1
    missing_models = [f"{folder}/{name}" for folder, name in MODEL_FILES if not (models_root / folder / name).exists()]
    if missing_models:
        print("Error: missing UltraTex model files under " + str(models_root) + ":\n  " + "\n  ".join(missing_models), file=sys.stderr)
        return 1

    run_id = uuid.uuid4().hex[:12]
    run_dir = env_root / "runs" / f"run_{run_id}"
    input_dir = run_dir / "input"
    output_dir = run_dir / "output"
    temp_dir = run_dir / "temp"
    user_dir = run_dir / "user"
    mesh_input_dir = input_dir / "3d"
    for directory in (input_dir, mesh_input_dir, output_dir, temp_dir, user_dir):
        directory.mkdir(parents=True, exist_ok=True)

    extra_config = run_dir / "extra_model_paths.yaml"
    extra_config.write_text(
        "\n".join(
            [
                "realm_ultratex:",
                f"    base_path: {models_root.as_posix()}",
                "    diffusion_models: diffusion_models",
                "    loras: loras",
                "    vae: vae",
                "    embeddings: embeddings",
            ]
        ),
        encoding="utf-8",
    )

    mesh_input_name = f"mesh_{run_id}{mesh_path.suffix.lower()}"
    shutil.copyfile(mesh_path, mesh_input_dir / mesh_input_name)
    try:
        reference_rgb_name, reference_mask_name = prepare_reference(reference_path, args.resolution, input_dir, run_id)
    except Exception as error:
        print(f"Error: could not prepare reference image: {error}", file=sys.stderr)
        return 1

    port = find_free_port()
    base_url = f"http://127.0.0.1:{port}"
    server_log_path = run_dir / "comfyui.log"
    server_command = [
        sys.executable,
        str(comfy_main),
        "--listen",
        "127.0.0.1",
        "--port",
        str(port),
        "--input-directory",
        str(input_dir),
        "--output-directory",
        str(output_dir),
        "--temp-directory",
        str(temp_dir),
        "--user-directory",
        str(user_dir),
        "--extra-model-paths-config",
        str(extra_config),
        "--disable-auto-launch",
        "--dont-print-server",
    ]

    server_process = None
    exit_code = 1
    try:
        log(f"Starting ComfyUI on {base_url}")
        with open(server_log_path, "wb") as server_log:
            server_process = subprocess.Popen(
                server_command,
                cwd=str(comfy_root),
                stdin=subprocess.DEVNULL,
                stdout=server_log,
                stderr=subprocess.STDOUT,
            )
            wait_for_server(base_url, server_process, server_log_path, timeout=300.0)

        graph = build_graph(
            mesh_relative_name=f"3d/{mesh_input_name}",
            reference_rgb_name=reference_rgb_name,
            reference_mask_name=reference_mask_name,
            resolution=args.resolution,
            texture_size=args.texture_size,
            steps=args.steps,
            seed=args.seed,
        )

        log("Queueing UltraTex albedo graph")
        try:
            _, prompt_response = http_json(f"{base_url}/api/prompt", {"prompt": graph, "client_id": run_id})
        except urllib.error.HTTPError as error:
            body = error.read().decode("utf-8", errors="replace")
            raise RuntimeError(f"ComfyUI rejected the graph ({error.code}): {body}") from error
        prompt_id = prompt_response.get("prompt_id")
        if not prompt_id:
            raise RuntimeError(f"ComfyUI returned no prompt id: {prompt_response}")

        deadline = time.monotonic() + args.timeout
        last_report = 0.0
        history_entry = None
        while time.monotonic() < deadline:
            if server_process.poll() is not None:
                raise RuntimeError(f"ComfyUI exited during generation with code {server_process.returncode}.\n{tail_text(server_log_path)}")
            _, history = http_json(f"{base_url}/api/history/{prompt_id}", timeout=10.0)
            entry = history.get(prompt_id)
            if entry is not None:
                status = entry.get("status", {})
                status_str = status.get("status_str")
                if status_str == "error" or status.get("completed") is False and status_str:
                    raise RuntimeError(f"ComfyUI execution failed: {json.dumps(status.get('messages', status))[:2000]}\n{tail_text(server_log_path)}")
                if status.get("completed") or status_str == "success":
                    history_entry = entry
                    break
            now = time.monotonic()
            if now - last_report >= 15.0:
                last_report = now
                log(f"Waiting for UltraTex result ({int(args.timeout - (deadline - now))}s elapsed)")
            time.sleep(1.0)

        if history_entry is None:
            raise RuntimeError(f"UltraTex generation timed out after {int(args.timeout)}s.\n{tail_text(server_log_path)}")

        glb_path = extract_glb_from_history(history_entry, output_dir)
        output_path.parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(glb_path, output_path)
        log(f"Saved textured mesh to {output_path}")
        exit_code = 0
    except Exception as error:
        print(f"Error: {error}", file=sys.stderr)
        exit_code = 1
    finally:
        if server_process is not None and server_process.poll() is None:
            server_process.terminate()
            try:
                server_process.wait(timeout=10)
            except subprocess.TimeoutExpired:
                server_process.kill()
        if not args.keep_run_dir:
            shutil.rmtree(run_dir, ignore_errors=True)
    return exit_code


if __name__ == "__main__":
    raise SystemExit(main())
