import type { ApiResponse } from '../types'
import type { AsnRow, AsnInput, ReceivingDiff } from './types'
import { createAuthedHttp } from '@/utils/http'

const http = createAuthedHttp('/api/asn')

function unwrap<T>(res: { data: ApiResponse<T> }): T {
  if (res.data.code !== 200) throw new Error(res.data.msg || '请求失败')
  return res.data.data
}

export async function getAsns(params: { status?: string; warehouseId?: number }): Promise<{ rows: AsnRow[]; total: number }> {
  return unwrap(await http.get<ApiResponse<{ rows: AsnRow[]; total: number }>>('', { params }))
}

export async function getAsn(id: number): Promise<AsnRow> {
  return unwrap(await http.get<ApiResponse<AsnRow>>(`/${id}`))
}

export async function createAsn(data: AsnInput): Promise<AsnRow> {
  return unwrap(await http.post<ApiResponse<AsnRow>>('', data))
}

export async function arriveAsn(id: number): Promise<AsnRow> {
  return unwrap(await http.put<ApiResponse<AsnRow>>(`/${id}/arrive`))
}

export async function generateInbound(id: number): Promise<AsnRow> {
  return unwrap(await http.put<ApiResponse<AsnRow>>(`/${id}/generate-inbound`))
}

export async function receiveAsn(id: number, lines: Array<{ itemId: number; receivedQty: number; damageQty: number }>): Promise<AsnRow> {
  return unwrap(await http.put<ApiResponse<AsnRow>>(`/${id}/receive`, { lines }))
}

export async function getDiffs(params: { asnId?: number; status?: string }): Promise<{ rows: ReceivingDiff[]; total: number }> {
  return unwrap(await http.get<ApiResponse<{ rows: ReceivingDiff[]; total: number }>>('/diffs', { params }))
}

export async function confirmDiff(diffId: number, approved: boolean): Promise<ReceivingDiff> {
  return unwrap(await http.put<ApiResponse<ReceivingDiff>>(`/diffs/${diffId}/confirm`, { approved }))
}
