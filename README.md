# CampusGuard · 校园安防监控（边缘 NPU + 边云协同）

工程骨架（2026-12-13）。结构与分工见报告 §10.2：三个前端入口 + 云端 API + 边缘 agent。
本阶段只搭可运行骨架，不含业务代码。

## 目录

| 路径 | 说明 |
|---|---|
| `cloud/CampusGuard.Api/` | ASP.NET Core 10 云端（API + SignalR，端口 8080） |
| `web/` | Vue3 + Vite + TS 多入口：screen / console / edge |
| `edge/agent/` | FastAPI 边缘 agent（端口 8000），Python 3.10，板上运行 |
| `edge/streams/` / `edge/deploy/` / `edge/tests/` | 推流素材 / 部署 / 测试 占位 |
| `benchmarks/` | NPU / CPU 基准脚本（原始数据见 `../board_benchmarks_20261213/`） |
| `docs/` | 文档 |

## 启动

### 前端（三入口，开发机 Windows）

```bash
cd web
pnpm install
pnpm dev
# 大屏    http://localhost:5173/screen.html
# 管理台  http://localhost:5173/console.html
# 边缘屏  http://localhost:5173/edge.html
pnpm build    # 产物在 web/dist/
```

### 云端 API（开发机 Windows）

```bash
cd cloud/CampusGuard.Api
dotnet run
# http://localhost:8080/health   /swagger
```

### 边缘 agent（WSL2 联调 / RK3588 运行）

```bash
cd edge/agent
pip install -r requirements.txt   # WSL2 已装 fastapi / uvicorn
python main.py
# http://localhost:8000/health
```

接入云端（心跳 / 配置拉取 / Mock 事件与快照上报）——节点需先在云端创建并拿到 GUID：

```bash
export CAMPUS_GUARD_CLOUD_URL=http://<云端IP>:8080   # WSL2 访问 Windows 可用默认网关 IP
export CAMPUS_GUARD_NODE_ID=<节点GUID>
python main.py
# 本地接口：/health  /api/local/config  /api/local/events
```

端到端验证（WSL2，需云端已监听 0.0.0.0:8080）：

```bash
python3 edge/tests/e2e_cloud_sync.py --cloud http://172.28.208.1:8080
```

真实 RKNN + RTSP（RK3588）：

```bash
export CAMPUS_GUARD_ENGINE=rknn
export CAMPUS_GUARD_MODEL_PATH=/root/campus-guard-edge/models/best-rk3588.rknn
export CAMPUS_GUARD_RTSP_URL=rtsp://127.0.0.1:8554/cam0   # 或 CAMPUS_GUARD_FRAME_DIR=<样例帧目录>
python3 main.py
```

## 文档

- [阶段性成果总结](docs/阶段性成果总结.md)：总体架构、已完成模块、实验数据、验证记录、板端部署与踩坑经验。
