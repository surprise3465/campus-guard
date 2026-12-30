"""推理流水线骨架：RTSP(子码流 640x360) -> 解码 -> 推理 -> 后处理 -> 事件策略 -> 上报/缓存。

具体实现接入时补全；此处固定模块职责与对外接口，避免边云契约漂移。
"""
from __future__ import annotations

from engines import InferenceEngine


class Pipeline:
    def __init__(self, engine: InferenceEngine, rtsp_url: str) -> None:
        self.engine = engine
        self.rtsp_url = rtsp_url
        self._running = False

    def start(self) -> None:
        """启动拉流 + 推理循环（实现时用独立线程/进程，多路各自一条）。"""
        raise NotImplementedError

    def stop(self) -> None:
        raise NotImplementedError

    @property
    def running(self) -> bool:
        return self._running
