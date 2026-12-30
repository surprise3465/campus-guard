"""ONNX Runtime(CPU) 推理引擎占位 —— 用于对照实验，非主链路。"""
from __future__ import annotations

from typing import List

import numpy as np

from .base import Detection


class OnnxEngine:
    def __init__(self, model_path: str, threads: int = 4) -> None:
        self.model_path = model_path
        self.threads = threads
        self._sess = None

    def load(self) -> None:
        import onnxruntime as ort  # 延迟导入

        so = ort.SessionOptions()
        so.intra_op_num_threads = self.threads
        self._sess = ort.InferenceSession(
            self.model_path, sess_options=so, providers=["CPUExecutionProvider"]
        )

    def infer(self, frame_bgr: np.ndarray) -> List[Detection]:
        if self._sess is None:
            raise RuntimeError("engine not loaded")
        raise NotImplementedError

    def release(self) -> None:
        self._sess = None
