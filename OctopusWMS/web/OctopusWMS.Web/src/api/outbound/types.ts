export type OutboundStatus = 'pending' | 'picking' | 'shipped' | 'cancelled'

export interface OutboundItemRow {
  itemId: number
  plmProductId: number
  productName: string
  sku: string | null
  quantity: number
  unit: string | null
  /** 后端实体字段（列表/详情实际返回），保留旧字段兼容历史调用 */
  requestedQty?: number
  shippedQty?: number
  spec?: string | null
  skuCode?: string | null
  locationId?: number | null
}

export interface OutboundListRow {
  outboundId: number
  outboundCode: string
  warehouseId: number
  warehouseName: string
  status: OutboundStatus
  crmContractId: number | null
  shippedAt: string | null
  remark: string | null
  createdAt: string
  /** V2 P1：由 WMS 后端聚合 UMC 用户主数据，UMC 不可达时为 null */
  createdByName?: string | null
  createdByDept?: string | null
  createdByDisplay?: string | null
}

export interface OutboundDetail extends OutboundListRow {
  items: OutboundItemRow[]
}

export interface CreateOutboundItemRequest {
  plmProductId: number
  productName: string
  sku?: string
  quantity: number
  unit?: string
}

export interface CreateOutboundRequest {
  warehouseId: number
  crmContractId?: number
  remark?: string
  items: CreateOutboundItemRequest[]
}

export interface OutboundQuery {
  warehouseId?: number
  status?: OutboundStatus
  keyword?: string
  rules?: string
}
