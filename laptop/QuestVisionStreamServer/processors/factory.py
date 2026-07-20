from .base import FrameProcessor
from .detector_adapter import DetectorAdapter
from .edge_processor import EdgeProcessor
from .identity_processor import IdentityProcessor

AVAILABLE_PROCESSORS = (
    "identity",
    "orientation",
    "edge",
    "yolo",
    "florence2",
    "owl2",
    "grounding_dino",
    "body",
    "diffusion",
)


def list_available_processors() -> list[str]:
    return list(AVAILABLE_PROCESSORS)


def create_processor(name: str, **kwargs) -> FrameProcessor | None:
    name = (name or "").lower().strip()

    if name in ("identity", "passthrough", "noop", "none"):
        return IdentityProcessor()

    if name in ("orientation", "orientation-probe"):
        from .orientation_processor import OrientationProcessor
        return OrientationProcessor()

    if name in ("edge", "edges", "canny"):
        return EdgeProcessor()

    if name == "yolo":
        from detectors.yolo_detector import detect_objects
        return DetectorAdapter("yolo", detect_objects)

    if name == "florence2":
        from detectors.florence2_detector import detect_objects
        return DetectorAdapter("florence2", detect_objects)

    if name in ("owl2", "owlv2"):
        from detectors.owlv2_detector import detect_objects
        return DetectorAdapter("owlv2", detect_objects)

    if name == "grounding_dino":
        from detectors.grounding_dino_detector import detect_objects
        return DetectorAdapter("grounding_dino", detect_objects)

    if name == "body":
        from detectors.body_tracker import track_body
        return DetectorAdapter("body", track_body)

    if name == "diffusion":
        from .diffusion_processor import DiffusionProcessor
        return DiffusionProcessor(**kwargs)

    return None
