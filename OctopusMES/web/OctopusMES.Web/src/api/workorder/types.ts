export type WorkOrderStatus = 'draft' | 'scheduled' | 'in_progress' | 'completed' | 'cancelled'

export interface WorkOrderProcessRow {
  processId: number
  processName: string
  /** 后端实体字段为 stepOrder（旧字段 processOrder 兼容保留） */
  stepOrder?: number
  processOrder?: number
  workCenter?: string | null
  status: string
  startedAt: string | null
  finishedAt?: string | null
  completedAt?: string | null
  qualifiedQty?: number
  defectQty?: number
  reworkQty?: number
  operatorName?: string | null
  standardCycleSec?: number
  actualCycleSec?: number
  downtimeMinutes?: number
  downtimeReason?: string | null
  remark: string | null
}

export interface WorkOrderListRow {
  workOrderId: number
  workOrderCode: string
  plmProductId: number
  productName: string
  plannedQuantity: number
  completedQuantity: number
  status: WorkOrderStatus
  plannedStartDate: string | null
  plannedEndDate: string | null
  createdAt: string
  /** V2 P1：由 MES 后端聚合 UMC 用户主数据，UMC 不可达时为 null */
  createdByName?: string | null
  createdByDept?: string | null
  createdByDisplay?: string | null
}

export interface WorkOrderDetail extends WorkOrderListRow {
  remark: string | null
  processes: WorkOrderProcessRow[]
}

export interface CreateWorkOrderRequest {
  plmProductId: number
  productName: string
  plannedQuantity: number
  plannedStartDate?: string
  plannedEndDate?: string
  remark?: string
}

export interface WorkOrderQuery {
  status?: WorkOrderStatus
  plmProductId?: number
  keyword?: string
  rules?: string
}
