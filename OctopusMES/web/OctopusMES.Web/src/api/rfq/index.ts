import type { ApiResponse } from '../types'
import type {
  RfqListRow,
  RfqDetailDto,
  RfqCreateInput,
  RfqUpdateInput,
  RfqSendInput,
  RfqQuoteInput,
  RfqCompareResult,
  RfqConvertResult,
} from './types'
import { createAuthedHttp } from '@/utils/http'

const http = createAuthedHttp('/api/rfq')

function unwrap<T>(res: { data: ApiResponse<T> }): T {
  if (res.data.code !== 200) throw new Error(res.data.msg || '请求失败')
  return res.data.data
}

export async function getRfqList(params?: { keyword?: string; status?: string }): Promise<RfqListRow[]> {
  return unwrap(await http.get<ApiResponse<RfqListRow[]>>('', { params }))
}

export async function getRfqDetail(id: number): Promise<RfqDetailDto> {
  return unwrap(await http.get<ApiResponse<RfqDetailDto>>(`/${id}`))
}

export async function createRfq(input: RfqCreateInput): Promise<RfqDetailDto> {
  return unwrap(await http.post<ApiResponse<RfqDetailDto>>('', input))
}

export async function updateRfq(id: number, input: RfqUpdateInput): Promise<RfqDetailDto> {
  return unwrap(await http.put<ApiResponse<RfqDetailDto>>(`/${id}`, input))
}

export async function sendRfq(id: number, input: RfqSendInput): Promise<RfqDetailDto> {
  return unwrap(await http.post<ApiResponse<RfqDetailDto>>(`/${id}/send`, input))
}

export async function submitRfqQuote(id: number, input: RfqQuoteInput): Promise<RfqDetailDto> {
  return unwrap(await http.post<ApiResponse<RfqDetailDto>>(`/${id}/quotes`, input))
}

export async function getRfqCompare(id: number): Promise<RfqCompareResult> {
  return unwrap(await http.get<ApiResponse<RfqCompareResult>>(`/${id}/compare`))
}

export async function awardRfq(id: number, quoteId: number): Promise<RfqDetailDto> {
  return unwrap(await http.post<ApiResponse<RfqDetailDto>>(`/${id}/award`, { quoteId }))
}

export async function convertRfqToPo(id: number): Promise<RfqConvertResult> {
  return unwrap(await http.post<ApiResponse<RfqConvertResult>>(`/${id}/convert-to-po`, {}))
}

export async function cancelRfq(id: number): Promise<RfqDetailDto> {
  return unwrap(await http.post<ApiResponse<RfqDetailDto>>(`/${id}/cancel`, {}))
}
