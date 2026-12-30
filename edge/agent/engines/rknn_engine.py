"""RKNN(NPU) 推理引擎 —— 仅在 RK3588 / 转换环境可用。

骨架阶段只固定接口签名；具体实现接入时补全（参考 board_benchmarks 脚本）。
多核并发时每路进程显式 core_mask 绑不同核（见报告 §11.6，显式绑核优于 AUTO）。
"""
from __future__ import annotations

from typing import List

import numpy as np

from .base import Detection


class RknnEngine:
    def __init__(self, model_path: str, core_mask: int = 0) -> None:
        self.model_path = model_path
        self.core_mask = core_mask
        self._rk = None

    def load(self) -> None:
        from rknnlite.api import RKNNLite  # 延迟导入：x86 环境无此包

        self._rk = RKNNLite()
        if self._rk.load_rknn(self.model_path) != 0:
            raise RuntimeError(f"load rknn failed: {self.model_path}")
        if self._rk.init_runtime(core_mask=self.core_mask) != 0:
            raise RuntimeError("init_runtime failed")

    def infer(self, frame_bgr: np.ndarray) -> List[Detection]:
        if self._rk is None:
            raise RuntimeError("engine not loaded")
        # TODO: preprocess(letterbox 320) -> inference(data_format='nhwc') -> postprocess
        raise NotImplementedError

    def release(self) -> None:
        if self._rk is not None:
            self._rk.release()
            self._rk = None
