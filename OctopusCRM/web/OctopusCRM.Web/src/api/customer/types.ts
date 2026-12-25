export type CustomerLevel = 'A' | 'B' | 'C'
export type CustomerStatus = 'active' | 'prospect' | 'inactive'
export type CustomerType = 'customer' | 'agent' | 'franchisee'
export type CustomerSource = 'wechat_private' | '1688' | 'baidu' | 'douyin'
export type CustomerModel = 'custom' | 'bulk' | 'franchise' | 'agency'
export type OwnershipType = 'private' | 'company' | 'pool'
export type LifecycleStage = 'lead' | 'prospect' | 'qualified' | 'won' | 'pool'
export type PrivacyLevel = 'normal' | 'restricted'
export type CustomerScope = 'mine' | 'pool' | 'all'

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

export const ownershipLabel: Record<OwnershipType, string> = {
  private: '专属',
  company: '公司客户',
  pool: '公海',
}

export const stageLabel: Record<LifecycleStage, string> = {
  lead: '线索',
  prospect: '潜客',
  qualified: '已确认意向',
  won: '成交',
  pool: '公海待领取',
}

export interface ContactRow {
  contactId: number
  name: string
  title: string | null
  phone: string | null
  email: string | null
  isPrimary: boolean
  isMasked?: boolean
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
  ownerUserId: number | null
  ownerName: string | null
  ownershipType: OwnershipType
  lifecycleStage: LifecycleStage
  privacyLevel: PrivacyLevel
  protectionUntil: string | null
  canClaim: boolean
  isMine: boolean
  primaryContactId: number | null
  primaryContactName: string | null
  primaryPhoneMasked: string | null
}

export interface CustomerDetail extends CustomerListRow {
  address: string | null
  website: string | null
  remark: string | null
  ownerDeptId: number | null
  lastFollowUpAt: string | null
  inquiryCount: number
  contacts: ContactRow[]
  canManage: boolean
  isMasked: boolean
}

export interface DuplicateHint {
  customerId: number
  customerCode: string
  customerName: string
  ownerUserId: number | null
  ownerName: string | null
  ownerDeptId: number | null
  ownershipType: OwnershipType
  lifecycleStage: LifecycleStage
  state: 'mine' | 'pool' | 'occupied'
  message: string
}

export interface FollowUpView {
  followUpId: number
  customerId: number
  ownerUserId: number
  channel: string
  content: string
  nextAction: string | null
  contactedAt: string
  createdBy: number
  createdAt: string
  source?: string
  createdByName?: string | null
}

export interface FollowUpLogRow {
  followUpId: number
  customerId: number
  customerCode: string
  customerName: string
  ownerUserId: number | null
  ownerName: string | null
  createdBy: number
  createdByName: string | null
  channel: string
  source: string
  content: string
  nextAction: string | null
  contactedAt: string
  createdAt: string
}

export interface FollowUpLogQuery {
  ownerUserId?: number
  customer?: string
  from?: string
  to?: string
  keyword?: string
  rules?: string
}

export interface AccessLogView {
  id: number
  customerId: number
  userId: number
  userName: string | null
  action: string
  reason: string | null
  detail: string | null
  createdAt: string
}

export interface CreateCustomerRequest {
  customerName: string
  industryType?: string
  level: CustomerLevel
  status: CustomerStatus
  address?: string
  website?: string
  remark?: string
  customerType?: CustomerType
  lifecycleStage?: LifecycleStage
  privacyLevel?: PrivacyLevel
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

export interface FollowUpRequest {
  channel?: string
  content: string
  nextAction?: string
  contactedAt?: string
}

export interface CustomerQuery {
  keyword?: string
  level?: CustomerLevel
  status?: CustomerStatus
  scope?: CustomerScope
  stage?: LifecycleStage
  rules?: string
}
