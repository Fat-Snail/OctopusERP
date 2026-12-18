import type { ApiResponse } from '../types'
import type { SalesWorkbenchView } from './types'
import { createAuthedHttp } from '@/utils/http'

const http = createAuthedHttp('/api/sales-workbench')

/** 实时拉取销售流程看板（服务端强制数据范围：业务员仅本人订单） */
export async function getSalesWorkbench(): Promise<SalesWorkbenchView> {
  const res = await http.get<ApiResponse<SalesWorkbenchView>>('', { params: { _t: Date.now() } })
  if (res.data.code !== 200) throw new Error(res.data.msg || '获取销售流程看板失败')
  return res.data.data
}
