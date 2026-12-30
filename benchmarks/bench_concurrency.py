#!/usr/bin/env python3
"""Multi-stream ONNX-CPU concurrency probe on RK3588.

Spawns N independent worker processes, each running its own ONNX Runtime
session with T intra-op threads, for a fixed wall-clock duration. Reports
aggregate throughput (FPS) and per-stream FPS. Estimates how many real-time
(>=25 FPS) streams the CPU can sustain vs the NPU.
"""
from __future__ import annotations

import argparse
import json
import multiprocessing as mp
import time
from pathlib import Path

import numpy as np


def worker(onnx_path: str, threads: int, seconds: float, warmup: int,
           return_dict, idx: int) -> None:
    import onnxruntime as ort
    so = ort.SessionOptions()
    so.intra_op_num_threads = int(threads)
    so.inter_op_num_threads = 1
    so.log_severity_level = 3
    sess = ort.InferenceSession(onnx_path, sess_options=so,
                                providers=["CPUExecutionProvider"])
    inp = sess.get_inputs()[0]
    x = np.zeros([1, 3, 320, 320], np.float32)
    for _ in range(warmup):
        sess.run(None, {inp.name: x})
    end = time.perf_counter() + seconds
    n = 0
    t0 = time.perf_counter()
    while time.perf_counter() < end:
        sess.run(None, {inp.name: x})
        n += 1
    elapsed = time.perf_counter() - t0
    return_dict[idx] = (n, elapsed)


def main() -> int:
    p = argparse.ArgumentParser()
    p.add_argument("--onnx", default="models/best.onnx")
    p.add_argument("--seconds", type=float, default=12.0)
    p.add_argument("--warmup", type=int, default=3)
    p.add_argument("--configs", default="1x4,2x2,2x4,4x2,4x1,8x1")
    p.add_argument("--out", default="results/cpu_concurrency.json")
    args = p.parse_args()

    ctx = mp.get_context("spawn")
    results = {}
    print(f"{'config':<10}{'streams':>8}{'thr/str':>9}{'agg_fps':>10}{'wall_s':>9}")
    for cfg in args.configs.split(","):
        streams, threads = map(int, cfg.split("x"))
        mgr = ctx.Manager()
        rd = mgr.dict()
        procs = [ctx.Process(target=worker,
                             args=(args.onnx, threads, args.seconds,
                                   args.warmup, rd, i))
                 for i in range(streams)]
        t_start = time.perf_counter()
        for pr in procs:
            pr.start()
        for pr in procs:
            pr.join()
        wall = time.perf_counter() - t_start
        total = sum(rd[i][0] for i in range(streams))
        agg_fps = total / wall
        per = [{"n": rd[i][0], "elapsed_s": round(rd[i][1], 2),
                "fps": round(rd[i][0] / rd[i][1], 2)} for i in range(streams)]
        avg_per_stream = total / streams / max(
            (sum(rd[i][1] for i in range(streams)) / streams), 1e-9)
        row = {
            "streams": streams, "threads_per_stream": threads,
            "wall_s": round(wall, 2), "total_inferences": total,
            "aggregate_fps": round(agg_fps, 2),
            "avg_per_stream_fps": round(avg_per_stream, 2),
            "per_worker": per,
        }
        results[cfg] = row
        print(f"{cfg:<10}{streams:>8}{threads:>9}{agg_fps:>10.1f}{wall:>9.1f}")

    Path(args.out).parent.mkdir(parents=True, exist_ok=True)
    Path(args.out).write_text(json.dumps(results, indent=2, ensure_ascii=False),
                              encoding="utf-8")
    print(f"written: {args.out}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
