/** 跨境扩展栏目共享类型：轨迹告警 / 汇率 / 装箱 / 序列号 / 报关 / 税费 / 合规 / 清关 */

export interface TrackingAlert {
  alertId: number
  labelId: number
  trackingNo: string
  alertType: string
  severity: string
  message: string
  status: string
  closedAt?: string | null
  closeNote?: string | null
  createdAt: string
}

export interface ExchangeRate {
  rateId: number
  baseCurrency: string
  currencyCode: string
  rateDate: string
  rate: number
  source?: string | null
  createdAt: string
  updatedAt: string
}

export interface CurrencyAmount {
  amountId: number
  refType: string
  refNo: string
  currencyCode: string
  originalAmount: number
  baseCurrency: string
  baseAmount: number
  rate: number
  rateDate: string
  status: string
  finVoucherNo?: string | null
  createdAt: string
}

export interface PackingItem {
  itemId: number
  packingListId: number
  boxNo: string
  plmProductId: number
  productName: string
  productCode: string
  quantity: number
  receivedQty: number
  grossWeight: number
  netWeight: number
}

export interface PackingList {
  packingListId: number
  packingListNo: string
  headwayShipmentId?: number | null
  warehouseId: number
  containerNo?: string | null
  packageCount: number
  grossWeight: number
  volume: number
  remark?: string | null
  createdAt: string
  items: PackingItem[]
}

export interface BillOfLading {
  billId: number
  blNo: string
  blType: string
  headwayShipmentId?: number | null
  carrier?: string | null
  shipper?: string | null
  consignee?: string | null
  issueAt?: string | null
  status: string
  remark?: string | null
  createdAt: string
}

export interface SerialNumber {
  serialId: number
  serialNo: string
  plmProductId: number
  productName: string
  productCode: string
  warehouseId: number
  stockType: string
  batchNo?: string | null
  expiryDate?: string | null
  fnsku?: string | null
  status: string
  createdAt: string
  updatedAt: string
}

export interface LabelingOrder {
  labelOrderId: number
  labelOrderNo: string
  labelType: string
  warehouseId: number
  plmProductId: number
  productName: string
  fromFnsku?: string | null
  toFnsku: string
  quantity: number
  status: string
  processedQty: number
  createdAt: string
  completedAt?: string | null
}

export interface CustomsDocument {
  docId: number
  docNo: string
  docType: string
  headwayShipmentId?: number | null
  outboundId?: number | null
  customsRegime: string
  destinationCountry: string
  declareJson: string
  status: string
  fileUrl?: string | null
  remark?: string | null
  createdAt: string
  archivedAt?: string | null
}

export interface TaxRate {
  taxRateId: number
  countryCode: string
  hsCode: string
  taxType: string
  rate: number
  minValue: number
  currency: string
  effectiveFrom: string
  effectiveTo?: string | null
  remark?: string | null
  createdAt: string
}

export interface ComplianceRule {
  ruleId: number
  ruleCode: string
  ruleType: string
  keyword?: string | null
  destinationCountry?: string | null
  action: string
  message: string
  isActive: string
  createdAt: string
}

export interface CustomsClearance {
  clearanceId: number
  clearanceNo: string
  customsDocumentId?: number | null
  headwayShipmentId?: number | null
  outboundId?: number | null
  destinationCountry: string
  customsRegime: string
  status: string
  remark?: string | null
  createdAt: string
  updatedAt: string
}

export interface ClearanceException {
  exceptionId: number
  clearanceId: number
  exceptionType: string
  description: string
  severity: string
  status: string
  handler?: string | null
  resolution?: string | null
  createdAt: string
  closedAt?: string | null
}

export const ALERT_TYPE_LABEL: Record<string, string> = {
  delay: '延误', lost: '丢件', refused: '拒收', damage: '破损', customs_hold: '海关扣留',
}
export const DOC_TYPE_LABEL: Record<string, string> = {
  customs_declaration: '报关单', commercial_invoice: '商业发票',
  packing_list: '装箱单', certificate_of_origin: '原产地证',
}
export const TAX_TYPE_LABEL: Record<string, string> = {
  duty: '关税', vat: '增值税', sales_tax: '销售税', ioss: 'IOSS', oss: 'OSS',
}
export const CLEARANCE_STATUS_LABEL: Record<string, string> = {
  declared: '已申报', inspection: '查验中', released: '已放行',
  detained: '扣关', returned: '退运', destroyed: '销毁',
}
export const SERIAL_STATUS_LABEL: Record<string, string> = {
  unlabeled: '未贴标', labeled: '已贴标', relabeled: '已换标', shipped: '已发货', returned: '已退货',
}
