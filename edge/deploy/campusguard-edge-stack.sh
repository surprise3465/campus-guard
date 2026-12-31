#!/bin/bash
# CampusGuard edge stack: MediaMTX + ffmpeg simulated camera + edge-agent (RKNN/RTSP)
set -u
IMG=/root/rk3588_e2e/frames/DefenseKnifeAttack0198_jpg.rf.1cb24ed9e7eb5d82cae8a948ad1e9bee.jpg

if ! pgrep -x mediamtx >/dev/null 2>&1; then
  setsid -f /root/mediamtx/mediamtx /root/mediamtx/mediamtx_board.yml >/tmp/mediamtx.log 2>&1 < /dev/null
  sleep 2
fi

if ! pgrep -x ffmpeg >/dev/null 2>&1; then
  setsid -f ffmpeg -re -loop 1 -framerate 15 -i "$IMG" \
    -vf "scale=640:360:force_original_aspect_ratio=decrease,pad=640:360:(ow-iw)/2:(oh-ih)/2:color=black,format=yuv420p" \
    -c:v libx264 -preset ultrafast -tune zerolatency -g 15 -b:v 400k \
    -f rtsp -rtsp_transport tcp rtsp://127.0.0.1:8554/cam0 >/tmp/ffmpeg_push.log 2>&1 < /dev/null
  sleep 2
fi

if ! pgrep -f "[p]ython3 main.py" >/dev/null 2>&1; then
  cd /root/campus-guard-edge/agent
  setsid -f env \
    CAMPUS_GUARD_CLOUD_URL=http://192.168.137.1:8080 \
    CAMPUS_GUARD_NODE_ID=ab027400-892e-4b97-892b-b087fb714457 \
    CAMPUS_GUARD_DATA_DIR=/root/campus-guard-edge/agent/data \
    CAMPUS_GUARD_HEARTBEAT_INTERVAL=5 \
    CAMPUS_GUARD_EVENT_INTERVAL=3 \
    CAMPUS_GUARD_EDGE_PORT=8000 \
    CAMPUS_GUARD_ENGINE=rknn \
    CAMPUS_GUARD_MODEL_PATH=/root/campus-guard-edge/models/best-rk3588.rknn \
    CAMPUS_GUARD_RTSP_URL=rtsp://127.0.0.1:8554/cam0 \
    python3 main.py >/tmp/cg_agent.log 2>&1 < /dev/null
fi
exit 0
