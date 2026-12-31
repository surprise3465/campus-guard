<script setup lang="ts">
import { computed } from 'vue'
import type { HotspotPoint } from '@shared/types/event'

const props = withDefaults(defineProps<{ points: HotspotPoint[]; theme?: 'dark' | 'light' }>(), {
  theme: 'dark',
})

const maxCount = computed(() => Math.max(1, ...props.points.map((p) => p.count)))

function markerSize(count: number) {
  const ratio = count / maxCount.value
  return 30 + Math.round(ratio * 34)
}

function level(count: number) {
  const ratio = count / maxCount.value
  if (ratio >= 0.66) return 'high'
  if (ratio >= 0.33) return 'mid'
  return 'low'
}

function cameraSummary(p: HotspotPoint) {
  if (!p.cameras?.length) return '暂无摄像头明细'
  return p.cameras.map((c) => `${c.cameraName} × ${c.count}`).join(' / ')
}
</script>

<template>
  <div class="campus-map" :class="theme">
    <div class="map-grid"></div>
    <div class="map-road road-h"></div>
    <div class="map-road road-v"></div>
    <div class="map-road road-h second"></div>
    <div class="map-building b1"><span>教学楼</span></div>
    <div class="map-building b2"><span>图书馆</span></div>
    <div class="map-building b3"><span>实验楼</span></div>
    <div class="map-building b4"><span>操场</span></div>
    <div class="map-building b5"><span>宿舍区</span></div>

    <div
      v-for="p in points"
      :key="p.locationId"
      class="hotspot"
      :class="level(p.count)"
      :style="{ left: p.x * 100 + '%', top: p.y * 100 + '%' }"
    >
      <span class="pulse"></span>
      <span class="marker" :style="{ width: markerSize(p.count) + 'px', height: markerSize(p.count) + 'px' }">
        <b>{{ p.count }}</b>
      </span>
      <div class="tip">
        <strong>{{ p.locationName }}</strong>
        <span class="tip-count">近 24h 事件 {{ p.count }} 起</span>
        <span class="tip-cams">{{ cameraSummary(p) }}</span>
      </div>
    </div>

    <div v-if="!points.length" class="map-empty">暂无热点数据</div>
    <div class="map-legend">
      <span><i class="low"></i>低</span>
      <span><i class="mid"></i>中</span>
      <span><i class="high"></i>高</span>
      <em>热点 = 近 24h 地点事件聚合</em>
    </div>
  </div>
</template>

<style scoped>
.campus-map {
  position: relative;
  width: 100%;
  height: 100%;
  min-height: 260px;
  overflow: hidden;
  border-radius: 12px;
  isolation: isolate;
}
.campus-map.dark {
  background: radial-gradient(circle at 50% 40%, #133247 0%, #0c1c29 58%, #08131c 100%);
  border: 1px solid rgba(72, 150, 190, 0.28);
}
.campus-map.light {
  background: radial-gradient(circle at 50% 40%, #f2f8fd 0%, #e7f0f8 60%, #dde9f3 100%);
  border: 1px solid #d5e2ee;
}

.map-grid {
  position: absolute;
  inset: 0;
  background-image:
    linear-gradient(rgba(56, 201, 232, 0.08) 1px, transparent 1px),
    linear-gradient(90deg, rgba(56, 201, 232, 0.08) 1px, transparent 1px);
  background-size: 36px 36px;
}
.light .map-grid {
  background-image:
    linear-gradient(rgba(60, 120, 170, 0.09) 1px, transparent 1px),
    linear-gradient(90deg, rgba(60, 120, 170, 0.09) 1px, transparent 1px);
}

.map-road {
  position: absolute;
  background: rgba(56, 201, 232, 0.12);
}
.dark .map-road { background: rgba(56, 201, 232, 0.12); }
.light .map-road { background: rgba(70, 130, 180, 0.14); }
.road-h { left: 4%; right: 4%; top: 48%; height: 8px; border-radius: 4px; }
.road-h.second { top: 72%; height: 5px; }
.road-v { top: 6%; bottom: 12%; left: 46%; width: 8px; border-radius: 4px; }

.map-building {
  position: absolute;
  border-radius: 8px;
  display: flex;
  align-items: center;
  justify-content: center;
  font-size: 12px;
  letter-spacing: 1px;
  opacity: 0.7;
  user-select: none;
}
.dark .map-building {
  background: rgba(40, 92, 120, 0.25);
  border: 1px solid rgba(90, 170, 205, 0.25);
  color: #8fb8cd;
}
.light .map-building {
  background: rgba(255, 255, 255, 0.72);
  border: 1px solid rgba(140, 175, 205, 0.5);
  color: #6c8aa3;
}
.b1 { left: 8%; top: 12%; width: 24%; height: 24%; }
.b2 { left: 58%; top: 10%; width: 22%; height: 28%; }
.b3 { left: 10%; top: 58%; width: 20%; height: 24%; }
.b4 { left: 56%; top: 58%; width: 32%; height: 28%; border-radius: 50%; }
.b5 { left: 62%; top: 40%; width: 14%; height: 10%; }

.hotspot {
  position: absolute;
  transform: translate(-50%, -50%);
  display: flex;
  align-items: center;
  justify-content: center;
  z-index: 3;
  cursor: default;
}
.marker {
  display: flex;
  align-items: center;
  justify-content: center;
  border-radius: 50%;
  font-size: 13px;
  color: #fff;
  box-shadow: 0 0 16px rgba(56, 201, 232, 0.55);
  border: 2px solid rgba(255, 255, 255, 0.55);
  transition: width 0.3s, height 0.3s;
}
.hotspot.low .marker { background: linear-gradient(145deg, #2ca7c8, #1d6e9a); }
.hotspot.mid .marker { background: linear-gradient(145deg, #f5b84b, #d17c14); box-shadow: 0 0 18px rgba(245, 184, 75, 0.55); }
.hotspot.high .marker { background: linear-gradient(145deg, #ff5f5f, #c62f3a); box-shadow: 0 0 22px rgba(255, 95, 95, 0.6); }
.pulse {
  position: absolute;
  width: 100%;
  height: 100%;
  border-radius: 50%;
  animation: pulse 2.2s infinite;
  opacity: 0;
}
.hotspot.low .pulse { box-shadow: 0 0 0 2px rgba(56, 201, 232, 0.55); }
.hotspot.mid .pulse { box-shadow: 0 0 0 2px rgba(245, 184, 75, 0.65); }
.hotspot.high .pulse { box-shadow: 0 0 0 2px rgba(255, 95, 95, 0.7); }
@keyframes pulse {
  0% { transform: scale(1); opacity: 0.8; }
  100% { transform: scale(2.4); opacity: 0; }
}
.tip {
  position: absolute;
  bottom: calc(100% + 10px);
  left: 50%;
  transform: translateX(-50%) translateY(4px);
  min-width: 150px;
  max-width: 240px;
  padding: 8px 10px;
  border-radius: 8px;
  font-size: 12px;
  display: flex;
  flex-direction: column;
  gap: 3px;
  opacity: 0;
  pointer-events: none;
  transition: opacity 0.15s, transform 0.15s;
  z-index: 9;
  white-space: nowrap;
}
.dark .tip { background: rgba(8, 20, 30, 0.95); border: 1px solid rgba(72, 150, 190, 0.4); color: #dceef8; }
.light .tip { background: rgba(28, 42, 56, 0.94); color: #f0f6fb; }
.hotspot:hover .tip { opacity: 1; transform: translateX(-50%) translateY(0); }
.tip strong { font-size: 13px; }
.tip-count { color: #7fd8ef; }
.tip-cams { color: #9eb3c5; overflow: hidden; text-overflow: ellipsis; }

.map-empty {
  position: absolute;
  inset: 0;
  display: flex;
  align-items: center;
  justify-content: center;
  font-size: 13px;
  color: #7f96a8;
}
.map-legend {
  position: absolute;
  right: 12px;
  bottom: 10px;
  display: flex;
  align-items: center;
  gap: 10px;
  font-size: 11px;
  z-index: 4;
}
.dark .map-legend { color: #7f9aad; }
.light .map-legend { color: #6d8498; }
.map-legend span { display: inline-flex; align-items: center; gap: 4px; }
.map-legend i { width: 9px; height: 9px; border-radius: 50%; display: inline-block; }
.map-legend i.low { background: #2ca7c8; }
.map-legend i.mid { background: #f5b84b; }
.map-legend i.high { background: #ff5f5f; }
.map-legend em { font-style: normal; opacity: 0.8; }
</style>
