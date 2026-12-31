<script setup lang="ts">
import { computed, onMounted, onUnmounted, ref } from 'vue'
import type { HubConnection } from '@microsoft/signalr'
import { ElMessage } from 'element-plus'
import CampusMap from '@shared/components/CampusMap.vue'
import { fetchCameras, fetchEvents, fetchHotspots, fetchNodes, reviewEvent } from '@shared/api/campus'
import { connectAlerts, type RealtimeState } from '@shared/realtime'
import type { DetectionEvent, HotspotPoint } from '@shared/types/event'
import type { CameraDto, NodeDto } from '@shared/types/campus'

const events = ref<DetectionEvent[]>([])
const total = ref(0)
const page = ref(1)
const pageSize = ref(8)
const reviewFilter = ref('')
const eventTypeFilter = ref('')
const loading = ref(false)
const pendingTotal = ref(0)
const hotspots = ref<HotspotPoint[]>([])
const nodes = ref<NodeDto[]>([])
const cameras = ref<CameraDto[]>([])
const liveState = ref<RealtimeState>('disconnected')
const dialogVisible = ref(false)
const selected = ref<DetectionEvent | null>(null)
const errorText = ref('')
const tableLoadingId = ref<string | null>(null)

let conn: HubConnection | null = null
let pollTimer: number | undefined
let refreshTimer: number | undefined

const onlineNodes = computed(() => nodes.value.filter((n) => n.online).length)
const hotspotTotal = computed(() => hotspots.value.reduce((s, p) => s + p.count, 0))
const rankedHotspots = computed(() => [...hotspots.value].sort((a, b) => b.count - a.count))
const maxHotspot = computed(() => Math.max(1, ...hotspots.value.map((p) => p.count)))
const liveText = computed(() => {
  if (liveState.value === 'connected') return '实时推送已连接'
  if (liveState.value === 'reconnecting') return '实时推送重连中'
  return '实时推送断开 · 轮询兜底'
})
const liveTagType = computed(() => (liveState.value === 'connected' ? 'success' : liveState.value === 'reconnecting' ? 'warning' : 'danger'))

function fmtDateTime(iso?: string | null) {
  if (!iso) return '—'
  const d = new Date(iso)
  return Number.isNaN(d.getTime()) ? '—' : d.toLocaleString('zh-CN', { hour12: false })
}
// Element Plus 表格插槽的 row 类型为 DefaultRow，这里对模板辅助函数放宽为 any 后按 DetectionEvent 使用
function topClass(ev: any) {
  const list: DetectionEvent['detections'] = ev?.detections || []
  if (!list.length) return { className: '未知', confidence: 0, bbox: [] as number[] }
  return [...list].sort((a, b) => b.confidence - a.confidence)[0]
}
function reviewLabel(status: string) {
  if (status === 'confirmed') return '已确认'
  if (status === 'rejected') return '已驳回'
  return '待复核'
}
function reviewTagType(status: string) {
  if (status === 'confirmed') return 'success'
  if (status === 'rejected') return 'danger'
  return 'warning'
}
function eventMatchesFilter(ev: DetectionEvent) {
  if (reviewFilter.value && ev.reviewStatus !== reviewFilter.value) return false
  if (eventTypeFilter.value && ev.eventType !== eventTypeFilter.value) return false
  return true
}

async function loadEvents() {
  loading.value = true
  try {
    const query: Parameters<typeof fetchEvents>[0] = { page: page.value, pageSize: pageSize.value }
    if (reviewFilter.value) query.reviewStatus = reviewFilter.value
    if (eventTypeFilter.value) query.eventType = eventTypeFilter.value
    const res = await fetchEvents(query)
    events.value = res.items
    total.value = res.total
    errorText.value = ''
  } catch {
    errorText.value = '云端接口不可用，请确认后端已启动（:8080）'
  } finally {
    loading.value = false
  }
}

async function loadStats() {
  try {
    const from = new Date(Date.now() - 24 * 3600 * 1000).toISOString()
    const [pending, hot, nodeList, camList] = await Promise.all([
      fetchEvents({ page: 1, pageSize: 1, reviewStatus: 'pending' }),
      fetchHotspots({ from }),
      fetchNodes(),
      fetchCameras(),
    ])
    pendingTotal.value = pending.total
    hotspots.value = hot.points
    nodes.value = nodeList
    cameras.value = camList
  } catch {
    /* 保留上次数据 */
  }
}

async function loadAll() {
  await Promise.all([loadEvents(), loadStats()])
}

function applyFilters() {
  page.value = 1
  loadEvents()
}

function handlePageChange(p: number) {
  page.value = p
  loadEvents()
}

function handleSizeChange(size: number) {
  pageSize.value = size
  page.value = 1
  loadEvents()
}

function scheduleRefresh() {
  if (refreshTimer) window.clearTimeout(refreshTimer)
  refreshTimer = window.setTimeout(() => {
    loadStats()
  }, 700)
}

function openDetail(ev: any) {
  selected.value = ev as DetectionEvent
  dialogVisible.value = true
}

async function handleReview(ev: any, status: 'confirmed' | 'rejected') {
  const event = ev as DetectionEvent
  tableLoadingId.value = event.id
  try {
    const updated = await reviewEvent(event.id, status)
    const idx = events.value.findIndex((e) => e.id === event.id)
    if (idx >= 0) events.value[idx] = updated
    if (selected.value?.id === event.id) selected.value = updated
    ElMessage.success(`已${status === 'confirmed' ? '确认' : '驳回'}：${ev.cameraName}`)
    if (reviewFilter.value && updated.reviewStatus !== reviewFilter.value) loadEvents()
    loadStats()
  } catch {
    ElMessage.error('复核失败，请检查云端接口')
  } finally {
    tableLoadingId.value = null
  }
}

onMounted(async () => {
  await loadAll()
  pollTimer = window.setInterval(loadAll, 30000)

  conn = connectAlerts({
    onStatus: (state) => {
      liveState.value = state
      if (state === 'connected') loadAll()
    },
    onEventCreated: (ev) => {
      pendingTotal.value += 1
      if (page.value === 1 && eventMatchesFilter(ev)) {
        events.value = [ev, ...events.value.filter((e) => e.id !== ev.id)].slice(0, pageSize.value)
        total.value += 1
      }
      ElMessage({ type: 'warning', message: `新告警：${topClass(ev).className} @ ${ev.cameraName}（${ev.locationName}）`, duration: 3500 })
      scheduleRefresh()
    },
    onEventReviewed: (ev) => {
      const idx = events.value.findIndex((e) => e.id === ev.id)
      if (idx >= 0) {
        if (eventMatchesFilter(ev)) {
          events.value[idx] = ev
        } else {
          loadEvents()
        }
      }
      if (selected.value?.id === ev.id) selected.value = ev
      scheduleRefresh()
    },
    onEventDeleted: (id) => {
      if (events.value.some((e) => e.id === id)) {
        events.value = events.value.filter((e) => e.id !== id)
        total.value = Math.max(0, total.value - 1)
      }
      if (selected.value?.id === id) dialogVisible.value = false
      scheduleRefresh()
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
          latestHealth: { ...p.latestHealth },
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
  if (refreshTimer) window.clearTimeout(refreshTimer)
  conn?.stop().catch(() => undefined)
})
</script>

<template>
  <main class="console-page">
    <header class="console-header">
      <div class="title-block">
        <span class="brand-mark"></span>
        <div>
          <h1>CampusGuard 管理台</h1>
          <p>事件复核 · 地图热点 · 边缘设备态势</p>
        </div>
      </div>
      <div class="header-actions">
        <el-tag :type="liveTagType" effect="light" round>{{ liveText }}</el-tag>
        <el-button type="primary" plain size="default" @click="loadAll">刷新数据</el-button>
      </div>
    </header>

    <section class="stat-grid">
      <div class="stat-card">
        <span class="stat-label">事件总数</span>
        <strong class="stat-value">{{ total }}</strong>
        <span class="stat-sub">当前筛选结果</span>
      </div>
      <div class="stat-card amber">
        <span class="stat-label">待复核</span>
        <strong class="stat-value">{{ pendingTotal }}</strong>
        <span class="stat-sub">等待人工确认 / 驳回</span>
      </div>
      <div class="stat-card green">
        <span class="stat-label">在线节点</span>
        <strong class="stat-value">{{ onlineNodes }} <small>/ {{ nodes.length }}</small></strong>
        <span class="stat-sub">RK3588 心跳</span>
      </div>
      <div class="stat-card">
        <span class="stat-label">接入摄像头</span>
        <strong class="stat-value">{{ cameras.length }}</strong>
        <span class="stat-sub">{{ cameras.filter((c) => c.enabled).length }} 路启用</span>
      </div>
    </section>

    <section class="console-main">
      <el-card class="panel-card events-card" shadow="never">
        <template #header>
          <div class="card-head">
            <div class="card-title">检测事件</div>
            <div class="filters">
              <el-select v-model="reviewFilter" placeholder="复核状态" clearable size="default" style="width: 130px" @change="applyFilters">
                <el-option label="待复核" value="pending" />
                <el-option label="已确认" value="confirmed" />
                <el-option label="已驳回" value="rejected" />
              </el-select>
              <el-select v-model="eventTypeFilter" placeholder="事件类型" clearable size="default" style="width: 170px" @change="applyFilters">
                <el-option label="weapon_detection" value="weapon_detection" />
                <el-option label="fire_smoke_detection" value="fire_smoke_detection" />
              </el-select>
              <el-button size="default" @click="applyFilters">查询</el-button>
            </div>
          </div>
        </template>

        <el-table v-loading="loading" :data="events" stripe style="width: 100%" empty-text="暂无事件数据">
          <el-table-column label="快照" width="126">
            <template #default="{ row }">
              <div class="thumb" @click="openDetail(row)">
                <img v-if="row.snapshotUrl" :src="row.snapshotUrl" :alt="row.cameraName" />
                <span v-else>无快照</span>
              </div>
            </template>
          </el-table-column>
          <el-table-column label="时间" width="176">
            <template #default="{ row }">
              <span class="mono">{{ fmtDateTime(row.timestamp) }}</span>
            </template>
          </el-table-column>
          <el-table-column label="目标 / 置信度" width="150">
            <template #default="{ row }">
              <div class="target-cell">
                <el-tag :type="topClass(row).className === 'pistol' ? 'danger' : 'warning'" effect="light" size="small">
                  {{ topClass(row).className }}
                </el-tag>
                <span class="conf">{{ (topClass(row).confidence * 100).toFixed(0) }}%</span>
              </div>
            </template>
          </el-table-column>
          <el-table-column label="摄像头 / 地点" min-width="190">
            <template #default="{ row }">
              <div class="cell-main">{{ row.cameraName }}</div>
              <div class="cell-sub">{{ row.locationName || '未绑定地点' }}</div>
            </template>
          </el-table-column>
          <el-table-column label="边缘节点" min-width="130">
            <template #default="{ row }">
              <div class="cell-main">{{ row.nodeName }}</div>
              <div class="cell-sub">{{ row.model?.name || '—' }} {{ row.model?.version || '' }}</div>
            </template>
          </el-table-column>
          <el-table-column label="推理" width="92">
            <template #default="{ row }">
              <span class="mono">{{ row.inferenceMs != null ? row.inferenceMs.toFixed(1) + ' ms' : '—' }}</span>
            </template>
          </el-table-column>
          <el-table-column label="状态" width="98">
            <template #default="{ row }">
              <el-tag :type="reviewTagType(row.reviewStatus)" effect="light" size="small">{{ reviewLabel(row.reviewStatus) }}</el-tag>
            </template>
          </el-table-column>
          <el-table-column label="操作" width="210" fixed="right">
            <template #default="{ row }">
              <el-button link type="primary" size="small" @click="openDetail(row)">详情</el-button>
              <el-button
                v-if="row.reviewStatus === 'pending'"
                link type="success" size="small"
                :loading="tableLoadingId === row.id"
                @click="handleReview(row, 'confirmed')"
              >确认</el-button>
              <el-button
                v-if="row.reviewStatus === 'pending'"
                link type="danger" size="small"
                :loading="tableLoadingId === row.id"
                @click="handleReview(row, 'rejected')"
              >驳回</el-button>
            </template>
          </el-table-column>
        </el-table>

        <div class="pager">
          <el-pagination
            background
            layout="total, sizes, prev, pager, next"
            :total="total"
            :current-page="page"
            :page-size="pageSize"
            :page-sizes="[8, 15, 30]"
            @current-change="handlePageChange"
            @size-change="handleSizeChange"
          />
        </div>
      </el-card>

      <aside class="side-col">
        <el-card class="panel-card map-card" shadow="never">
          <template #header>
            <div class="card-head">
              <div class="card-title">校园地图热点</div>
              <span class="card-meta">近 24h · {{ hotspotTotal }} 起</span>
            </div>
          </template>
          <div class="map-box">
            <CampusMap :points="hotspots" theme="light" />
          </div>
        </el-card>

        <el-card class="panel-card" shadow="never">
          <template #header>
            <div class="card-head">
              <div class="card-title">热点排行</div>
              <span class="card-meta">按事件数</span>
            </div>
          </template>
          <div v-if="rankedHotspots.length" class="rank-list">
            <div v-for="(p, index) in rankedHotspots.slice(0, 5)" :key="p.locationId" class="rank-item">
              <span class="rank-no" :class="{ top: index < 2 }">{{ index + 1 }}</span>
              <div class="rank-main">
                <div class="rank-top">
                  <strong>{{ p.locationName }}</strong>
                  <span>{{ p.count }} 起</span>
                </div>
                <div class="rank-bar"><i :style="{ width: Math.max(6, (p.count / maxHotspot) * 100) + '%' }"></i></div>
                <span class="rank-cams">{{ p.cameras.map((c) => `${c.cameraName}×${c.count}`).join(' / ') || '暂无摄像头' }}</span>
              </div>
            </div>
          </div>
          <div v-else class="empty-hint">暂无热点数据</div>
        </el-card>

        <el-card class="panel-card node-card" shadow="never">
          <template #header>
            <div class="card-head">
              <div class="card-title">边缘节点</div>
              <span class="card-meta">{{ onlineNodes }} 在线</span>
            </div>
          </template>
          <div v-if="nodes.length" class="node-list">
            <div v-for="n in nodes" :key="n.id" class="node-item" :class="{ offline: !n.online }">
              <div class="node-top">
                <span class="node-dot" :class="{ on: n.online }"></span>
                <strong>{{ n.name }}</strong>
                <el-tag :type="n.online ? 'success' : 'info'" size="small" effect="light">{{ n.online ? '在线' : '离线' }}</el-tag>
              </div>
              <div class="node-metrics">
                <span>温度 <b>{{ n.latestHealth?.temperatureC != null ? n.latestHealth.temperatureC.toFixed(1) + '°C' : '—' }}</b></span>
                <span>内存 <b>{{ n.latestHealth?.memoryUsagePercent != null ? n.latestHealth.memoryUsagePercent.toFixed(0) + '%' : '—' }}</b></span>
                <span>CPU <b>{{ n.latestHealth?.cpuUsagePercent != null ? n.latestHealth.cpuUsagePercent.toFixed(1) + '%' : '—' }}</b></span>
                <span>配置 <b>v{{ n.configVersion }}</b></span>
              </div>
              <div class="node-sub">最后心跳 {{ fmtDateTime(n.lastHeartbeatAt) }} · {{ n.cameraCount }} 路摄像头</div>
            </div>
          </div>
          <div v-else class="empty-hint">暂无节点</div>
        </el-card>
      </aside>
    </section>

    <el-dialog v-model="dialogVisible" title="事件详情" width="780px" destroy-on-close>
      <div v-if="selected" class="detail-layout">
        <div class="detail-image">
          <img v-if="selected.snapshotUrl" :src="selected.snapshotUrl" alt="snapshot" />
          <span v-else>无快照</span>
        </div>
        <div class="detail-info">
          <div class="detail-row"><span>目标</span><strong>{{ topClass(selected).className }}（{{ (topClass(selected).confidence * 100).toFixed(0) }}%）</strong></div>
          <div class="detail-row"><span>事件类型</span><strong>{{ selected.eventType }}</strong></div>
          <div class="detail-row"><span>摄像头</span><strong>{{ selected.cameraName }}</strong></div>
          <div class="detail-row"><span>地点</span><strong>{{ selected.locationName || '—' }}（{{ selected.x.toFixed(2) }}, {{ selected.y.toFixed(2) }}）</strong></div>
          <div class="detail-row"><span>边缘节点</span><strong>{{ selected.nodeName }}</strong></div>
          <div class="detail-row"><span>时间</span><strong>{{ fmtDateTime(selected.timestamp) }}</strong></div>
          <div class="detail-row"><span>推理耗时</span><strong>{{ selected.inferenceMs != null ? selected.inferenceMs.toFixed(2) + ' ms' : '—' }}</strong></div>
          <div class="detail-row"><span>模型</span><strong>{{ selected.model?.name || '—' }} {{ selected.model?.version || '' }} / {{ selected.model?.backend || '—' }}</strong></div>
          <div class="detail-row"><span>复核状态</span><el-tag :type="reviewTagType(selected.reviewStatus)" effect="light" size="small">{{ reviewLabel(selected.reviewStatus) }}</el-tag></div>
          <div class="detail-bbox">
            <span>检测框（归一化 x / y / w / h）</span>
            <code v-for="d in selected.detections" :key="d.id">{{ d.className }} {{ (d.confidence * 100).toFixed(0) }}% · {{ d.bbox.map((v) => v.toFixed(3)).join(', ') }}</code>
          </div>
        </div>
      </div>
      <template #footer>
        <el-button @click="dialogVisible = false">关闭</el-button>
        <el-button
          v-if="selected && selected.reviewStatus === 'pending'"
          type="danger" plain :loading="tableLoadingId === selected.id"
          @click="handleReview(selected, 'rejected')"
        >驳回</el-button>
        <el-button
          v-if="selected && selected.reviewStatus === 'pending'"
          type="success" :loading="tableLoadingId === selected.id"
          @click="handleReview(selected, 'confirmed')"
        >确认事件</el-button>
      </template>
    </el-dialog>
  </main>
</template>
