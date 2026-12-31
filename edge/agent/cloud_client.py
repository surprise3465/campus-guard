"""云端 REST 客户端（标准库 urllib，无额外依赖）。

对接云端 Ingest API：
- GET  /api/v1/ingest/nodes/{id}/config
- POST /api/v1/ingest/nodes/{id}/heartbeat
- POST /api/v1/ingest/events
- POST /api/v1/ingest/events/{eventId}/snapshot
"""
from __future__ import annotations

import json
import urllib.error
import urllib.request
import uuid
from typing import Any


class CloudError(RuntimeError):
    """云端请求失败（网络不可用或非 2xx 响应）。"""


class CloudClient:
    def __init__(self, base_url: str, timeout: float = 5.0) -> None:
        self.base_url = base_url.rstrip("/")
        self.timeout = timeout

    def _request(
        self,
        method: str,
        path: str,
        *,
        json_body: Any = None,
        body: bytes | None = None,
        content_type: str | None = None,
    ) -> tuple[int, Any]:
        headers = {"Accept": "application/json"}
        if json_body is not None:
            body = json.dumps(json_body, ensure_ascii=False).encode("utf-8")
            content_type = "application/json"
        if content_type:
            headers["Content-Type"] = content_type

        req = urllib.request.Request(self.base_url + path, data=body, headers=headers, method=method)
        try:
            with urllib.request.urlopen(req, timeout=self.timeout) as resp:
                raw = resp.read()
                data = json.loads(raw.decode("utf-8")) if raw else None
                return resp.status, data
        except urllib.error.HTTPError as e:
            detail = e.read().decode("utf-8", "replace")[:300]
            raise CloudError(f"{method} {path} -> HTTP {e.code}: {detail}") from e
        except urllib.error.URLError as e:
            raise CloudError(f"{method} {path} failed: {e.reason}") from e

    def get_node_config(self, node_id: str) -> dict:
        _, data = self._request("GET", f"/api/v1/ingest/nodes/{node_id}/config")
        return data

    def send_heartbeat(self, node_id: str, payload: dict) -> dict:
        _, data = self._request("POST", f"/api/v1/ingest/nodes/{node_id}/heartbeat", json_body=payload)
        return data

    def ingest_event(self, event: dict) -> tuple[int, dict | None]:
        return self._request("POST", "/api/v1/ingest/events", json_body=event)

    def upload_snapshot(
        self,
        event_id: str,
        image_bytes: bytes,
        *,
        filename: str = "snapshot.jpg",
        width: int | None = None,
        height: int | None = None,
    ) -> dict:
        boundary = "----cg" + uuid.uuid4().hex
        parts = bytearray()
        for name, value in (("width", width), ("height", height)):
            if value is None:
                continue
            parts += f"--{boundary}\r\nContent-Disposition: form-data; name=\"{name}\"\r\n\r\n{value}\r\n".encode()
        parts += (
            f"--{boundary}\r\n"
            f"Content-Disposition: form-data; name=\"file\"; filename=\"{filename}\"\r\n"
            "Content-Type: image/jpeg\r\n\r\n"
        ).encode()
        parts += image_bytes
        parts += f"\r\n--{boundary}--\r\n".encode()

        _, data = self._request(
            "POST",
            f"/api/v1/ingest/events/{event_id}/snapshot",
            body=bytes(parts),
            content_type=f"multipart/form-data; boundary={boundary}",
        )
        return data
