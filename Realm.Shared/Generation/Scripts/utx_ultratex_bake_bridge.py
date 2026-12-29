from __future__ import annotations

import sys
from pathlib import Path

import numpy as np
import torch
from PIL import Image
from comfy_api.latest import io

from .simple import SETUP, VIEWS, schema

ULTRATEX_PREP = io.Custom("ULTRATEX_PREP")


def _ultra_tex_prep_type():
    for name, module in list(sys.modules.items()):
        if name.endswith("ultratex_core.prep") and hasattr(module, "UltraTexPrep"):
            return module.UltraTexPrep
    candidate_directory = Path(__file__).resolve().parent.parent / "ComfyUI-UltraTex"
    if str(candidate_directory) not in sys.path:
        sys.path.insert(0, str(candidate_directory))
    from ultratex_core.prep import UltraTexPrep

    return UltraTexPrep


def _view_batch(view_set):
    images = []
    for image_ref in view_set.images:
        image = np.asarray(image_ref.read())
        if image.dtype != np.uint8:
            image = np.clip(image.astype(np.float32) * 255.0 + 0.5, 0.0, 255.0).astype(np.uint8)
        if image.ndim == 2:
            image = np.repeat(image[..., None], 3, axis=-1)
        images.append(image[..., :3].astype(np.float32) / 255.0)
    if len(images) != 6:
        raise ValueError(f"UltraTex Bake Bridge requires six views per view set, got {len(images)}")
    return torch.from_numpy(np.stack(images).astype(np.float32, copy=False))


def _normal_rgba(gbuffer):
    return np.stack([np.asarray(reference.read(), dtype=np.uint8) for reference in gbuffer.normals], axis=0)


def _reference_rgba(reference, size):
    array = np.asarray(reference.rgba.read(), dtype=np.uint8)
    if array.ndim == 2:
        array = np.repeat(array[..., None], 3, axis=-1)
    if array.shape[-1] == 3:
        array = np.concatenate([array, np.full((*array.shape[:2], 1), 255, dtype=np.uint8)], axis=-1)
    if array.shape[0] != size or array.shape[1] != size:
        array = np.asarray(Image.fromarray(array).resize((size, size), Image.Resampling.BILINEAR))
    return array


def _build_prep(setup, gbuffer_index, rig, rig_label):
    context = setup.context
    gbuffer = setup.gbuffers[gbuffer_index]
    render_size = int(gbuffer.plan.render_size)
    uvs = np.array(context.uvs, dtype=np.float32, copy=True)
    if getattr(context, "uv_convention", "v_down") == "v_down":
        uvs[:, 1] = 1.0 - uvs[:, 1]
    return _ultra_tex_prep_type()(
        vertices=np.asarray(context.vertices, dtype=np.float32),
        normals=np.asarray(context.normals, dtype=np.float32),
        faces=np.asarray(context.faces, dtype=np.int32),
        uvs=uvs,
        centre=np.asarray(context.centre, dtype=np.float32),
        scale=float(context.scale),
        normal_rgba=_normal_rgba(gbuffer),
        reference_rgba=_reference_rgba(setup.reference, render_size),
        render_size=render_size,
        rig=np.asarray(rig, dtype=np.float64),
        rig_label=rig_label,
    )


class UltraTexBakeBridge(io.ComfyNode):
    @classmethod
    def define_schema(cls):
        return schema(
            "UTXUltraTexBakeBridge",
            "UltraTex Bake Bridge (Realm)",
            [
                SETUP.Input("albedo_setup"),
                VIEWS.Input("albedo_views"),
                VIEWS.Input("mr_views", optional=True),
            ],
            [
                ULTRATEX_PREP.Output(display_name="prep"),
                ULTRATEX_PREP.Output(display_name="prep_2"),
                io.Image.Output(display_name="albedo_views"),
                io.Image.Output(display_name="albedo_views_2"),
                io.Image.Output(display_name="metallic_roughness_views"),
            ],
            "Converts UTX generation setup and view collections into inputs for the UltraTex Bake Texture node.",
        )

    @classmethod
    def execute(cls, albedo_setup, albedo_views, mr_views=None):
        if len(albedo_views.sets) not in (1, 2):
            raise ValueError(f"Albedo view collection must hold one or two view sets, got {len(albedo_views.sets)}")
        prep = _build_prep(albedo_setup, 0, np.eye(3), "canonical")
        prep_2 = None
        albedo_views_2 = None
        if len(albedo_views.sets) == 2:
            rotated_gbuffer = albedo_setup.gbuffers[1]
            prep_2 = _build_prep(
                albedo_setup,
                1,
                np.asarray(rotated_gbuffer.plan.rotation, dtype=np.float64),
                "45 deg",
            )
            albedo_views_2 = _view_batch(albedo_views.sets[1])
        metallic_roughness_views = _view_batch(mr_views.sets[0]) if mr_views is not None else None
        return io.NodeOutput(prep, prep_2, _view_batch(albedo_views.sets[0]), albedo_views_2, metallic_roughness_views)
