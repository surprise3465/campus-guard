"""Mock 引擎：不依赖 NPU/ONNX，供前端联调与无硬件环境使用。"""
from __future__ import annotations

from typing import List

import numpy as np

from .base import Detection


class MockEngine:
    def __init__(self, fake_detections: List[Detection] | None = None) -> None:
        self._dets = fake_detections or []
        self.loaded = False

    def load(self) -> None:
        self.loaded = True

    def infer(self, frame_bgr: np.ndarray) -> List[Detection]:
        return list(self._dets)

    def release(self) -> None:
        self.loaded = False
