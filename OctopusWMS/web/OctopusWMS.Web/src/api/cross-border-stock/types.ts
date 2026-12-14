export interface CrossBorderStockRow {
  countryCode: string
  warehouseId: number
  warehouseName: string
  warehouseType: string
  ownerId: number
  stockType: string
  /** 阶段 3.2：质量/可用状态 */
  stockStatus: string
  /** 阶段 3.2：海关监管状态 */
  customsStatus: string
  availableQty: number
  lockedQty: number
  inTransitQty: number
  totalQty: number
}

export const STOCK_TYPE_LABEL: Record<string, string> = {
  duty_paid: '完税', bonded: '保税', inspect: '待检', defect: '不良', return: '退运', unknown: '待确认',
}

/** 阶段 3.2：双维度中文标签（与库存台账口径一致）。 */
export const STOCK_STATUS_LABEL: Record<string, string> = {
  available: '可用', inspect: '待检', defect: '不良', return: '退运', in_production: '在制',
}

export const CUSTOMS_STATUS_LABEL: Record<string, string> = {
  duty_paid: '完税', bonded: '保税', none: '无监管',
}

export const WAREHOUSE_TYPE_LABEL: Record<string, string> = {
  domestic: '国内仓', overseas: '海外仓', bonded: '保税仓', fba: 'FBA', '3pl': '三方仓',
}
