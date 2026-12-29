import argparse
import importlib.machinery
import sys
import types
from pathlib import Path


def write_png(path: Path, image) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    temporary = path.with_name(path.name + ".part")
    image.save(temporary, format="PNG")
    temporary.replace(path)


def main() -> int:
    parser = argparse.ArgumentParser(description="Convert a photorealistic reference image into a PBR reference image with SuperMat.")
    parser.add_argument("--supermat-root", required=True)
    parser.add_argument("--base-model", required=True)
    parser.add_argument("--checkpoint", required=True)
    parser.add_argument("--input", required=True)
    parser.add_argument("--alpha-image", default="")
    parser.add_argument("--output", required=True)
    parser.add_argument("--output-albedo", required=True)
    parser.add_argument("--output-roughness", required=True)
    parser.add_argument("--output-metalness", required=True)
    parser.add_argument("--output-orm", required=True)
    parser.add_argument("--size", type=int, default=512)
    args = parser.parse_args()

    supermat_root = Path(args.supermat_root).resolve()
    if not supermat_root.is_dir():
        raise RuntimeError(f"SuperMat repository not found: {supermat_root}")
    sys.path.insert(0, str(supermat_root))

    xformers_module = types.ModuleType("xformers")
    xformers_module.__spec__ = importlib.machinery.ModuleSpec("xformers", loader=None, is_package=True)
    xformers_module.__path__ = []
    xformers_ops_module = types.ModuleType("xformers.ops")
    xformers_ops_module.__spec__ = importlib.machinery.ModuleSpec("xformers.ops", loader=None)
    xformers_module.ops = xformers_ops_module
    sys.modules["xformers"] = xformers_module
    sys.modules["xformers.ops"] = xformers_ops_module

    import numpy as np
    import torch
    from PIL import Image
    from diffusers import DDIMScheduler

    from src.adapters import SuperMatAdapterWrapper
    from src.pipelines.pipeline_supermat_stable_diffusion import SuperMatStableDiffusionPipeline
    from src.utils import load_rgba_image_as_rgb_tensor, load_unet_weights, orm_to_roughness_metallic, to_uint8_rgb

    if not torch.cuda.is_available():
        raise RuntimeError("SuperMat requires a CUDA device.")

    size = int(args.size)
    device = torch.device("cuda")
    dtype = torch.float16
    pipe = SuperMatStableDiffusionPipeline.from_pretrained(
        str(Path(args.base_model).resolve()),
        safety_checker=None,
        requires_safety_checker=False,
        variant="fp16",
        torch_dtype=dtype,
    )
    pipe = SuperMatAdapterWrapper.convert(pipe, use_camera_embeddings=False)
    unet_weights = load_unet_weights(Path(args.checkpoint).resolve())
    pipe.unet.load_state_dict(unet_weights, strict=False)
    pipe.unet = pipe.unet.to(dtype=dtype)
    pipe.scheduler = DDIMScheduler.from_config(pipe.scheduler.config, timestep_spacing="trailing")
    pipe = pipe.to(device)
    pipe.unet.eval()

    image_tensor = load_rgba_image_as_rgb_tensor(Path(args.input).resolve(), size, device)
    image_tensor = image_tensor.half()
    with torch.no_grad():
        images = pipe(
            prompt="",
            num_inference_steps=1,
            source_image=image_tensor,
            output_type="pt",
            generator=None,
            use_fp32_input=False,
        )

    albedo = to_uint8_rgb(images[0])
    orm = to_uint8_rgb(images[1])
    roughness, metallic = orm_to_roughness_metallic(images[1])

    write_png(Path(args.output_albedo), Image.fromarray(albedo))
    write_png(Path(args.output_roughness), Image.fromarray(roughness))
    write_png(Path(args.output_metalness), Image.fromarray(metallic))
    write_png(Path(args.output_orm), Image.fromarray(orm))

    alpha_path = Path(args.alpha_image).resolve() if args.alpha_image else Path(args.input).resolve()
    with Image.open(alpha_path) as alpha_source:
        alpha = np.asarray(alpha_source.convert("RGBA").resize((size, size), Image.Resampling.LANCZOS))[:, :, 3]

    roughness_values = roughness[:, :, 0].astype(np.float32) / 255.0
    metallic_values = metallic[:, :, 0].astype(np.float32) / 255.0
    quantized_roughness = np.clip(np.round(roughness_values * 8.0) / 8.0, 0.0, 1.0)
    quantized_metallic = np.clip(np.round(metallic_values * 8.0) / 8.0, 0.0, 1.0)
    rgba = np.zeros((size, size, 4), dtype=np.uint8)
    rgba[:, :, 0] = 255
    rgba[:, :, 1] = np.round(quantized_roughness * 255.0).astype(np.uint8)
    rgba[:, :, 2] = np.round(quantized_metallic * 255.0).astype(np.uint8)
    rgba[:, :, 3] = alpha
    write_png(Path(args.output), Image.fromarray(rgba, mode="RGBA"))
    print(f"[SuperMat] Saved PBR reference to {Path(args.output).resolve()}", flush=True)
    return 0


if __name__ == "__main__":
    try:
        sys.exit(main())
    except Exception as error:
        print(f"Error: {error}", file=sys.stderr, flush=True)
        sys.exit(1)
