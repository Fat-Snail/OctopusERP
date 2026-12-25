// ── Request types ──

export interface CreateSkuRequest {
  skuCode: string
  barcode?: string
  saleAttributes?: Record<string, string>
  price: number
  costPrice?: number
  stock: number
}

export interface CreateProductRequest {
  categoryId: number
  productName: string
  description?: string
  mainImage?: string
  attributes?: Record<string, string>
  skus?: CreateSkuRequest[]
  images?: string[]
  vectorizeAfterSave?: boolean
}

export interface UpdateProductRequest {
  categoryId: number
  productName: string
  description?: string
  mainImage?: string
  attributes?: Record<string, string>
  skus?: CreateSkuRequest[]
  images?: string[]
  vectorizeAfterSave?: boolean
}

export interface ReviewActionRequest {
  comment?: string
}

// ── Response types ──

export interface SkuResponse {
  skuId: number
  skuCode: string
  barcode: string | null
  saleAttributes: Record<string, string>
  price: number
  costPrice: number | null
  stock: number
  status: number
}

export interface ProductModelVersionInfo {
  modelVersionId: number
  versionNo: string
  status: string
  createdByName: string | null
  publishedByName: string | null
  publishedAt: string | null
  effectiveFrom: string
  changeSummary: string | null
}

export interface ProductResponse {
  productId: number
  categoryId: number
  categoryName: string
  productName: string
  itemType: string
  description: string | null
  mainImage: string | null
  images: string[]
  attributes: Record<string, string>
  status: string
  statusLabel: string
  createdBy: number
  createdByName: string
  createdAt: string
  updatedAt: string
  skus: SkuResponse[]
  reviews: ReviewHistoryItem[]
  modelVersionInfo: ProductModelVersionInfo | null
}

export interface ProductListRow {
  productId: number
  categoryId: number
  categoryName: string
  productName: string
  mainImage: string | null
  itemType: string
  status: string
  statusLabel: string
  statusInt: number
  minPrice: number
  maxPrice: number
  totalStock: number
  skuCount: number
  createdByName: string
  sourceChannel: string | null
  createdAt: string
  updatedAt: string
  crossStockTotal?: number | null
  crossStockAvailable?: number | null
}

export interface ProductListQuery {
  page?: number
  size?: number
  keyword?: string
  categoryId?: number
  status?: string
  itemType?: string
  minPrice?: number
  maxPrice?: number
  createdFrom?: string
  createdTo?: string
  withStock?: boolean
  withSales?: boolean
  rules?: string
}

export interface ProductListResult {
  rows: ProductListRow[]
  total: number
}

export interface ReviewHistoryItem {
  reviewId: number
  action: string
  actionLabel: string
  reviewerId: number
  reviewerName: string
  comment: string | null
  createdAt: string
}

export interface ProductStatsResponse {
  total: number
  draft: number
  pendingReview: number
  approved: number
  rejected: number
  active: number
  discontinued: number
}

export interface ImageSearchItem {
  score: number
  imageDescription: string
  product: ProductListRow
}

export interface ImageSearchResult {
  queryDescription: string
  items: ImageSearchItem[]
}

// ── 1688 批量导入 ──

export interface Import1688ItemResult {
  sourceId: number
  subject: string
  status: 'imported' | 'skipped' | 'failed'
  productId: number | null
  error: string | null
}

export interface Import1688Result {
  total: number
  imported: number
  skipped: number
  failed: number
  items: Import1688ItemResult[]
}
