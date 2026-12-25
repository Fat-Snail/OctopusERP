export type LeadSource = 'wechat_private' | '1688' | 'baidu' | 'douyin'
export type LeadBusinessModel = 'custom' | 'bulk' | 'franchise' | 'agency'
export type LeadStage = 'new' | 'contacted' | 'qualified' | 'converted' | 'lost'
export type LeadIntent = 'A' | 'B' | 'C'

export const sourceLabel: Record<LeadSource, string> = {
  wechat_private: '企微私域',
  '1688': '1688',
  baidu: '百度百家号',
  douyin: '抖音',
}

export const modelLabel: Record<LeadBusinessModel, string> = {
  custom: '定制',
  bulk: '批量分销',
  franchise: '加盟',
  agency: '代理',
}

export const stageLabel: Record<LeadStage, string> = {
  new: '新线索',
  contacted: '已联系',
  qualified: '已确认意向',
  converted: '已转化',
  lost: '已流失',
}

export interface LeadRow {
  leadId: number
  leadCode: string
  leadName: string
  sourceChannel: LeadSource | null
  businessModel: LeadBusinessModel | null
  stage: LeadStage
  intentLevel: LeadIntent | null
  contactName: string | null
  phone: string | null
  remark: string | null
  convertedCustomerId: number | null
  createdAt: string
}

export interface LeadQuery {
  keyword?: string
  source?: string
  model?: string
  stage?: string
  rules?: string
}

export interface CreateLeadRequest {
  leadName: string
  sourceChannel?: string
  businessModel?: string
  stage?: string
  intentLevel?: string
  contactName?: string
  phone?: string
  remark?: string
}

export interface ConvertLeadRequest {
  level?: string
}
