import type { ApiResponse } from '../types'
import { createAuthedHttp } from '@/utils/http'

const http = createAuthedHttp('/api/inventory-share')

function unwrap<T>(res: { data: ApiResponse<T> }): T {
  if (res.data.code !== 200) throw new Error(res.data.msg || '请求失败')
  return res.data.data
}

export interface InventoryPushRow {
  plmProductId: number
  skuCode: string
  productName: string
  warehouseCode: string
  warehouseName: string
  countryCode: string
  stockType: string
  sellableQty: number
  inTransitQty: number
  lockedQty: number
}

export interface InventoryPushResult {
  status: string
  message: string
  pushed: number
  failed: number
  rows: InventoryPushRow[]
}

export async function preview(): Promise<{ rows: InventoryPushRow[]; total: number }> {
  return unwrap(await http.get<ApiResponse<{ rows: InventoryPushRow[]; total: number }>>('/preview'))
}

export async function push(): Promise<InventoryPushResult> {
  return unwrap(await http.post<ApiResponse<InventoryPushResult>>('/push'))
}
