"""Low-rate image-to-image diffusion processor for the Quest return stream."""

from __future__ import annotations

import base64
import io
import time
from dataclasses import dataclass
from typing import Optional

import cv2
import numpy as np

from .base import FrameProcessor, ProcessorResult


DEFAULT_MODEL_ID = "SimianLuo/LCM_Dreamshaper_v7"
DEFAULT_PROMPT = "watercolor illustration, clean expressive brushwork"


@dataclass(frozen=True)
class DiffusionConfig:
    backend: str = "local-mps"
    model_id: str = DEFAULT_MODEL_ID
    prompt: str = DEFAULT_PROMPT
    negative_prompt: str = "blurry, distorted, low quality, text, watermark"
    width: int = 384
    height: int = 216
    steps: int = 4
    strength: float = 0.35
    guidance_scale: float = 7.5
    seed: int = 1234
    target_fps: float = 1.0
    remote_url: str = "ws://127.0.0.1:8765"


class DiffusionProcessor(FrameProcessor):
    """Runs a lazy image-to-image model locally or through an SSH-forwarded worker."""

    name = "diffusion"
    is_heavy = True

    def __init__(
        self,
        backend: str = "local-mps",
        model_id: str = DEFAULT_MODEL_ID,
        prompt: str = DEFAULT_PROMPT,
        negative_prompt: str = "blurry, distorted, low quality, text, watermark",
        width: int = 384,
        height: int = 216,
        steps: int = 4,
        strength: float = 0.35,
        guidance_scale: float = 7.5,
        seed: int = 1234,
        target_fps: float = 1.0,
        remote_url: str = "ws://127.0.0.1:8765",
    ):
        backend = (backend or "local-mps").strip().lower()
        if backend not in ("local-mps", "remote-farmshare"):
            raise ValueError(f"Unsupported diffusion backend: {backend}")

        # Diffusion latent sizes must be divisible by eight. Keeping a fixed
        # 16:9 output prevents resolution drift in the WebRTC return track.
        width = max(64, int(width) // 8 * 8)
        height = max(64, int(height) // 8 * 8)
        self.config = DiffusionConfig(
            backend=backend,
            model_id=model_id,
            prompt=prompt,
            negative_prompt=negative_prompt,
            width=width,
            height=height,
            steps=max(1, min(8, int(steps))),
            strength=max(0.0, min(1.0, float(strength))),
            guidance_scale=max(0.0, float(guidance_scale)),
            seed=int(seed),
            target_fps=max(0.1, float(target_fps)),
            remote_url=remote_url,
        )
        self.min_process_interval_seconds = 1.0 / self.config.target_fps
        self._pipeline = None
        self._torch = None

    def validate_startup(self) -> None:
        """Fail before the Quest connects instead of silently falling back to CPU."""
        if self.config.backend == "remote-farmshare":
            return

        try:
            import torch
        except ImportError as error:
            raise RuntimeError("Diffusion requires PyTorch. Install requirements.txt first.") from error

        if not torch.backends.mps.is_available():
            raise RuntimeError(
                "local-mps requires an available PyTorch MPS device. "
                "This environment must be repaired before local diffusion; "
                "use --diffusion-backend remote-farmshare instead of CPU fallback."
            )

    def _load_local_pipeline(self):
        if self._pipeline is not None:
            return self._pipeline

        self.validate_startup()
        try:
            import torch
            from diffusers import AutoPipelineForImage2Image
        except ImportError as error:
            raise RuntimeError(
                "Diffusion dependencies are missing. Run pip install -r requirements.txt "
                "inside the questvisionstream environment."
            ) from error

        print(f"[Diffusion] Loading {self.config.model_id} on local MPS...")
        pipeline = AutoPipelineForImage2Image.from_pretrained(
            self.config.model_id,
            torch_dtype=torch.float32,
        )
        pipeline.to("mps")
        pipeline.set_progress_bar_config(disable=True)
        self._torch = torch
        self._pipeline = pipeline
        print("[Diffusion] Local MPS model loaded")
        return pipeline

    def _process_local(self, img: np.ndarray) -> np.ndarray:
        from PIL import Image

        pipeline = self._load_local_pipeline()
        resized = cv2.resize(img, (self.config.width, self.config.height), interpolation=cv2.INTER_AREA)
        input_image = Image.fromarray(cv2.cvtColor(resized, cv2.COLOR_BGR2RGB))
        generator = self._torch.Generator(device="mps").manual_seed(self.config.seed)
        output = pipeline(
            prompt=self.config.prompt,
            negative_prompt=self.config.negative_prompt,
            image=input_image,
            num_inference_steps=self.config.steps,
            strength=self.config.strength,
            guidance_scale=self.config.guidance_scale,
            generator=generator,
        ).images[0]
        return cv2.cvtColor(np.asarray(output.convert("RGB")), cv2.COLOR_RGB2BGR)

    def _process_remote(self, img: np.ndarray) -> tuple[np.ndarray, float]:
        """Send one frame through an SSH-forwarded localhost WebSocket worker."""
        try:
            from websockets.sync.client import connect
        except ImportError as error:
            raise RuntimeError("Remote diffusion requires websockets with sync client support.") from error

        success, encoded = cv2.imencode(".jpg", img, [int(cv2.IMWRITE_JPEG_QUALITY), 95])
        if not success:
            raise RuntimeError("Failed to encode frame for the remote diffusion worker.")

        request = {
            "type": "diffusion_request",
            "image_jpeg_base64": base64.b64encode(encoded.tobytes()).decode("ascii"),
            "config": {
                "model_id": self.config.model_id,
                "prompt": self.config.prompt,
                "negative_prompt": self.config.negative_prompt,
                "width": self.config.width,
                "height": self.config.height,
                "steps": self.config.steps,
                "strength": self.config.strength,
                "guidance_scale": self.config.guidance_scale,
                "seed": self.config.seed,
            },
        }
        import json

        with connect(self.config.remote_url, open_timeout=10, close_timeout=10, max_size=32 * 1024 * 1024) as websocket:
            websocket.send(json.dumps(request))
            response = json.loads(websocket.recv())

        if response.get("type") != "diffusion_result":
            raise RuntimeError(response.get("message", "Remote diffusion worker returned an invalid response."))
        output_bytes = base64.b64decode(response["image_png_base64"])
        output = cv2.imdecode(np.frombuffer(output_bytes, dtype=np.uint8), cv2.IMREAD_COLOR)
        if output is None:
            raise RuntimeError("Remote diffusion worker returned an undecodable image.")
        return output, float(response.get("processing_ms", 0.0))

    def process(self, img: np.ndarray, frame=None, frame_index: int = 0) -> ProcessorResult:
        started = time.perf_counter()
        if self.config.backend == "remote-farmshare":
            output, reported_processing_ms = self._process_remote(img)
        else:
            output = self._process_local(img)
            reported_processing_ms = 0.0

        processing_ms = (time.perf_counter() - started) * 1000.0
        return ProcessorResult(
            image=output,
            metadata={
                "processor": self.name,
                "frame_index": frame_index,
                "backend": self.config.backend,
                "model_id": self.config.model_id,
                "prompt": self.config.prompt,
                "diffusion_steps": self.config.steps,
                "diffusion_strength": self.config.strength,
                "reported_backend_processing_ms": round(reported_processing_ms, 3),
                "processor_elapsed_ms": round(processing_ms, 3),
            },
            kind="diffusion",
        )
