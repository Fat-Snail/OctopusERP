export interface FollowUpReminderRow {
  reminderId: number
  reminderCode: string
  customerId: number
  customerName?: string | null
  skuCode: string | null
  dayOfMonth: number
  action: string
  assignedTo: number
  assignedToName: string | null
  status: string
  lastDoneMonth: string | null
  remark: string | null
  createdAt: string
}

/** 带到期状态的视图（列表 / 本月待办返回） */
export interface FollowUpReminderView {
  reminder: FollowUpReminderRow
  dueDay: number
  dueState: 'done' | 'overdue' | 'due_today' | 'upcoming' | 'paused'
  isDoneThisMonth: boolean
  isOverdue: boolean
  isDueToday: boolean
}

export interface FollowUpQuery {
  assignedTo?: number
  status?: string
  rules?: string
}

/** 新建 / 编辑提醒入参 */
export interface FollowUpUpsert {
  customerId: number | null
  skuCode?: string | null
  dayOfMonth: number
  action: string
  assignedTo?: number | null
  status?: string | null
  remark?: string | null
}
