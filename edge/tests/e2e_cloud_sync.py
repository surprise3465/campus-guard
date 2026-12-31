#!/usr/bin/env python3
"""edge-agent ↔ cloud 端到端验证。

在 WSL2 中运行（需要云端 API 已监听 0.0.0.0:8080）：
    python3 edge/tests/e2e_cloud_sync.py --cloud http://172.28.208.1:8080

覆盖：
1. 云端创建地点/节点/摄像头/模型
2. 启动 edge-agent（Mock 引擎 + 云同步线程）
3. 心跳上报 -> 节点 online + 健康记录
4. 拉取配置 -> /api/local/config + 本地缓存文件
5. Mock 事件上报 + 上传烧框快照 -> 云端可查到事件与快照
6. 云端改配置（加摄像头/改阈值）-> 节点 configVersion 递增 -> edge 自动重新拉取
"""
from __future__ import annotations

import argparse
import json
import os
import shutil
import subprocess
import sys
import tempfile
import time
import urllib.error
import urllib.request
from pathlib import Path

PASS = 0
FAIL = 0


def check(name: str, cond: bool, detail: str = "") -> bool:
    global PASS, FAIL
    if cond:
        PASS += 1
        print(f"  PASS  {name} {detail}")
    else:
        FAIL += 1
        print(f"  FAIL  {name} {detail}")
    return cond


def request(method: str, url: str, body=None, timeout: float = 5.0):
    data = None
    headers = {"Accept": "application/json"}
    if body is not None:
        data = json.dumps(body, ensure_ascii=False).encode("utf-8")
        headers["Content-Type"] = "application/json"
    req = urllib.request.Request(url, data=data, headers=headers, method=method)
    try:
        with urllib.request.urlopen(req, timeout=timeout) as resp:
            raw = resp.read()
            return resp.status, (json.loads(raw.decode("utf-8")) if raw else None)
    except urllib.error.HTTPError as e:
        raw = e.read().decode("utf-8", "replace")
        try:
            parsed = json.loads(raw)
        except Exception:
            parsed = raw[:300]
        return e.code, parsed
    except urllib.error.URLError as e:
        return 0, str(e.reason)


def wait_until(desc: str, fn, timeout: float = 8.0, interval: float = 0.25):
    deadline = time.time() + timeout
    last = None
    while time.time() < deadline:
        last = fn()
        if last:
            return last
        time.sleep(interval)
    return None


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--cloud", default=os.getenv("CAMPUS_GUARD_CLOUD_URL", "http://172.28.208.1:8080"))
    parser.add_argument("--port", type=int, default=8010)
    parser.add_argument("--keep-data", action="store_true")
    args = parser.parse_args()
    cloud = args.cloud.rstrip("/")
    edge_base = f"http://127.0.0.1:{args.port}"
    repo = Path(__file__).resolve().parents[2]
    agent_dir = repo / "edge" / "agent"
    data_dir = Path(tempfile.mkdtemp(prefix="cg_edge_e2e_"))
    log_path = data_dir / "agent.log"
    proc: subprocess.Popen | None = None
    suffix = uuid_hex = os.urandom(3).hex()

    try:
        print(f"== cloud: {cloud} | edge: {edge_base} | data: {data_dir} ==")
        st, loc = request("POST", f"{cloud}/api/v1/locations", {"name": f"测试点-{suffix}", "x": 0.25, "y": 0.35})
        check("POST /locations -> 201", st == 201, f"status={st}")
        st, node = request("POST", f"{cloud}/api/v1/nodes", {
            "name": f"RK3588-EDGE-{suffix}", "description": "wsl e2e",
            "confidenceThreshold": 0.25, "eventCooldownSeconds": 0,
        })
        check("POST /nodes -> 201", st == 201, f"status={st}")
        st, cam = request("POST", f"{cloud}/api/v1/cameras", {
            "name": f"摄像头A-{suffix}", "ipAddress": "192.168.137.201", "nodeId": node["id"],
            "locationId": loc["id"], "channel": 0, "enabled": True,
        })
        check("POST /cameras -> 201", st == 201, f"status={st}")
        st, model = request("POST", f"{cloud}/api/v1/models", {
            "name": "yolo26s", "version": "v1", "taskType": "weapon_detection",
            "format": "rknn", "precision": "int8", "inputSize": "320x320",
            "labels": ["knife", "gun"], "isActive": True,
        })
        check("POST /models -> 201", st == 201, f"status={st}")

        env = os.environ.copy()
        env.update({
            "CAMPUS_GUARD_CLOUD_URL": cloud,
            "CAMPUS_GUARD_NODE_ID": node["id"],
            "CAMPUS_GUARD_DATA_DIR": str(data_dir),
            "CAMPUS_GUARD_HEARTBEAT_INTERVAL": "1",
            "CAMPUS_GUARD_EVENT_INTERVAL": "0.8",
            "CAMPUS_GUARD_EDGE_PORT": str(args.port),
        })
        log_file = open(log_path, "wb")
        proc = subprocess.Popen(
            [sys.executable, "main.py"], cwd=str(agent_dir), env=env,
            stdout=log_file, stderr=subprocess.STDOUT,
        )

        health = wait_until("edge health", lambda: (
            (lambda r: r[1] if r[0] == 200 else None)(request("GET", f"{edge_base}/health"))
        ), timeout=10)
        check("edge /health 启动", bool(health) and health.get("status") == "ok", f"engine={health.get('engine') if health else None}")
        check("edge cloud sync enabled", bool(health and health.get("cloud", {}).get("enabled")), f"node={node['id'][:8]}")

        def node_online():
            s, d = request("GET", f"{cloud}/api/v1/nodes/{node['id']}")
            if s == 200 and d.get("online") and d.get("latestHealth"):
                return d
            return None
        node_d = wait_until("node online", node_online, timeout=8)
        check("心跳上报 -> 节点 online + latestHealth", bool(node_d), f"status={node_d.get('status') if node_d else 'n/a'}")

        def config_ok():
            s, d = request("GET", f"{edge_base}/api/local/config")
            if s == 200 and d.get("configVersion") == 3 and len(d.get("cameras") or []) == 1 and len(d.get("models") or []) == 1:
                return d
            return None
        cfg = wait_until("edge config v3", config_ok, timeout=8)
        check("edge 拉取云端配置 v3", bool(cfg), f"version={cfg.get('configVersion') if cfg else None}")
        check("本地缓存 config_cache.json 落盘", (data_dir / "config_cache.json").is_file())

        def cloud_event():
            s, d = request("GET", f"{cloud}/api/v1/events?cameraId={cam['id']}")
            if s == 200 and d.get("total", 0) >= 1:
                item = next((x for x in d["items"] if x.get("snapshotUrl")), None)
                if item:
                    return {"total": d["total"], "item": item}
            return None
        events = wait_until("cloud event", cloud_event, timeout=10)
        check("Mock 事件上报 -> 云端可查", bool(events), f"total={events.get('total') if events else None}")
        ev = events["item"] if events else None
        if ev:
            det = (ev.get("detections") or [{}])[0]
            check("事件字段（type/label/bbox/confidence）",
                  ev.get("eventType") == "weapon_detection"
                  and det.get("className") in ("knife", "gun")
                  and len(det.get("bbox") or []) == 4
                  and 0 < det.get("confidence", 0) <= 1,
                  f"type={ev.get('eventType')} label={det.get('className')} conf={det.get('confidence')}")
            snap_url = ev.get("snapshotUrl")
            check("事件带 snapshotUrl", bool(snap_url), f"snapshotUrl={snap_url}")
            if snap_url:
                # 用 raw 请求确认静态快照可访问且是 JPEG
                req = urllib.request.Request(f"{cloud}{snap_url}")
                try:
                    with urllib.request.urlopen(req, timeout=5) as r:
                        raw = r.read()
                        check("快照静态访问 -> 200 JPEG", r.status == 200 and raw[:2] == b"\xff\xd8", f"bytes={len(raw)}")
                except Exception as exc:
                    check("快照静态访问 -> 200 JPEG", False, str(exc))

        def local_events():
            s, d = request("GET", f"{edge_base}/api/local/events")
            return d if s == 200 and isinstance(d, list) and len(d) >= 1 else None
        local_ev = wait_until("edge local events", local_events, timeout=5)
        check("edge /api/local/events 有记录", bool(local_ev), f"count={len(local_ev) if local_ev else 0}")

        # 配置变更 1：新增摄像头 -> configVersion 4
        st, cam2 = request("POST", f"{cloud}/api/v1/cameras", {
            "name": f"摄像头B-{suffix}", "ipAddress": "192.168.137.202", "nodeId": node["id"],
            "locationId": loc["id"], "channel": 1, "enabled": True,
        })
        check("云端新增摄像头 -> 201", st == 201, f"status={st}")

        def config_v4():
            s, d = request("GET", f"{edge_base}/api/local/config")
            return d if s == 200 and d.get("configVersion") == 4 and len(d.get("cameras") or []) == 2 else None
        cfg4 = wait_until("edge config v4", config_v4, timeout=8)
        check("edge 自动拉取新配置 v4（2 摄像头）", bool(cfg4), f"version={cfg4.get('configVersion') if cfg4 else None}")

        # 配置变更 2：改阈值/冷却 -> configVersion 5
        st, _ = request("PUT", f"{cloud}/api/v1/nodes/{node['id']}", {
            "name": f"RK3588-EDGE-{suffix}", "description": "updated",
            "confidenceThreshold": 0.45, "eventCooldownSeconds": 1,
        })
        check("云端修改节点阈值 -> 200", st == 200, f"status={st}")

        def config_v5():
            s, d = request("GET", f"{edge_base}/api/local/config")
            return d if s == 200 and d.get("configVersion") == 5 and abs(d.get("confidenceThreshold", 0) - 0.45) < 1e-6 else None
        cfg5 = wait_until("edge config v5", config_v5, timeout=8)
        check("edge 自动拉取新配置 v5（阈值 0.45）", bool(cfg5), f"threshold={cfg5.get('confidenceThreshold') if cfg5 else None}")

        # 心跳历史
        def heartbeat_count():
            hs, hd = request("GET", f"{cloud}/api/v1/nodes/{node['id']}/health?limit=50")
            return len(hd) if hs == 200 and isinstance(hd, list) and len(hd) >= 2 else None
        counts = wait_until("heartbeat history", heartbeat_count, timeout=5)
        check("云端心跳历史 >= 2 条", counts is not None, f"count={counts}")

        st, ev2 = request("GET", f"{cloud}/api/v1/events?cameraId={cam2['id']}")
        check("新摄像头也产生事件（可选）", st == 200, f"total={ev2.get('total') if isinstance(ev2, dict) else 'n/a'}")

        print(f"== SUMMARY: PASS={PASS} FAIL={FAIL} ==")
    finally:
        if proc is not None:
            proc.terminate()
            try:
                proc.wait(timeout=4)
            except subprocess.TimeoutExpired:
                proc.kill()
            if not args.keep_data:
                try:
                    if log_path.is_file():
                        tail = log_path.read_text(encoding="utf-8", errors="replace").splitlines()[-8:]
                        print("--- agent log tail ---")
                        print("\n".join(tail))
                except Exception:
                    pass
        if not args.keep_data:
            shutil.rmtree(data_dir, ignore_errors=True)

    return 0 if FAIL == 0 else 1


if __name__ == "__main__":
    raise SystemExit(main())
