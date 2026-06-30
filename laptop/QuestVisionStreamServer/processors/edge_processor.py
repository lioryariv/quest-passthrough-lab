import cv2

from .base import FrameProcessor, ProcessorResult


class EdgeProcessor(FrameProcessor):
    name = "edge"

    def __init__(self, canny_low: int = 60, canny_high: int = 160, blur_kernel: int = 5):
        self.canny_low = canny_low
        self.canny_high = canny_high
        self.blur_kernel = max(1, blur_kernel | 1)

    def process(self, img, frame=None, frame_index: int = 0) -> ProcessorResult:
        gray = cv2.cvtColor(img, cv2.COLOR_BGR2GRAY)
        blurred = cv2.GaussianBlur(gray, (self.blur_kernel, self.blur_kernel), 0)
        edges = cv2.Canny(blurred, self.canny_low, self.canny_high)
        color = cv2.cvtColor(edges, cv2.COLOR_GRAY2BGR)
        return ProcessorResult(
            image=color,
            metadata={
                "processor": self.name,
                "frame_index": frame_index,
                "canny_low": self.canny_low,
                "canny_high": self.canny_high,
                "blur_kernel": self.blur_kernel,
            },
            kind="edges",
        )
