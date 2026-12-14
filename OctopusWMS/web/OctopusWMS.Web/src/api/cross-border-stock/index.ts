import type { ApiResponse } from '../types'
import type { CrossBorderStockRow } from './types'
import { createAuthedHttp } from '@/utils/http'

const http = createAuthedHttp('/api/inventory')

function unwrap<T>(res: { data: ApiResponse<T> }): T {
  if (res.data.code !== 200) throw new Error(res.data.msg || '请求失败')
  return res.data.data
}

export async function getCrossBorderStock(params: {
  countryCode?: string; warehouseType?: string; stockType?: string
  stockStatus?: string; customsStatus?: string; keyword?: string
}): Promise<{ rows: CrossBorderStockRow[]; total: number }> {
  return unwrap(await http.get<ApiResponse<{ rows: CrossBorderStockRow[]; total: number }>>('/cross-border-view', { params }))
}
