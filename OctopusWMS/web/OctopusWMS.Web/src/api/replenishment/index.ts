import type { ApiResponse } from '../types'
import { createAuthedHttp } from '@/utils/http'

const http = createAuthedHttp('/api/replenishment')

function unwrap<T>(res: { data: ApiResponse<T> }): T {
  if (res.data.code !== 200) throw new Error(res.data.msg || '请求失败')
  return res.data.data
}

export interface ReplenishmentSuggestion {
  suggestionId: number
  suggestionNo: string
  plmProductId: number | null
  sku: string
  productName: string
  sourceWarehouseId: number
  targetWarehouseId: number
  avgDailySales: number
  leadTimeDays: number
  safetyStock: number
  availableQty: number
  inTransitQty: number
  suggestedQty: number
  status: string
  transferId: number | null
  generatedAt: string
}

export async function getSuggestions(status?: string): Promise<{ rows: ReplenishmentSuggestion[]; total: number }> {
  return unwrap(await http.get<ApiResponse<{ rows: ReplenishmentSuggestion[]; total: number }>>('/suggestions', { params: status ? { status } : {} }))
}

export async function generate(leadTimeDays: number): Promise<{ generated: number; rows: ReplenishmentSuggestion[] }> {
  return unwrap(await http.post<ApiResponse<{ generated: number; rows: ReplenishmentSuggestion[] }>>('/generate', { leadTimeDays }))
}

export async function toTransfer(id: number): Promise<ReplenishmentSuggestion> {
  return unwrap(await http.post<ApiResponse<ReplenishmentSuggestion>>(`/suggestions/${id}/to-transfer`))
}

export async function ignoreSuggestion(id: number): Promise<unknown> {
  return unwrap(await http.post<ApiResponse<unknown>>(`/suggestions/${id}/ignore`))
}
