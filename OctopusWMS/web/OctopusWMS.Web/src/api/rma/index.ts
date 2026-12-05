import type { ApiResponse } from '../types'
import { createAuthedHttp } from '@/utils/http'

const http = createAuthedHttp('/api/rma')

function unwrap<T>(res: { data: ApiResponse<T> }): T {
  if (res.data.code !== 200) throw new Error(res.data.msg || '请求失败')
  return res.data.data
}

export interface Rma {
  rmaId: number
  rmaNo: string
  afterSaleNo: string | null
  platformOrderNo: string | null
  originalOutboundCode: string | null
  warehouseId: number
  plmProductId: number | null
  productName: string
  skuCode: string | null
  quantity: number
  reason: string
  returnAddress: string | null
  returnCountryCode: string | null
  status: string
  appointmentAt: string | null
  carrier: string | null
  returnTrackingNo: string | null
  inboundCode: string | null
  createdAt: string
}

export async function getRmas(status?: string): Promise<{ rows: Rma[]; total: number }> {
  return unwrap(await http.get<ApiResponse<{ rows: Rma[]; total: number }>>('/', { params: status ? { status } : {} }))
}

export async function createRma(req: Partial<Rma>): Promise<Rma> {
  return unwrap(await http.post<ApiResponse<Rma>>('/', req))
}

export async function appoint(id: number, at: string, carrier: string, trackingNo: string): Promise<Rma> {
  return unwrap(await http.post<ApiResponse<Rma>>(`/${id}/appoint`, { at, carrier, trackingNo }))
}

export async function receive(id: number, receivedQty?: number): Promise<Rma> {
  return unwrap(await http.post<ApiResponse<Rma>>(`/${id}/receive`, { receivedQty }))
}
