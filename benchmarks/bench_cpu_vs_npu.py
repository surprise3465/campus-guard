#!/usr/bin/env python3
"""Pure-inference benchmark: RKNN (NPU) vs ONNX Runtime (CPU) on RK3588.

Same model family (YOLO26s), same input spatial size (320x320), same source
image and preprocessing. Only the model-forward call is timed (no pre/post).
Methodology matches the existing NPU baseline in rk3588_e2e/results.
"""
from __future__ import annotations

import argparse
import json
import os
import platform
import subprocess
import sys
import time
from pathlib import Path

import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parent))
from yolo26_postprocess import preprocess_image  # noqa: E402


def percentile(values, frac):
    return float(np.percentile(np.asarray(values, dtype=np.float64), frac))


def stats(timings_ms):
    a = np.asarray(timings_ms, dtype=np.float64)
    mean = float(a.mean())
    return {
        "n": int(a.size),
        "mean_ms": round(mean, 4),
        "min_ms": round(float(a.min()), 4),
        "max_ms": round(float(a.max()), 4),
        "p50_ms": round(percentile(a, 50), 4),
        "p90_ms": round(percentile(a, 90), 4),
        "p95_ms": round(percentile(a, 95), 4),
        "fps": round(1000.0 / mean, 2) if mean > 0 else None,
    }


def bench_npu(rknn_path, tensor_nhwc_uint8, iters, warmup):
    from rknnlite.api import RKNNLite
    rk = RKNNLite()
    assert rk.load_rknn(str(rknn_path)) == 0
    assert rk.init_runtime() == 0
    try:
        for _ in range(warmup):
            rk.inference(inputs=[tensor_nhwc_uint8], data_format="nhwc")
        out = []
        ts = []
        for _ in range(iters):
            t0 = time.perf_counter_ns()
            outputs = rk.inference(inputs=[tensor_nhwc_uint8], data_format="nhwc")
            ts.append((time.perf_counter_ns() - t0) / 1e6)
            if not out:
                out = [list(np.asarray(o).shape) for o in outputs]
    finally:
        rk.release()
    return stats(ts), out


def bench_onnx(onnx_path, tensor_nchw_uint8, threads, iters, warmup):
    import onnxruntime as ort
    so = ort.SessionOptions()
    so.intra_op_num_threads = int(threads)
    so.inter_op_num_threads = 1
    so.log_severity_level = 3
    sess = ort.InferenceSession(str(onnx_path), sess_options=so,
                                providers=["CPUExecutionProvider"])
    inp = sess.get_inputs()[0]
    feed = tensor_nchw_uint8.astype(np.float32) / 255.0
    for _ in range(warmup):
        sess.run(None, {inp.name: feed})
    out = []
    ts = []
    for _ in range(iters):
        t0 = time.perf_counter_ns()
        outputs = sess.run(None, {inp.name: feed})
        ts.append((time.perf_counter_ns() - t0) / 1e6)
        if not out:
            out = [list(np.asarray(o).shape) for o in outputs]
    return stats(ts), out


def cpu_info():
    try:
        out = subprocess.check_output(["lscpu"], text=True)
    except Exception:
        return {}
    info = {}
    for line in out.splitlines():
        if ":" in line:
            k, v = line.split(":", 1)
            info[k.strip()] = v.strip()
    return {
        "model_names": [info.get("Model name", "")],
        "cpu(s)": info.get("CPU(s)", ""),
        "architecture": info.get("Architecture", ""),
    }


def main():
    p = argparse.ArgumentParser()
    p.add_argument("--rknn", default="models/best-rk3588.rknn")
    p.add_argument("--onnx", default="models/best.onnx")
    p.add_argument("--image", default="data/1.jpg")
    p.add_argument("--size", type=int, default=320)
    p.add_argument("--iters", type=int, default=100)
    p.add_argument("--iters-onnx", type=int, default=80)
    p.add_argument("--warmup", type=int, default=20)
    p.add_argument("--threads", default="1,2,4,6,8")
    p.add_argument("--out", default="results/cpu_vs_npu.json")
    args = p.parse_args()

    import cv2
    img = cv2.imread(args.image, cv2.IMREAD_COLOR)
    if img is None:
        raise FileNotFoundError(args.image)
    nhwc, _ = preprocess_image(img, size=args.size, data_format="nhwc")  # [1,H,W,3] uint8
    nchw, _ = preprocess_image(img, size=args.size, data_format="nchw")  # [1,3,H,W] uint8

    result = {
        "timestamp": time.strftime("%Y-%m-%d %H:%M:%S"),
        "image": args.image,
        "image_shape_bgr": list(img.shape),
        "input_size": args.size,
        "platform": {
            "system": platform.system(),
            "release": platform.release(),
            "machine": platform.machine(),
            "python": platform.python_version(),
            "cpu": cpu_info(),
        },
        "models": {
            "rknn": args.rknn,
            "rknn_bytes": os.path.getsize(args.rknn),
            "onnx": args.onnx,
            "onnx_bytes": os.path.getsize(args.onnx),
        },
    }

    print("=== NPU (RKNN INT8) ===")
    s, shapes = bench_npu(args.rknn, nhwc, args.iters, args.warmup)
    print(json.dumps(s, indent=2))
    print("output_shapes:", shapes)
    result["npu"] = {"stats": s, "input_shape": list(nhwc.shape),
                     "input_dtype": str(nhwc.dtype), "output_shapes": shapes}

    print("\n=== ONNX Runtime (CPU) ===")
    import onnxruntime as ort
    result["onnxruntime_version"] = ort.__version__
    result["available_providers"] = ort.get_available_providers()
    print("available_providers:", ort.get_available_providers())
    threads = [int(x) for x in args.threads.split(",")]
    onnx_runs = {}
    for t in threads:
        print(f"-- threads={t} --")
        s, shapes = bench_onnx(args.onnx, nchw, t, args.iters_onnx, args.warmup)
        print(json.dumps(s, indent=2))
        onnx_runs[f"threads_{t}"] = {"stats": s, "output_shapes": shapes}
    result["onnx_cpu"] = onnx_runs

    out_path = Path(args.out)
    out_path.parent.mkdir(parents=True, exist_ok=True)
    out_path.write_text(json.dumps(result, indent=2, ensure_ascii=False), encoding="utf-8")
    print(f"\nJSON written: {out_path}")

    # summary table
    print("\n### SUMMARY (pure inference, same 320 input)")
    print(f"{'backend':<22}{'mean_ms':>10}{'p50':>10}{'p95':>10}{'fps':>10}")
    n = result["npu"]["stats"]
    print(f"{'NPU INT8':<22}{n['mean_ms']:>10}{n['p50_ms']:>10}{n['p95_ms']:>10}{n['fps']:>10}")
    for k, v in onnx_runs.items():
        s = v["stats"]
        label = f"ONNX-CPU {k}"
        print(f"{label:<22}{s['mean_ms']:>10}{s['p50_ms']:>10}{s['p95_ms']:>10}{s['fps']:>10}")
    base = result["npu"]["stats"]["mean_ms"]
    for k, v in onnx_runs.items():
        slowdown = v["stats"]["mean_ms"] / base
        print(f"  NPU vs {k}: {slowdown:.1f}x faster")


if __name__ == "__main__":
    main()
