import argparse
import os
import sys
from pathlib import Path

import torch
import trimesh
from PIL import Image

from hy3dgen.shapegen import Hunyuan3DDiTFlowMatchingPipeline


def parse_arguments() -> argparse.Namespace:
    parser = argparse.ArgumentParser(description="Generate an untextured GLB mesh with Hunyuan3D-2mini Turbo.")
    parser.add_argument("--input", required=True, help="Source reference image path (RGBA recommended).")
    parser.add_argument("--output", required=True, help="Output GLB mesh path.")
    parser.add_argument("--model-dir", default=None, help="Local Hunyuan3D-2mini Turbo model directory.")
    parser.add_argument("--subfolder", default="hunyuan3d-dit-v2-mini-turbo", help="DiT subfolder in the model directory.")
    parser.add_argument("--seed", type=int, default=42, help="Random seed.")
    parser.add_argument("--steps", type=int, default=5, help="Inference steps for the turbo model.")
    parser.add_argument("--guidance-scale", type=float, default=5.5, help="Guidance scale.")
    parser.add_argument("--octree-resolution", type=int, default=256, help="VAE octree resolution.")
    parser.add_argument("--num-chunks", type=int, default=8000, help="VAE decode chunk count.")
    parser.add_argument("--mc-level", type=float, default=0.0, help="Marching cubes level.")
    parser.add_argument("--target-face-count", type=int, default=30000, help="Decimate the mesh to at most this face count; 0 disables.")
    parser.add_argument("--device", default=None, help="Torch device, default cuda when available.")
    return parser.parse_args()


def default_model_directory() -> str:
    environment_path = os.environ.get("REALM_HY3D3D_MODEL_DIR")
    if environment_path:
        return environment_path
    app_data = os.environ.get("APPDATA") or str(Path.home())
    return str(Path(app_data) / "Realm.Tools.Cli" / "Models" / "hunyuan3d-mini-turbo")


def main() -> int:
    arguments = parse_arguments()
    model_directory = os.path.abspath(arguments.model_dir or default_model_directory())
    if not Path(model_directory).is_dir():
        raise SystemExit(f"Hunyuan3D-2mini Turbo model directory not found: {model_directory}")

    device = arguments.device or ("cuda" if torch.cuda.is_available() else "cpu")
    image = Image.open(arguments.input).convert("RGBA")

    print(f"Loading Hunyuan3D-2mini Turbo from {model_directory}")
    pipeline = Hunyuan3DDiTFlowMatchingPipeline.from_pretrained(
        model_directory,
        subfolder=arguments.subfolder,
        use_safetensors=True,
        device=device,
    )

    print("Generating latent shape")
    latents = pipeline(
        image=image,
        num_inference_steps=arguments.steps,
        guidance_scale=arguments.guidance_scale,
        generator=torch.manual_seed(arguments.seed),
        output_type="latent",
        enable_pbar=False,
    )

    pipeline.model.to("cpu")
    pipeline.conditioner.to("cpu")
    if torch.cuda.is_available():
        torch.cuda.empty_cache()
        print(f"Sampling peak VRAM: allocated={torch.cuda.max_memory_allocated() // (1024 * 1024)} MB reserved={torch.cuda.max_memory_reserved() // (1024 * 1024)} MB")

    print("Decoding mesh")
    meshes = pipeline._export(
        latents,
        output_type="trimesh",
        box_v=1.01,
        mc_level=arguments.mc_level,
        num_chunks=arguments.num_chunks,
        octree_resolution=arguments.octree_resolution,
        mc_algo=None,
        enable_pbar=False,
    )
    if torch.cuda.is_available():
        print(f"Peak VRAM: allocated={torch.cuda.max_memory_allocated() // (1024 * 1024)} MB reserved={torch.cuda.max_memory_reserved() // (1024 * 1024)} MB")
    mesh = meshes[0]
    print(f"Generated mesh: {len(mesh.vertices)} vertices, {len(mesh.faces)} faces")

    if arguments.target_face_count > 0 and len(mesh.faces) > arguments.target_face_count:
        mesh = mesh.simplify_quadric_decimation(face_count=arguments.target_face_count)
        print(f"Decimated mesh: {len(mesh.vertices)} vertices, {len(mesh.faces)} faces")

    output_path = Path(arguments.output)
    output_path.parent.mkdir(parents=True, exist_ok=True)
    mesh.export(output_path)
    print(f"Saved mesh to {output_path}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
