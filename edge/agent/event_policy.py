"""事件策略：置信度阈值 + 同摄像头冷却（避免误报/刷屏）。"""
from __future__ import annotations

import time


class EventPolicy:
    def __init__(self, confidence_threshold: float = 0.25, cooldown_seconds: float = 5.0) -> None:
        self.confidence_threshold = float(confidence_threshold)
        self.cooldown_seconds = float(cooldown_seconds)
        self._last_emit: dict[str, float] = {}

    def update_config(self, confidence_threshold: float | None, cooldown_seconds: float | None) -> None:
        if confidence_threshold is not None:
            self.confidence_threshold = float(confidence_threshold)
        if cooldown_seconds is not None:
            self.cooldown_seconds = float(cooldown_seconds)

    def reset(self) -> None:
        self._last_emit.clear()

    def should_emit(self, camera_id: str, confidence: float, now: float | None = None) -> bool:
        if confidence < self.confidence_threshold:
            return False
        now = time.monotonic() if now is None else now
        last = self._last_emit.get(camera_id)
        if last is not None and (now - last) < self.cooldown_seconds:
            return False
        self._last_emit[camera_id] = now
        return True
