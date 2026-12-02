export interface ShippingLabel {
  labelId: number
  labelNo: string
  outboundId: number
  outboundCode: string
  trackingNo: string
  carrier: string
  labelUrl: string
  customsDocsJson: string
  destinationCountry: string
  status: string
  shippedAt?: string
  deliveredAt?: string
  createdAt: string
}
