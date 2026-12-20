import type { RfqListRow, RfqQuoteStatus } from '../rfq/types'
import type { MilestoneRow } from '../milestone/types'
import type { IqcRow } from '../iqc/types'
import type { ToolingOverview } from '../tooling/types'
import type { SupplierScorecardRow } from '../supplier/types'

export interface RfqQuoteDue {
  rfqId: number
  rfqCode: string
  title: string
  supplierId: number
  supplierName: string
  validUntil: string | null
  expired: boolean
  status: RfqQuoteStatus
}

export interface MatchingRow {
  supplierInvoiceId: number
  invoiceNo: string
  purchaseOrderId: number
  supplierName: string
  totalAmount: number
  status: string
  exceptionReason: string | null
  invoiceDate: string
}

export interface MatchingSummary {
  ok: boolean
  pending: number
  matched: number
  exception: number
  rows: MatchingRow[]
  error: string | null
}

export interface BuyerWorkbenchView {
  generatedAt: string
  buyerId: number
  buyerName: string | null
  scopeAll: boolean
  draftRfq: number
  sentRfq: number
  quotedRfq: number
  awardedRfq: number
  convertedRfq: number
  rfqs: RfqListRow[]
  dueQuotes: RfqQuoteDue[]
  overdueMilestones: MilestoneRow[]
  pendingIqc: IqcRow[]
  suppliers: SupplierScorecardRow[]
  toolings: ToolingOverview
  matching: MatchingSummary
}

export interface McMrpSuggestion {
  type: string
  itemCode: string
  itemName: string
  unit: string | null
  netQty: number
  reason: string
}

export interface McMrpSnapshot {
  runId: number | null
  runCode: string | null
  asOf: string | null
  totalSuggestions: number
  buy: McMrpSuggestion[]
  warnings: string[]
}

export interface McRequisitionRow {
  requisitionId: number
  requisitionCode: string
  status: string
  itemCount: number
  requestedAt: string
  remark: string | null
}

export interface McPurchaseRow {
  purchaseId: number
  purchaseCode: string
  supplierName: string
  status: string
  expectedDelivery: string | null
  totalAmount: number
  itemCount: number
}

export interface McRiskItem {
  requisitionId: number
  requisitionCode: string
  materialCode: string
  materialName: string
  quantity: number
  requiredDate: string | null
  overdue: boolean
  daysLeft: number
}

export interface McWorkbenchView {
  generatedAt: string
  mrp: McMrpSnapshot
  draftRequisitions: number
  submittedRequisitions: number
  approvedRequisitions: number
  requisitions: McRequisitionRow[]
  inTransit: McPurchaseRow[]
  overdueMilestones: MilestoneRow[]
  requisitionRisks: McRiskItem[]
  pendingWorkOrders: number
}
