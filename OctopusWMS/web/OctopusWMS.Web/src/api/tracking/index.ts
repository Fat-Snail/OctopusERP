import type { ApiResponse } from '../types'
import type { TrackingEvent, TrackingAlert } from './types'
import { createAuthedHttp } from '@/utils/http'

const http = createAuthedHttp('/api/tracking')

function unwrap<T>(res: { data: ApiResponse<T> }): T {
  if (res.data.code !== 200) throw new Error(res.data.msg || '请求失败')
  return res.data.data
}

export async function getEvents(labelId: number): Promise<TrackingEvent[]> {
  return unwrap(await http.get<ApiResponse<TrackingEvent[]>>(`/labels/${labelId}/events`))
}

export async function appendEvent(labelId: number, payload: {
  status: string
  exceptionType?: string
  location?: string
  description?: string
}): Promise<TrackingEvent> {
  return unwrap(await http.post<ApiResponse<TrackingEvent>>(`/labels/${labelId}/events`, payload))
}

export async function getAlerts(status?: string): Promise<{ rows: TrackingAlert[]; total: number }> {
  return unwrap(await http.get<ApiResponse<{ rows: TrackingAlert[]; total: number }>>('/alerts', { params: { status } }))
}

export async function closeAlert(alertId: number, note: string): Promise<TrackingAlert> {
  return unwrap(await http.put<ApiResponse<TrackingAlert>>(`/alerts/${alertId}/close`, { note }))
}
