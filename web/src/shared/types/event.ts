// 云端事件 API 响应契约（与 cloud/CampusGuard.Api/Contracts/Events.cs 对齐）
// 坐标均为归一化 bbox [x, y, w, h]（0~1，相对原始帧）；地点坐标 x/y 为 0~1 相对校园平面图。
export interface DetectionDto {
  id: number
  trackId?: number | null
  classId?: number | null
  className: string
  confidence: number
  bbox: [number, number, number, number]
}

export interface ModelRefDto {
  id?: string | null
  name?: string | null
  version?: string | null
  backend?: string | null
}

export interface DetectionEvent {
  id: string
  /** 任务类型：weapon_detection / fire_smoke_detection / ...（可扩展） */
  eventType: string
  nodeId: string
  nodeName: string
  cameraId: string
  cameraName: string
  locationId: string
  locationName: string
  x: number
  y: number
  timestamp: string
  frameIndex?: number | null
  imageWidth?: number | null
  imageHeight?: number | null
  inferenceMs?: number | null
  model?: ModelRefDto | null
  /** pending / confirmed / rejected */
  reviewStatus: string
  reviewedAt?: string | null
  reviewedBy?: string | null
  reviewNote?: string | null
  snapshotUrl?: string | null
  snapshotWidth?: number | null
  snapshotHeight?: number | null
  createdAt: string
  detections: DetectionDto[]
}

export interface PagedResult<T> {
  items: T[]
  page: number
  pageSize: number
  total: number
}

export interface HotspotCamera {
  cameraId: string
  cameraName: string
  count: number
}

export interface HotspotPoint {
  locationId: string
  locationName: string
  x: number
  y: number
  count: number
  cameras: HotspotCamera[]
}

export interface HotspotsResponse {
  from: string
  to: string
  points: HotspotPoint[]
}
