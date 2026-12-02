import type { ApiResponse } from '../types'
import type { SkuMappingRow, SkuMappingInput, SkuExpandLine, SkuExpandResult } from './types'
import { createAuthedHttp } from '@/utils/http'

const http = createAuthedHttp('/api/sku-mappings')

function unwrap<T>(res: { data: ApiResponse<T> }): T {
  if (res.data.code !== 200) throw new Error(res.data.msg || '请求失败')
  return res.data.data
}

export async function getSkuMappings(params: { platform?: string; keyword?: string }): Promise<{ rows: SkuMappingRow[]; total: number }> {
  return unwrap(await http.get<ApiResponse<{ rows: SkuMappingRow[]; total: number }>>('', { params }))
}

export async function resolveSku(platform: string, platformSku: string, shopId?: string): Promise<SkuMappingRow> {
  return unwrap(await http.get<ApiResponse<SkuMappingRow>>('/resolve', { params: { platform, platformSku, shopId } }))
}

export async function expandSkuLines(platform: string, lines: SkuExpandLine[]): Promise<SkuExpandResult> {
  return unwrap(await http.post<ApiResponse<SkuExpandResult>>('/expand', { platform, lines }))
}

export async function upsertSkuMapping(data: SkuMappingInput): Promise<SkuMappingRow> {
  return unwrap(await http.put<ApiResponse<SkuMappingRow>>('', data))
}

export async function deleteSkuMapping(id: number): Promise<void> {
  return unwrap(await http.delete<ApiResponse<void>>(`/${id}`))
}
