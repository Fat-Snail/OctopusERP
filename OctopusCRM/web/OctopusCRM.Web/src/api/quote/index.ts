import type { ApiResponse, PagedResult, PageQuery } from '../types'
import type {
  QuoteListRow, QuoteDetail, QuoteQuery, QuoteVersionRow, QuoteStatusLogRow,
  QuoteApprovalLogRow, QuotePrecheck, PriceQuoteResult, PriceList,
} from './types'
import { createAuthedHttp } from '@/utils/http'

const http = createAuthedHttp('/api/quote')
const pricingHttp = createAuthedHttp('/api/pricing')

function unwrap<T>(res: { data: ApiResponse<T> }): T {
  if (res.data.code !== 200) throw new Error(res.data.msg || '请求失败')
  return res.data.data
}

export async function getQuoteList(
  params: QuoteQuery & PageQuery
): Promise<PagedResult<QuoteListRow>> {
  return unwrap(await http.get<ApiResponse<PagedResult<QuoteListRow>>>('', { params }))
}

export async function getQuoteById(id: number): Promise<QuoteDetail> {
  return unwrap(await http.get<ApiResponse<QuoteDetail>>(`/${id}`))
}

export async function getQuoteVersions(id: number): Promise<QuoteVersionRow[]> {
  return unwrap(await http.get<ApiResponse<QuoteVersionRow[]>>(`/${id}/versions`))
}

export async function getQuoteStatusLog(id: number): Promise<QuoteStatusLogRow[]> {
  return unwrap(await http.get<ApiResponse<QuoteStatusLogRow[]>>(`/${id}/status-log`))
}

export async function getQuoteApprovalLog(id: number): Promise<QuoteApprovalLogRow[]> {
  return unwrap(await http.get<ApiResponse<QuoteApprovalLogRow[]>>(`/${id}/approval-log`))
}

export async function getQuotePrecheck(id: number): Promise<QuotePrecheck> {
  return unwrap(await http.get<ApiResponse<QuotePrecheck>>(`/${id}/precheck`))
}

export async function createQuote(data: {
  inquiryId: number
  customerId: number
  currency?: string
  validUntil?: string
  expectedDelivery?: string
  terms?: string
  remark?: string
  priceListId?: number
  fromInquiry?: boolean
}): Promise<QuoteDetail> {
  return unwrap(await http.post<ApiResponse<QuoteDetail>>('', data))
}

export async function updateQuote(id: number, data: Record<string, unknown>): Promise<void> {
  await unwrap(await http.put<ApiResponse<void>>(`/${id}`, data))
}

export async function deleteQuote(id: number): Promise<void> {
  await unwrap(await http.delete<ApiResponse<void>>(`/${id}`))
}

export async function addQuoteItem(id: number, data: {
  productName: string
  quantity: number
  unitPrice: number
  spec?: string
  unit?: string
  plmProductId?: number
  skuCode?: string
  remark?: string
}): Promise<{ item: unknown; possibleDuplicate: boolean; warning: string | null }> {
  return unwrap(await http.post<ApiResponse<{ item: unknown; possibleDuplicate: boolean; warning: string | null }>>(`/${id}/item`, data))
}

export async function addItemsFromQuote(id: number, sourceQuoteId: number): Promise<void> {
  await unwrap(await http.post<ApiResponse<void>>(`/${id}/items/from-quote`, { sourceQuoteId }))
}

export async function updateQuoteItem(itemId: number, data: Record<string, unknown>): Promise<void> {
  await unwrap(await http.put<ApiResponse<void>>(`/item/${itemId}`, data))
}

export async function deleteQuoteItem(itemId: number): Promise<void> {
  await unwrap(await http.delete<ApiResponse<void>>(`/item/${itemId}`))
}

export async function applyPrice(id: number, priceListId?: number): Promise<PriceQuoteResult> {
  return unwrap(await http.post<ApiResponse<PriceQuoteResult>>(`/${id}/price`, { priceListId }))
}

export async function activateQuote(id: number): Promise<{
  activated: boolean
  pendingApproval: boolean
  oaApprovalId: number
  approverRole: string | null
}> {
  return unwrap(await http.post<ApiResponse<{
    activated: boolean
    pendingApproval: boolean
    oaApprovalId: number
    approverRole: string | null
  }>>(`/${id}/activate`))
}

export async function reviseQuote(id: number): Promise<QuoteDetail> {
  return unwrap(await http.post<ApiResponse<QuoteDetail>>(`/${id}/revise`))
}

export async function closeQuote(id: number, reason: string): Promise<void> {
  await unwrap(await http.post<ApiResponse<void>>(`/${id}/close`, { reason }))
}

export async function submitQuote(id: number): Promise<{ oaApprovalId: number }> {
  return unwrap(await http.put<ApiResponse<{ oaApprovalId: number }>>(`/${id}/submit`))
}

export async function confirmQuote(id: number): Promise<void> {
  await unwrap(await http.put<ApiResponse<void>>(`/${id}/confirm`))
}

export async function getPriceLists(): Promise<PriceList[]> {
  return unwrap(await pricingHttp.get<ApiResponse<PriceList[]>>('/price-lists'))
}

export async function getDiscountPolicies(): Promise<unknown[]> {
  return unwrap(await pricingHttp.get<ApiResponse<unknown[]>>('/discount-policies'))
}

export async function getApprovalRules(): Promise<unknown[]> {
  return unwrap(await pricingHttp.get<ApiResponse<unknown[]>>('/approval-rules'))
}
