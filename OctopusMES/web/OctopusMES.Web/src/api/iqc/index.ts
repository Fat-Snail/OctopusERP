import type { ApiResponse } from '../types'
import type { IqcRow, IqcInput } from './types'
import { createAuthedHttp } from '@/utils/http'

const http = createAuthedHttp('/api/iqc')

function unwrap<T>(res: { data: ApiResponse<T> }): T {
  if (res.data.code !== 200) throw new Error(res.data.msg || '请求失败')
  return res.data.data
}

export async function getIqcList(params?: {
  supplierId?: number
  purchaseId?: number
  disposition?: string
  keyword?: string
}): Promise<IqcRow[]> {
  return unwrap(await http.get<ApiResponse<IqcRow[]>>('', { params }))
}

export async function getIqcExceptions(): Promise<IqcRow[]> {
  return unwrap(await http.get<ApiResponse<IqcRow[]>>('/exceptions'))
}

export async function createIqc(input: IqcInput): Promise<IqcRow> {
  return unwrap(await http.post<ApiResponse<IqcRow>>('', input))
}

export async function updateIqc(id: number, input: IqcInput): Promise<IqcRow> {
  return unwrap(await http.put<ApiResponse<IqcRow>>(`/${id}`, input))
}
