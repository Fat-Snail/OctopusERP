export type StocktakeStatus = 'pending' | 'in_progress' | 'completed' | 'applied' | 'cancelled'

export interface StocktakeItemRow {
  itemId: number
  inventoryId: number
  plmProductId: number
  productName: string
  systemQuantity: number
  actualQuantity: number | null
  difference: number | null
  /** 后端实体字段（列表/详情实际返回），保留旧字段兼容历史调用 */
  bookQty?: number
  actualQty?: number
  diffQty?: number
  spec?: string | null
  unit?: string | null
}

export interface StocktakeListRow {
  stocktakeId: number
  stocktakeCode: string
  warehouseId: number
  warehouseName: string
  stockType: string
  status: StocktakeStatus
  completedAt: string | null
  remark: string | null
  createdAt: string
  /** V2 P1：由 WMS 后端聚合 UMC 用户主数据，UMC 不可达时为 null */
  createdByName?: string | null
  createdByDept?: string | null
  createdByDisplay?: string | null
}

export interface StocktakeDetail extends StocktakeListRow {
  items: StocktakeItemRow[]
}

export interface SubmitStocktakeRequest {
  stocktakeId: number
  items: { itemId: number; actualQuantity: number }[]
}

export interface StocktakeQuery {
  warehouseId?: number
  status?: StocktakeStatus
  stockType?: string
  rules?: string
}
