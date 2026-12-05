import type { ApiResponse } from '../types'
import type { BillingRule, ChargeEvent, BillingBill } from './types'
import { createAuthedHttp } from '@/utils/http'

const http = createAuthedHttp('/api/billing')

function unwrap<T>(res: { data: ApiResponse<T> }): T {
  if (res.data.code !== 200) throw new Error(res.data.msg || '请求失败')
  return res.data.data
}

export async function getRules(): Promise<{ rows: BillingRule[]; total: number }> {
  return unwrap(await http.get<ApiResponse<{ rows: BillingRule[]; total: number }>>('/rules'))
}

export async function upsertRule(req: Partial<BillingRule>): Promise<BillingRule> {
  return unwrap(await http.post<ApiResponse<BillingRule>>('/rules', req))
}

export async function getChargeEvents(): Promise<{ rows: ChargeEvent[]; total: number }> {
  return unwrap(await http.get<ApiResponse<{ rows: ChargeEvent[]; total: number }>>('/charge-events'))
}

export async function calcStorage(from: string, to: string): Promise<ChargeEvent> {
  return unwrap(await http.post<ApiResponse<ChargeEvent>>('/calculate/storage', { from, to }))
}

export async function calcOutbound(id: number): Promise<ChargeEvent> {
  return unwrap(await http.post<ApiResponse<ChargeEvent>>(`/calculate/outbound/${id}`))
}

export async function getBills(): Promise<{ rows: BillingBill[]; total: number }> {
  return unwrap(await http.get<ApiResponse<{ rows: BillingBill[]; total: number }>>('/bills'))
}

export async function generateBill(billNo: string, from: string, to: string): Promise<BillingBill> {
  return unwrap(await http.post<ApiResponse<BillingBill>>('/bills', { billNo, from, to }))
}

export async function postBill(id: number, voucherNo: string): Promise<BillingBill> {
  return unwrap(await http.post<ApiResponse<BillingBill>>(`/bills/${id}/post`, { voucherNo }))
}
