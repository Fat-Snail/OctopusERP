export interface LedgerRow {
  ledgerId: number
  warehouseId: number
  inventoryId: number
  plmProductId: number | null
  productName: string
  stockType: string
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

export const CHANGE_TYPE_LABEL: Record<string, string> = {
  in: '入库', out: '出库', transfer: '调拨', writeoff: '核销',
}
