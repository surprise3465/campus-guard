"""RKNN(NPU) 推理引擎 —— 仅在 RK3588 / 转换环境可用。

流程：letterbox(320) -> RKNNLite.inference(data_format="nhwc") -> yolo26 后处理(NMS)
输出 Detection 的 bbox 统一转换为归一化 [x, y, w, h]（0~1，相对原始帧）。
多核并发时每路进程显式 core_mask 绑不同核（见报告 §11.6，显式绑核优于 AUTO）。
"""
from __future__ import annotations

import time
from typing import List

import numpy as np

from .base import Detection
from postprocess import postprocess_yolo26, preprocess_image


class RknnEngine:
    def __init__(
        self,
        model_path: str,
        core_mask: int = 0,
        *,
        input_size: int = 320,
        conf_threshold: float = 0.25,
        iou_threshold: float = 0.7,
        class_names: tuple[str, ...] = ("knife", "pistol"),
        apply_sigmoid: bool = True,
    ) -> None:
        self.model_path = model_path
        self.core_mask = core_mask
        self.input_size = input_size
        self.conf_threshold = conf_threshold
        self.iou_threshold = iou_threshold
        self.class_names = tuple(class_names)
        self.apply_sigmoid = apply_sigmoid
        self._rk = None
        self.loaded = False
        self.last_inference_ms: float | None = None

    def set_thresholds(self, conf_threshold: float | None = None, iou_threshold: float | None = None) -> None:
        if conf_threshold is not None:
            self.conf_threshold = float(conf_threshold)
        if iou_threshold is not None:
            self.iou_threshold = float(iou_threshold)

    def load(self) -> None:
        from rknnlite.api import RKNNLite  # 延迟导入：x86 环境无此包

        self._rk = RKNNLite()
        if self._rk.load_rknn(self.model_path) != 0:
            raise RuntimeError(f"load rknn failed: {self.model_path}")
        if self._rk.init_runtime(core_mask=self.core_mask) != 0:
            raise RuntimeError("init_runtime failed")
        # 预热：避免首帧推理耗时异常
        dummy = np.zeros((1, self.input_size, self.input_size, 3), dtype=np.uint8)
        self._rk.inference(inputs=[dummy], data_format="nhwc")
        self.loaded = True

    def infer(
        self,
        frame_bgr: np.ndarray,
        *,
        conf_threshold: float | None = None,
        iou_threshold: float | None = None,
    ) -> List[Detection]:
        if self._rk is None:
            raise RuntimeError("engine not loaded")
        if frame_bgr is None or frame_bgr.ndim != 3 or frame_bgr.shape[2] != 3:
            return []

        tensor, meta = preprocess_image(frame_bgr, size=self.input_size, data_format="nhwc")
        t0 = time.perf_counter()
        outputs = self._rk.inference(inputs=[tensor], data_format="nhwc")
        self.last_inference_ms = round((time.perf_counter() - t0) * 1000.0, 2)
        if not outputs:
            return []

        pred = np.array(outputs[0], dtype=np.float32, copy=True)
        if pred.ndim == 3:
            pred = pred[0]
        # RKNN 输出的类别通道是截断到 >=0 的 logits（实测背景=0、前景可达 1.64），
        # 与 ONNX 概率输出对照：正 logit 做 sigmoid 才对应 ONNX 置信度，0 仍视为背景。
        if self.apply_sigmoid and pred.shape[0] == 4 + len(self.class_names):
            cls = pred[4:, :]
            pred[4:, :] = np.where(cls > 0, 1.0 / (1.0 + np.exp(-cls)), 0.0)

        raw = postprocess_yolo26(
            pred[None, ...],
            meta,
            conf_threshold=self.conf_threshold if conf_threshold is None else conf_threshold,
            iou_threshold=self.iou_threshold if iou_threshold is None else iou_threshold,
            class_names=self.class_names,
        )

        h, w = frame_bgr.shape[:2]
        detections: List[Detection] = []
        for item in raw:
            x1, y1, x2, y2 = [float(v) for v in item["xyxy"]]
            x1 = max(0.0, min(float(w), x1))
            y1 = max(0.0, min(float(h), y1))
            x2 = max(0.0, min(float(w), x2))
            y2 = max(0.0, min(float(h), y2))
            bw = max(0.0, x2 - x1)
            bh = max(0.0, y2 - y1)
            if bw <= 0 or bh <= 0:
                continue
            detections.append(
                Detection(
                    label=str(item["class_name"]),
                    confidence=float(item["confidence"]),
                    bbox=(
                        round(x1 / w, 4),
                        round(y1 / h, 4),
                        round(bw / w, 4),
                        round(bh / h, 4),
                    ),
                )
            )
        return detections

    def release(self) -> None:
        if self._rk is not None:
            self._rk.release()
            self._rk = None
        self.loaded = False
