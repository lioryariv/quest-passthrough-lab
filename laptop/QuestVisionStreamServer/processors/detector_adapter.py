from typing import Any, Callable

from .base import FrameProcessor, ProcessorResult


class DetectorAdapter(FrameProcessor):
    def __init__(self, name: str, detector: Callable[[Any, Any], Any]):
        self.name = name
        self.detector = detector

    def process(self, img, frame=None, frame_index: int = 0) -> ProcessorResult:
        result = self.detector(img, frame)

        if isinstance(result, tuple) and len(result) == 2:
            processed_img, detections = result
            metadata = {
                "processor": self.name,
                "frame_index": frame_index,
            }
            return ProcessorResult(
                image=processed_img,
                detections=detections or [],
                metadata=metadata,
                kind="detections",
            )

        if isinstance(result, dict):
            return ProcessorResult(
                image=img,
                metadata={"processor": self.name, "frame_index": frame_index, **result},
                kind="metadata",
            )

        if isinstance(result, list):
            return ProcessorResult(
                image=img,
                detections=result,
                metadata={"processor": self.name, "frame_index": frame_index},
                kind="detections",
            )

        return ProcessorResult(
            image=img,
            metadata={"processor": self.name, "frame_index": frame_index},
            kind="frame",
        )

