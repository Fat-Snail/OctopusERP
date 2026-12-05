export interface AuditEvent {
  eventId: number
  tenant: string
  system: string
  userId: string
  operation: string
  method: string
  path: string
  params: string
  result: string
  status: number
  error: string | null
  occurredAt: string
  costMs: number
  traceId: string
}

export interface DomainEvent {
  eventId: number
  eventType: string
  severity: string
  refType: string
  refNo: string
  payloadJson: string | null
  status: string
  traceId: string
  createdAt: string
  closedAt: string | null
}

export const EVENT_TYPE_LABEL: Record<string, string> = {
  customs_detained: '海关扣关',
  oversell: '渠道超卖',
  stock_negative: '库存为负',
  tracking_exception: '轨迹异常',
  fulfillment_delay: '履约超时',
}
