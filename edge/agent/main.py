"""edge-agent 入口（FastAPI）：本机托管边缘 HMI + 本地 API，断网仍可用。

环境变量（可选）：
- CAMPUS_GUARD_CLOUD_URL  云端地址，例如 http://192.168.137.1:8080
- CAMPUS_GUARD_NODE_ID    本节点在云端注册的 GUID
- CAMPUS_GUARD_DATA_DIR   本地配置缓存目录，默认 edge/agent/data
- CAMPUS_GUARD_HEARTBEAT_INTERVAL  心跳间隔秒（默认 5）
- CAMPUS_GUARD_EVENT_INTERVAL      Mock 事件间隔秒（默认 4）
- CAMPUS_GUARD_EDGE_PORT          监听端口（默认 8000）

不配置 CLOUD_URL / NODE_ID 时只提供本地 /health，不联网。
"""
from __future__ import annotations

import os
import time
from contextlib import asynccontextmanager
from pathlib import Path

from fastapi import FastAPI, HTTPException
from fastapi.staticfiles import StaticFiles

from cloud_sync import CloudSyncService
from engines import MockEngine

AGENT_VERSION = "0.1.0"
STARTED = time.time()

# 骨架阶段默认 Mock 引擎；接入时按配置切到 RknnEngine 并显式绑核。
engine = MockEngine()
engine.load()

cloud_sync: CloudSyncService | None = None


def _build_cloud_sync() -> CloudSyncService | None:
    url = os.getenv("CAMPUS_GUARD_CLOUD_URL", "").strip()
    node_id = os.getenv("CAMPUS_GUARD_NODE_ID", "").strip()
    if not url or not node_id:
        return None
    data_dir = os.getenv("CAMPUS_GUARD_DATA_DIR", str(Path(__file__).resolve().parent / "data"))
    heartbeat_interval = float(os.getenv("CAMPUS_GUARD_HEARTBEAT_INTERVAL", "5"))
    event_interval = float(os.getenv("CAMPUS_GUARD_EVENT_INTERVAL", "4"))
    engine_name = os.getenv("CAMPUS_GUARD_ENGINE", "mock").strip().lower()
    model_path = os.getenv("CAMPUS_GUARD_MODEL_PATH", "/root/campus-guard-edge/models/best-rk3588.rknn")
    frame_dir = os.getenv("CAMPUS_GUARD_FRAME_DIR") or None
    rtsp_url = os.getenv("CAMPUS_GUARD_RTSP_URL") or None
    core_mask = int(os.getenv("CAMPUS_GUARD_CORE_MASK", "0"))
    return CloudSyncService(
        url,
        node_id,
        data_dir,
        agent_version=AGENT_VERSION,
        heartbeat_interval=heartbeat_interval,
        event_interval=event_interval,
        engine_name=engine_name,
        model_path=model_path,
        frame_dir=frame_dir,
        rtsp_url=rtsp_url,
        core_mask=core_mask,
    )


@asynccontextmanager
async def lifespan(_: FastAPI):
    global cloud_sync
    cloud_sync = _build_cloud_sync()
    if cloud_sync is not None:
        cloud_sync.start()
    try:
        yield
    finally:
        if cloud_sync is not None:
            cloud_sync.stop()
        cloud_sync = None


app = FastAPI(title="CampusGuard Edge Agent", version=AGENT_VERSION, lifespan=lifespan)


@app.get("/health")
def health():
    sync_state = cloud_sync.snapshot_state() if cloud_sync is not None else {"enabled": False}
    active_engine = cloud_sync.engine if cloud_sync is not None else engine
    return {
        "status": "ok",
        "version": AGENT_VERSION,
        "engine": type(active_engine).__name__,
        "engine_loaded": bool(getattr(active_engine, "loaded", True)),
        "uptime_s": round(time.time() - STARTED, 1),
        "cloud": sync_state,
    }


@app.get("/api/local/config")
def local_config():
    if cloud_sync is None:
        raise HTTPException(status_code=404, detail="cloud sync not configured")
    cfg = cloud_sync.get_config()
    if cfg is None:
        raise HTTPException(status_code=503, detail="no config available yet (offline and no cache)")
    return cfg


@app.get("/api/local/events")
def local_events():
    return cloud_sync.get_recent_events() if cloud_sync is not None else []


# 边缘 HMI 构建产物：web/ 的 edge 入口 build 后拷贝到此处（报告 §10.2）。
_hmi = Path(__file__).parent / "hmi"
if _hmi.exists():
    app.mount("/", StaticFiles(directory=str(_hmi), html=True), name="hmi")


if __name__ == "__main__":
    import uvicorn

    port = int(os.getenv("CAMPUS_GUARD_EDGE_PORT", "8000"))
    # 仅提供 HTTP 接口，禁用 WebSocket 协议实现（避免与系统旧版 websockets 包冲突）
    uvicorn.run("main:app", host="0.0.0.0", port=port, reload=False, ws="none")
