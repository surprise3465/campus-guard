"""事件上报器：重试退避 + 幂等(event_id) + 断网补传。骨架占位。"""
from __future__ import annotations


class Uploader:
    async def upload(self, event) -> None:
        raise NotImplementedError
