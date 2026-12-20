import type { ApiResponse } from '../types'
import type { MilestoneRow, MilestoneInput } from './types'
import { createAuthedHttp } from '@/utils/http'

const http = createAuthedHttp('/api/milestone')

function unwrap<T>(res: { data: ApiResponse<T> }): T {
  if (res.data.code !== 200) throw new Error(res.data.msg || '请求失败')
  return res.data.data
}

export async function getMilestones(purchaseId: number): Promise<MilestoneRow[]> {
  return unwrap(await http.get<ApiResponse<MilestoneRow[]>>('', { params: { purchaseId } }))
}

export async function getOverdueMilestones(): Promise<MilestoneRow[]> {
  return unwrap(await http.get<ApiResponse<MilestoneRow[]>>('/overdue'))
}

export async function createMilestone(purchaseId: number, input: MilestoneInput): Promise<MilestoneRow[]> {
  return unwrap(await http.post<ApiResponse<MilestoneRow[]>>('', input, { params: { purchaseId } }))
}

export async function updateMilestone(id: number, input: MilestoneInput): Promise<MilestoneRow[]> {
  return unwrap(await http.put<ApiResponse<MilestoneRow[]>>(`/${id}`, input))
}
