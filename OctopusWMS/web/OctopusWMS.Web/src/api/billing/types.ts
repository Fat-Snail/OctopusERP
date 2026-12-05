export interface BillingRule {
  ruleId: number
  ruleName: string
  feeType: string
  chargeBasis: string
  unitPrice: number
  currencyCode: string
  minQty: number
  ownerId: number | null
  isActive: boolean
}

export interface ChargeEvent {
  eventId: number
  feeType: string
  refType: string
  refNo: string
  ownerId: number | null
  qty: number
  unit: string
  amount: number
  currencyCode: string
  occurredAt: string
  billedBillId: number | null
}

export interface BillingBillItem {
  itemId: number
  billId: number
  feeType: string
  refNo: string
  qty: number
  unit: string
  unitPrice: number
  originalAmount: number
  baseAmount: number
  rate: number
}

export interface BillingBill {
  billId: number
  billNo: string
  ownerId: number | null
  currencyCode: string
  periodFrom: string
  periodTo: string
  totalOriginalAmount: number
  totalBaseAmount: number
  status: string
  finVoucherNo: string | null
  items: BillingBillItem[]
}

export const FEE_TYPE_LABEL: Record<string, string> = {
  storage: '仓租',
  inbound: '入库操作费',
  outbound: '出库操作费',
  labeling: '贴标费',
  first_mile: '头程运费',
  duty: '关税代垫',
  last_mile: '尾程运费',
}
