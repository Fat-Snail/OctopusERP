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
  // FIX-08 逆向跨境退货
  returnMode: string
  taxHandling: string
  declaredValue: number | null
  currency: string | null
  hsCode: string | null
  customsRegime: string
  importCustomsDocId: number | null
  repairOutboundCode: string | null
}

/** FIX-08 四类退货方式 */
export const RETURN_MODE_LABEL: Record<string, string> = {
  local_return: '本地退货', refund_only: '仅退款', reexport: '退运出境', repair_return: '返修再入境',
}

/** FIX-08 税务处理口径 */
export const TAX_HANDLING_LABEL: Record<string, string> = {
  none: '不计退税', refund: '退税', exempt: '免税', domestic: '转内销',
}

/** FIX-08 需要退货进口报关的退货方式 */
export const IMPORT_DOC_MODES = ['reexport', 'repair_return']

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

/** FIX-08：生成退货进口报关单据（draft），仅 reexport / repair_return 适用 */
export async function generateImportDoc(id: number): Promise<Rma> {
  return unwrap(await http.post<ApiResponse<Rma>>(`/${id}/import-doc`, {}))
}
