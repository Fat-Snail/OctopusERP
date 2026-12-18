export interface WorkbenchShortage {
  materialCode: string
  materialName: string
  unit: string
  required: number
  available: number
  shortage: number
}

export interface WorkbenchKitting {
  ok: boolean
  rate: number
  complete: boolean
  satisfiedLines: number
  totalLines: number
  shortages: WorkbenchShortage[]
  error?: string | null
}

export interface WorkbenchWorkOrder {
  workOrderCode: string
  workshopName: string
  status: string
  plannedQty: number
  completedQty: number
  plannedStart?: string | null
  plannedEnd?: string | null
  actualStart?: string | null
  actualEnd?: string | null
}

export interface WorkbenchSchedule {
  ok: boolean
  hasSchedule: boolean
  earliestStart?: string | null
  latestEnd?: string | null
  timelineStatus?: string | null
  workOrderCount: number
  workOrders: WorkbenchWorkOrder[]
  error?: string | null
}

export interface WorkbenchOutbound {
  ok: boolean
  outboundCode?: string | null
  status?: string | null
  shippedAt?: string | null
  error?: string | null
}

export interface WorkbenchStage {
  key: string
  label: string
  state: 'done' | 'active' | 'pending' | 'error' | 'warn' | string
  text: string
}

export interface WorkbenchLink {
  system: string
  label: string
  url: string
}

export interface WorkbenchAnomaly {
  code: string
  level: 'error' | 'warn' | string
  message: string
  system: string
  linkLabel?: string | null
  linkUrl?: string | null
}

export interface WorkbenchLine {
  skuCode: string
  productName: string
  quantity: number
  kitting: WorkbenchKitting
  schedule: WorkbenchSchedule
}

export interface WorkbenchOrder {
  orderId: number
  orderNo: string
  externalOrderNo: string
  customerName: string
  status: string
  orderDate: string
  totalAmount: number
  paidAmount: number
  currency: string
  outbound: WorkbenchOutbound
  lines: WorkbenchLine[]
  stages: WorkbenchStage[]
  anomalies: WorkbenchAnomaly[]
  links: WorkbenchLink[]
}

export interface WorkbenchSummary {
  orderCount: number
  kitCompleteCount: number
  scheduledCount: number
  anomalyCount: number
  degradedCount: number
  totalAmount: number
}

export interface WorkbenchDeposit {
  receiptNo: string
  invoiceNo: string
  customerName: string
  amount: number
  receiptDate: string
}

export interface WorkbenchSettledInvoice {
  invoiceNo: string
  customerName: string
  amount: number
  settledAt: string
}

export interface WorkbenchOpenInvoice {
  invoiceNo: string
  customerName: string
  amount: number
  receivedAmount: number
  outstanding: number
  dueDate: string
  status: string
}

export interface WorkbenchWindow {
  key: string
  label: string
  start: string
  end: string
  dealAmount: number
  dealCount: number
  receivedAmount: number
}

export interface WorkbenchPayments {
  ok: boolean
  asOfDate?: string | null
  depositAmount: number
  depositCount: number
  deposits: WorkbenchDeposit[]
  settledAmount: number
  settledCount: number
  settledInvoices: WorkbenchSettledInvoice[]
  outstandingAmount: number
  outstandingCount: number
  openInvoices: WorkbenchOpenInvoice[]
  windows: WorkbenchWindow[]
  error?: string | null
}

export interface SalesWorkbenchView {
  generatedAt: string
  scopeAll: boolean
  scopeUserId: number
  ordersError?: string | null
  orders: WorkbenchOrder[]
  summary: WorkbenchSummary
  payments: WorkbenchPayments
}
