#!/usr/bin/env python3
"""NPU multi-core concurrency benchmark on RK3588.

Measures whether spreading inference across the 3 NPU cores scales throughput
and/or lowers single-stream latency. Each worker is an independent process
bound to a specific core via init_runtime(core_mask=...).

Pure-inference only (matches §11 methodology): input [1,320,320,3] uint8 NHWC,
only rk.inference() is timed.
"""
from __future__ import annotations

import argparse
import json
import multiprocessing as mp
import time
from pathlib import Path

import numpy as np


def worker(rknn_path: str, core_mask: int, seconds: float, warmup: int,
           return_dict, idx: int) -> None:
    from rknnlite.api import RKNNLite
    rk = RKNNLite()
    load_rc = rk.load_rknn(rknn_path)
    init_rc = rk.init_runtime(core_mask=core_mask)
    x = np.zeros([1, 320, 320, 3], np.uint8)
    out_shape = None
    try:
        for _ in range(warmup):
            o = rk.inference(inputs=[x], data_format="nhwc")
            if out_shape is None:
                out_shape = [list(np.asarray(oo).shape) for oo in o]
        ts = []
        end = time.perf_counter() + seconds
        n = 0
        t0 = time.perf_counter()
        while time.perf_counter() < end:
            a = time.perf_counter_ns()
            o = rk.inference(inputs=[x], data_format="nhwc")
            ts.append((time.perf_counter_ns() - a) / 1e6)
            n += 1
            if out_shape is None:
                out_shape = [list(np.asarray(oo).shape) for oo in o]
        elapsed = time.perf_counter() - t0
    finally:
        try:
            rk.release()
        except Exception:
            pass
    arr = np.asarray(ts, dtype=np.float64)
    return_dict[idx] = {
        "core_mask": int(core_mask),
        "load_rc": int(load_rc), "init_rc": int(init_rc),
        "n": int(n), "elapsed_s": round(elapsed, 3),
        "out_shape": out_shape,
        "mean_ms": round(float(arr.mean()), 3) if arr.size else None,
        "p50_ms": round(float(np.percentile(arr, 50)), 3) if arr.size else None,
        "p95_ms": round(float(np.percentile(arr, 95)), 3) if arr.size else None,
        "fps": round(n / elapsed, 2) if elapsed > 0 else None,
    }


def main() -> int:
    from rknnlite.api import RKNNLite
    C = RKNNLite
    CORES = {
        "C0": C.NPU_CORE_0, "C1": C.NPU_CORE_1, "C2": C.NPU_CORE_2,
        "C012": C.NPU_CORE_0_1_2, "AUTO": C.NPU_CORE_AUTO,
    }
    p = argparse.ArgumentParser()
    p.add_argument("--rknn", default="models/best-rk3588.rknn")
    p.add_argument("--seconds", type=float, default=12.0)
    p.add_argument("--warmup", type=int, default=15)
    p.add_argument("--configs",
                   default="1xC0,1xC012,2xC0xC1,3xC0xC1xC2,3xAUTO")
    p.add_argument("--out", default="results/npu_multicore.json")
    args = p.parse_args()

    # parse "1xC0" -> ["C0"]; "2xC0xC1" -> ["C0","C1"]; "3xAUTO" -> ["AUTO"]*3
    def parse(cfg: str):
        n_part, rest = cfg.split("x", 1)
        n = int(n_part)
        names = rest.split("x")
        if len(names) == 1:
            names = names * n
        assert len(names) == n, f"bad config {cfg}"
        return [CORES[nm] for nm in names]

    ctx = mp.get_context("spawn")
    results = {}
    hdr = f"{'config':<16}{'procs':>6}{'agg_fps':>9}{'wall_s':>8}{'per_str_fps':>12}{'str_ms_p50':>11}"
    print(hdr)
    for cfg in args.configs.split(","):
        masks = parse(cfg)
        mgr = ctx.Manager()
        rd = mgr.dict()
        procs = [ctx.Process(target=worker,
                             args=(args.rknn, masks[i], args.seconds,
                                   args.warmup, rd, i))
                 for i in range(len(masks))]
        t_start = time.perf_counter()
        for pr in procs:
            pr.start()
        for pr in procs:
            pr.join()
        wall = time.perf_counter() - t_start
        per = [rd[i] for i in range(len(masks))]
        total = sum(w["n"] for w in per)
        agg_fps = total / wall if wall > 0 else 0
        per_stream_fps = total / len(masks) / max(
            (sum(w["elapsed_s"] for w in per) / len(masks)), 1e-9)
        p50s = [w["p50_ms"] for w in per if w["p50_ms"] is not None]
        avg_p50 = round(sum(p50s) / len(p50s), 2) if p50s else None
        row = {
            "streams": len(masks), "core_masks": [int(m) for m in masks],
            "wall_s": round(wall, 2), "total_inferences": total,
            "aggregate_fps": round(agg_fps, 2),
            "avg_per_stream_fps": round(per_stream_fps, 2),
            "avg_p50_ms": avg_p50,
            "streams_25fps_realizable": int(agg_fps // 25),
            "workers": per,
        }
        results[cfg] = row
        print(f"{cfg:<16}{len(masks):>6}{agg_fps:>9.1f}{wall:>8.1f}"
              f"{per_stream_fps:>12.1f}{str(avg_p50):>11}")

    out_path = Path(args.out)
    out_path.parent.mkdir(parents=True, exist_ok=True)
    out_path.write_text(json.dumps(results, indent=2, ensure_ascii=False),
                        encoding="utf-8")
    print(f"\nwritten: {out_path}")

    print("\n### real-time (25 FPS) stream capacity")
    for cfg, r in results.items():
        print(f"  {cfg:<16} agg={r['aggregate_fps']:>6.1f} FPS "
              f"-> ~{r['streams_25fps_realizable']} stream(s) @25fps")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
