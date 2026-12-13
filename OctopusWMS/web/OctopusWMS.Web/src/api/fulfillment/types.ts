export interface FulfillmentRule {
  ruleId: number
  ruleName: string
  destinationCountry: string
  warehouseType: string
  priority: number
  weightLeadTime: number
  weightShippingCost: number
  weightTax: number
  leadTimeDaysOverride?: number | null
  shippingCostOverride?: number | null
  taxRateOverride?: number | null
  minAvailableQty: number
  isActive: string
  remark?: string
}

export interface RouteRequest {
  orderNo: string
  destinationCountry: string
  requiredQty: number
}

export interface FulfillmentCandidate {
  warehouseId: number
  warehouseName: string
  warehouseType: string
  countryCode: string
  availableQty: number
  leadTimeDays: number
  shippingCost: number
  taxRate: number
  score: number
  rejectReason?: string | null
}

export interface RouteResult {
  warehouseId: number | null
  warehouseName: string | null
  result: string
  ruleId: number | null
  ruleName: string | null
  candidates: FulfillmentCandidate[]
  reason?: string | null
}

export interface FulfillmentAudit {
  auditId: number
  orderNo: string
  destinationCountry: string
  ruleName?: string
  selectedWarehouseName?: string
  result: string
  reason?: string
  createdAt: string
}
