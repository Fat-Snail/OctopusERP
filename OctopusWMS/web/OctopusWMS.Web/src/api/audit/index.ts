import type { ApiResponse } from '../types'
import type { AuditEvent, DomainEvent } from './types'
import { createAuthedHttp } from '@/utils/http'

const http = createAuthedHttp('/api/audit')

function unwrap<T>(res: { data: ApiResponse<T> }): T {
  if (res.data.code !== 200) throw new Error(res.data.msg || '请求失败')
  return res.data.data
}

export async function getAuditEvents(params: {
  userId?: string; operation?: string; status?: number
}): Promise<{ rows: AuditEvent[]; total: number }> {
  return unwrap(await http.get<ApiResponse<{ rows: AuditEvent[]; total: number }>>('/events', { params }))
}

export async function getDomainEvents(params: {
  eventType?: string; status?: string
}): Promise<{ rows: DomainEvent[]; total: number }> {
  return unwrap(await http.get<ApiResponse<{ rows: DomainEvent[]; total: number }>>('/domain-events', { params }))
}

export async function closeDomainEvent(id: number, note?: string): Promise<unknown> {
  return unwrap(await http.post<ApiResponse<unknown>>(`/domain-events/${id}/close`, { note }))
}
