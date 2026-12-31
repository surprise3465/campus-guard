<script setup lang="ts">
import { computed, onMounted, onUnmounted, ref } from 'vue'

interface CloudState {
  enabled: boolean
  nodeId?: string
  cloudUrl?: string
  engine?: string
  frameSource?: string
  rtspUrl?: string | null
  framesAvailable?: number
  cloudReachable?: boolean
  configVersion?: number | null
  configLoaded?: boolean
  cameraCount?: number
  lastHeartbeatAt?: string | null
  lastError?: string | null
  eventsSent?: number
  snapshotsSent?: number
  lastEventAt?: string | null
  lastInferenceMs?: number | null
  lastMetrics?: {
    cpuUsagePercent?: number
    memoryUsagePercent?: number
    temperatureC?: number
    uptimeSeconds?: number
  }
}

interface HealthResp {
  status: string
  version: string
  engine: string
  engine_loaded: boolean
  uptime_s: number
  cloud: CloudState
}

interface CameraCfg {
  cameraId: string
  name: string
  ipAddress: string
  channel: number
  enabled: boolean
  location?: { name?: string }
}

interface LocalConfig {
  nodeId: string
  nodeName: string
  configVersion: number
  confidenceThreshold: number
  eventCooldownSeconds: number
  cameras?: CameraCfg[]
  models?: { name: string; version: string; taskType: string; labels?: string[] }[]
}

interface LocalEvent {
  eventId: string
  eventType: string
  cameraName?: string
  className?: string
  confidence?: number
  inferenceMs?: number
  timestamp?: string
  engine?: string
}

const health = ref<HealthResp | null>(null)
const config = ref<LocalConfig | null>(null)
const events = ref<LocalEvent[]>([])
const now = ref(new Date())
const connected = ref(false)
let timer: number | undefined
let clockTimer: number | undefined

async function fetchJson<T>(url: string): Promise<T | null> {
  try {
    const res = await fetch(url, { cache: 'no-store' })
    if (!res.ok) return null
    return (await res.json()) as T
  } catch {
    return null
  }
}

async function refresh() {
  const h = await fetchJson<HealthResp>('/health')
  health.value = h
  connected.value = !!h && h.status === 'ok'
  if (h) {
    config.value = await fetchJson<LocalConfig>('/api/local/config')
    events.value = (await fetchJson<LocalEvent[]>('/api/local/events')) ?? []
  }
}

onMounted(() => {
  refresh()
  timer = window.setInterval(refresh, 1000)
  clockTimer = window.setInterval(() => { now.value = new Date() }, 1000)
})

onUnmounted(() => {
  if (timer) window.clearInterval(timer)
  if (clockTimer) window.clearInterval(clockTimer)
})

const cloud = computed<CloudState>(() => health.value?.cloud ?? { enabled: false })
const online = computed(() => connected.value && cloud.value.enabled && cloud.value.cloudReachable === true)
const statusText = computed(() => {
  if (!connected.value) return 'edge-agent 未连接'
  if (!cloud.value.enabled) return '未配置云端'
  return cloud.value.cloudReachable ? '云端在线' : '离线 · 使用缓存'
})
const statusClass = computed(() => (online.value ? 'ok' : connected.value ? 'warn' : 'down'))
const engineText = computed(() => health.value?.engine ?? '—')
const sourceText = computed(() => {
  switch (cloud.value.frameSource) {
    case 'rtsp': return 'RTSP 流'
    case 'frames': return '本地帧回放'
    case 'mock': return 'Mock 合成'
    default: return '—'
  }
})
function fmtTime(iso?: string | null) {
  if (!iso) return '—'
  const d = new Date(iso)
  return Number.isNaN(d.getTime()) ? '—' : d.toLocaleTimeString('zh-CN', { hour12: false })
}
function fmtUptime(sec?: number) {
  if (sec === undefined || sec === null) return '—'
  const s = Math.floor(sec)
  const h = Math.floor(s / 3600)
  const m = Math.floor((s % 3600) / 60)
  return h > 0 ? `${h}h ${m}m` : `${m}m ${s % 60}s`
}
function pct(v?: number) {
  return v === undefined || v === null ? '—' : `${v.toFixed(1)}%`
}
</script>

<template>
  <main class="edge-shell">
    <header class="topbar">
      <div class="brand">
        <span class="brand-mark"></span>
        <div>
          <h1>CAMPUS GUARD · 边缘节点</h1>
          <p class="sub">{{ config?.nodeName || cloud.nodeId || '等待节点配置' }}<span v-if="config" class="mono"> · {{ config.nodeId.slice(0, 8) }}</span></p>
        </div>
      </div>
      <div class="top-right">
        <span class="pill" :class="statusClass"><i></i>{{ statusText }}</span>
        <span class="clock mono">{{ now.toLocaleTimeString('zh-CN', { hour12: false }) }}</span>
      </div>
    </header>

    <section class="stats-row">
      <div class="stat">
        <span class="label">推理引擎</span>
        <strong class="value">{{ engineText }}</strong>
        <span class="hint">{{ cloud.engine || '—' }} · {{ cloud.lastInferenceMs != null ? cloud.lastInferenceMs.toFixed(1) + ' ms' : '—' }}</span>
      </div>
      <div class="stat">
        <span class="label">视频源</span>
        <strong class="value">{{ sourceText }}</strong>
        <span class="hint mono">{{ cloud.rtspUrl || (cloud.framesAvailable ? cloud.framesAvailable + ' 帧样例' : '—') }}</span>
      </div>
      <div class="stat">
        <span class="label">配置版本</span>
        <strong class="value">v{{ config?.configVersion ?? cloud.configVersion ?? '—' }}</strong>
        <span class="hint">阈值 {{ config?.confidenceThreshold ?? '—' }} · 冷却 {{ config?.eventCooldownSeconds ?? '—' }}s</span>
      </div>
      <div class="stat">
        <span class="label">事件 / 快照</span>
        <strong class="value">{{ cloud.eventsSent ?? 0 }} <small>/ {{ cloud.snapshotsSent ?? 0 }}</small></strong>
        <span class="hint">最近 {{ fmtTime(cloud.lastEventAt) }}</span>
      </div>
      <div class="stat">
        <span class="label">板端健康</span>
        <strong class="value">{{ cloud.lastMetrics?.temperatureC != null ? cloud.lastMetrics.temperatureC.toFixed(1) + '°C' : '—' }}</strong>
        <span class="hint">内存 {{ pct(cloud.lastMetrics?.memoryUsagePercent) }} · 运行 {{ fmtUptime(cloud.lastMetrics?.uptimeSeconds) }}</span>
      </div>
    </section>

    <section class="main-grid">
      <div class="panel">
        <div class="panel-head">
          <h2>摄像头通道</h2>
          <span class="count">{{ config?.cameras?.length ?? 0 }} 路</span>
        </div>
        <div v-if="config?.cameras?.length" class="camera-list">
          <div v-for="cam in config.cameras" :key="cam.cameraId" class="camera-item">
            <div class="cam-top">
              <span class="dot" :class="{ on: cam.enabled }"></span>
              <strong>{{ cam.name }}</strong>
              <span class="chan mono">CH{{ cam.channel }}</span>
            </div>
            <div class="cam-meta mono">{{ cam.ipAddress }}</div>
            <div class="cam-loc">{{ cam.location?.name || '未绑定地点' }}</div>
          </div>
        </div>
        <div v-else class="empty">等待云端配置下发…</div>

        <div class="divider"></div>
        <div class="panel-head">
          <h2>模型</h2>
          <span class="count">{{ config?.models?.length ?? 0 }} 个</span>
        </div>
        <div v-if="config?.models?.length" class="model-list">
          <div v-for="m in config.models" :key="m.name + m.version" class="model-row">
            <span class="mono">{{ m.name }} {{ m.version }}</span>
            <span class="tag">{{ m.taskType }}</span>
            <span class="labels">{{ (m.labels || []).join(' / ') }}</span>
          </div>
        </div>
        <div v-else class="empty small">暂无模型</div>
      </div>

      <div class="panel events-panel">
        <div class="panel-head">
          <h2>最近检测事件</h2>
          <span class="count">{{ events.length }} 条</span>
        </div>
        <div v-if="events.length" class="event-list">
          <div v-for="ev in events.slice(0, 6)" :key="ev.eventId" class="event-row">
            <div class="event-main">
              <span class="badge" :class="ev.className === 'pistol' ? 'danger' : 'warn'">{{ ev.className || '目标' }}</span>
              <div class="event-info">
                <strong>{{ ev.cameraName || '未知摄像头' }}</strong>
                <span class="mono">{{ fmtTime(ev.timestamp) }} · {{ ev.inferenceMs != null ? ev.inferenceMs.toFixed(1) + ' ms' : '—' }} · {{ ev.eventType }}</span>
              </div>
            </div>
            <div class="event-conf">
              <span class="mono">{{ ((ev.confidence ?? 0) * 100).toFixed(0) }}%</span>
              <div class="bar"><i :style="{ width: Math.min(100, (ev.confidence ?? 0) * 100) + '%' }"></i></div>
            </div>
          </div>
        </div>
        <div v-else class="empty">
          {{ connected ? '暂无检测事件，等待推理流水线输出…' : '本地 edge-agent 未连接' }}
        </div>
      </div>
    </section>

    <footer class="statusbar">
      <span>节点 {{ cloud.nodeId || '—' }}</span>
      <span>云端 {{ cloud.cloudUrl || '—' }}</span>
      <span>最后心跳 {{ fmtTime(cloud.lastHeartbeatAt) }}</span>
      <span v-if="cloud.lastError" class="err">错误：{{ cloud.lastError }}</span>
      <span class="spacer"></span>
      <span class="mono">edge-agent {{ health?.version || '—' }}</span>
    </footer>
  </main>
</template>
