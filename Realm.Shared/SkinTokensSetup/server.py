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

_PROCESS_START = time.perf_counter()


def _timing(label, started):
    now = time.perf_counter()
    print(f"[Timing] skintokens.{label} {(now - started) * 1000.0:.1f} ms", flush=True)
    return now

import numpy as np
import requests
import torch

_TIMING = _timing("imports", _PROCESS_START)

CHECKPOINT = "experiments/articulation_xl_quantization_256_token_4/grpo_1400.ckpt"
BPY_PORT = 59876

MIXAMO_JOINT_NAMES = [
    "mixamorig:Hips",
    "mixamorig:Spine",
    "mixamorig:Spine1",
    "mixamorig:Spine2",
    "mixamorig:Neck",
    "mixamorig:Head",
    "mixamorig:LeftShoulder",
    "mixamorig:LeftArm",
    "mixamorig:LeftForeArm",
    "mixamorig:LeftHand",
    "mixamorig:LeftHandThumb1",
    "mixamorig:LeftHandThumb2",
    "mixamorig:LeftHandThumb3",
    "mixamorig:LeftHandIndex1",
    "mixamorig:LeftHandIndex2",
    "mixamorig:LeftHandIndex3",
    "mixamorig:LeftHandMiddle1",
    "mixamorig:LeftHandMiddle2",
    "mixamorig:LeftHandMiddle3",
    "mixamorig:LeftHandRing1",
    "mixamorig:LeftHandRing2",
    "mixamorig:LeftHandRing3",
    "mixamorig:LeftHandPinky1",
    "mixamorig:LeftHandPinky2",
    "mixamorig:LeftHandPinky3",
    "mixamorig:RightShoulder",
    "mixamorig:RightArm",
    "mixamorig:RightForeArm",
    "mixamorig:RightHand",
    "mixamorig:RightHandIndex1",
    "mixamorig:RightHandIndex2",
    "mixamorig:RightHandIndex3",
    "mixamorig:RightHandThumb1",
    "mixamorig:RightHandThumb2",
    "mixamorig:RightHandThumb3",
    "mixamorig:RightHandMiddle1",
    "mixamorig:RightHandMiddle2",
    "mixamorig:RightHandMiddle3",
    "mixamorig:RightHandRing1",
    "mixamorig:RightHandRing2",
    "mixamorig:RightHandRing3",
    "mixamorig:RightHandPinky1",
    "mixamorig:RightHandPinky2",
    "mixamorig:RightHandPinky3",
    "mixamorig:LeftUpLeg",
    "mixamorig:LeftLeg",
    "mixamorig:LeftFoot",
    "mixamorig:LeftToeBase",
    "mixamorig:RightUpLeg",
    "mixamorig:RightLeg",
    "mixamorig:RightFoot",
    "mixamorig:RightToeBase",
]

MIXAMO_JOINT_PARENTS = [
    -1,
    0, 1, 2, 3, 4,
    3, 6, 7, 8,
    9, 10, 11,
    9, 13, 14,
    9, 16, 17,
    9, 19, 20,
    9, 22, 23,
    3, 25, 26, 27,
    28, 29, 30,
    28, 32, 33,
    28, 35, 36,
    28, 38, 39,
    28, 41, 42,
    0, 44, 45, 46,
    0, 48, 49, 50,
]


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


def configure_joint_names(model, tokenizer):
    from src.data.order import Order

    order_config = None
    if isinstance(model.tokenizer_config, dict):
        order_config = model.tokenizer_config.get("order_config")
    if order_config is None:
        return
    order = tokenizer.order
    if order is None:
        order = Order.parse(**order_config)
        tokenizer.order = order
    if "mixamo" in order.parts:
        for class_name in ("articulation", "rignet"):
            if class_name not in order.parts:
                order.parts[class_name] = order.parts["mixamo"]
                order.parts_order[class_name] = order.parts_order["mixamo"]


def align_mixamo_joint_indices(parents):
    canonical_children = [[] for _ in range(len(MIXAMO_JOINT_PARENTS))]
    for index, parent in enumerate(MIXAMO_JOINT_PARENTS):
        if parent >= 0:
            canonical_children[parent].append(index)
    canonical_subtree_end = [0] * len(MIXAMO_JOINT_PARENTS)

    def compute_canonical_subtree_end(node):
        end = node
        for child in canonical_children[node]:
            end = max(end, compute_canonical_subtree_end(child))
        canonical_subtree_end[node] = end
        return end

    compute_canonical_subtree_end(0)

    joint_count = len(parents)
    generated_children = [[] for _ in range(joint_count)]
    for index, parent in enumerate(parents):
        if parent >= 0:
            generated_children[parent].append(index)
    generated_subtree_size = [0] * joint_count

    def compute_generated_subtree_size(node):
        size = 1
        for child in generated_children[node]:
            size += compute_generated_subtree_size(child)
        generated_subtree_size[node] = size
        return size

    compute_generated_subtree_size(0)
    mapping = [-1] * joint_count
    mapped_canonical = set()

    def search(generated_index, minimum_canonical_index):
        if generated_index == joint_count:
            return True
        for canonical_index in range(minimum_canonical_index, len(MIXAMO_JOINT_PARENTS)):
            if canonical_subtree_end[canonical_index] - canonical_index + 1 < generated_subtree_size[generated_index]:
                continue
            if generated_index == 0:
                if canonical_index != 0:
                    continue
            else:
                expected_parent = mapping[parents[generated_index]]
                if expected_parent < 0:
                    continue
                ancestor = MIXAMO_JOINT_PARENTS[canonical_index]
                while ancestor >= 0 and ancestor not in mapped_canonical:
                    ancestor = MIXAMO_JOINT_PARENTS[ancestor]
                if ancestor != expected_parent:
                    continue
            mapping[generated_index] = canonical_index
            mapped_canonical.add(canonical_index)
            if search(generated_index + 1, canonical_index + 1):
                return True
            mapped_canonical.remove(canonical_index)
            mapping[generated_index] = -1
        return False

    if not search(0, 0):
        return None
    return mapping


def assign_joint_names(asset, detokenize_output, creature_mode=False):
    predicted_names = detokenize_output.joint_names if detokenize_output is not None else None
    if creature_mode and predicted_names:
        asset.joint_names = list(predicted_names)
        return
    if detokenize_output is not None and detokenize_output.parents is not None:
        parents = [int(parent) for parent in detokenize_output.parents]
        mapping = align_mixamo_joint_indices(parents)
        if mapping is not None:
            asset.joint_names = [MIXAMO_JOINT_NAMES[index] for index in mapping]
            return
    if predicted_names:
        asset.joint_names = list(predicted_names)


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
        timing = _timing("bpy_server_start", _TIMING)

        model = get_model(str(REPO_ROOT / CHECKPOINT))
        tokenizer = get_tokenizer(**model.tokenizer_config)
        configure_joint_names(model, model.tokenizer)
        configure_joint_names(model, tokenizer)
        transform = Transform.parse(**model.transform_config["predict_transform"])
        timing = _timing("model_load", timing)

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
        timing = _timing("dataset_prepare", timing)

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

            predict_start = time.perf_counter()
            preds = model.predict_step(
                batch,
                skeleton_tokens=[skeleton_tokens] if skeleton_tokens is not None else None,
                make_asset=True,
            )["results"]
            timing = _timing("predict", predict_start)
            asset = preds[0].asset
            assert asset is not None
            assign_joint_names(asset, preds[0].detokenize_output, bool(params.get("creature_mode", False)))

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
            export_start = time.perf_counter()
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
                _timing("transfer_export", export_start)
                print(f"[OK] Rigged and transferred: {out_path}")
            else:
                payload = dict(asset=asset, filepath=str(out_path), group_per_vertex=4)
                result = post_bpy("export", payload, BPY_PORT)
                if result != "ok":
                    raise RuntimeError(f"export failed: {result}")
                _timing("export", export_start)
                print(f"[OK] Exported: {out_path}")
            _timing("total", _PROCESS_START)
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
