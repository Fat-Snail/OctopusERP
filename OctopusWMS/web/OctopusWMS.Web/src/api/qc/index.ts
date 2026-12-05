import type { ApiResponse } from '../types'
import { createAuthedHttp } from '@/utils/http'

const http = createAuthedHttp('/api/qc-orders')

function unwrap<T>(res: { data: ApiResponse<T> }): T {
  if (res.data.code !== 200) throw new Error(res.data.msg || '请求失败')
  return res.data.data
}

export interface QcOrder {
  qcOrderId: number
  qcNo: string
  rmaNo: string | null
  warehouseId: number
  productName: string
  productCode: string | null
  quantity: number
  grade: string | null
  status: string
  inspector: string | null
  createdAt: string
}

export const GRADE_LABEL: Record<string, string> = {
  resalable: '可再售', relabel: '换标', repair: '维修', scrap: '报废',
}

export async function getQcOrders(status?: string): Promise<{ rows: QcOrder[]; total: number }> {
  return unwrap(await http.get<ApiResponse<{ rows: QcOrder[]; total: number }>>('/', { params: status ? { status } : {} }))
}

export async function gradeOrder(id: number, grade: string, note?: string): Promise<QcOrder> {
  return unwrap(await http.put<ApiResponse<QcOrder>>(`/${id}/grade`, { grade, note }))
}

export async function relistOrder(id: number): Promise<QcOrder> {
  return unwrap(await http.put<ApiResponse<QcOrder>>(`/${id}/relist`))
}
