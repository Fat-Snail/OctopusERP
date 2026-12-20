import type { ApiResponse } from '../types'
import { createAuthedHttp } from '@/utils/http'

const http = createAuthedHttp('/api/mrp')

function unwrap<T>(res: { data: ApiResponse<T> }): T {
  if (res.data.code !== 200) throw new Error(res.data.msg || '请求失败')
  return res.data.data
}

export interface MrpRunSummary {
  runId: number
  runCode: string
  asOfUtc: string
  status: string
  demandLineCount: number
  suggestionCount: number
  warningsJson: string
  createdBy: number
  createdAt: string
}

export interface MrpSuggestion {
  type: 'make' | 'buy' | string
  itemCode: string
  itemName: string
  unit?: string | null
  demandQty: number
  onHandQty: number
  openSupplyQty: number
  netQty: number
  dueDate?: string | null
  reason: string
}

export interface MrpRunResult {
  runId: number
  runCode: string
  asOfUtc: string
  status: string
  demandLineCount: number
  suggestions: MrpSuggestion[]
  warnings: string[]
}

export interface MrpReleaseResult {
  releaseId: number
  runId: number
  releaseCode: string
  releasedAt: string
  productionOrderIds: number[]
  purchaseRequisitionId?: number | null
  purchaseRequisitionItemCount: number
}

export interface AtpQueryResult {
  productCode: string
  productName: string
  requestedQty: number
  requiredDate: string
  onHandQty: number
  firmDemandQty: number
  openSupplyByDate: number
  availableNow: number
  projectedByDate: number
  canPromiseNow: boolean
  canPromiseByDate: boolean
  shortfallByDate: number
}

export async function getMrpRuns(): Promise<MrpRunSummary[]> {
  return unwrap(await http.get<ApiResponse<MrpRunSummary[]>>('/runs'))
}

export async function runMrp(): Promise<MrpRunResult> {
  return unwrap(await http.post<ApiResponse<MrpRunResult>>('/runs', {}))
}

export async function getMrpRun(id: number): Promise<MrpRunResult> {
  return unwrap(await http.get<ApiResponse<MrpRunResult>>(`/runs/${id}`))
}

export async function releaseMrp(id: number): Promise<MrpReleaseResult> {
  return unwrap(await http.post<ApiResponse<MrpReleaseResult>>(`/runs/${id}/release`, {}))
}

export async function getMrpRelease(id: number): Promise<MrpReleaseResult | null> {
  try {
    return unwrap(await http.get<ApiResponse<MrpReleaseResult>>(`/runs/${id}/release`))
  } catch {
    return null
  }
}

export async function queryAtp(skuCode: string, quantity: number, requiredDate?: string): Promise<AtpQueryResult> {
  return unwrap(await http.get<ApiResponse<AtpQueryResult>>('/atp', {
    params: { skuCode, quantity, requiredDate: requiredDate || undefined },
  }))
}
