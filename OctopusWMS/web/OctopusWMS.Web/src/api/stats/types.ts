export interface StatsSummaryResponse {
  warehouseCount: number
  inboundToday: number
  outboundPending: number
  lowStockCount: number
  totalInventoryItems: number
}

export interface HeadwayInTransit {
  shipments: number
  quantity: number
  transferCount: number
}

export interface ExceptionAlerts {
  clearanceOpen: number
  clearanceCritical: number
  trackingAlertOpen: number
  trackingAlertCritical: number
  total: number
}

export interface AgeBucket {
  label: string
  skuCount: number
  quantity: number
}

export interface FulfillmentTimeliness {
  shippedOrders: number
  deliveredOrders: number
  onTimeDeliveries: number
  lateDeliveries: number
  avgProcessDays: number
  avgDeliveryDays: number
}

export interface StockOverviewRow {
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

export interface CrossBorderDashboardResponse {
  headwayInTransit: HeadwayInTransit
  exceptions: ExceptionAlerts
  inventoryAge: AgeBucket[]
  fulfillment: FulfillmentTimeliness
  stockOverview: StockOverviewRow[]
}
