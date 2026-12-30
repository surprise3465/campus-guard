"""推理引擎统一接口（报告：engines/ 做统一接口 infer(frame)->detections）。"""
from __future__ import annotations

from dataclasses import dataclass
from typing import List, Protocol

import numpy as np


@dataclass
class Detection:
    label: str
    confidence: float
    bbox: tuple[float, float, float, float]  # 归一化 x,y,w,h (0~1)，相对原始帧
    track_id: int | None = None


class InferenceEngine(Protocol):
    def load(self) -> None: ...
    def infer(self, frame_bgr: np.ndarray) -> List[Detection]: ...
    def release(self) -> None: ...
