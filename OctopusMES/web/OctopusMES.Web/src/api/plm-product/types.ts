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
