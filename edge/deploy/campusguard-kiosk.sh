#!/bin/bash
# CampusGuard edge HMI kiosk on the 1280x800 rotated panel
xset s off 2>/dev/null || true
xset -dpms 2>/dev/null || true
xset s noblank 2>/dev/null || true
pkill -x xfce4-screensaver 2>/dev/null || true
exec /usr/bin/chromium \
  --kiosk --no-sandbox --noerrdialogs --disable-infobars \
  --disable-session-crashed-bubble --disable-features=Translate \
  --check-for-update-interval=31536000 \
  --user-data-dir=/home/topeet/.config/campusguard-kiosk \
  http://127.0.0.1:8000/
