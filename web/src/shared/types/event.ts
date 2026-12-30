// 边云事件契约（报告 §3.3）：bbox 归一化 [x,y,w,h]，相对原始帧 0~1。
// 前端按视频实际渲染矩形反算像素坐标，换分辨率/宫格都不偏。
export interface DetectionEvent {
  event_id: string // 幂等键，补传去重用
  device_id: string
  channel: number
  timestamp: number // ms epoch
  label: string
  confidence: number
  bbox: [number, number, number, number] // x, y, w, h (0~1)
  track_id?: number
  snapshot_url?: string
  inference_ms?: number
  model: { name: string; version: string; backend: string }
}
