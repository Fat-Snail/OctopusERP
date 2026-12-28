export interface InventoryRow {
  inventoryId: number
  warehouseId: number
  warehouseName: string
  warehouseCode: string
  plmProductId: number
  productName: string
  sku: string | null
  stockType: string
  /** 阶段 3.2：质量/可用状态（后端统一口径，可能与 stockType 不同，如保税不良品） */
  stockStatus: string
  /** 阶段 3.2：海关监管状态 */
  customsStatus: string
  quantity: number
  reservedQuantity: number
  availableQuantity: number
  /** OMS 订单模拟锁库持有量（跨系统反查，点击可下钻订单/归属公司/销售） */
  orderLockQty: number
  unit: string | null
  safetyStock: number
  updatedAt: string
}

export interface InventorySummary {
  totalItems: number
  totalQuantity: number
  lowStockCount: number
}

export interface AdjustInventoryRequest {
  inventoryId: number
  delta: number
  reason: string
}

export interface InventoryQuery {
  warehouseId?: number
  keyword?: string
  stockType?: string
  stockStatus?: string
  customsStatus?: string
  rules?: string
  /** 仅支持 orderLockQty（锁库数量来自 OMS 跨系统反查，由后端按全量结果排序） */
  orderBy?: 'orderLockQty'
  orderDir?: 'asc' | 'desc'
}

/** 齐套检查：按成品 SKU + 数量折算物料毛需求，比对可用库存。 */
export interface KittingMaterialLine {
  materialCode: string
  materialName: string
  unit: string
  required: number
  available: number
  shortage: number
  satisfied: boolean
}
export interface KittingResult {
  skuCode: string
  quantity: number
  kittingRateRule: string
  totalLines: number
  satisfiedLines: number
  rate: number
  complete: boolean
  lines: KittingMaterialLine[]
  shortages: KittingMaterialLine[]
}

/** 阶段 3.2：双维度中文标签。取值域见后端 StockStatuses / CustomsStatuses。 */
export const STOCK_STATUS_LABEL: Record<string, string> = {
  available: '可用', inspect: '待检', defect: '不良', return: '退运', in_production: '在制',
}

export const CUSTOMS_STATUS_LABEL: Record<string, string> = {
  duty_paid: '完税', bonded: '保税', none: '无监管',
}
