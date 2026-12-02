export interface SkuMappingRow {
  mappingId: number
  platform: string
  shopId: string
  platformSku: string
  msku: string | null
  fnsku: string | null
  asin: string | null
  sku: string
  barcodeType: string
  barcode: string | null
  bundleQty: number
  updatedAt: string
}

export type SkuMappingInput = Omit<SkuMappingRow, 'mappingId' | 'updatedAt'>

export interface SkuExpandLine {
  platformSku: string
  quantity: number
  shopId?: string | null
}

export interface SkuExpandResult {
  lines: Array<{ platformSku: string; sku: string; quantity: number; bundleQty: number }>
  unresolved: string[]
}
