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

export interface FollowUpQuery {
  assignedTo?: number
  status?: string
}
