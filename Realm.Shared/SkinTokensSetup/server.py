import argparse
import atexit
import json
import os
import signal
import subprocess
import sys
import time
import traceback
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parent
SHIM_ROOT = REPO_ROOT.parent / "shim"
if str(SHIM_ROOT) not in sys.path:
    sys.path.insert(0, str(SHIM_ROOT))
if str(REPO_ROOT) not in sys.path:
    sys.path.insert(0, str(REPO_ROOT))
os.chdir(REPO_ROOT)

import numpy as np
import requests
import torch

CHECKPOINT = "experiments/articulation_xl_quantization_256_token_4/grpo_1400.ckpt"
BPY_PORT = 59876


def start_bpy_server():
    env = dict(os.environ)
    env["PYTHONPATH"] = str(SHIM_ROOT) + os.pathsep + str(REPO_ROOT) + os.pathsep + env.get("PYTHONPATH", "")
    env["PYTHONUNBUFFERED"] = "1"
    popen_kwargs = dict(args=[sys.executable, "-u", "bpy_server.py"], env=env)
    if os.name == "nt":
        popen_kwargs["creationflags"] = subprocess.CREATE_NEW_PROCESS_GROUP
    else:
        popen_kwargs["preexec_fn"] = os.setsid
    proc = subprocess.Popen(**popen_kwargs)

    def cleanup():
        try:
            if proc.poll() is not None:
                return
            if os.name == "nt":
                proc.terminate()
            else:
                os.killpg(os.getpgid(proc.pid), signal.SIGTERM)
        except Exception:
            pass

    atexit.register(cleanup)
    return proc


def wait_for_bpy_server(port, timeout):
    started = time.time()
    while True:
        try:
            requests.get(f"http://127.0.0.1:{port}/ping", timeout=1)
            return
        except Exception:
            if time.time() - started > timeout:
                raise RuntimeError("bpy server did not start")
            time.sleep(0.5)


def patch_transformers_attention():
    from transformers import AutoModelForCausalLM
    original = AutoModelForCausalLM.from_config.__func__

    def from_config_sdpa(cls, config, **kwargs):
        if kwargs.get("attn_implementation") == "flash_attention_2":
            kwargs["attn_implementation"] = "sdpa"
        return original(cls, config, **kwargs)

    AutoModelForCausalLM.from_config = classmethod(from_config_sdpa)


def post_bpy(endpoint, payload, port):
    from src.server.spec import bytes_to_object, object_to_bytes
    response = requests.post(f"http://127.0.0.1:{port}/{endpoint}", data=object_to_bytes(payload))
    response.raise_for_status()
    return bytes_to_object(response.content)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--input", required=True)
    parser.add_argument("--output", required=True)
    parser.add_argument("--kwargs", default="{}")
    args = parser.parse_args()

    params = json.loads(args.kwargs)
    seed = int(params.get("seed", 0) or 0)
    torch.manual_seed(seed)
    np.random.seed(seed % (2**32 - 1))

    patch_transformers_attention()
    from src.server.spec import get_model
    from src.data.dataset import DatasetConfig, RigDatasetModule
    from src.data.transform import Transform
    from src.tokenizer.parse import get_tokenizer

    server_proc = start_bpy_server()
    try:
        wait_for_bpy_server(BPY_PORT, float(params.get("startup_timeout", 120)))

        model = get_model(str(REPO_ROOT / CHECKPOINT))
        tokenizer = get_tokenizer(**model.tokenizer_config)
        transform = Transform.parse(**model.transform_config["predict_transform"])

        datapath = {
            "data_name": None,
            "loader": "bpy_server",
            "filepaths": {"articulation": [str(Path(args.input).resolve())]},
        }
        dataset_config = DatasetConfig.parse(
            shuffle=False,
            batch_size=1,
            num_workers=1,
            pin_memory=True,
            persistent_workers=False,
            datapath=datapath,
        ).split_by_cls()
        module = RigDatasetModule(
            predict_dataset_config=dataset_config,
            predict_transform=transform,
            tokenizer=tokenizer,
            process_fn=model._process_fn,
        )
        dataloader = module.predict_dataloader()["articulation"]

        for batch in dataloader:
            batch = {k: v.to("cuda") if isinstance(v, torch.Tensor) else v for k, v in batch.items()}
            if not bool(params.get("use_skeleton", False)):
                batch.pop("skeleton_tokens", None)
                batch.pop("skeleton_mask", None)
            batch["generate_kwargs"] = dict(
                max_length=2048,
                top_k=int(params.get("top_k", 5)),
                top_p=float(params.get("top_p", 0.95)),
                temperature=float(params.get("temperature", 1.0)),
                repetition_penalty=float(params.get("repetition_penalty", 2.0)),
                num_return_sequences=1,
                num_beams=int(params.get("num_beams", 10)),
                do_sample=True,
            )
            if "skeleton_tokens" in batch and "skeleton_mask" in batch:
                mask = batch["skeleton_mask"][0] == 1
                skeleton_tokens = batch["skeleton_tokens"][0][mask].cpu().numpy()
            else:
                skeleton_tokens = None

            preds = model.predict_step(
                batch,
                skeleton_tokens=[skeleton_tokens] if skeleton_tokens is not None else None,
                make_asset=True,
            )["results"]
            asset = preds[0].asset
            assert asset is not None

            if bool(params.get("postprocess", False)):
                from src.data.vertex_group import voxel_skin
                voxel = asset.voxel(resolution=196)
                asset.skin *= voxel_skin(
                    grid=0,
                    grid_coords=voxel.coords,
                    joints=asset.joints,
                    vertices=asset.vertices,
                    faces=asset.faces,
                    mode="square",
                    voxel_size=voxel.voxel_size,
                )
                asset.normalize_skin()

            out_path = Path(args.output).resolve()
            out_path.parent.mkdir(parents=True, exist_ok=True)
            transfer_target = params.get("transfer_target")
            if transfer_target:
                payload = dict(
                    source_asset=asset,
                    target_path=str(Path(transfer_target).resolve()),
                    export_path=str(out_path),
                    group_per_vertex=4,
                )
                result = post_bpy("transfer", payload, BPY_PORT)
                if result != "ok":
                    raise RuntimeError(f"rig transfer failed: {result}")
                print(f"[OK] Rigged and transferred: {out_path}")
            else:
                payload = dict(asset=asset, filepath=str(out_path), group_per_vertex=4)
                result = post_bpy("export", payload, BPY_PORT)
                if result != "ok":
                    raise RuntimeError(f"export failed: {result}")
                print(f"[OK] Exported: {out_path}")
            return 0
    except Exception:
        traceback.print_exc()
        return 1
    finally:
        try:
            server_proc.terminate()
        except Exception:
            pass


if __name__ == "__main__":
    sys.exit(main())
