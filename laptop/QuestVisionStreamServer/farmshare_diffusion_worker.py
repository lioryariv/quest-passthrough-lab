"""FarmShare GPU worker for the Quest diffusion POC.

Bind this service only to 127.0.0.1 on an allocated GPU node. The MacBook reaches
it through an SSH local port forward, so the worker is not an internet service.
"""

from __future__ import annotations

import argparse
import asyncio
import base64
import io
import json
import time

import cv2
import numpy as np
import websockets


def parse_arguments():
    parser = argparse.ArgumentParser(description="FarmShare diffusion worker")
    parser.add_argument("--host", default="127.0.0.1")
    parser.add_argument("--port", type=int, default=8765)
    parser.add_argument("--model", default="SimianLuo/LCM_Dreamshaper_v7")
    return parser.parse_args()


class FarmShareDiffusionWorker:
    def __init__(self, model_id: str):
        self.model_id = model_id
        self.pipeline = None
        self.torch = None

    def _load_pipeline(self):
        if self.pipeline is not None:
            return self.pipeline

        import torch
        from diffusers import AutoPipelineForImage2Image

        if not torch.cuda.is_available():
            raise RuntimeError("FarmShare diffusion worker requires an allocated CUDA GPU.")
        print(f"[FarmShareDiffusion] Loading {self.model_id} on CUDA...", flush=True)
        pipeline = AutoPipelineForImage2Image.from_pretrained(self.model_id, torch_dtype=torch.float16)
        pipeline.to("cuda")
        pipeline.set_progress_bar_config(disable=True)
        self.torch = torch
        self.pipeline = pipeline
        print("[FarmShareDiffusion] Model loaded", flush=True)
        return pipeline

    def process(self, request: dict) -> dict:
        config = request.get("config") or {}
        if config.get("model_id", self.model_id) != self.model_id:
            raise RuntimeError("Requested model does not match this worker's configured model.")

        image_bytes = base64.b64decode(request["image_jpeg_base64"])
        image = cv2.imdecode(np.frombuffer(image_bytes, dtype=np.uint8), cv2.IMREAD_COLOR)
        if image is None:
            raise RuntimeError("Worker received an invalid JPEG frame.")

        width = max(64, int(config.get("width", 384)) // 8 * 8)
        height = max(64, int(config.get("height", 216)) // 8 * 8)
        steps = max(1, min(8, int(config.get("steps", 4))))
        strength = max(0.0, min(1.0, float(config.get("strength", 0.35))))
        guidance_scale = max(0.0, float(config.get("guidance_scale", 7.5)))
        seed = int(config.get("seed", 1234))

        from PIL import Image

        pipeline = self._load_pipeline()
        resized = cv2.resize(image, (width, height), interpolation=cv2.INTER_AREA)
        input_image = Image.fromarray(cv2.cvtColor(resized, cv2.COLOR_BGR2RGB))
        started = time.perf_counter()
        output = pipeline(
            prompt=str(config.get("prompt", "watercolor illustration, clean expressive brushwork")),
            negative_prompt=str(config.get("negative_prompt", "blurry, distorted, low quality, text, watermark")),
            image=input_image,
            num_inference_steps=steps,
            strength=strength,
            guidance_scale=guidance_scale,
            generator=self.torch.Generator(device="cuda").manual_seed(seed),
        ).images[0]
        processing_ms = (time.perf_counter() - started) * 1000.0

        encoded_output = io.BytesIO()
        output.convert("RGB").save(encoded_output, format="PNG", optimize=True)
        return {
            "type": "diffusion_result",
            "image_png_base64": base64.b64encode(encoded_output.getvalue()).decode("ascii"),
            "processing_ms": round(processing_ms, 3),
            "backend": "remote-farmshare",
            "output_width": width,
            "output_height": height,
        }


async def main():
    args = parse_arguments()
    worker = FarmShareDiffusionWorker(args.model)

    async def handle_request(websocket):
        try:
            request = json.loads(await websocket.recv())
            if request.get("type") != "diffusion_request":
                raise RuntimeError("Expected diffusion_request.")
            response = await asyncio.to_thread(worker.process, request)
        except Exception as error:
            response = {"type": "diffusion_error", "message": str(error)}
        await websocket.send(json.dumps(response))

    print(f"[FarmShareDiffusion] Listening on ws://{args.host}:{args.port}", flush=True)
    async with websockets.serve(handle_request, args.host, args.port, max_size=32 * 1024 * 1024):
        await asyncio.Future()


if __name__ == "__main__":
    asyncio.run(main())
