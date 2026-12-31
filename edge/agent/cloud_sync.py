"""边缘与云端同步：心跳、配置拉取与缓存、检测事件上报。

运行方式：由 main.py 在配置了 CAMPUS_GUARD_CLOUD_URL + CAMPUS_GUARD_NODE_ID 时启动后台线程。
- 心跳响应携带 configVersion；与本地缓存不一致时拉取 /config 并落盘（断网仍可用缓存）。
- 推理引擎可选：
  * mock（默认）：MockEngine 生成合成检测事件，供前端联调。
  * rknn：RknnEngine 在 RK3588 NPU 上跑 best-rk3588.rknn；帧来源支持
    RTSP 拉流（CAMPUS_GUARD_RTSP_URL）或本地样例帧目录（CAMPUS_GUARD_FRAME_DIR）。
- 事件按配置的置信度阈值/冷却时间生成 Schema v2，并在真实帧上烧框生成 JPEG 快照上传。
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

os.environ.setdefault("OPENCV_FFMPEG_CAPTURE_OPTIONS", "rtsp_transport;tcp")

try:  # WSL/板上均有 Pillow；缺失时 Mock 快照跳过但不影响事件上报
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
        engine_name: str = "mock",
        model_path: str | None = None,
        frame_dir: str | None = None,
        rtsp_url: str | None = None,
        core_mask: int = 0,
    ) -> None:
        self.cloud_url = cloud_url.rstrip("/")
        self.node_id = node_id
        self.data_dir = Path(data_dir)
        self.config_path = self.data_dir / "config_cache.json"
        self.agent_version = agent_version
        self.heartbeat_interval = max(0.5, float(heartbeat_interval))
        self.event_interval = max(0.5, float(event_interval))

        self.client = CloudClient(self.cloud_url, timeout=request_timeout)
        self.engine_name = (engine_name or "mock").strip().lower()
        self.model_path = model_path or "/root/campus-guard-edge/models/best-rk3588.rknn"
        self.rtsp_url = (rtsp_url or "").strip() or None
        self.class_names = ("knife", "pistol")
        self._frame_dir = Path(frame_dir) if frame_dir else None
        self._frame_paths = self._discover_frames()
        self._frame_cursor = 0
        self._capture = None

        if self.engine_name == "rknn":
            from engines.rknn_engine import RknnEngine

            self.engine: Any = RknnEngine(
                self.model_path,
                core_mask=core_mask,
                class_names=self.class_names,
            )
        else:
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
        self._last_metrics: dict[str, Any] = {}
        self._last_inference_ms: float | None = None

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
        if self._capture is not None:
            try:
                self._capture.release()
            except Exception:
                pass
            self._capture = None
        try:
            self.engine.release()
        except Exception:
            pass

    # ------------------------------------------------------------------ state
    def snapshot_state(self) -> dict:
        with self._lock:
            config = self._config or {}
            cameras = config.get("cameras") or []
            if self.rtsp_url:
                source = "rtsp"
            elif self._frame_paths:
                source = "frames"
            else:
                source = "mock"
            return {
                "enabled": True,
                "nodeId": self.node_id,
                "cloudUrl": self.cloud_url,
                "engine": self.engine_name,
                "frameSource": source,
                "rtspUrl": self.rtsp_url,
                "framesAvailable": len(self._frame_paths),
                "cloudReachable": self._cloud_reachable,
                "configVersion": self._config_version,
                "configLoaded": self._config is not None,
                "cameraCount": len(cameras),
                "lastHeartbeatAt": self._last_heartbeat_at,
                "lastError": self._last_error,
                "eventsSent": self._events_sent,
                "snapshotsSent": self._snapshots_sent,
                "lastEventAt": self._last_event_at,
                "lastInferenceMs": self._last_inference_ms,
                "lastMetrics": dict(self._last_metrics),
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
            if hasattr(self.engine, "set_thresholds"):
                self.engine.set_thresholds(conf_threshold=cfg.get("confidenceThreshold"))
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
            f"cameras={len(cfg.get('cameras') or [])} models={len(cfg.get('models') or [])} "
            f"threshold={cfg.get('confidenceThreshold')}",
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
                emitted = self._emit_event()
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

        with self._lock:
            self._last_metrics = {
                k: payload[k]
                for k in ("cpuUsagePercent", "memoryUsagePercent", "temperatureC", "uptimeSeconds")
                if k in payload
            }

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

    # ------------------------------------------------------------------ event dispatch
    def _emit_event(self) -> bool:
        if self.engine_name == "rknn":
            return self._emit_rknn_event()
        return self._emit_mock_event()

    def _pick_camera(self, cfg: dict) -> tuple[dict, int] | None:
        cameras = [c for c in (cfg.get("cameras") or []) if c.get("enabled", True)]
        if not cameras:
            return None
        with self._lock:
            camera = cameras[self._camera_cursor % len(cameras)]
            self._camera_cursor += 1
            frame_index = self._frame_index
            self._frame_index += 1
        return camera, frame_index

    @staticmethod
    def _pick_model(cfg: dict, default_backend: str) -> dict:
        models = cfg.get("models") or []
        if models:
            return models[0]
        return {
            "name": "mock" if default_backend == "mock" else "yolo26s",
            "version": "v0" if default_backend == "mock" else "v1",
            "taskType": "weapon_detection",
            "precision": default_backend,
            "backend": default_backend,
            "labels": ["knife"],
        }

    # ------------------------------------------------------------------ mock event
    def _emit_mock_event(self) -> bool:
        with self._lock:
            cfg = self._config
        if not cfg:
            return False
        picked = self._pick_camera(cfg)
        if picked is None:
            return False
        camera, frame_index = picked

        model = self._pick_model(cfg, "mock")
        labels = model.get("labels") or ["knife"]
        label_idx = frame_index % len(labels)
        class_name = labels[label_idx]
        threshold = float(cfg.get("confidenceThreshold", 0.25))
        confidence = round(min(0.999, max(0.85, threshold + 0.05)), 3)
        if confidence < threshold:
            return False
        if not self.policy.should_emit(camera["cameraId"], confidence):
            return False

        x = round(0.12 + (frame_index * 7 % 35) / 100.0, 3)
        y = round(0.18 + (frame_index * 5 % 30) / 100.0, 3)
        w, h = 0.18, 0.24

        event_id = str(uuid.uuid4())
        t0 = time.perf_counter()
        self.engine.infer(None)  # MockEngine 不依赖画面
        inference_ms = round((time.perf_counter() - t0) * 1000.0, 3)

        event = {
            "schema_version": 2,
            "event_id": event_id,
            "type": model.get("taskType") or "weapon_detection",
            "node_id": self.node_id,
            "camera_id": camera["cameraId"],
            "frame_index": frame_index,
            "timestamp_ns": time.time_ns(),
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
        dets = [{"class_name": class_name, "class_id": label_idx, "confidence": confidence, "bbox": [x, y, w, h]}]
        image_bytes = self._make_mock_snapshot(camera, class_name, confidence, (x, y, w, h))
        return self._publish_event(event, camera, image_bytes, 640, 360, dets)

    # ------------------------------------------------------------------ real RKNN event
    def _emit_rknn_event(self) -> bool:
        with self._lock:
            cfg = self._config
        if not cfg:
            return False
        frame_bgr = self._next_frame()
        if frame_bgr is None:
            return False
        picked = self._pick_camera(cfg)
        if picked is None:
            return False
        camera, frame_index = picked

        model = self._pick_model(cfg, "rknn")
        threshold = float(cfg.get("confidenceThreshold", 0.25))
        t0 = time.perf_counter()
        detections = self.engine.infer(frame_bgr, conf_threshold=threshold)
        total_ms = round((time.perf_counter() - t0) * 1000.0, 2)
        if not detections:
            return False

        top = max(detections, key=lambda d: d.confidence)
        if not self.policy.should_emit(camera["cameraId"], top.confidence):
            return False

        class_to_id = {name: i for i, name in enumerate(self.class_names)}
        payload_dets = []
        det_summary = []
        for idx, d in enumerate(detections[:10]):
            bbox = [round(float(v), 4) for v in d.bbox]
            payload_dets.append(
                {
                    "track_id": idx + 1,
                    "class_id": class_to_id.get(d.label, 0),
                    "class_name": d.label,
                    "confidence": round(float(d.confidence), 4),
                    "bbox": bbox,
                }
            )
            det_summary.append(
                {
                    "className": d.label,
                    "confidence": round(float(d.confidence), 4),
                    "bbox": bbox,
                }
            )

        h, w = frame_bgr.shape[:2]
        inference_ms = getattr(self.engine, "last_inference_ms", None)
        if inference_ms is None:
            inference_ms = total_ms

        event_id = str(uuid.uuid4())
        event = {
            "schema_version": 2,
            "event_id": event_id,
            "type": model.get("taskType") or "weapon_detection",
            "node_id": self.node_id,
            "camera_id": camera["cameraId"],
            "frame_index": frame_index,
            "timestamp_ns": time.time_ns(),
            "image_shape": [h, w, 3],
            "model": {
                "name": model.get("name"),
                "version": model.get("version"),
                "precision": model.get("precision") or model.get("backend"),
                "backend": model.get("backend") or model.get("precision"),
            },
            "inference_ms": inference_ms,
            "detections": payload_dets,
            "thumb": {"w": w, "h": h},
        }
        image_bytes = self._make_rknn_snapshot(frame_bgr, detections)
        return self._publish_event(
            event,
            camera,
            image_bytes,
            w,
            h,
            payload_dets,
            summary_dets=det_summary,
            total_ms=total_ms,
        )

    # ------------------------------------------------------------------ upload
    def _publish_event(
        self,
        event: dict,
        camera: dict,
        image_bytes: bytes | None,
        snap_width: int,
        snap_height: int,
        detections_payload: list[dict],
        *,
        summary_dets: list[dict] | None = None,
        total_ms: float | None = None,
    ) -> bool:
        event_id = event["event_id"]
        try:
            status, result = self.client.ingest_event(event)
            snapshot_ok = False
            snapshot_url = None
            if image_bytes:
                try:
                    snap = self.client.upload_snapshot(
                        event_id,
                        image_bytes,
                        filename=f"{event_id}.jpg",
                        width=snap_width,
                        height=snap_height,
                    )
                    snapshot_ok = True
                    snapshot_url = (snap or {}).get("snapshotUrl")
                except CloudError as exc:
                    with self._lock:
                        self._last_error = f"snapshot upload failed: {exc}"

            top = detections_payload[0] if detections_payload else {}
            # 取置信度最高的检测作为摘要
            if detections_payload:
                top = max(detections_payload, key=lambda d: d.get("confidence", 0))
            now_iso = _utc_now_iso()
            with self._lock:
                self._cloud_reachable = True
                self._last_error = None
                self._events_sent += 1
                self._last_event_at = now_iso
                if snapshot_ok:
                    self._snapshots_sent += 1
                if event.get("inference_ms") is not None:
                    self._last_inference_ms = float(event["inference_ms"])
                self._recent_events.appendleft(
                    {
                        "eventId": event_id,
                        "eventType": event["type"],
                        "cameraId": camera["cameraId"],
                        "cameraName": camera.get("name"),
                        "className": top.get("class_name"),
                        "confidence": top.get("confidence"),
                        "bbox": top.get("bbox"),
                        "detections": summary_dets
                        if summary_dets is not None
                        else [
                            {
                                "className": d.get("class_name"),
                                "confidence": d.get("confidence"),
                                "bbox": d.get("bbox"),
                            }
                            for d in detections_payload
                        ],
                        "inferenceMs": event.get("inference_ms"),
                        "engine": self.engine_name,
                        "timestamp": now_iso,
                        "status": (result or {}).get("status", "unknown"),
                        "snapshotUploaded": snapshot_ok,
                        "snapshotUrl": snapshot_url,
                    }
                )
            print(
                f"[cloud-sync] ({self.engine_name}) event {event_id} type={event['type']} "
                f"label={top.get('class_name')} camera={camera.get('name')} "
                f"conf={top.get('confidence')} inference_ms={event.get('inference_ms')} "
                f"http={status} snapshot={snapshot_ok}",
                flush=True,
            )
            return True
        except CloudError as exc:
            with self._lock:
                self._cloud_reachable = False
                self._last_error = str(exc)
            print(f"[cloud-sync] event upload failed: {exc}", flush=True)
            return False

    # ------------------------------------------------------------------ frame sources
    def _discover_frames(self) -> list[Path]:
        if not self._frame_dir or not self._frame_dir.is_dir():
            return []
        paths: list[Path] = []
        for pattern in ("*.jpg", "*.jpeg", "*.png"):
            paths.extend(sorted(self._frame_dir.glob(pattern)))
        return paths

    def _next_frame(self):
        if self.rtsp_url:
            return self._read_rtsp_frame()
        if not self._frame_paths:
            return None
        try:
            import cv2

            path = self._frame_paths[self._frame_cursor % len(self._frame_paths)]
            self._frame_cursor += 1
            return cv2.imread(str(path))
        except Exception as exc:
            with self._lock:
                self._last_error = f"read frame failed: {exc}"
            return None

    def _read_rtsp_frame(self):
        try:
            import cv2

            if self._capture is None or not self._capture.isOpened():
                if self._capture is not None:
                    self._capture.release()
                self._capture = cv2.VideoCapture(self.rtsp_url, cv2.CAP_FFMPEG)
                try:
                    self._capture.set(cv2.CAP_PROP_BUFFERSIZE, 1)
                except Exception:
                    pass
            if self._capture is None or not self._capture.isOpened():
                return None
            ok, frame = self._capture.read()
            if not ok or frame is None:
                return None
            return frame
        except Exception as exc:
            with self._lock:
                self._last_error = f"rtsp read failed: {exc}"
            return None

    # ------------------------------------------------------------------ snapshots
    def _make_mock_snapshot(self, camera: dict, label: str, confidence: float, bbox: tuple[float, float, float, float]) -> bytes | None:
        if Image is None or ImageDraw is None:
            return None
        width, height = 640, 360
        img = Image.new("RGB", (width, height), (14, 22, 32))
        draw = ImageDraw.Draw(img)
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

    @staticmethod
    def _make_rknn_snapshot(frame_bgr, detections) -> bytes | None:
        try:
            import cv2

            img = frame_bgr.copy()
            h, w = img.shape[:2]
            for d in detections:
                x, y, bw, bh = d.bbox
                x1, y1 = int(x * w), int(y * h)
                x2, y2 = int((x + bw) * w), int((y + bh) * h)
                cv2.rectangle(img, (x1, y1), (x2, y2), (60, 60, 255), 2)
                cv2.putText(
                    img,
                    f"{d.label} {d.confidence:.2f}",
                    (x1, max(18, y1 - 6)),
                    cv2.FONT_HERSHEY_SIMPLEX,
                    0.55,
                    (80, 220, 255),
                    2,
                    cv2.LINE_AA,
                )
            ok, buf = cv2.imencode(".jpg", img, [int(cv2.IMWRITE_JPEG_QUALITY), 82])
            return buf.tobytes() if ok else None
        except Exception:
            return None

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
