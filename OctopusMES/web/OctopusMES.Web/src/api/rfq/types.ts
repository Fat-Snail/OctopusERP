export type RfqStatus = 'draft' | 'sent' | 'quoted' | 'awarded' | 'converted' | 'cancelled'
export type RfqQuoteStatus = 'invited' | 'submitted' | 'selected' | 'rejected'
export type RfqCostType = 'material' | 'process' | 'tooling' | 'packaging' | 'other'

export const rfqStatusLabel: Record<RfqStatus, string> = {
  draft: '草稿',
  sent: '已发出',
  quoted: '已收报价',
  awarded: '已定标',
  converted: '已转采购单',
  cancelled: '已取消',
}

export const quoteStatusLabel: Record<RfqQuoteStatus, string> = {
  invited: '已邀价',
  submitted: '已报价',
  selected: '已中标',
  rejected: '未中标',
}

export const costTypeLabel: Record<RfqCostType, string> = {
  material: '素体·白模',
  process: '喷漆·移印',
  tooling: '模具',
  packaging: '包装套件',
  other: '其他',
}

export const COST_TYPES: RfqCostType[] = ['material', 'process', 'tooling', 'packaging', 'other']

export interface RfqListRow {
  rfqId: number
  rfqCode: string
  title: string
  status: RfqStatus
  buyerId: number
  buyerName: string | null
  estFirstBatchQty: number
  estAnnualQty: number
  requiredDate: string | null
  itemCount: number
  quoteCount: number
  submittedQuoteCount: number
  awardSupplierId: number | null
  awardSupplierName: string | null
  convertedPurchaseOrderId: number | null
  createdAt: string
  updatedAt: string
}

export interface RfqTierDto {
  tierId: number
  minQty: number
  maxQty: number | null
  unitPrice: number
}

export interface RfqQuoteLineDto {
  quoteLineId: number
  rfqItemId: number
  costType: RfqCostType
  itemName: string
  specText: string | null
  unitPrice: number
  quantity: number
  unit: string | null
  taxIncluded: boolean
  freightIncluded: boolean
  note: string | null
  tiers: RfqTierDto[]
}

export interface RfqQuoteDto {
  quoteId: number
  rfqId: number
  supplierId: number
  supplierName: string
  status: RfqQuoteStatus
  taxIncluded: boolean
  freightIncluded: boolean
  quoteRemark: string | null
  invitedAt: string | null
  quotedAt: string | null
  validUntil: string | null
  deliveryDays: number | null
  totalAmount: number
  lines: RfqQuoteLineDto[]
}

export interface RfqItemDto {
  rfqItemId: number
  lineNo: number
  materialCode: string
  materialName: string
  unit: string | null
  quantity: number
  specJson: string
  requiredDate: string | null
  remark: string | null
}

export interface RfqDetailDto {
  rfqId: number
  rfqCode: string
  title: string
  status: RfqStatus
  buyerId: number
  buyerName: string | null
  sourceRequisitionId: number | null
  requiredDate: string | null
  estFirstBatchQty: number
  estAnnualQty: number
  remark: string | null
  awardQuoteId: number | null
  awardSupplierId: number | null
  awardSupplierName: string | null
  convertedPurchaseOrderId: number | null
  createdAt: string
  updatedAt: string
  items: RfqItemDto[]
  quotes: RfqQuoteDto[]
}

export interface RfqCompareCell {
  quoteId: number
  unitPrice: number
  perSetAmount: number
}

export interface RfqCompareRow {
  rfqItemId: number
  materialCode: string
  materialName: string
  costType: RfqCostType
  itemName: string
  cells: RfqCompareCell[]
}

export interface RfqCompareSupplier {
  quoteId: number
  supplierId: number
  supplierName: string
  status: RfqQuoteStatus
  taxIncluded: boolean
  freightIncluded: boolean
  deliveryDays: number | null
  validUntil: string | null
  perSetPrice: number
  firstBatchTotal: number
  annualPerSetPrice: number
  annualTotal: number
  isLowest: boolean
  isAwarded: boolean
}

export interface RfqCompareResult {
  rfqId: number
  rfqCode: string
  title: string
  firstBatchQty: number
  annualQty: number
  suppliers: RfqCompareSupplier[]
  rows: RfqCompareRow[]
}

export interface RfqItemInput {
  materialCode: string
  materialName: string
  unit?: string | null
  quantity: number
  specJson?: string | null
  requiredDate?: string | null
  remark?: string | null
}

export interface RfqCreateInput {
  title: string
  sourceRequisitionId?: number | null
  requiredDate?: string | null
  estFirstBatchQty: number
  estAnnualQty: number
  remark?: string | null
  items: RfqItemInput[]
}

export interface RfqUpdateInput {
  title?: string | null
  requiredDate?: string | null
  estFirstBatchQty: number
  estAnnualQty: number
  remark?: string | null
  items?: RfqItemInput[] | null
}

export interface RfqSendInput {
  supplierIds: number[]
}

export interface RfqQuoteTierInput {
  minQty: number
  maxQty: number | null
  unitPrice: number
}

export interface RfqQuoteLineInput {
  rfqItemId: number
  costType: RfqCostType
  itemName: string
  specText?: string | null
  unitPrice: number
  quantity: number
  unit?: string | null
  taxIncluded?: boolean | null
  freightIncluded?: boolean | null
  note?: string | null
  tiers?: RfqQuoteTierInput[] | null
}

export interface RfqQuoteInput {
  supplierId: number
  taxIncluded?: boolean | null
  freightIncluded?: boolean | null
  quoteRemark?: string | null
  deliveryDays?: number | null
  validUntil?: string | null
  lines: RfqQuoteLineInput[]
}

export interface RfqConvertResult {
  purchaseId: number
  purchaseCode: string
  totalAmount: number
}
