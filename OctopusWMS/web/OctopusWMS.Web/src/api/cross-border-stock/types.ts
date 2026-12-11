export interface CrossBorderStockRow {
  countryCode: string
  warehouseId: number
  warehouseName: string
  warehouseType: string
  ownerId: number
  stockType: string
  availableQty: number
  lockedQty: number
  inTransitQty: number
  totalQty: number
}

export const STOCK_TYPE_LABEL: Record<string, string> = {
  duty_paid: '完税', bonded: '保税', inspect: '待检', defect: '不良', return: '退运', unknown: '待确认',
}

export const WAREHOUSE_TYPE_LABEL: Record<string, string> = {
  domestic: '国内仓', overseas: '海外仓', bonded: '保税仓', fba: 'FBA', '3pl': '三方仓',
}
