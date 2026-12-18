import { UserManager, WebStorageStateStore } from 'oidc-client-ts'

// ── 跨系统单点登出信号 ─────────────────────────────────────────────
// UMC 在同 host（localhost，cookie 不按端口隔离）写 umc_session_signal：
// 登录=当前 UserId，退出="0"。读本地 OIDC token 时若发现 signal 与 token.sub
// 不符（UMC 已换账号）或 signal="0"（已退出），立即清除本地会话，使路由守卫跳登录。
// signal 缺失时不拦截，兼容子系统独立登录 / 老数据。
function umcSessionMatches(sub: string): boolean {
  try {
    const m = document.cookie.match(/(?:^|;\s*)umc_session_signal=([^;]*)/)
    if (!m) return true // 无信号：不干预既有登录流程
    const signal = decodeURIComponent(m[1] ?? '')
    if (!signal || signal === '0') return false
    return signal === sub
  } catch { return true }
}


const UMC_AUTHORITY = 'http://localhost:5001'
const CLIENT_ID = 'octopus-supplier-portal'
const REDIRECT_URI = 'http://localhost:5185/callback'
const POST_LOGOUT_URI = 'http://localhost:5185'

const userManager = new UserManager({
  authority: UMC_AUTHORITY,
  client_id: CLIENT_ID,
  redirect_uri: REDIRECT_URI,
  post_logout_redirect_uri: POST_LOGOUT_URI,
  response_type: 'code',
  scope: 'openid profile email roles offline_access',
  automaticSilentRenew: true,
  silentRequestTimeoutInSeconds: 10,
  accessTokenExpiringNotificationTimeInSeconds: 60,
  userStore: new WebStorageStateStore({ store: window.localStorage }),
})

userManager.events.addSilentRenewError(() => {
  oidcService.login()
})

async function probeUmcReady(timeoutMs = 5000): Promise<void> {
  const tryProbe = async (path: string): Promise<boolean> => {
    const ctrl = new AbortController()
    const timer = setTimeout(() => ctrl.abort(), timeoutMs)
    try {
      const r = await fetch(`${UMC_AUTHORITY}${path}`, { signal: ctrl.signal, cache: 'no-store' })
      return r.ok
    } catch { return false }
    finally { clearTimeout(timer) }
  }

  if (await tryProbe('/health/ready')) return
  if (await tryProbe('/health')) return
  if (await tryProbe('/.well-known/openid-configuration')) return

  throw new Error(
    'UMC 后端未就绪（5s 内无响应）。\n' +
    '请在 Aspire Dashboard (http://localhost:15256) 检查 umc-api 状态后重试。'
  )
}

export interface OidcUserInfo {
  sub: string
  name: string
  email: string
  roles: string[]
  exp: number
}

/** 登录回跳地址白名单：仅允许站内绝对路径，避免回到 /login、/callback 或跳出站外。 */
function normalizeReturnTo(raw?: string): string {
  if (!raw || typeof raw !== 'string') return '/home'
  if (!raw.startsWith('/') || raw.startsWith('//') || raw.startsWith('/login') || raw.startsWith('/callback')) {
    return '/home'
  }
  return raw
}

export const oidcService = {
  async login(returnTo?: string): Promise<void> {
    try {
      await probeUmcReady()
    } catch (e) {
      // eslint-disable-next-line no-alert
      alert((e as Error).message)
      return
    }
    void userManager.signinRedirect(returnTo ? { state: { returnTo } } : undefined)
  },

  logout(): void {
    userManager.signoutRedirect()
  },

  getUser(): OidcUserInfo | null {
    const key = `oidc.user:${UMC_AUTHORITY}:${CLIENT_ID}`
    const raw = localStorage.getItem(key)
    if (!raw) return null
    try {
      const data = JSON.parse(raw) as { profile?: { sub?: string; name?: string; preferred_username?: string; email?: string; role?: string | string[] }; expires_at?: number }
      if (!data.profile) return null
      return {
        sub: data.profile.sub ?? '',
        name: data.profile.name ?? data.profile.preferred_username ?? '',
        email: data.profile.email ?? '',
        roles: Array.isArray(data.profile.role) ? data.profile.role : data.profile.role ? [data.profile.role] : [],
        exp: data.expires_at ?? 0,
      }
    } catch {
      return null
    }
  },

  isLoggedIn(): boolean {
    const user = this.getUser()
    if (!user) return false
    if (user && !umcSessionMatches(user.sub)) {
      try { Object.keys(localStorage).filter(k => k.startsWith('oidc.user:')).forEach(k => localStorage.removeItem(k)) } catch { /* ignore */ }
      return false
    }
    return user.exp > Math.floor(Date.now() / 1000)
  },

  hasRole(role: string): boolean {
    return this.getUser()?.roles.includes(role) ?? false
  },

  async handleCallback(): Promise<string> {
    const user = await userManager.signinRedirectCallback()
    const state = user.state as { returnTo?: string } | undefined
    return normalizeReturnTo(state?.returnTo)
  },

  getAccessToken(): string | null {
    const key = `oidc.user:${UMC_AUTHORITY}:${CLIENT_ID}`
    const raw = localStorage.getItem(key)
    if (!raw) return null
    try {
      const data = JSON.parse(raw) as { access_token?: string }
      return data.access_token ?? null
    } catch {
      return null
    }
  },
}
