import type { ApiResponse, PagedResult, PageQuery } from '../types'
import type { InventoryRow, InventorySummary, AdjustInventoryRequest, InventoryQuery, KittingResult } from './types'
import { createAuthedHttp } from '@/utils/http'

const http = createAuthedHttp('/api/inventory')
const kittingHttp = createAuthedHttp('/api/kitting')

function unwrap<T>(res: { data: ApiResponse<T> }): T {
  if (res.data.code !== 200) throw new Error(res.data.msg || '请求失败')
  return res.data.data
}

export async function getInventoryList(params: InventoryQuery & PageQuery): Promise<PagedResult<InventoryRow>> {
  return unwrap(await http.get<ApiResponse<PagedResult<InventoryRow>>>('', { params }))
}

export async function getInventorySummary(): Promise<InventorySummary> {
  return unwrap(await http.get<ApiResponse<InventorySummary>>('/summary'))
}

export async function getLowStock(): Promise<InventoryRow[]> {
  return unwrap(await http.get<ApiResponse<InventoryRow[]>>('/low-stock'))
}

export async function adjustInventory(data: AdjustInventoryRequest): Promise<void> {
  const { inventoryId, ...body } = data
  return unwrap(await http.put<ApiResponse<void>>(`/${inventoryId}/adjust`, body))
}

/** 齐套检查：成品 SKU × 数量 → 齐套率 + 物料需求/可用/缺口。 */
export async function checkKitting(skuCode: string, quantity: number): Promise<KittingResult> {
  return unwrap(await kittingHttp.get<ApiResponse<KittingResult>>('/check', { params: { skuCode, quantity } }))
}
