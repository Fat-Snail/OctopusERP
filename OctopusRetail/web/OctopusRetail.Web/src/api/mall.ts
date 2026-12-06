import { api } from './http'

/** 商场商品（与后端 MallProductResponse 对齐）。 */
export interface MallProduct {
  id: number
  sourceType: 'self' | 'plm'
  name: string
  mainImage: string | null
  price: number
  status: 'draft' | 'listed' | 'offline'
  availableQty: number
  lockedQty: number
  plmSkuCode: string | null
}

export interface CreateSelfProductBody {
  name: string
  description?: string
  mainImage?: string
  price: number
  availableQty: number
}

export interface ListFromPlmBody {
  plmProductId: number
  plmSkuId: number
  name?: string
  price: number
  lockQty: number
}

/** 店主侧：商品列表 */
export const listProducts = () => api.get<MallProduct[]>('/mall/products')

/** 顾客侧：在售商品 */
export const listCatalog = () => api.get<MallProduct[]>('/mall/catalog')

export const getProduct = (id: number) => api.get<MallProduct>(`/mall/products/${id}`)

export const addSelfProduct = (body: CreateSelfProductBody) =>
  api.post<MallProduct>('/mall/products', body)

export const listFromPlm = (body: ListFromPlmBody) =>
  api.post<MallProduct>('/mall/products/from-plm', body)

export const updateProduct = (
  id: number,
  body: Partial<{ name: string; description: string; mainImage: string; price: number }>,
) => api.put<MallProduct>(`/mall/products/${id}`, body)

export const updateStock = (id: number, availableQty: number) =>
  api.put<MallProduct>(`/mall/products/${id}/stock`, { availableQty })

export const offlineProduct = (id: number) =>
  api.post<MallProduct>(`/mall/products/${id}/offline`)

// ── PLM 选品搜索 / 详情 ────────────────────────────────
export interface PlmProductSummary {
  productId: number
  productName: string
  mainImage?: string | null
  status: string
  statusLabel: string
  minPrice: number
  maxPrice: number
  skuCount: number
}

export interface PlmSelectionSku {
  skuId: number
  skuCode: string
  barcode?: string | null
  price: number
  costPrice?: number | null
  available: number
}

export interface PlmSelection {
  productId: number
  productName: string
  mainImage?: string | null
  skus: PlmSelectionSku[]
}

/** 搜索 PLM 商品（店主） */
export const searchPlm = (keyword: string, page = 1, size = 20) =>
  api.get<{ rows: PlmProductSummary[]; total: number }>('/mall/plm/products', { keyword, page, size })

/** 取 PLM 商品详情 + 各 SKU 的 WMS 可用量（店主） */
export const getPlmSelection = (plmProductId: number) =>
  api.get<PlmSelection>(`/mall/plm/products/${plmProductId}`)