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

/** UMC 下发的菜单节点（扁平，按 parentId 构树） */
export interface MenuNode {
  menuId: number
  parentId: number
  menuName: string
  menuType: 'M' | 'C' | 'F'
  path: string
  orderNum: number
}

export interface MyMenus {
  /** umc=来自 UMC 配置；local=UMC 不可达时的本地兜底 */
  source: 'umc' | 'local' | 'anonymous'
  menus: MenuNode[]
}

/**
 * GET /api/wms/my-menus — 侧边栏菜单事实源。
 * 后端优先回源 UMC，失败时返回本地清单，所以这里不会因为拉取失败而空白。
 */
export async function getMyMenus(): Promise<MyMenus> {
  return unwrap(await http.get<ApiResponse<MyMenus>>('/my-menus'))
}
