import type { ApiResponse } from '../types'
import { createAuthedHttp } from '@/utils/plmHttp'

const http = createAuthedHttp('/api')

export interface WmsStockDetail {
  warehouseId: number
  warehouseName: string
  countryCode: string
  stockType: string
  sku: string
  quantity: number
  lockedQty: number
  availableQty: number
  inTransitQty: number
  safetyStock: number
  ageBucket: string
}

export async function getWmsStock(productId: number): Promise<WmsStockDetail[]> {
  const res = await http.get<ApiResponse<WmsStockDetail[]>>(`/product/${productId}/wms-stock`)
  if (res.data.code !== 200) throw new Error(res.data.msg || 'WMS 仓储加载失败')
  return res.data.data ?? []
}
