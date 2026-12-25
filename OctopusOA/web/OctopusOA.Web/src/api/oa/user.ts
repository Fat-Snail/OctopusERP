import type { ApiResponse } from '../types'
import type { SyncUserResponse } from './types'
import { createAuthedHttp } from '@/utils/http'

const http = createAuthedHttp('/api')

function unwrap<T>(res: { data: ApiResponse<T> }): T {
  if (res.data.code !== 200) throw new Error(res.data.msg || '请求失败')
  return res.data.data
}

export async function getOaUserList(): Promise<{ rows: SyncUserResponse[]; total: number }> {
  return unwrap(await http.get<ApiResponse<{ rows: SyncUserResponse[]; total: number }>>('/oa/user/list'))
}

export async function updateOaRoles(id: number, oaRoles: string[]): Promise<void> {
  unwrap(await http.put<ApiResponse<null>>(`/oa/user/${id}/roles`, { oaRoles }))
}

export interface OaRoleItem {
  roleKey: string
  roleName: string
}

export async function getOaRoleList(): Promise<OaRoleItem[]> {
  return unwrap(await http.get<ApiResponse<OaRoleItem[]>>('/oa/role/list'))
}

export async function getCurrentUser(): Promise<SyncUserResponse> {
  return unwrap(await http.get<ApiResponse<SyncUserResponse>>('/me'))
}

/**
 * 当前用户权限清单（后端 OA RBAC 下发）。
 * 管理员会拿到通配 `*`。前端菜单/按钮门禁以它为准，与后端判定保持一致。
 */
export async function getMyPerms(): Promise<string[]> {
  return unwrap(await http.get<ApiResponse<string[]>>('/oa/my-perms'))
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

/** GET /api/oa/my-menus — 侧边栏菜单事实源，失败时返回本地清单 */
export async function getMyMenus(): Promise<MyMenus> {
  return unwrap(await http.get<ApiResponse<MyMenus>>('/oa/my-menus'))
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
  oaRoles: string[]
}

/** GET /api/me — UMC 身份上下文中的租户/部门/数据范围（只读，不伪造） */
export async function getMe(): Promise<MeProfile> {
  const meHttp = createAuthedHttp('/api/me')
  return unwrap(await meHttp.get<ApiResponse<MeProfile>>(''))
}
