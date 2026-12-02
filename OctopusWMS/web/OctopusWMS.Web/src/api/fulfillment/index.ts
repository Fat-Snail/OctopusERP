import type { ApiResponse } from '../types'
import type { FulfillmentRule, RouteRequest, RouteResult, FulfillmentAudit } from './types'
import { createAuthedHttp } from '@/utils/http'

const http = createAuthedHttp('/api/fulfillment')

function unwrap<T>(res: { data: ApiResponse<T> }): T {
  if (res.data.code !== 200) throw new Error(res.data.msg || '请求失败')
  return res.data.data
}

export async function getRules(): Promise<FulfillmentRule[]> {
  return unwrap(await http.get<ApiResponse<FulfillmentRule[]>>('/rules'))
}

export async function routeOrder(req: RouteRequest): Promise<RouteResult> {
  return unwrap(await http.post<ApiResponse<RouteResult>>('/route', req))
}

export async function getAudits(orderNo?: string): Promise<{ rows: FulfillmentAudit[]; total: number }> {
  return unwrap(await http.get<ApiResponse<{ rows: FulfillmentAudit[]; total: number }>>('/audits', { params: { orderNo } }))
}
