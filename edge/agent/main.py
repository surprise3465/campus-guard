"""edge-agent 入口（FastAPI）：本机托管边缘 HMI + 本地 API，断网仍可用。"""
from __future__ import annotations

import time
from pathlib import Path

from fastapi import FastAPI
from fastapi.staticfiles import StaticFiles

from engines import MockEngine

STARTED = time.time()

app = FastAPI(title="CampusGuard Edge Agent", version="0.1.0")

# 骨架阶段默认 Mock 引擎；接入时按配置切到 RknnEngine 并显式绑核。
engine = MockEngine()
engine.load()


@app.get("/health")
def health():
    return {
        "status": "ok",
        "engine": type(engine).__name__,
        "engine_loaded": engine.loaded,
        "uptime_s": round(time.time() - STARTED, 1),
    }


# 边缘 HMI 构建产物：web/ 的 edge 入口 build 后拷贝到此处（报告 §10.2）。
_hmi = Path(__file__).parent / "hmi"
if _hmi.exists():
    app.mount("/", StaticFiles(directory=str(_hmi), html=True), name="hmi")


if __name__ == "__main__":
    import uvicorn

    uvicorn.run("main:app", host="0.0.0.0", port=8000, reload=False)
