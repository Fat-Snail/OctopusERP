export type CustomerLevel = 'A' | 'B' | 'C'
export type CustomerStatus = 'active' | 'prospect' | 'inactive'
export type CustomerType = 'customer' | 'agent' | 'franchisee'
export type CustomerSource = 'wechat_private' | '1688' | 'baidu' | 'douyin'
export type CustomerModel = 'custom' | 'bulk' | 'franchise' | 'agency'

export const customerTypeLabel: Record<CustomerType, string> = {
  customer: '客户',
  agent: '代理商',
  franchisee: '加盟商',
}

export const customerSourceLabel: Record<CustomerSource, string> = {
  wechat_private: '企微私域',
  '1688': '1688',
  baidu: '百度百家号',
  douyin: '抖音',
}

export const customerModelLabel: Record<CustomerModel, string> = {
  custom: '定制',
  bulk: '批量分销',
  franchise: '加盟',
  agency: '代理',
}

export interface ContactRow {
  contactId: number
  name: string
  title: string | null
  phone: string | null
  email: string | null
  isPrimary: boolean
}

export interface CustomerListRow {
  customerId: number
  customerCode: string
  customerName: string
  industryType: string | null
  customerType: CustomerType | null
  sourceChannel: CustomerSource | null
  businessModel: CustomerModel | null
  level: CustomerLevel
  status: CustomerStatus
  createdAt: string
}

export interface CustomerDetail extends CustomerListRow {
  address: string | null
  website: string | null
  remark: string | null
  contacts: ContactRow[]
}

export interface CreateCustomerRequest {
  customerName: string
  industryType?: string
  level: CustomerLevel
  status: CustomerStatus
  address?: string
  website?: string
  remark?: string
}

export interface UpdateCustomerRequest extends CreateCustomerRequest {
  customerId: number
}

export interface CreateContactRequest {
  customerId: number
  name: string
  title?: string
  phone?: string
  email?: string
  isPrimary: boolean
}

export interface CustomerQuery {
  keyword?: string
  level?: CustomerLevel
  status?: CustomerStatus
}
