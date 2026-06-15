from dataclasses import dataclass, field
from typing import Any, Dict, List, Optional

import numpy as np


@dataclass
class ProcessorResult:
    image: Optional[np.ndarray]
    detections: List[Dict[str, Any]] = field(default_factory=list)
    metadata: Dict[str, Any] = field(default_factory=dict)
    kind: str = "frame"


class FrameProcessor:
    name = "base"

    def process(self, img: np.ndarray, frame=None, frame_index: int = 0) -> ProcessorResult:
        raise NotImplementedError

