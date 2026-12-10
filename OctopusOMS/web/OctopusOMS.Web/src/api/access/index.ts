import type { ApiResponse } from '../types'
import { createAuthedHttp } from '@/utils/http'

const http = createAuthedHttp('/api/oms')

function unwrap<T>(res: { data: ApiResponse<T> }): T {
  if (res.data.code !== 200) throw new Error(res.data.msg || '请求失败')
  return res.data.data
}

/**
 * GET /api/oms/my-perms — 当前用户权限清单。
 *
 * 与控制器上的 [RequirePermission] 共用同一套码（oms:*:manage）；管理员返回 `*`。
 * 前端据此隐藏写操作按钮，避免「点了才 403」。
 */
export async function getMyPerms(): Promise<string[]> {
  return unwrap(await http.get<ApiResponse<string[]>>('/my-perms'))
}

export interface FieldAccess {
  canViewSensitive: boolean
}

/** GET /api/oms/my-field-access — 敏感字段（客户资料/黑名单匹配值）是否可见。 */
export async function getMyFieldAccess(): Promise<FieldAccess> {
  return unwrap(await http.get<ApiResponse<FieldAccess>>('/my-field-access'))
}
