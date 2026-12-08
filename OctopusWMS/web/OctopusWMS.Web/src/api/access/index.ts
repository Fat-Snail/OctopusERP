import type { ApiResponse } from '../types'
import { createAuthedHttp } from '@/utils/http'

const http = createAuthedHttp('/api/wms')

function unwrap<T>(res: { data: ApiResponse<T> }): T {
  if (res.data.code !== 200) throw new Error(res.data.msg || '请求失败')
  return res.data.data
}

/**
 * GET /api/wms/my-perms — 当前用户权限清单。
 *
 * 与控制器上的 [RequirePermission] 共用同一套码（wms:xxx:manage）。
 * 管理员返回通配 `*`。
 */
export async function getMyPerms(): Promise<string[]> {
  return unwrap(await http.get<ApiResponse<string[]>>('/my-perms'))
}
