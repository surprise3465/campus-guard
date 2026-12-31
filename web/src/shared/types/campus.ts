// 云端设备/节点相关响应契约（与 cloud/CampusGuard.Api/Contracts 对齐）
export interface HealthSummary {
  id?: number
  timestamp?: string
  cpuUsagePercent?: number | null
  npuUsagePercent?: number | null
  temperatureC?: number | null
  memoryUsagePercent?: number | null
  uptimeSeconds?: number | null
  inferenceFps?: number | null
  pendingUploads?: number | null
  agentVersion?: string | null
}

export interface NodeDto {
  id: string
  name: string
  description?: string | null
  createdAt: string
  updatedAt: string
  lastHeartbeatAt?: string | null
  online: boolean
  /** online / offline / never_connected */
  status: string
  cameraCount: number
  confidenceThreshold: number
  eventCooldownSeconds: number
  configVersion: number
  configUpdatedAt?: string | null
  latestHealth?: HealthSummary | null
}

export interface CameraDto {
  id: string
  name: string
  ipAddress: string
  channel: number
  enabled: boolean
  description?: string | null
  nodeId: string
  nodeName: string
  locationId: string
  locationName: string
  x: number
  y: number
  createdAt: string
  updatedAt: string
}
