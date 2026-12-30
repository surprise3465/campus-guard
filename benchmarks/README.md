# Benchmarks

NPU / CPU 推理基准脚本（板上运行，纯推理口径）。

- `bench_cpu_vs_npu.py` — 单路 NPU vs ONNX-CPU（1/2/4/6/8 线程）
- `bench_concurrency.py` — CPU 多路并发吞吐上限
- `bench_npu_multicore.py` — NPU 3 核并发（显式绑核 vs AUTO）

原始 JSON 结果存档在仓库根的 `../board_benchmarks_20261213/`；板上工作区 `/root/campus-guard-edge/`。
结论见报告 §11（CPU vs NPU）与 §11.6（NPU 多核）。
