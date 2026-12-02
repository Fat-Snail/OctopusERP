export interface CustomsProductRow {
  customsProductId: number
  plmProductId: number
  productName: string
  hsCode: string
  declareNameZh: string
  declareNameEn: string
  material: string | null
  usage: string | null
  originCountry: string
  declareValue: number
  grossWeight: number
  netWeight: number
  length: number
  width: number
  height: number
  batteryFlag: boolean
  hazardousFlag: boolean
  certificationJson: string | null
  updatedAt: string
}

export type CustomsProductInput = Omit<CustomsProductRow, 'customsProductId' | 'updatedAt'>

export interface CustomsValidation {
  valid: boolean
  errors: string[]
}
