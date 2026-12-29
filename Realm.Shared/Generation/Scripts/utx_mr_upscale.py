from __future__ import annotations

from dataclasses import replace

import numpy as np
import torch
from PIL import Image
from comfy_api.latest import io

from .core.conditions import views_from_images
from .core.contracts import GBuffer, TextureSetup, ViewCollection
from .core.runtime import fingerprint
from .simple import SETUP, VIEWS, schema


class UpscaleMRBranch(io.ComfyNode):
    @classmethod
    def define_schema(cls):
        return schema(
            "UTXUpscaleMRBranch",
            "Upscale MR Branch (Realm)",
            [
                SETUP.Input("mr_setup"),
                VIEWS.Input("mr_views"),
                io.Int.Input("target_resolution", default=1024, min=512, max=2048, step=64),
            ],
            [
                SETUP.Output(display_name="mr_setup_upscaled"),
                VIEWS.Output(display_name="mr_views_upscaled"),
            ],
            "Upscales generated MR camera views and rebuilds matching setup metadata for the PBR bake branch.",
        )

    @classmethod
    def execute(cls, mr_setup, mr_views, target_resolution):
        target_size = int(target_resolution)
        if target_size % 16:
            raise ValueError("target_resolution must be a multiple of 16")
        new_gbuffers = []
        new_sets = []
        for view_set in mr_views.sets:
            old_gbuffer = view_set.gbuffer
            old_plan = old_gbuffer.plan
            new_plan = replace(
                old_plan,
                sample_size=target_size,
                identity=fingerprint("realm-mr-upscale-v1", old_plan.identity, target_size),
            )
            new_gbuffer = GBuffer(new_plan, old_gbuffer.normals, old_gbuffer.depths, old_gbuffer.masks)
            images = []
            for image_ref in view_set.images:
                rgb = image_ref.read()
                if rgb.dtype != np.uint8:
                    rgb = np.clip(rgb * 255.0 + 0.5, 0, 255).astype(np.uint8)
                if rgb.shape[0] != target_size or rgb.shape[1] != target_size:
                    rgb = np.asarray(Image.fromarray(rgb).resize((target_size, target_size), Image.Resampling.LANCZOS))
                images.append(rgb.astype(np.float32) / 255.0)
            upscaled = views_from_images(torch.from_numpy(np.stack(images)), new_gbuffer, mr_setup.runtime, task="mr")
            new_sets.append(upscaled.sets[0])
            new_gbuffers.append(new_gbuffer)
        setup = TextureSetup(
            mr_setup.context,
            tuple(new_gbuffers),
            mr_setup.reference,
            mr_setup.runtime,
            mr_setup.extra_references,
            mr_setup.view_reference_strength,
        )
        return io.NodeOutput(setup, ViewCollection(tuple(new_sets)))
