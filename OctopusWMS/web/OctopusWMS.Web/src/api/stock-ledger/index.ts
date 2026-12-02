import type { ApiResponse } from '../types'
import type { LedgerRow } from './types'
import { createAuthedHttp } from '@/utils/http'

const http = createAuthedHttp('/api/stock-ledger')

function unwrap<T>(res: { data: ApiResponse<T> }): T {
  if (res.data.code !== 200) throw new Error(res.data.msg || '请求失败')
  return res.data.data
}

export async function getStockLedger(params: {
  warehouseId?: number; stockType?: string; plmProductId?: number; refNo?: string; take?: number
}): Promise<{ rows: LedgerRow[]; total: number }> {
  return unwrap(await http.get<ApiResponse<{ rows: LedgerRow[]; total: number }>>('', { params }))
}

export async function getStockTypes(): Promise<string[]> {
  return unwrap(await http.get<ApiResponse<string[]>>('/types'))
}
