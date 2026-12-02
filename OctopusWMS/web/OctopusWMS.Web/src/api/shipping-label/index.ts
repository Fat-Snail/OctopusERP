import type { ApiResponse } from '../types'
import type { ShippingLabel } from './types'
import { createAuthedHttp } from '@/utils/http'

const http = createAuthedHttp('/api/shipping-labels')

function unwrap<T>(res: { data: ApiResponse<T> }): T {
  if (res.data.code !== 200) throw new Error(res.data.msg || '请求失败')
  return res.data.data
}

export async function getLabels(status?: string): Promise<{ rows: ShippingLabel[]; total: number }> {
  return unwrap(await http.get<ApiResponse<{ rows: ShippingLabel[]; total: number }>>('', { params: { status } }))
}

export async function createLabel(outboundId: number): Promise<ShippingLabel> {
  return unwrap(await http.post<ApiResponse<ShippingLabel>>(`/outbound/${outboundId}`))
}

export async function advanceTracking(labelId: number, status: string): Promise<ShippingLabel> {
  return unwrap(await http.put<ApiResponse<ShippingLabel>>(`/${labelId}/tracking`, { status }))
}
