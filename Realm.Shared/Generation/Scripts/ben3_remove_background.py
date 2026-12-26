import argparse
import os
import sys
from pathlib import Path

from PIL import Image
import torch
from ben3 import BEN3


def parse_arguments() -> argparse.Namespace:
    parser = argparse.ArgumentParser(description="Remove the background from an image with BEN3.")
    parser.add_argument("--input", required=True, help="Source image path.")
    parser.add_argument("--output", required=True, help="Output RGBA PNG path.")
    parser.add_argument("--mask", default=None, help="Optional output grayscale mask PNG path.")
    parser.add_argument("--weights", default=None, help="Path to ben3.safetensors or ben3.pth.")
    parser.add_argument("--image-size", type=int, default=1024, help="Model input size.")
    parser.add_argument("--device", default=None, help="Torch device, default cuda when available.")
    parser.add_argument("--no-fp16", action="store_true", help="Disable fp16 inference.")
    return parser.parse_args()


def resolve_weights(explicit_path: str | None) -> str:
    candidate = explicit_path or os.environ.get("REALM_BEN3_WEIGHTS")
    if not candidate:
        raise SystemExit("No BEN3 weights path given. Pass --weights or set REALM_BEN3_WEIGHTS.")
    if not Path(candidate).is_file():
        raise SystemExit(f"BEN3 weights file not found: {candidate}")
    return candidate


def main() -> int:
    arguments = parse_arguments()
    weights_path = resolve_weights(arguments.weights)
    device = arguments.device or ("cuda" if torch.cuda.is_available() else "cpu")

    image = Image.open(arguments.input)
    model = BEN3(
        checkpoint_path=weights_path,
        image_size=arguments.image_size,
        device=device,
        use_fp16=not arguments.no_fp16,
    )
    foreground, mask = model.inference(image)

    output_path = Path(arguments.output)
    output_path.parent.mkdir(parents=True, exist_ok=True)
    foreground.save(output_path)
    print(f"Saved cutout to {output_path}")

    if arguments.mask:
        mask_path = Path(arguments.mask)
        mask_path.parent.mkdir(parents=True, exist_ok=True)
        mask.save(mask_path)
        print(f"Saved mask to {mask_path}")

    return 0


if __name__ == "__main__":
    sys.exit(main())
