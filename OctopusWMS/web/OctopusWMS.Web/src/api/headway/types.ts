export interface HeadwayItem {
  itemId: number
  shipmentId: number
  plmProductId: number | null
  productName: string
  quantity: number
  packageCount: number
}

export interface HeadwayRow {
  shipmentId: number
  shipmentNo: string
  transportMode: string
  /** FIX-07 贸易术语：DDP / DDU */
  incoterm: string
  /** FIX-09 头程在途库存属性权威来源：duty_paid / bonded / ... / unknown（未指定） */
  stockType: string
  originWarehouseId: number
  destinationWarehouseId: number
  carrier: string | null
  vesselOrFlight: string | null
  blNo: string | null
  packingListNo: string | null
  packageCount: number
  grossWeight: number
  departureAt: string | null
  eta: string | null
  status: string
  remark: string | null
  createdAt: string
  items: HeadwayItem[]
}

export type HeadwayInput = Omit<HeadwayRow, 'shipmentId' | 'shipmentNo' | 'createdAt' | 'items'> & {
  items: Array<Omit<HeadwayItem, 'itemId' | 'shipmentId'>>
}

export const HEADWAY_STATUS: Record<string, string> = {
  planned: '计划中',
  departed: '已发运',
  in_transit: '运输中',
  arrived: '已到港',
  customs: '清关中',
  closed: '已关闭',
  cancelled: '已取消',
}

export const HEADWAY_MODE: Record<string, string> = {
  sea: '海运', air: '空运', rail: '铁运', truck: '卡航',
}

/** FIX-09 头程库存属性标签；unknown 表示未指定，在途视图不会误标为完税。 */
export const STOCK_TYPE_LABEL: Record<string, string> = {
  unknown: '未指定（待确认）', duty_paid: '完税', bonded: '保税', inspect: '待检', defect: '不良', return: '退运',
}
