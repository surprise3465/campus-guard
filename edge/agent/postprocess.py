"""后处理占位：复用 yolo26_postprocess.py（letterbox 还原 + NMS）。

接入时从板上工作区同步实现，保持与模型转换侧口径一致；bbox 输出归一化 0~1。
"""
from __future__ import annotations

from typing import List

from engines.base import Detection


def postprocess(outputs, orig_shape) -> List[Detection]:
    """outputs: 模型原始输出；orig_shape: (H, W)；返回归一化 bbox 检测列表。"""
    raise NotImplementedError
