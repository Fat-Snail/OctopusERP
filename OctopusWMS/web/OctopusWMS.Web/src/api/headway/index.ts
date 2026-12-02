import type { ApiResponse } from '../types'
import type { HeadwayRow, HeadwayInput } from './types'
import { createAuthedHttp } from '@/utils/http'

const http = createAuthedHttp('/api/headway')

function unwrap<T>(res: { data: ApiResponse<T> }): T {
  if (res.data.code !== 200) throw new Error(res.data.msg || '请求失败')
  return res.data.data
}

export async function getHeadwayList(params: { status?: string; transportMode?: string; keyword?: string }): Promise<{ rows: HeadwayRow[]; total: number }> {
  return unwrap(await http.get<ApiResponse<{ rows: HeadwayRow[]; total: number }>>('', { params }))
}

export async function getHeadwayTransitions(): Promise<Record<string, string[]>> {
  return unwrap(await http.get<ApiResponse<Record<string, string[]>>>('/transitions'))
}

export async function getHeadwayById(id: number): Promise<HeadwayRow> {
  return unwrap(await http.get<ApiResponse<HeadwayRow>>(`/${id}`))
}

export async function createHeadway(data: HeadwayInput): Promise<HeadwayRow> {
  return unwrap(await http.post<ApiResponse<HeadwayRow>>('', data))
}

export async function updateHeadway(id: number, data: HeadwayInput): Promise<HeadwayRow> {
  return unwrap(await http.put<ApiResponse<HeadwayRow>>(`/${id}`, data))
}

export async function transitionHeadway(id: number, status: string): Promise<HeadwayRow> {
  return unwrap(await http.put<ApiResponse<HeadwayRow>>(`/${id}/status`, { status }))
}

export async function deleteHeadway(id: number): Promise<void> {
  return unwrap(await http.delete<ApiResponse<void>>(`/${id}`))
}
