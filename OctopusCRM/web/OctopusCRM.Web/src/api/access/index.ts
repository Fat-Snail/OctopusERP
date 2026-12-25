import type { ApiResponse } from '../types'
import { createAuthedHttp } from '@/utils/http'

const http = createAuthedHttp('/api/crm')

function unwrap<T>(res: { data: ApiResponse<T> }): T {
  if (res.data.code !== 200) throw new Error(res.data.msg || '请求失败')
  return res.data.data
}

/**
 * GET /api/crm/my-perms — 当前用户权限清单。
 *
 * 与控制器上的 [RequirePermission] 共用同一套码（crm:*:manage）；管理员返回 `*`。
 * 门户端点不参与这套码，customer/supplier 令牌本来就是空权限。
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

/** GET /api/me — 当前用户身份与 UMC 租户上下文 */
export interface MeProfile {
  userId: number
  userName: string
  nickName?: string | null
  email?: string | null
  tenantId?: number | null
  tenant?: string | null
  dept?: string | null
  scopeLabel?: string | null
  crmRoles: string[]
}

export async function getMe(): Promise<MeProfile> {
  const meHttp = createAuthedHttp('/api/me')
  return unwrap(await meHttp.get<ApiResponse<MeProfile>>(''))
}
