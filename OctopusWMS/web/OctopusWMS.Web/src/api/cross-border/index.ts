import type { ApiResponse } from '../types'
import { createAuthedHttp } from '@/utils/http'
import type {
  TrackingAlert, ExchangeRate, CurrencyAmount, PackingList, BillOfLading,
  SerialNumber, LabelingOrder, CustomsDocument, TaxRate, ComplianceRule,
  CustomsClearance, ClearanceException,
} from './types'

function wrap(base: string) {
  const http = createAuthedHttp(base)
  function unwrap<T>(res: { data: ApiResponse<T> }): T {
    if (res.data.code !== 200) throw new Error(res.data.msg || '请求失败')
    return res.data.data
  }
  // 列表端点统一返回 { rows, total }；页面只需要行数组，解包集中在这一层，
  // 避免把响应对象直接喂给 v-for 导致「有种子数据但页面恒为空」。
  function unwrapRows<T>(res: { data: ApiResponse<{ rows: T[]; total: number }> }): T[] {
    return unwrap(res).rows
  }
  return { http, unwrap, unwrapRows }
}

const tracking = wrap('/api/tracking')
const currency = wrap('/api/currency')
const packing = wrap('/api/packing')
const serials = wrap('/api/serials')
const customsDoc = wrap('/api/customs-documents')
const tax = wrap('/api/tax')
const compliance = wrap('/api/compliance')
const clearance = wrap('/api/customs-clearance')

export async function getTrackingAlerts(status?: string): Promise<TrackingAlert[]> {
  return tracking.unwrap(await tracking.http.get<ApiResponse<TrackingAlert[]>>('/alerts', { params: { status } }))
}
export async function closeTrackingAlert(id: number, note?: string): Promise<TrackingAlert> {
  return tracking.unwrap(await tracking.http.put<ApiResponse<TrackingAlert>>(`/alerts/${id}/close`, { note: note || null }))
}

export async function getExchangeRates(): Promise<ExchangeRate[]> {
  return currency.unwrap(await currency.http.get<ApiResponse<ExchangeRate[]>>('/rates'))
}
export async function upsertExchangeRate(req: { currencyCode: string; rate: number; rateDate: string; source?: string }): Promise<ExchangeRate> {
  return currency.unwrap(await currency.http.post<ApiResponse<ExchangeRate>>('/rates', req))
}
export async function getCurrencyAmounts(refType?: string, refNo?: string): Promise<CurrencyAmount[]> {
  return currency.unwrap(await currency.http.get<ApiResponse<CurrencyAmount[]>>('/amounts', { params: { refType, refNo } }))
}
export async function postCurrencyAmount(id: number, voucherNo: string): Promise<CurrencyAmount> {
  return currency.unwrap(await currency.http.put<ApiResponse<CurrencyAmount>>(`/amounts/${id}/post`, { voucherNo }))
}

export async function getPackingLists(): Promise<PackingList[]> {
  return packing.unwrapRows(await packing.http.get<ApiResponse<{ rows: PackingList[]; total: number }>>('/lists'))
}
export async function getBillsOfLading(): Promise<BillOfLading[]> {
  return packing.unwrapRows(await packing.http.get<ApiResponse<{ rows: BillOfLading[]; total: number }>>('/bills'))
}

export async function getSerials(productCode?: string, status?: string): Promise<SerialNumber[]> {
  return serials.unwrapRows(await serials.http.get<ApiResponse<{ rows: SerialNumber[]; total: number }>>('', { params: { productCode, status } }))
}
export async function getLabelingOrders(): Promise<LabelingOrder[]> {
  return serials.unwrapRows(await serials.http.get<ApiResponse<{ rows: LabelingOrder[]; total: number }>>('/orders'))
}
export async function executeLabelingOrder(id: number): Promise<unknown> {
  return serials.unwrap(await serials.http.post<ApiResponse<unknown>>(`/orders/${id}/execute`))
}

export async function getCustomsDocuments(docType?: string, status?: string): Promise<CustomsDocument[]> {
  return customsDoc.unwrapRows(await customsDoc.http.get<ApiResponse<{ rows: CustomsDocument[]; total: number }>>('', { params: { docType, status } }))
}
export async function archiveCustomsDocument(id: number): Promise<CustomsDocument> {
  return customsDoc.unwrap(await customsDoc.http.post<ApiResponse<CustomsDocument>>(`/${id}/archive`))
}

export async function getTaxRates(): Promise<TaxRate[]> {
  return tax.unwrap(await tax.http.get<ApiResponse<TaxRate[]>>('/rates'))
}
export async function upsertTaxRate(req: Partial<TaxRate>): Promise<TaxRate> {
  return tax.unwrap(await tax.http.post<ApiResponse<TaxRate>>('/rates', req))
}

export async function getComplianceRules(): Promise<ComplianceRule[]> {
  return compliance.unwrap(await compliance.http.get<ApiResponse<ComplianceRule[]>>('/rules'))
}
export async function upsertComplianceRule(req: Partial<ComplianceRule>): Promise<ComplianceRule> {
  return compliance.unwrap(await compliance.http.post<ApiResponse<ComplianceRule>>('/rules', req))
}
export async function validateCompliance(plmProductId: number, destinationCountry?: string): Promise<{ allowed: boolean; violations: { code: string; message: string; severity: string }[] }> {
  return compliance.unwrap(await compliance.http.post<ApiResponse<{ allowed: boolean; violations: { code: string; message: string; severity: string }[] }>>('/validate', { plmProductId, destinationCountry }))
}

export async function getCustomsClearances(status?: string): Promise<CustomsClearance[]> {
  return clearance.unwrap(await clearance.http.get<ApiResponse<CustomsClearance[]>>('/', { params: { status } }))
}
export async function transitionClearance(id: number, status: string, note?: string): Promise<CustomsClearance> {
  return clearance.unwrap(await clearance.http.put<ApiResponse<CustomsClearance>>(`/${id}/status`, { status, note: note || null, handler: null }))
}
export async function getClearanceExceptions(status?: string): Promise<ClearanceException[]> {
  return clearance.unwrap(await clearance.http.get<ApiResponse<ClearanceException[]>>('/exceptions', { params: { status } }))
}
export async function resolveClearanceException(id: number, handler: string, resolution: string): Promise<ClearanceException> {
  return clearance.unwrap(await clearance.http.put<ApiResponse<ClearanceException>>(`/exceptions/${id}/resolve`, { handler, resolution }))
}
