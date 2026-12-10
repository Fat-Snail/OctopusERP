import type { ApiResponse } from '../types'
import { createAuthedHttp } from '@/utils/plmHttp'

const http = createAuthedHttp('/api/plm')

function unwrap<T>(res: { data: ApiResponse<T> }): T {
  if (res.data.code !== 200) throw new Error(res.data.msg || '请求失败')
  return res.data.data
}

/**
 * GET /api/plm/my-perms — 当前用户权限清单。
 *
 * 与 Program.cs 里注册的命名策略同源（都从 PlmPolicies.Rules 派生），
 * 管理员返回通配 `*`。前端据此隐藏写操作按钮，不再靠猜角色名。
 */
export async function getMyPerms(): Promise<string[]> {
  return unwrap(await http.get<ApiResponse<string[]>>('/my-perms'))
}
