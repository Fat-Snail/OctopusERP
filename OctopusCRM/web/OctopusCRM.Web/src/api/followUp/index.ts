import type { ApiResponse } from '../types'
import type {
  FollowUpReminderRow,
  FollowUpReminderView,
  FollowUpQuery,
  FollowUpUpsert,
} from './types'
import { createAuthedHttp } from '@/utils/http'

const http = createAuthedHttp('/api/follow-up-reminder')

function unwrap<T>(res: { data: ApiResponse<T> }): T {
  if (res.data.code !== 200) throw new Error(res.data.msg || '请求失败')
  return res.data.data
}

/** 列表：返回带到期状态的视图（服务端强制数据范围） */
export async function getFollowUpList(params: FollowUpQuery): Promise<FollowUpReminderView[]> {
  return unwrap(await http.get<ApiResponse<FollowUpReminderView[]>>('', { params }))
}

/** 本月待办（销售工作台 / 提醒页快捷入口） */
export async function getFollowUpDue(): Promise<FollowUpReminderView[]> {
  return unwrap(await http.get<ApiResponse<FollowUpReminderView[]>>('/due'))
}

export async function createFollowUp(input: FollowUpUpsert): Promise<FollowUpReminderRow> {
  return unwrap(await http.post<ApiResponse<FollowUpReminderRow>>('', input))
}

export async function updateFollowUp(id: number, input: FollowUpUpsert): Promise<FollowUpReminderRow> {
  return unwrap(await http.put<ApiResponse<FollowUpReminderRow>>(`/${id}`, input))
}

export async function deleteFollowUp(id: number): Promise<void> {
  await unwrap(await http.delete<ApiResponse<null>>(`/${id}`))
}

export async function markFollowUpDone(id: number, month?: string): Promise<FollowUpReminderRow> {
  return unwrap(await http.put<ApiResponse<FollowUpReminderRow>>(`/${id}/done`, { month }))
}
