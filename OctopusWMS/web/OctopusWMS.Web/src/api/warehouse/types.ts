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
}
