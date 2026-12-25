export type WarehouseStatus = 'active' | 'inactive'
export type WarehouseType = 'domestic' | 'bonded' | 'overseas' | 'fba' | '3pl'

export const WAREHOUSE_TYPE_LABEL: Record<WarehouseType, string> = {
  domestic: '国内仓',
  bonded: '保税仓',
  overseas: '海外仓',
  fba: 'FBA 仓',
  '3pl': '三方仓',
}

export interface WarehouseListRow {
  warehouseId: number
  warehouseCode: string
  warehouseName: string
  location: string | null
  contactPerson: string | null
  contactPhone: string | null
  status: WarehouseStatus
  createdAt: string
  warehouseType: WarehouseType
  countryCode: string
  currencyCode: string
  timeZone: string | null
  customsRegime: string | null
  eoriNo: string | null
  vatNo: string | null
}

export interface WarehouseDetail extends WarehouseListRow {
  remark: string | null
}

export interface CreateWarehouseRequest {
  warehouseName: string
  location?: string
  contactPerson?: string
  contactPhone?: string
  status: WarehouseStatus
  remark?: string
  warehouseType?: WarehouseType
  countryCode?: string
  currencyCode?: string
  timeZone?: string
  customsRegime?: string
  eoriNo?: string
  vatNo?: string
}

export interface UpdateWarehouseRequest extends CreateWarehouseRequest {
  warehouseId: number
}

export interface WarehouseQuery {
  keyword?: string
  status?: WarehouseStatus
  warehouseType?: WarehouseType
  countryCode?: string
  rules?: string
}

/** 阶段 1：仓型能力目录（能力项 / 仓型→能力映射 / 补货目标优先级）。 */
export type WarehouseCapability =
  | 'batch' | 'serial' | 'customs_declaration' | 'bonded_ledger'
  | 'multi_currency' | 'line_side_pull' | 'forward_replenish' | 'replenishment_target'

export interface CapabilityCatalog {
  capabilities: WarehouseCapability[]
  byType: Record<string, WarehouseCapability[]>
  replenishmentTargetPriority: string[]
}

export const CAPABILITY_LABEL: Record<WarehouseCapability, string> = {
  batch: '批次',
  serial: '序列号',
  customs_declaration: '报关',
  bonded_ledger: '保税台账',
  multi_currency: '多币种',
  line_side_pull: '线边拉动',
  forward_replenish: '前置补货',
  replenishment_target: '补货目标',
}
