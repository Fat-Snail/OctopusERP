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


/** UMC 下发的菜单节点（扁平，前端按 parentId 构树） */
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

/** GET /api/{sys}/my-menus — 侧边栏菜单事实源，失败时返回本地清单 */
export async function getMyMenus(): Promise<MyMenus> {
  return unwrap(await http.get<ApiResponse<MyMenus>>('/my-menus'))
}
