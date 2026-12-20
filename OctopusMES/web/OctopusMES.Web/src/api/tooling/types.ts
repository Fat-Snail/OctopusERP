export type ToolingType = 'injection' | 'hidden_variant' | 'blister'
export type ToolingOwnership = 'company' | 'supplier' | 'shared'
export type ToolingAmortizeMode = 'unit_price' | 'separate' | 'one_time'
export type ToolingStatus = 'pending' | 'in_progress' | 'trial' | 'mass_production' | 'retired'

export const toolingTypeLabel: Record<ToolingType, string> = {
  injection: '注塑模',
  hidden_variant: '隐藏款独立模',
  blister: '吸塑模',
}

export const toolingOwnershipLabel: Record<ToolingOwnership, string> = {
  company: '甲方出模',
  supplier: '供应商承担',
  shared: '共担',
}

export const toolingAmortizeLabel: Record<ToolingAmortizeMode, string> = {
  unit_price: '摊入单价',
  separate: '单独报价',
  one_time: '一次性费用',
}

export const toolingStatusLabel: Record<ToolingStatus, string> = {
  pending: '待开模',
  in_progress: '开模中',
  trial: '试模',
  mass_production: '量产',
  retired: '退役',
}

export interface ToolingRow {
  toolingId: number
  toolingCode: string
  name: string
  toolingType: ToolingType
  materialCode: string | null
  supplierId: number | null
  supplierName: string | null
  ownership: ToolingOwnership
  amortizeMode: ToolingAmortizeMode
  cost: number
  amortizedQty: number
  lifeShots: number | null
  usedShots: number
  lifeRemainingPct: number | null
  status: ToolingStatus
  remark: string | null
  createdAt: string
  updatedAt: string
}

export interface ToolingOverview {
  total: number
  pending: number
  inProgress: number
  trial: number
  massProduction: number
  retired: number
  totalCost: number
  hiddenVariantCount: number
}

export interface ToolingInput {
  name: string
  toolingType?: ToolingType | null
  materialCode?: string | null
  supplierId?: number | null
  ownership?: ToolingOwnership | null
  amortizeMode?: ToolingAmortizeMode | null
  cost: number
  amortizedQty: number
  lifeShots?: number | null
  usedShots?: number | null
  status?: ToolingStatus | null
  remark?: string | null
}
