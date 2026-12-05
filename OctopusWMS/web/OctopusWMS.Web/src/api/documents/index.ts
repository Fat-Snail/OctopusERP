import type { ApiResponse } from '../types'
import type { WmsDocument } from './types'
import { createAuthedHttp } from '@/utils/http'

const http = createAuthedHttp('/api/documents')

function unwrap<T>(res: { data: ApiResponse<T> }): T {
  if (res.data.code !== 200) throw new Error(res.data.msg || '请求失败')
  return res.data.data
}

export async function searchDocuments(params: {
  docType?: string; refNo?: string; keyword?: string; ownerId?: number
}): Promise<{ rows: WmsDocument[]; total: number }> {
  return unwrap(await http.get<ApiResponse<{ rows: WmsDocument[]; total: number }>>('/', { params }))
}

export async function archiveCustomsDoc(docId: number): Promise<WmsDocument> {
  return unwrap(await http.post<ApiResponse<WmsDocument>>(`/archive/customs-doc/${docId}`))
}

export async function archiveLabel(labelId: number): Promise<WmsDocument> {
  return unwrap(await http.post<ApiResponse<WmsDocument>>(`/archive/label/${labelId}`))
}

export async function archiveBill(billId: number): Promise<WmsDocument> {
  return unwrap(await http.post<ApiResponse<WmsDocument>>(`/archive/bill/${billId}`))
}

export async function downloadDocument(id: number): Promise<WmsDocument> {
  return unwrap(await http.get<ApiResponse<WmsDocument>>(`/${id}/download`))
}
