import type { ApiResponse } from '../types'
import type { BuyerWorkbenchView, McWorkbenchView } from './types'
import { createAuthedHttp } from '@/utils/http'

// 注意：两个工作台端点挂在根路径（/api/buyer-workbench、/api/mc-workbench），
// 这里复用同一 axios 实例、以绝对路径传入。
const http = createAuthedHttp('')

function unwrap<T>(res: { data: ApiResponse<T> }): T {
  if (res.data.code !== 200) throw new Error(res.data.msg || '请求失败')
  return res.data.data
}

export async function getBuyerWorkbench(): Promise<BuyerWorkbenchView> {
  return unwrap(await http.get<ApiResponse<BuyerWorkbenchView>>('/api/buyer-workbench'))
}

export async function getMcWorkbench(): Promise<McWorkbenchView> {
  return unwrap(await http.get<ApiResponse<McWorkbenchView>>('/api/mc-workbench'))
}
