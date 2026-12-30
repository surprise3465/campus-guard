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
