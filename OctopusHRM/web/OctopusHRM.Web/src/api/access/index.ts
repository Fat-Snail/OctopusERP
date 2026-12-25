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


/** UMC 下发的菜单节点（扁平，前端按 parentId 构树） */
export interface MenuNode {
  menuId: number
  parentId: number
  menuName: string
  menuType: 'M' | 'C' | 'F'
  path: string
  orderNum: number
  permission?: string | null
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

export interface MeProfile {
  userId: number
  userName: string
  nickName?: string | null
  email?: string | null
  tenantId?: number | null
  tenant?: string | null
  dept?: string | null
  scopeLabel?: string | null
  hrmRoles: string[]
}

/** GET /api/me — UMC 身份上下文中的租户/部门/数据范围（只读，不伪造） */
export async function getMe(): Promise<MeProfile> {
  const meHttp = createAuthedHttp('/api/me')
  return unwrap(await meHttp.get<ApiResponse<MeProfile>>(''))
}
