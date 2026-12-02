import type { ApiResponse } from '../types'
import type { CustomsProductRow, CustomsProductInput, CustomsValidation } from './types'
import { createAuthedHttp } from '@/utils/http'

const http = createAuthedHttp('/api/customs-products')

function unwrap<T>(res: { data: ApiResponse<T> }): T {
  if (res.data.code !== 200) throw new Error(res.data.msg || '请求失败')
  return res.data.data
}

export async function getCustomsProducts(keyword?: string): Promise<{ rows: CustomsProductRow[]; total: number }> {
  return unwrap(await http.get<ApiResponse<{ rows: CustomsProductRow[]; total: number }>>('', { params: { keyword } }))
}

export async function upsertCustomsProduct(data: CustomsProductInput): Promise<CustomsProductRow> {
  return unwrap(await http.put<ApiResponse<CustomsProductRow>>('', data))
}

export async function deleteCustomsProduct(id: number): Promise<void> {
  return unwrap(await http.delete<ApiResponse<void>>(`/${id}`))
}

export async function validateCustomsProducts(plmProductIds: number[]): Promise<CustomsValidation> {
  return unwrap(await http.post<ApiResponse<CustomsValidation>>('/validate', { plmProductIds }))
}
