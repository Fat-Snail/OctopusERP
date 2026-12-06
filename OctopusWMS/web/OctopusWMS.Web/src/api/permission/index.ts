import type { ApiResponse } from '../types'
import { createAuthedHttp } from '@/utils/http'

const http = createAuthedHttp('/api/permissions/scopes')

function unwrap<T>(res: { data: ApiResponse<T> }): T {
  if (res.data.code !== 200) throw new Error(res.data.msg || '请求失败')
  return res.data.data
}

export interface UserScope {
  scopeId: number
  umcUserId: number
  scopeType: string
  ownerId: number | null
  countryCode: string | null
  warehouseId: number | null
  shopId: string | null
}

export async function getScopes(userId?: number): Promise<{ rows: UserScope[]; total: number }> {
  return unwrap(await http.get<ApiResponse<{ rows: UserScope[]; total: number }>>('/', { params: userId ? { userId } : {} }))
}

export async function upsertScope(req: Partial<UserScope>): Promise<UserScope> {
  return unwrap(await http.post<ApiResponse<UserScope>>('/', req))
}

export async function deleteScope(id: number): Promise<unknown> {
  return unwrap(await http.delete<ApiResponse<unknown>>(`/${id}`))
}

/** V2 P3：只读诊断，不改变查询结果 */
export interface ScopeDimension {
  owners: number[]
  countries: string[]
  warehouses: number[]
  shops: string[]
}

export interface EffectiveScope {
  restricted: boolean
  unrestricted: boolean
  reason: string
  userId?: number
  allow: ScopeDimension
  deny: ScopeDimension
  note: string
}

export async function getEffectiveScope(userId?: number): Promise<EffectiveScope> {
  return unwrap(await http.get<ApiResponse<EffectiveScope>>('/effective', { params: userId ? { userId } : {} }))
}
