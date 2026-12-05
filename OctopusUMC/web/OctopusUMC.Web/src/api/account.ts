import { get, post, put } from '@/utils/http'
import type { LoginRequest, LoginResponse } from './types'

/** POST /api/account/login — 登录，颁发 HttpOnly Cookie */
export function login(data: LoginRequest) {
  return post<LoginResponse>('/account/login', data)
}

/** POST /api/account/logout — 登出，清除 Cookie */
export function logout() {
  return post<null>('/account/logout', {})
}

/** GET /api/account/me — 当前登录用户信息 */
export function getMe() {
  return get<LoginResponse>('/account/me')
}

/** PUT /api/account/me — 修改本人资料（昵称/手机/邮箱/性别/头像） */
export function updateProfile(data: {
  nickName: string
  phoneNumber?: string
  email?: string
  sex?: string
  avatar?: string
}) {
  return put<null>('/account/me', data)
}

/** PUT /api/account/password — 修改本人密码（校验旧密码） */
export function changePassword(data: { oldPassword: string; newPassword: string }) {
  return put<null>('/account/password', data)
}
