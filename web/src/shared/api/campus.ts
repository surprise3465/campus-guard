import { http } from './http'
import type { DetectionEvent, HotspotsResponse, PagedResult } from '../types/event'
import type { CameraDto, NodeDto } from '../types/campus'

export interface EventQuery {
  page?: number
  pageSize?: number
  nodeId?: string
  cameraId?: string
  eventType?: string
  label?: string
  reviewStatus?: string
  from?: string
  to?: string
}

export async function fetchEvents(params: EventQuery = {}): Promise<PagedResult<DetectionEvent>> {
  const { data } = await http.get<PagedResult<DetectionEvent>>('/v1/events', { params })
  return data
}

export interface HotspotQuery {
  from?: string
  to?: string
  eventType?: string
  nodeId?: string
}

export async function fetchHotspots(params: HotspotQuery = {}): Promise<HotspotsResponse> {
  const { data } = await http.get<HotspotsResponse>('/v1/events/hotspots', { params })
  return data
}

export async function fetchNodes(): Promise<NodeDto[]> {
  const { data } = await http.get<NodeDto[]>('/v1/nodes')
  return data
}

export async function fetchCameras(): Promise<CameraDto[]> {
  const { data } = await http.get<CameraDto[]>('/v1/cameras')
  return data
}

export async function reviewEvent(id: string, status: 'confirmed' | 'rejected', note?: string): Promise<DetectionEvent> {
  const { data } = await http.patch<DetectionEvent>(`/v1/events/${id}/review`, {
    status,
    reviewedBy: 'console',
    note,
  })
  return data
}

export async function deleteEvent(id: string): Promise<void> {
  await http.delete(`/v1/events/${id}`)
}
