<script setup lang="ts">
import { computed, onMounted, onUnmounted, ref } from 'vue'
import type { HubConnection } from '@microsoft/signalr'
import CampusMap from '@shared/components/CampusMap.vue'
import { fetchCameras, fetchEvents, fetchHotspots, fetchNodes } from '@shared/api/campus'
import { connectAlerts, type RealtimeState } from '@shared/realtime'
import type { DetectionEvent, HotspotPoint } from '@shared/types/event'
import type { CameraDto, NodeDto } from '@shared/types/campus'

const events = ref<DetectionEvent[]>([])
const totalEvents = ref(0)
const pendingTotal = ref(0)
const hotspots = ref<HotspotPoint[]>([])
const nodes = ref<NodeDto[]>([])
const cameras = ref<CameraDto[]>([])
const liveState = ref<RealtimeState>('disconnected')
const alertBanner = ref<DetectionEvent | null>(null)
const now = ref(new Date())
const lastUpdated = ref<Date | null>(null)
const errorText = ref('')

let conn: HubConnection | null = null
let pollTimer: number | undefined
let clockTimer: number | undefined
let alertTimer: number | undefined
let hotspotTimer: number | undefined

const onlineNodes = computed(() => nodes.value.filter((n) => n.online).length)
const avgInference = computed(() => {
  const vals = events.value.map((e) => e.inferenceMs).filter((v): v is number => typeof v === 'number' && v > 0)
  if (!vals.length) return null
  return vals.reduce((a, b) => a + b, 0) / vals.length
})
const hotspotTotal = computed(() => hotspots.value.reduce((sum, p) => sum + p.count, 0))
const rankedHotspots = computed(() => [...hotspots.value].sort((a, b) => b.count - a.count))
const maxHotspot = computed(() => Math.max(1, ...hotspots.value.map((p) => p.count)))
const liveText = computed(() => {
  if (liveState.value === 'connected') return '实时链路已连接'
  if (liveState.value === 'reconnecting') return '实时链路重连中'
  return '实时链路断开 · 轮询兜底'
})

function fmtTime(iso?: string | null) {
  if (!iso) return '—'
  const d = new Date(iso)
  return Number.isNaN(d.getTime()) ? '—' : d.toLocaleTimeString('zh-CN', { hour12: false })
}
function fmtDateTime(iso?: string | null) {
  if (!iso) return '—'
  const d = new Date(iso)
  return Number.isNaN(d.getTime()) ? '—' : d.toLocaleString('zh-CN', { hour12: false })
}
function reviewLabel(status: string) {
  if (status === 'confirmed') return '已确认'
  if (status === 'rejected') return '已驳回'
  return '待复核'
}
function topClass(ev: DetectionEvent) {
  const list = ev.detections || []
  if (!list.length) return { className: '未知', confidence: 0 }
  const top = [...list].sort((a, b) => b.confidence - a.confidence)[0]
  return { className: top.className, confidence: top.confidence }
}
function footerText() {
  return lastUpdated.value ? `数据更新 ${lastUpdated.value.toLocaleTimeString('zh-CN', { hour12: false })}` : '数据加载中…'
}

async function loadHotspots() {
  try {
    const from = new Date(Date.now() - 24 * 3600 * 1000).toISOString()
    const res = await fetchHotspots({ from })
    hotspots.value = res.points
  } catch {
    /* 轮询失败保留上次数据 */
  }
}

async function loadAll() {
  try {
    const from = new Date(Date.now() - 24 * 3600 * 1000).toISOString()
    const [page, pending, hot, nodeList, camList] = await Promise.all([
      fetchEvents({ page: 1, pageSize: 12 }),
      fetchEvents({ page: 1, pageSize: 1, reviewStatus: 'pending' }),
      fetchHotspots({ from }),
      fetchNodes(),
      fetchCameras(),
    ])
    events.value = page.items
    totalEvents.value = page.total
    pendingTotal.value = pending.total
    hotspots.value = hot.points
    nodes.value = nodeList
    cameras.value = camList
    lastUpdated.value = new Date()
    errorText.value = ''
  } catch (e) {
    errorText.value = '云端接口不可用，请确认后端已启动（:8080）'
  }
}

function scheduleHotspotRefresh() {
  if (hotspotTimer) window.clearTimeout(hotspotTimer)
  hotspotTimer = window.setTimeout(async () => {
    await loadHotspots()
    try {
      const pending = await fetchEvents({ page: 1, pageSize: 1, reviewStatus: 'pending' })
      pendingTotal.value = pending.total
    } catch {
      /* ignore */
    }
  }, 700)
}

function showAlert(ev: DetectionEvent) {
  alertBanner.value = ev
  if (alertTimer) window.clearTimeout(alertTimer)
  alertTimer = window.setTimeout(() => {
    alertBanner.value = null
  }, 7000)
}

async function refreshPending() {
  try {
    const pending = await fetchEvents({ page: 1, pageSize: 1, reviewStatus: 'pending' })
    pendingTotal.value = pending.total
  } catch {
    /* ignore */
  }
}

onMounted(async () => {
  await loadAll()
  clockTimer = window.setInterval(() => {
    now.value = new Date()
  }, 1000)
  pollTimer = window.setInterval(loadAll, 30000)

  conn = connectAlerts({
    onStatus: (state) => {
      liveState.value = state
      if (state === 'connected') loadAll()
    },
    onEventCreated: (ev) => {
      events.value = [ev, ...events.value.filter((e) => e.id !== ev.id)].slice(0, 12)
      totalEvents.value += 1
      pendingTotal.value += 1
      showAlert(ev)
      scheduleHotspotRefresh()
    },
    onEventReviewed: (ev) => {
      const idx = events.value.findIndex((e) => e.id === ev.id)
      if (idx >= 0) events.value[idx] = ev
      refreshPending()
    },
    onEventDeleted: (id) => {
      if (events.value.some((e) => e.id === id)) {
        events.value = events.value.filter((e) => e.id !== id)
        totalEvents.value = Math.max(0, totalEvents.value - 1)
        refreshPending()
        scheduleHotspotRefresh()
      }
    },
    onNodeStatusChanged: (p) => {
      const idx = nodes.value.findIndex((n) => n.id === p.nodeId)
      if (idx >= 0) {
        nodes.value[idx] = { ...nodes.value[idx], online: p.online, status: p.status, lastHeartbeatAt: p.lastHeartbeatAt }
      } else {
        fetchNodes().then((list) => { nodes.value = list }).catch(() => undefined)
      }
    },
    onNodeHeartbeat: (p) => {
      const idx = nodes.value.findIndex((n) => n.id === p.nodeId)
      if (idx >= 0) {
        nodes.value[idx] = {
          ...nodes.value[idx],
          online: true,
          status: 'online',
          lastHeartbeatAt: new Date().toISOString(),
          latestHealth: { ...p.latestHealth, timestamp: new Date().toISOString() },
        }
      }
    },
    onNodeConfigChanged: () => {
      fetchNodes().then((list) => { nodes.value = list }).catch(() => undefined)
    },
  })
})

onUnmounted(() => {
  if (pollTimer) window.clearInterval(pollTimer)
  if (clockTimer) window.clearInterval(clockTimer)
  if (alertTimer) window.clearTimeout(alertTimer)
  if (hotspotTimer) window.clearTimeout(hotspotTimer)
  conn?.stop().catch(() => undefined)
})
</script>

<template>
  <main class="screen-shell">
    <header class="screen-header">
      <div class="brand">
        <span class="brand-bar"></span>
        <div>
          <h1>CampusGuard 校园安防指挥中心</h1>
          <p>边缘 NPU 智能分析 · 边云协同 · 实时态势</p>
        </div>
      </div>
      <div class="header-right">
        <span class="live-pill" :class="liveState"><i></i>{{ liveText }}</span>
        <div class="clock-box">
          <span class="clock-time">{{ now.toLocaleTimeString('zh-CN', { hour12: false }) }}</span>
          <span class="clock-date">{{ now.toLocaleDateString('zh-CN', { year: 'numeric', month: '2-digit', day: '2-digit', weekday: 'short' }) }}</span>
        </div>
      </div>
    </header>

    <section class="kpi-row">
      <div class="kpi">
        <span class="kpi-label">累计告警事件</span>
        <strong class="kpi-value">{{ totalEvents }}</strong>
        <span class="kpi-sub">实时接入事件流</span>
      </div>
      <div class="kpi warn">
        <span class="kpi-label">待复核事件</span>
        <strong class="kpi-value">{{ pendingTotal }}</strong>
        <span class="kpi-sub">需人工确认 / 驳回</span>
      </div>
      <div class="kpi ok">
        <span class="kpi-label">在线边缘节点</span>
        <strong class="kpi-value">{{ onlineNodes }} <small>/ {{ nodes.length }}</small></strong>
        <span class="kpi-sub">RK3588 实时心跳</span>
      </div>
      <div class="kpi">
        <span class="kpi-label">接入摄像头</span>
        <strong class="kpi-value">{{ cameras.length }}</strong>
        <span class="kpi-sub">{{ cameras.filter((c) => c.enabled).length }} 路启用</span>
      </div>
      <div class="kpi">
        <span class="kpi-label">平均推理耗时</span>
        <strong class="kpi-value">{{ avgInference != null ? avgInference.toFixed(1) : '—' }} <small>ms</small></strong>
        <span class="kpi-sub">最近事件 · NPU / Mock</span>
      </div>
      <div class="kpi">
        <span class="kpi-label">热点区域 / 事件</span>
        <strong class="kpi-value">{{ hotspots.length }} <small>/ {{ hotspotTotal }}</small></strong>
        <span class="kpi-sub">近 24 小时聚合</span>
      </div>
    </section>

    <section class="screen-grid">
      <div class="panel alerts-panel">
        <div class="panel-head">
          <h2>实时告警事件</h2>
          <span class="panel-meta">{{ events.length }} 条显示 · 实时推送</span>
        </div>
        <div v-if="events.length" class="alert-list">
          <div v-for="ev in events" :key="ev.id" class="alert-item">
            <div class="alert-thumb">
              <img v-if="ev.snapshotUrl" :src="ev.snapshotUrl" :alt="ev.cameraName" />
              <span v-else class="thumb-empty">无快照</span>
            </div>
            <div class="alert-body">
              <div class="alert-top">
                <span class="label-badge" :class="{ danger: topClass(ev).className === 'pistol' }">{{ topClass(ev).className }}</span>
                <strong class="alert-camera">{{ ev.cameraName }}</strong>
                <span class="review-tag" :class="ev.reviewStatus">{{ reviewLabel(ev.reviewStatus) }}</span>
              </div>
              <div class="alert-meta">
                <span>{{ ev.locationName || '未绑定地点' }}</span>
                <span class="sep">·</span>
                <span>{{ ev.nodeName }}</span>
                <span class="sep">·</span>
                <span>{{ fmtTime(ev.timestamp) }}</span>
              </div>
              <div class="alert-stats">
                <span>置信度 <b>{{ (topClass(ev).confidence * 100).toFixed(0) }}%</b></span>
                <span v-if="ev.inferenceMs != null">推理 <b>{{ ev.inferenceMs.toFixed(1) }}ms</b></span>
                <span>{{ ev.eventType }}</span>
              </div>
            </div>
          </div>
        </div>
        <div v-else class="empty">{{ errorText || '等待真实事件上报…' }}</div>
      </div>

      <div class="panel map-panel">
        <div class="panel-head">
          <h2>校园地图热点</h2>
          <span class="panel-meta">近 24h · {{ hotspots.length }} 个地点 · 共 {{ hotspotTotal }} 起</span>
        </div>
        <div class="map-wrap">
          <CampusMap :points="hotspots" theme="dark" />
        </div>
      </div>

      <div class="panel side-panel">
        <div class="side-block">
          <div class="panel-head">
            <h2>热点区域排行</h2>
            <span class="panel-meta">按事件数</span>
          </div>
          <div v-if="rankedHotspots.length" class="rank-list">
            <div v-for="(p, index) in rankedHotspots.slice(0, 6)" :key="p.locationId" class="rank-item">
              <span class="rank-no" :class="{ top: index < 2 }">{{ index + 1 }}</span>
              <div class="rank-main">
                <div class="rank-top">
                  <strong>{{ p.locationName }}</strong>
                  <span>{{ p.count }} 起</span>
                </div>
                <div class="rank-bar"><i :style="{ width: Math.max(6, (p.count / maxHotspot) * 100) + '%' }"></i></div>
                <span class="rank-cams">{{ p.cameras.map((c) => c.cameraName).join(' / ') || '暂无摄像头' }}</span>
              </div>
            </div>
          </div>
          <div v-else class="empty small">暂无热点</div>
        </div>

        <div class="side-divider"></div>

        <div class="side-block nodes-block">
          <div class="panel-head">
            <h2>边缘节点状态</h2>
            <span class="panel-meta">{{ onlineNodes }} 在线</span>
          </div>
          <div v-if="nodes.length" class="node-list">
            <div v-for="n in nodes" :key="n.id" class="node-item" :class="{ offline: !n.online }">
              <div class="node-top">
                <span class="node-dot" :class="{ on: n.online }"></span>
                <strong>{{ n.name }}</strong>
                <span class="node-status">{{ n.online ? '在线' : n.status === 'never_connected' ? '未连接' : '离线' }}</span>
              </div>
              <div class="node-metrics">
                <span>温度 <b>{{ n.latestHealth?.temperatureC != null ? n.latestHealth.temperatureC.toFixed(1) + '°C' : '—' }}</b></span>
                <span>内存 <b>{{ n.latestHealth?.memoryUsagePercent != null ? n.latestHealth.memoryUsagePercent.toFixed(0) + '%' : '—' }}</b></span>
                <span>配置 <b>v{{ n.configVersion }}</b></span>
              </div>
              <div class="node-sub">最后心跳 {{ fmtDateTime(n.lastHeartbeatAt) }} · {{ n.cameraCount }} 路摄像头</div>
            </div>
          </div>
          <div v-else class="empty small">暂无节点</div>
        </div>
      </div>
    </section>

    <footer class="screen-footer">
      <span>{{ errorText || '系统运行正常 · 云端 SignalR 实时推送 / 30s 轮询兜底' }}</span>
      <span>{{ footerText() }}</span>
      <span class="mono">CampusGuard · 2027 竞赛演示</span>
    </footer>

    <transition name="alert-pop">
      <div v-if="alertBanner" class="alert-banner">
        <div class="banner-flash"></div>
        <img v-if="alertBanner.snapshotUrl" :src="alertBanner.snapshotUrl" alt="alert" />
        <div class="banner-body">
          <span class="banner-kicker">实时告警 · 检测到可疑目标</span>
          <strong>{{ topClass(alertBanner).className }} · {{ (topClass(alertBanner).confidence * 100).toFixed(0) }}%</strong>
          <span>{{ alertBanner.cameraName }} · {{ alertBanner.locationName }} · {{ alertBanner.nodeName }}</span>
        </div>
      </div>
    </transition>
  </main>
</template>
