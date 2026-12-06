import type { ApiResponse } from './types'
import { createAuthedHttp } from '@/utils/http'

const http = createAuthedHttp('/api/plm/products')

function unwrap<T>(res: { data: ApiResponse<T> }): T {
  if (res.data.code !== 200) throw new Error(res.data.msg || '请求失败')
  return res.data.data
}

export interface PlmSkuSnapshot {
  skuId: number
  skuCode: string
  barcode: string | null
  price: number
  costPrice: number | null
  stock: number
  status: number
  saleAttributes: Record<string, string>
}

export interface PlmProductSnapshot {
  productId: number
  productName: string
  categoryName: string
  mainImage: string | null
  description: string | null
  attributes: Record<string, string>
  status: string
  styleCode: string | null
  seasonCode: string | null
  series: string | null
  sourceChannel: string | null
  skus: PlmSkuSnapshot[]
  plmUrl: string
}

export async function getPlmProduct(id: number): Promise<PlmProductSnapshot | null> {
  return unwrap(await http.get<ApiResponse<PlmProductSnapshot | null>>(`/${id}`))
}

export async function getPlmProducts(ids: number[]): Promise<PlmProductSnapshot[]> {
  if (ids.length === 0) return []
  return unwrap(await http.post<ApiResponse<PlmProductSnapshot[]>>('/batch', { productIds: ids }))
}
