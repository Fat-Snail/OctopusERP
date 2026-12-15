import type { ApiResponse } from '../types'
import type { FollowUpReminderRow, FollowUpQuery } from './types'
import { createAuthedHttp } from '@/utils/http'

const http = createAuthedHttp('/api/follow-up-reminder')

function unwrap<T>(res: { data: ApiResponse<T> }): T {
  if (res.data.code !== 200) throw new Error(res.data.msg || '请求失败')
  return res.data.data
}

export async function getFollowUpList(params: FollowUpQuery): Promise<FollowUpReminderRow[]> {
  return unwrap(await http.get<ApiResponse<FollowUpReminderRow[]>>('', { params }))
}

export async function markFollowUpDone(id: number, month?: string): Promise<FollowUpReminderRow> {
  return unwrap(await http.put<ApiResponse<FollowUpReminderRow>>(`/${id}/done`, { month }))
}
