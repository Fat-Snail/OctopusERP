export interface LedgerRow {
  ledgerId: number
  warehouseId: number
  inventoryId: number
  plmProductId: number | null
  productName: string
  stockType: string
  /** 阶段 3.2：质量/可用状态（台账按 StockType+监管方式派生） */
  stockStatus: string
  /** 阶段 3.2：海关监管状态 */
  customsStatus: string
  customsRegime: string
  changeType: string
  quantity: number
  balanceAfter: number
  refType: string
  refNo: string
  operatorId: number | null
  remark: string | null
  createdAt: string
}

export const STOCK_TYPE_LABEL: Record<string, string> = {
  duty_paid: '完税', bonded: '保税', inspect: '待检', defect: '不良', return: '退运', unknown: '待确认',
}

/** 阶段 3.2：双维度中文标签。 */
export const STOCK_STATUS_LABEL: Record<string, string> = {
  available: '可用', inspect: '待检', defect: '不良', return: '退运', in_production: '在制',
}

export const CUSTOMS_STATUS_LABEL: Record<string, string> = {
  duty_paid: '完税', bonded: '保税', none: '无监管',
}

export const CHANGE_TYPE_LABEL: Record<string, string> = {
  in: '入库', out: '出库', transfer: '调拨', writeoff: '核销',
}
