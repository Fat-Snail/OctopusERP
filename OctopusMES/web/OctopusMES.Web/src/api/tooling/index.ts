import type { ApiResponse } from '../types'
import type { ToolingRow, ToolingInput } from './types'
import { createAuthedHttp } from '@/utils/http'

const http = createAuthedHttp('/api/tooling')

function unwrap<T>(res: { data: ApiResponse<T> }): T {
  if (res.data.code !== 200) throw new Error(res.data.msg || '请求失败')
  return res.data.data
}

export async function getToolingList(params?: {
  keyword?: string
  supplierId?: number
  status?: string
}): Promise<ToolingRow[]> {
  return unwrap(await http.get<ApiResponse<ToolingRow[]>>('', { params }))
}

export async function getToolingById(id: number): Promise<ToolingRow> {
  return unwrap(await http.get<ApiResponse<ToolingRow>>(`/${id}`))
}

export async function createTooling(input: ToolingInput): Promise<ToolingRow> {
  return unwrap(await http.post<ApiResponse<ToolingRow>>('', input))
}

export async function updateTooling(id: number, input: ToolingInput): Promise<ToolingRow> {
  return unwrap(await http.put<ApiResponse<ToolingRow>>(`/${id}`, input))
}
