export type InboundStatus = 'pending' | 'partial' | 'completed' | 'cancelled'

export interface InboundItemRow {
  itemId: number
  plmProductId: number
  productName: string
  sku: string | null
  expectedQuantity: number
  receivedQuantity: number
  /** 后端实体字段（列表/详情实际返回），保留旧字段兼容历史调用 */
  expectedQty?: number
  receivedQty?: number
  spec?: string | null
  unit?: string | null
  locationId?: number | null
}

export interface InboundListRow {
  inboundId: number
  inboundCode: string
  warehouseId: number
  warehouseName: string
  status: InboundStatus
  expectedDate: string | null
  completedAt: string | null
  remark: string | null
  createdAt: string
  /** V2 P1：由 WMS 后端聚合 UMC 用户主数据，UMC 不可达时为 null */
  createdByName?: string | null
  createdByDept?: string | null
  createdByDisplay?: string | null
}

export interface InboundDetail extends InboundListRow {
  items: InboundItemRow[]
}

export interface CreateInboundItemRequest {
  plmProductId: number
  productName: string
  sku?: string
  expectedQuantity: number
  unit?: string
}

export interface CreateInboundRequest {
  warehouseId: number
  expectedDate?: string
  remark?: string
  items: CreateInboundItemRequest[]
}

export interface ReceiveInboundRequest {
  inboundId: number
  items: { itemId: number; receivedQuantity: number }[]
}

export interface InboundQuery {
  warehouseId?: number
  status?: InboundStatus
  rules?: string
}
