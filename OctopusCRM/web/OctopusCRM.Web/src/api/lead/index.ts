import type { ApiResponse, PagedResult, PageQuery } from '../types'
import type {
  LeadRow, LeadQuery, CreateLeadRequest, ConvertLeadRequest,
} from './types'
import { createAuthedHttp } from '@/utils/http'

const http = createAuthedHttp('/api/lead')

function unwrap<T>(res: { data: ApiResponse<T> }): T {
  if (res.data.code !== 200) throw new Error(res.data.msg || '请求失败')
  return res.data.data
}

export async function getLeadList(params: LeadQuery & PageQuery): Promise<PagedResult<LeadRow>> {
  return unwrap(await http.get<ApiResponse<PagedResult<LeadRow>>>('', { params }))
}

export async function getLeadById(id: number): Promise<LeadRow> {
  return unwrap(await http.get<ApiResponse<LeadRow>>(`/${id}`))
}

export async function createLead(data: CreateLeadRequest): Promise<LeadRow> {
  return unwrap(await http.post<ApiResponse<LeadRow>>('', data))
}

export async function updateLeadStage(id: number, data: { stage?: string; remark?: string }): Promise<void> {
  return unwrap(await http.put<ApiResponse<void>>(`/${id}/stage`, data))
}

export async function convertLead(id: number, data: ConvertLeadRequest): Promise<unknown> {
  return unwrap(await http.post<ApiResponse<unknown>>(`/${id}/convert`, data))
}
