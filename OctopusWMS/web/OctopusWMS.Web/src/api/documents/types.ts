export interface WmsDocument {
  documentId: number
  docNo: string
  docType: string
  refType: string
  refNo: string | null
  fileName: string
  fileUrl: string
  mimeType: string | null
  fileSize: number | null
  ownerId: number | null
  warehouseId: number | null
  countryCode: string | null
  status: string
  tagsJson: string | null
  uploadedBy: string | null
  createdAt: string
  archivedAt: string | null
}

export const DOC_TYPE_LABEL: Record<string, string> = {
  invoice: '商业发票',
  packing_list: '装箱单',
  customs_declaration: '报关单',
  label: '国际面单',
  qc_report: '质检报告',
  bill_of_lading: '提单',
  other: '其他',
}
