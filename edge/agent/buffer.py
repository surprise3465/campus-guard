"""离线队列：SQLite(buffer.db) 缓存未上报事件，恢复后补传。骨架占位。"""
from __future__ import annotations


class EventBuffer:
    def enqueue(self, event) -> None:
        raise NotImplementedError

    def dequeue_batch(self, limit: int = 100):
        raise NotImplementedError
