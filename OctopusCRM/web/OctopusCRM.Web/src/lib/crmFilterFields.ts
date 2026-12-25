import type { FilterField } from '@/lib/filterRules'

const LOOKUP_OPS = ['eq', 'neq', 'contains', 'notContains'] as const
const TEXT_OPS = ['eq', 'neq', 'contains', 'notContains', 'isEmpty', 'isNotEmpty'] as const

const opts = (entries: Record<string, string>) =>
  Object.entries(entries).map(([value, label]) => ({ value, label }))

/** 字段键与后端 CrmFilterSpecs 白名单一一对应 */
export const CUSTOMER_FIELDS: FilterField[] = [
  { key: 'customerCode', label: '客户编码', type: 'text', operators: [...TEXT_OPS] },
  { key: 'customerName', label: '客户名称', type: 'text', operators: [...TEXT_OPS] },
  { key: 'customerType', label: '客户类型', type: 'enum', options: [
    { value: 'customer', label: '客户' }, { value: 'agent', label: '代理商' }, { value: 'franchisee', label: '加盟商' },
  ] },
  { key: 'sourceChannel', label: '来源渠道', type: 'enum', options: [
    { value: 'wechat_private', label: '企微私域' }, { value: '1688', label: '1688' },
    { value: 'baidu', label: '百度加盟' }, { value: 'douyin', label: '抖音加盟' },
  ] },
  { key: 'businessModel', label: '业务模式', type: 'enum', options: [
    { value: 'custom', label: '定制' }, { value: 'bulk', label: '批量分销' },
    { value: 'franchise', label: '加盟' }, { value: 'agency', label: '代理' },
  ] },
  { key: 'level', label: '客户等级', type: 'enum', options: opts({ A: 'A 级', B: 'B 级', C: 'C 级' }) },
  { key: 'status', label: '状态', type: 'enum', options: opts({ active: '活跃', prospect: '潜在', inactive: '停用' }) },
  { key: 'ownershipType', label: '归属类型', type: 'enum', options: opts({ private: '专属', company: '公司客户', pool: '公海' }) },
  { key: 'lifecycleStage', label: '生命周期', type: 'enum', options: opts({ lead: '线索', prospect: '潜客', qualified: '已确认意向', won: '已成交', pool: '公海' }) },
  { key: 'creditStatus', label: '授信状态', type: 'enum', options: opts({ active: '正常', hold: '冻结' }) },
  { key: 'creditLimit', label: '信用额度', type: 'number' },
  { key: 'ownerUserId', label: '负责人 ID', type: 'number' },
  { key: 'createdAt', label: '创建日期', type: 'date' },
  { key: 'protectionUntil', label: '保护期截止', type: 'date' },
  { key: 'lastFollowUpAt', label: '最近跟进', type: 'date' },
]

export const LEAD_FIELDS: FilterField[] = [
  { key: 'leadCode', label: '线索编号', type: 'text', operators: [...TEXT_OPS] },
  { key: 'leadName', label: '线索名称', type: 'text', operators: [...TEXT_OPS] },
  { key: 'sourceChannel', label: '来源渠道', type: 'enum', options: [
    { value: 'wechat_private', label: '企微私域' }, { value: '1688', label: '1688' },
    { value: 'baidu', label: '百度百家号' }, { value: 'douyin', label: '抖音' },
  ] },
  { key: 'businessModel', label: '业务模式', type: 'enum', options: [
    { value: 'custom', label: '定制' }, { value: 'bulk', label: '批量分销' },
    { value: 'franchise', label: '加盟' }, { value: 'agency', label: '代理' },
  ] },
  { key: 'stage', label: '阶段', type: 'enum', options: opts({ new: '新线索', contacted: '已联系', qualified: '已确认意向', converted: '已转化', lost: '已流失' }) },
  { key: 'intentLevel', label: '意向等级', type: 'enum', options: opts({ A: 'A', B: 'B', C: 'C' }) },
  { key: 'contactName', label: '联系人', type: 'text', operators: [...TEXT_OPS] },
  { key: 'phone', label: '电话', type: 'text', operators: [...TEXT_OPS] },
  { key: 'createdAt', label: '创建日期', type: 'date' },
  { key: 'updatedAt', label: '更新日期', type: 'date' },
]

export const INQUIRY_FIELDS: FilterField[] = [
  { key: 'inquiryCode', label: '询盘编码', type: 'text', operators: [...TEXT_OPS] },
  { key: 'title', label: '询盘标题', type: 'text', operators: [...TEXT_OPS] },
  { key: 'status', label: '状态', type: 'enum', options: opts({ open: '待处理', in_progress: '跟进中', quoted: '已报价', closed: '已关闭', cancelled: '已取消' }) },
  { key: 'customerName', label: '客户', type: 'text', operators: [...LOOKUP_OPS] },
  { key: 'assignedToName', label: '负责人', type: 'text', operators: [...TEXT_OPS] },
  { key: 'expectedDelivery', label: '期望交期', type: 'date' },
  { key: 'createdAt', label: '创建日期', type: 'date' },
]

export const CONTRACT_FIELDS: FilterField[] = [
  { key: 'contractCode', label: '合同编码', type: 'text', operators: [...TEXT_OPS] },
  { key: 'title', label: '合同标题', type: 'text', operators: [...TEXT_OPS] },
  { key: 'status', label: '状态', type: 'enum', options: opts({ draft: '草稿', submitted: '已提交', approved: '已审批', shipped: '已发货', completed: '已完成', cancelled: '已取消' }) },
  { key: 'currency', label: '币种', type: 'text' },
  { key: 'totalAmount', label: '合同金额', type: 'number' },
  { key: 'customerName', label: '客户', type: 'text', operators: [...LOOKUP_OPS] },
  { key: 'customerOrderNo', label: '客户款号', type: 'text', operators: [...TEXT_OPS] },
  { key: 'season', label: '季节', type: 'text' },
  { key: 'deliveryDate', label: '交期', type: 'date' },
  { key: 'signDate', label: '签约日期', type: 'date' },
  { key: 'createdAt', label: '创建日期', type: 'date' },
]

export const REMINDER_FIELDS: FilterField[] = [
  { key: 'reminderCode', label: '提醒编码', type: 'text', operators: [...TEXT_OPS] },
  { key: 'skuCode', label: 'SKU 型号', type: 'text', operators: [...TEXT_OPS] },
  { key: 'dayOfMonth', label: '每月触发日', type: 'number' },
  { key: 'action', label: '执行动作', type: 'text', operators: [...TEXT_OPS] },
  { key: 'assignedToName', label: '负责人', type: 'text', operators: [...TEXT_OPS] },
  { key: 'status', label: '状态', type: 'enum', options: opts({ active: '启用', paused: '暂停' }) },
  { key: 'lastDoneMonth', label: '上次完成月份', type: 'text' },
  { key: 'remark', label: '备注', type: 'text', operators: [...TEXT_OPS] },
  { key: 'createdAt', label: '创建日期', type: 'date' },
]

export const FOLLOW_UP_LOG_FIELDS: FilterField[] = [
  { key: 'content', label: '跟进内容', type: 'text', operators: [...TEXT_OPS] },
  { key: 'nextAction', label: '下一步', type: 'text', operators: [...TEXT_OPS] },
  { key: 'channel', label: '联系渠道', type: 'enum', options: opts({ phone: '电话', wechat: '企微', visit: '拜访', email: '邮件', other: '其他' }) },
  { key: 'source', label: '来源', type: 'enum', options: opts({ manual: '手动登记', reminder: '提醒完成' }) },
  { key: 'createdByName', label: '记录人', type: 'text', operators: [...TEXT_OPS] },
  { key: 'contactedAt', label: '联系日期', type: 'date' },
  { key: 'customerCode', label: '客户编码', type: 'text', operators: [...TEXT_OPS] },
  { key: 'customerName', label: '客户名称', type: 'text', operators: [...TEXT_OPS] },
  { key: 'ownerUserId', label: '负责人 ID', type: 'number' },
]
