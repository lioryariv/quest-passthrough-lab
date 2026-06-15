from .base import FrameProcessor, ProcessorResult


class IdentityProcessor(FrameProcessor):
    name = "identity"

    def process(self, img, frame=None, frame_index: int = 0) -> ProcessorResult:
        return ProcessorResult(
            image=img,
            metadata={"processor": self.name, "frame_index": frame_index},
            kind="identity",
        )

