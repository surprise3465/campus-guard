import { HubConnectionBuilder, LogLevel, type HubConnection } from '@microsoft/signalr'
import type { DetectionEvent } from './types/event'
import type { HealthSummary } from './types/campus'

export interface NodeStatusChangedPayload {
  nodeId: string
  name: string
  status: string
  online: boolean
  lastHeartbeatAt?: string | null
}

export interface NodeHeartbeatPayload {
  nodeId: string
  name: string
  latestHealth: HealthSummary
}

export interface NodeConfigChangedPayload {
  nodeId: string
  configVersion: number
  reason: string
  changedAt: string
}

export type RealtimeState = 'connected' | 'reconnecting' | 'disconnected'

export interface RealtimeHandlers {
  onEventCreated?: (ev: DetectionEvent) => void
  onEventReviewed?: (ev: DetectionEvent) => void
  onEventDeleted?: (id: string) => void
  onNodeStatusChanged?: (ev: NodeStatusChangedPayload) => void
  onNodeHeartbeat?: (ev: NodeHeartbeatPayload) => void
  onNodeConfigChanged?: (ev: NodeConfigChangedPayload) => void
  onStatus?: (state: RealtimeState) => void
}

/** 连接云端 SignalR 实时通知 Hub（/hubs/alerts，事件名与后端一致）。 */
export function connectAlerts(handlers: RealtimeHandlers): HubConnection {
  const conn = new HubConnectionBuilder()
    .withUrl('/hubs/alerts')
    .withAutomaticReconnect([0, 2000, 5000, 10000, 30000])
    .configureLogging(LogLevel.Warning)
    .build()

  conn.on('EventCreated', (ev: DetectionEvent) => handlers.onEventCreated?.(ev))
  conn.on('EventReviewed', (ev: DetectionEvent) => handlers.onEventReviewed?.(ev))
  conn.on('EventDeleted', (id: string) => handlers.onEventDeleted?.(id))
  conn.on('NodeStatusChanged', (ev: NodeStatusChangedPayload) => handlers.onNodeStatusChanged?.(ev))
  conn.on('NodeHeartbeat', (ev: NodeHeartbeatPayload) => handlers.onNodeHeartbeat?.(ev))
  conn.on('NodeConfigChanged', (ev: NodeConfigChangedPayload) => handlers.onNodeConfigChanged?.(ev))
  conn.onreconnecting(() => handlers.onStatus?.('reconnecting'))
  conn.onreconnected(() => handlers.onStatus?.('connected'))
  conn.onclose(() => handlers.onStatus?.('disconnected'))

  conn
    .start()
    .then(() => handlers.onStatus?.('connected'))
    .catch(() => handlers.onStatus?.('disconnected'))
  return conn
}
