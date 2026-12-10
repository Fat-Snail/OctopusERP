import type { ApiResponse } from '../types'
import { createAuthedHttp } from '@/utils/http'

const http = createAuthedHttp('/api/hrm')

function unwrap<T>(res: { data: ApiResponse<T> }): T {
  if (res.data.code !== 200) throw new Error(res.data.msg || '请求失败')
  return res.data.data
}

/**
 * GET /api/hrm/my-perms — 当前用户权限清单。
 *
 * 与控制器上的 [RequirePermission] 共用同一套码（hrm:*:manage）；管理员返回 `*`。
 * 前端据此隐藏写操作按钮，避免「点了才 403」。
 */
export async function getMyPerms(): Promise<string[]> {
  return unwrap(await http.get<ApiResponse<string[]>>('/my-perms'))
}

export interface FieldAccess {
  canViewSensitive: boolean
}

/** GET /api/hrm/my-field-access — 敏感字段（薪资/手机号等）是否可见。 */
export async function getMyFieldAccess(): Promise<FieldAccess> {
  return unwrap(await http.get<ApiResponse<FieldAccess>>('/my-field-access'))
}
