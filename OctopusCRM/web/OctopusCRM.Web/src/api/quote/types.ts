export type QuoteStatus = 'draft' | 'active' | 'superseded' | 'closed'
export type ApprovalStatus = 'none' | 'auto_passed' | 'pending' | 'approved' | 'rejected'

export interface QuoteListRow {
  quoteId: number
  quoteCode: string
  inquiryId: number
  inquiryCode: string | null
  status: QuoteStatus
  approvalStatus: ApprovalStatus
  revisionNo: number
  rootQuoteId: number | null
  totalAmount: number
  currency: string
  customerId: number
  customerName: string
  createdAt: string
}

export interface QuoteItem {
  itemId: number
  quoteId: number
  plmProductId: number | null
  skuCode: string | null
  productName: string
  spec: string | null
  quantity: number
  unit: string | null
  unitPrice: number
  amount: number
  listPrice: number
  discountRate: number
  costPrice: number | null
  marginRate: number | null
  priceSource: string
  priceListId: number | null
  isNonStandard: boolean
  sortOrder: number
  remark: string | null
}

export interface QuoteDetail extends QuoteListRow {
  remark: string | null
  validUntil: string | null
  expectedDelivery: string | null
  terms: string | null
  priceListId: number | null
  subtotalAmount: number
  discountAmount: number
  totalCost: number | null
  totalMarginRate: number | null
  closeReason: string | null
  activatedAt: string | null
  closedAt: string | null
  oaApprovalId: number | null
  approvalComment: string | null
  items: QuoteItem[]
}

export interface QuoteQuery {
  keyword?: string
  status?: QuoteStatus
  customerId?: number
  inquiryId?: number
  rootQuoteId?: number
  onlyCurrent?: boolean
  /** AND/OR 规则组 JSON（字段白名单由后端校验） */
  rules?: string
}

export interface QuoteVersionRow {
  quoteId: number
  quoteCode: string
  revisionNo: number
  status: QuoteStatus
  createdAt: string
  isCurrent: boolean
}

export interface QuoteStatusLogRow {
  id: number
  fromStatus: string | null
  toStatus: string
  action: string
  reason: string | null
  operatorId: number
  operatorName: string | null
  createdAt: string
}

export interface QuoteApprovalLogRow {
  logId: number
  oaApprovalId: number
  approverId: number | null
  approverName: string | null
  decision: string
  comment: string | null
  matchedRule: string | null
  createdAt: string
}

export interface QuotePrecheck {
  canSubmit: boolean
  blockers: string[]
  warnings: string[]
  requiresApproval: boolean
  matchedRules: string[]
  approverRole: string | null
  totalAmount: number
  totalCost: number
  marginRate: number | null
  redLineCount: number
}

export interface PriceQuoteResult {
  lines: {
    itemId: number
    productName: string
    skuCode: string | null
    quantity: number
    listPrice: number
    unitPrice: number
    discountRate: number
    costPrice: number | null
    marginRate: number | null
    priceSource: string
    priceListName: string | null
  }[]
  subtotalAmount: number
  totalAmount: number
  discountAmount: number
  totalCost: number | null
  marginRate: number | null
  priceListName: string | null
}

export interface PriceList {
  priceListId: number
  code: string
  name: string
  currency: string
  customerType: string | null
  customerLevel: string | null
  sourceChannel: string | null
  businessModel: string | null
  priority: number
  effectiveFrom: string | null
  effectiveTo: string | null
  status: string
  currentVersion: number
}
