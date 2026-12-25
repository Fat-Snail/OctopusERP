import type { ApiResponse } from '@/api/types'
import { createAuthedHttp } from '@/utils/plmHttp'

const http = createAuthedHttp('')

export interface PlmMeProfile {
  umcUserId: number
  userName: string
  nickName?: string | null
  email?: string | null
  avatar?: string | null
  status?: number
  userId: number
  tenantId: number | null
  tenant: string
  dept: string | null
  scopeLabel: string
  plmRoles: string[]
}

/** GET /api/me — 当前登录用户的 UMC 身份上下文（只读租户/部门/数据范围） */
export async function getMe(): Promise<PlmMeProfile> {
  const res = await http.get<ApiResponse<PlmMeProfile>>('/api/me')
  if (res.data.code !== 200) throw new Error(res.data.msg || '请求失败')
  return res.data.data
}
