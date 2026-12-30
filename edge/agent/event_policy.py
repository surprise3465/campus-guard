"""事件策略：冷却 / 去重 / 连续帧确认（避免误报刷屏）。骨架占位。"""
from __future__ import annotations


class EventPolicy:
    def should_emit(self, detection) -> bool:
        raise NotImplementedError
