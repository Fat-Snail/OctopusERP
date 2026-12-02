export interface TrackingEvent {
  eventId: number
  labelId: number
  trackingNo: string
  status: string
  exceptionType?: string | null
  location?: string | null
  description?: string | null
  eventAt: string
}

export interface TrackingAlert {
  alertId: number
  labelId: number
  trackingNo: string
  alertType: string
  severity: string
  message: string
  status: string
  closeNote?: string | null
  createdAt: string
  closedAt?: string
}
