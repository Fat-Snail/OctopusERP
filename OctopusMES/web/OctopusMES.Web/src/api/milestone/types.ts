export type MilestoneStatus = 'pending' | 'in_progress' | 'done' | 'delayed'

export const milestoneStatusLabel: Record<MilestoneStatus, string> = {
  pending: '待开始',
  in_progress: '进行中',
  done: '已完成',
  delayed: '已逾期',
}

export interface MilestoneRow {
  milestoneId: number
  purchaseId: number
  purchaseCode: string | null
  supplierName: string | null
  sequence: number
  name: string
  plannedDate: string | null
  actualDate: string | null
  status: MilestoneStatus
  isOverdue: boolean
  note: string | null
  updatedAt: string
}

export interface MilestoneInput {
  name: string
  sequence?: number | null
  plannedDate?: string | null
  actualDate?: string | null
  status?: MilestoneStatus | null
  note?: string | null
}
