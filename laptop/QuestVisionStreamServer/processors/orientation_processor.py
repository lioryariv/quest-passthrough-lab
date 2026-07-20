"""A visible orientation probe for the end-to-end WebRTC return path.

This is intentionally not a camera correction. It stamps labels into the
laptop's BGR output so one Quest test can identify whether an image becomes
inverted before or after it leaves the laptop.
"""

import cv2

from .base import FrameProcessor, ProcessorResult


class OrientationProcessor(FrameProcessor):
    name = "orientation"

    def process(self, img, frame=None, frame_index: int = 0) -> ProcessorResult:
        output = img.copy()
        height, width = output.shape[:2]
        band_height = max(24, height // 7)
        font_scale = max(0.45, min(width, height) / 900.0)
        thickness = max(1, int(font_scale * 2))

        # OpenCV uses BGR: green top band and red bottom band make inversion
        # obvious even when a headset capture makes text hard to read.
        cv2.rectangle(output, (0, 0), (width - 1, band_height), (0, 180, 0), -1)
        cv2.rectangle(output, (0, height - band_height), (width - 1, height - 1), (0, 0, 220), -1)
        cv2.putText(
            output,
            "LAPTOP OUTPUT TOP",
            (12, max(20, band_height - 10)),
            cv2.FONT_HERSHEY_SIMPLEX,
            font_scale,
            (255, 255, 255),
            thickness,
            cv2.LINE_AA,
        )
        cv2.putText(
            output,
            "LAPTOP OUTPUT BOTTOM",
            (12, height - max(10, band_height // 3)),
            cv2.FONT_HERSHEY_SIMPLEX,
            font_scale,
            (255, 255, 255),
            thickness,
            cv2.LINE_AA,
        )
        cv2.arrowedLine(
            output,
            (width // 2, height - band_height - 8),
            (width // 2, band_height + 8),
            (0, 255, 255),
            thickness,
            cv2.LINE_AA,
            tipLength=0.08,
        )

        return ProcessorResult(
            image=output,
            metadata={"processor": self.name, "frame_index": frame_index},
            kind="orientation-probe",
        )
