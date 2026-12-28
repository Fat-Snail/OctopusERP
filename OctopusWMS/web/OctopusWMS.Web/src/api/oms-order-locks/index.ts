import type { ApiResponse } from '../types'
import { createAuthedHttp } from '@/utils/http'

const http = createAuthedHttp('/api/oms-order-locks')

export interface OmsOrderLockRow {
  lockId: number
  orderId: number
  orderNo: string
  customerName: string
  shopName: string
  channelSkuCode: string
  warehouseCode: string
  quantity: number
  lockedAt: string
  expiresAt: string | null
  orderStatus: string
  salesName: string
  ownerCompany: string
  ownerDept: string
  groupNo: string | null
}

export interface OmsOrderLockDetail {
  sku: string
  warehouseCode: string
  totalQuantity: number
  rows: OmsOrderLockRow[]
}

export async function getOmsOrderLockDetail(sku: string, warehouseCode: string): Promise<OmsOrderLockDetail | null> {
  try {
    const res = await http.get<ApiResponse<OmsOrderLockDetail | null>>('/detail', {
      params: { sku, warehouseCode },
    })
    if (res.data.code !== 200) throw new Error(res.data.msg || '请求失败')
    return res.data.data
  } catch (e: unknown) {
    const err = e as { message?: string; config?: { url?: string; baseURL?: string }; response?: { status?: number } }
    const url = `${err.config?.baseURL ?? ''}${err.config?.url ?? ''}`
    if (err.response?.status === 404) {
      throw new Error(`锁库明细接口 404（${url}），请硬刷新页面后重试`)
    }
    throw new Error(err.message || `锁库明细请求失败（${url}）`)
  }
}
