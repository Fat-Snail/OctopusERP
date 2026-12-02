export interface AsnItem {
  itemId: number
  asnId: number
  plmProductId: number | null
  productName: string
  productCode: string | null
  expectedQty: number
  receivedQty: number
  damageQty: number
}

export interface AsnRow {
  asnId: number
  asnNo: string
  headwayShipmentId: number | null
  warehouseId: number
  stockType: string
  expectedArrivalAt: string
  status: string
  inboundOrderId: number | null
  remark: string | null
  createdAt: string
  items: AsnItem[]
}

export type AsnInput = Omit<AsnRow, 'asnId' | 'asnNo' | 'status' | 'inboundOrderId' | 'createdAt' | 'items'> & {
  items: Array<Omit<AsnItem, 'itemId' | 'asnId' | 'receivedQty' | 'damageQty'>>
}

export interface ReceivingDiff {
  diffId: number
  asnId: number
  asnItemId: number
  diffType: string
  diffQty: number
  reason: string | null
  status: string
  confirmedBy: number | null
  confirmedAt: string | null
  createdAt: string
}

export const ASN_STATUS: Record<string, string> = {
  scheduled: '已预约', arrived: '已到港', receiving: '收货中', completed: '已完成', cancelled: '已取消',
}

export const DIFF_TYPE: Record<string, string> = {
  short: '短装', over: '溢装', damage: '破损',
}
