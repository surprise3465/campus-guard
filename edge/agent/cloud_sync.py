"""边缘与云端同步：心跳、配置拉取与缓存、Mock 检测事件上报。

运行方式：由 main.py 在配置了 CAMPUS_GUARD_CLOUD_URL + CAMPUS_GUARD_NODE_ID 时启动后台线程。
- 心跳响应携带 configVersion；与本地缓存不一致时拉取 /config 并落盘（断网仍可用缓存）。
- 本地用 MockEngine 产出检测结果，按配置的置信度阈值/冷却时间生成 Schema v2 事件，
  上报事件后上传一张烧框 JPEG 快照，模拟完整「RK3588 → 云端」链路。
"""
from __future__ import annotations

import io
import json
import os
import threading
import time
import uuid
from collections import deque
from datetime import datetime, timezone
from pathlib import Path
from typing import Any

from engines import MockEngine
from event_policy import EventPolicy

from cloud_client import CloudClient, CloudError

try:  # WSL/板上均有 Pillow；缺失时快照跳过但不影响事件上报
    from PIL import Image, ImageDraw
except Exception:  # pragma: no cover
    Image = None  # type: ignore[assignment]
    ImageDraw = None  # type: ignore[assignment]


def _utc_now_iso() -> str:
    return datetime.now(timezone.utc).isoformat(timespec="milliseconds").replace("+00:00", "Z")


class CloudSyncService:
    def __init__(
        self,
        cloud_url: str,
        node_id: str,
        data_dir: str | Path,
        *,
        agent_version: str = "0.1.0",
        heartbeat_interval: float = 5.0,
        event_interval: float = 4.0,
        request_timeout: float = 5.0,
    ) -> None:
        self.cloud_url = cloud_url.rstrip("/")
        self.node_id = node_id
        self.data_dir = Path(data_dir)
        self.config_path = self.data_dir / "config_cache.json"
        self.agent_version = agent_version
        self.heartbeat_interval = max(0.5, float(heartbeat_interval))
        self.event_interval = max(0.5, float(event_interval))

        self.client = CloudClient(self.cloud_url, timeout=request_timeout)
        self.engine = MockEngine()
        self.engine.load()
        self.policy = EventPolicy()

        self._lock = threading.RLock()
        self._config: dict | None = None
        self._config_version: int | None = None
        self._stop = threading.Event()
        self._thread: threading.Thread | None = None

        self._cloud_reachable = False
        self._last_heartbeat_at: str | None = None
        self._last_error: str | None = None
        self._events_sent = 0
        self._snapshots_sent = 0
        self._last_event_at: str | None = None
        self._frame_index = 0
        self._camera_cursor = 0
        self._recent_events: deque[dict] = deque(maxlen=20)
        self._prev_cpu: tuple[int, int] | None = None

    # ------------------------------------------------------------------ lifecycle
    def start(self) -> None:
        if self._thread and self._thread.is_alive():
            return
        self._stop.clear()
        self._load_cache()
        self._thread = threading.Thread(target=self._run, name="cg-cloud-sync", daemon=True)
        self._thread.start()

    def stop(self) -> None:
        self._stop.set()
        if self._thread and self._thread.is_alive():
            self._thread.join(timeout=3)

    # ------------------------------------------------------------------ state
    def snapshot_state(self) -> dict:
        with self._lock:
            config = self._config or {}
            cameras = config.get("cameras") or []
            return {
                "enabled": True,
                "nodeId": self.node_id,
                "cloudUrl": self.cloud_url,
                "cloudReachable": self._cloud_reachable,
                "configVersion": self._config_version,
                "configLoaded": self._config is not None,
                "cameraCount": len(cameras),
                "lastHeartbeatAt": self._last_heartbeat_at,
                "lastError": self._last_error,
                "eventsSent": self._events_sent,
                "snapshotsSent": self._snapshots_sent,
                "lastEventAt": self._last_event_at,
            }

    def get_config(self) -> dict | None:
        with self._lock:
            return json.loads(json.dumps(self._config)) if self._config is not None else None

    def get_recent_events(self) -> list[dict]:
        with self._lock:
            return list(self._recent_events)

    # ------------------------------------------------------------------ config cache
    def _load_cache(self) -> None:
        try:
            if self.config_path.is_file():
                cfg = json.loads(self.config_path.read_text(encoding="utf-8"))
                self._apply_config(cfg, persist=False, reason="cache")
        except Exception as exc:  # 缓存损坏不影响启动
            with self._lock:
                self._last_error = f"load cache failed: {exc}"

    def _apply_config(self, cfg: dict, *, persist: bool = True, reason: str = "cloud") -> None:
        with self._lock:
            self._config = cfg
            self._config_version = cfg.get("configVersion")
            self.policy.update_config(cfg.get("confidenceThreshold"), cfg.get("eventCooldownSeconds"))
            if persist:
                try:
                    self.data_dir.mkdir(parents=True, exist_ok=True)
                    tmp = self.config_path.with_suffix(".tmp")
                    tmp.write_text(json.dumps(cfg, ensure_ascii=False, indent=2), encoding="utf-8")
                    os.replace(tmp, self.config_path)
                except Exception as exc:
                    self._last_error = f"persist config failed: {exc}"
        print(
            f"[cloud-sync] config applied (reason={reason}) version={cfg.get('configVersion')} "
            f"cameras={len(cfg.get('cameras') or [])} models={len(cfg.get('models') or [])}",
            flush=True,
        )

    def _refresh_config_from_cloud(self, reason: str = "heartbeat") -> None:
        try:
            cfg = self.client.get_node_config(self.node_id)
            self._apply_config(cfg, persist=True, reason=reason)
        except CloudError as exc:
            with self._lock:
                self._last_error = f"fetch config failed: {exc}"

    # ------------------------------------------------------------------ main loop
    def _run(self) -> None:
        next_hb = 0.0
        next_event = time.monotonic() + 0.5
        while not self._stop.is_set():
            now = time.monotonic()
            if now >= next_hb:
                self._heartbeat_once()
                next_hb = time.monotonic() + self.heartbeat_interval
            if now >= next_event:
                emitted = self._emit_mock_event()
                next_event = time.monotonic() + (self.event_interval if emitted else 0.5)
            self._stop.wait(0.2)

    # ------------------------------------------------------------------ heartbeat
    def _heartbeat_once(self) -> None:
        payload: dict[str, Any] = {
            "pendingUploads": 0,
            "agentVersion": self.agent_version,
        }
        cpu = self._read_cpu_usage()
        if cpu is not None:
            payload["cpuUsagePercent"] = cpu
        mem = self._read_memory_usage()
        if mem is not None:
            payload["memoryUsagePercent"] = mem
        temp = self._read_temperature()
        if temp is not None:
            payload["temperatureC"] = temp
        uptime = self._read_uptime()
        if uptime is not None:
            payload["uptimeSeconds"] = uptime

        try:
            resp = self.client.send_heartbeat(self.node_id, payload) or {}
            with self._lock:
                self._cloud_reachable = True
                self._last_heartbeat_at = _utc_now_iso()
                self._last_error = None
            cloud_version = resp.get("configVersion")
            if self._config is None or cloud_version != self._config_version:
                self._refresh_config_from_cloud(reason="heartbeat")
        except CloudError as exc:
            with self._lock:
                self._cloud_reachable = False
                self._last_error = str(exc)

    # ------------------------------------------------------------------ mock event
    def _emit_mock_event(self) -> bool:
        with self._lock:
            cfg = self._config
            if not cfg:
                return False
        cameras = [c for c in (cfg.get("cameras") or []) if c.get("enabled", True)]
        if not cameras:
            return False

        with self._lock:
            camera = cameras[self._camera_cursor % len(cameras)]
            self._camera_cursor += 1
            frame_index = self._frame_index
            self._frame_index += 1

        models = cfg.get("models") or []
        model = models[0] if models else {
            "name": "mock", "version": "v0", "taskType": "weapon_detection",
            "precision": "mock", "backend": "mock", "labels": ["knife"],
        }
        labels = model.get("labels") or ["knife"]
        label_idx = frame_index % len(labels)
        class_name = labels[label_idx]
        threshold = float(cfg.get("confidenceThreshold", 0.25))
        confidence = round(min(0.999, max(0.85, threshold + 0.05)), 3)
        if confidence < threshold:
            return False

        if not self.policy.should_emit(camera["cameraId"], confidence):
            return False

        # 归一化 bbox（0~1），随帧号轻微移动，便于前端观察
        x = round(0.12 + (frame_index * 7 % 35) / 100.0, 3)
        y = round(0.18 + (frame_index * 5 % 30) / 100.0, 3)
        w, h = 0.18, 0.24

        event_id = str(uuid.uuid4())
        timestamp_ns = time.time_ns()
        t0 = time.perf_counter()
        detections = self.engine.infer(None)  # MockEngine 不依赖画面
        inference_ms = round((time.perf_counter() - t0) * 1000.0, 3)

        event = {
            "schema_version": 2,
            "event_id": event_id,
            "type": model.get("taskType") or "weapon_detection",
            "node_id": self.node_id,
            "camera_id": camera["cameraId"],
            "frame_index": frame_index,
            "timestamp_ns": timestamp_ns,
            "image_shape": [360, 640, 3],
            "model": {
                "name": model.get("name"),
                "version": model.get("version"),
                "precision": model.get("precision") or model.get("backend"),
                "backend": model.get("backend") or model.get("precision"),
            },
            "inference_ms": inference_ms,
            "detections": [
                {
                    "track_id": frame_index + 1,
                    "class_id": label_idx,
                    "class_name": class_name,
                    "confidence": confidence,
                    "bbox": [x, y, w, h],
                }
            ],
            "thumb": {"w": 640, "h": 360},
        }

        try:
            status, result = self.client.ingest_event(event)
            snapshot_ok = False
            snapshot_url = None
            image_bytes = self._make_snapshot(camera, class_name, confidence, (x, y, w, h))
            if image_bytes:
                try:
                    snap = self.client.upload_snapshot(
                        event_id, image_bytes, filename=f"{event_id}.jpg", width=640, height=360
                    )
                    snapshot_ok = True
                    snapshot_url = (snap or {}).get("snapshotUrl")
                except CloudError as exc:
                    with self._lock:
                        self._last_error = f"snapshot upload failed: {exc}"

            now_iso = _utc_now_iso()
            with self._lock:
                self._cloud_reachable = True
                self._last_error = None
                self._events_sent += 1
                self._last_event_at = now_iso
                if snapshot_ok:
                    self._snapshots_sent += 1
                self._recent_events.appendleft({
                    "eventId": event_id,
                    "eventType": event["type"],
                    "cameraId": camera["cameraId"],
                    "cameraName": camera.get("name"),
                    "className": class_name,
                    "confidence": confidence,
                    "bbox": [x, y, w, h],
                    "timestamp": now_iso,
                    "status": (result or {}).get("status", "unknown"),
                    "snapshotUploaded": snapshot_ok,
                    "snapshotUrl": snapshot_url,
                })
            print(
                f"[cloud-sync] event {event_id} type={event['type']} label={class_name} "
                f"camera={camera.get('name')} confidence={confidence} http={status} snapshot={snapshot_ok}",
                flush=True,
            )
            return True
        except CloudError as exc:
            with self._lock:
                self._cloud_reachable = False
                self._last_error = str(exc)
            print(f"[cloud-sync] event upload failed: {exc}", flush=True)
            return False

    # ------------------------------------------------------------------ snapshot
    def _make_snapshot(self, camera: dict, label: str, confidence: float, bbox: tuple[float, float, float, float]) -> bytes | None:
        if Image is None or ImageDraw is None:
            return None
        width, height = 640, 360
        img = Image.new("RGB", (width, height), (14, 22, 32))
        draw = ImageDraw.Draw(img)
        # 简单操场/建筑背景色块，让快照不是纯色
        draw.rectangle([0, int(height * 0.62), width, height], fill=(22, 36, 46))
        draw.rectangle([40, 80, 190, 250], outline=(50, 72, 88), width=2)
        x, y, w, h = bbox
        x1, y1 = int(x * width), int(y * height)
        x2, y2 = int((x + w) * width), int((y + h) * height)
        draw.rectangle([x1, y1, x2, y2], outline=(255, 72, 72), width=3)
        draw.text((x1 + 5, max(2, y1 - 14)), f"{label} {confidence:.2f}", fill=(255, 214, 102))
        draw.text((10, 10), f"CampusGuard edge mock | {camera.get('name', '')}", fill=(140, 160, 178))
        buf = io.BytesIO()
        img.save(buf, format="JPEG", quality=78)
        return buf.getvalue()

    # ------------------------------------------------------------------ local metrics
    def _read_cpu_usage(self) -> float | None:
        try:
            with open("/proc/stat", "r", encoding="utf-8") as f:
                parts = f.readline().split()
            vals = [int(v) for v in parts[1:]]
            idle = vals[3] + (vals[4] if len(vals) > 4 else 0)
            total = sum(vals)
            pct = None
            if self._prev_cpu is not None:
                d_total = total - self._prev_cpu[0]
                d_idle = idle - self._prev_cpu[1]
                if d_total > 0:
                    pct = round(100.0 * (1.0 - d_idle / d_total), 1)
            self._prev_cpu = (total, idle)
            return pct
        except Exception:
            return None

    @staticmethod
    def _read_memory_usage() -> float | None:
        try:
            info = {}
            with open("/proc/meminfo", "r", encoding="utf-8") as f:
                for line in f:
                    parts = line.split()
                    if len(parts) >= 2 and parts[0].endswith(":"):
                        info[parts[0][:-1]] = int(parts[1])
            total = info.get("MemTotal", 0)
            avail = info.get("MemAvailable", 0)
            if total <= 0:
                return None
            return round(100.0 * (total - avail) / total, 1)
        except Exception:
            return None

    @staticmethod
    def _read_temperature() -> float | None:
        try:
            raw = Path("/sys/class/thermal/thermal_zone0/temp").read_text(encoding="utf-8").strip()
            val = float(raw)
            return round(val / 1000.0 if val > 200 else val, 1)
        except Exception:
            return None

    @staticmethod
    def _read_uptime() -> int | None:
        try:
            return int(float(Path("/proc/uptime").read_text(encoding="utf-8").split()[0]))
        except Exception:
            return None
