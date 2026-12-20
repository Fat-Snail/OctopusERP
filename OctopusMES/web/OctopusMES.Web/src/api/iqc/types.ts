export type IqcDefectType = 'scratch' | 'color' | 'hot_stamp_offset' | 'damage' | 'other'
export type IqcDisposition = 'accept' | 'rework' | 'return' | 'replace' | 'concession'

export const defectTypeLabel: Record<IqcDefectType, string> = {
  scratch: '刮花',
  color: '色差',
  hot_stamp_offset: '烫金偏移',
  damage: '破损',
  other: '其他',
}

export const dispositionLabel: Record<IqcDisposition, string> = {
  accept: '接收',
  rework: '返工',
  return: '退货',
  replace: '补货',
  concession: '让步接收',
}

export interface IqcRow {
  inspectionId: number
  inspectionCode: string
  purchaseId: number
  purchaseCode: string | null
  supplierId: number | null
  supplierName: string | null
  inboundId: number | null
  inspectedAt: string
  inspectedQty: number
  qualifiedQty: number
  defectQty: number
  defectType: IqcDefectType
  disposition: IqcDisposition
  replacementDueDate: string | null
  photoUrl: string | null
  remark: string | null
  inspectedBy: number
  hasException: boolean
}

export interface IqcInput {
  purchaseId: number
  supplierId?: number | null
  inboundId?: number | null
  inspectedQty: number
  qualifiedQty: number
  defectQty: number
  defectType?: IqcDefectType | null
  disposition?: IqcDisposition | null
  replacementDueDate?: string | null
  photoUrl?: string | null
  remark?: string | null
  inspectedAt?: string | null
}
