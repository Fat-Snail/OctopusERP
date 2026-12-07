import { defineStore } from 'pinia'
import { ref, computed } from 'vue'
import { getCurrentUser, getMyPerms } from '@/api/oa/user'
import type { SyncUserResponse } from '@/api/oa/types'

/**
 * OA 当前用户状态。
 *
 * 权限来自后端 `GET /api/oa/my-perms`（OA 本地 RBAC 的事实源），
 * 而不是前端根据角色名猜——避免出现「前端藏了菜单，后端其实没拦」
 * 或反过来「后端允许但前端藏起来不让用」两类不一致。
 */
export const useOaUserStore = defineStore('oaUser', () => {
  const currentUser = ref<SyncUserResponse | null>(null)
  const perms = ref<string[]>([])
  const loaded = ref(false)

  const oaRoles = computed(() => currentUser.value?.oaRoles ?? [])
  const isOaAdmin = computed(() => hasPerm('*'))
  const isOaManager = computed(() => oaRoles.value.includes('oa_manager'))

  /** 是否具备某项权限（通配 `*` 直接放行） */
  function hasPerm(perm: string): boolean {
    return perms.value.includes('*') || perms.value.includes(perm)
  }

  function hasOaRole(role: string): boolean {
    return oaRoles.value.includes(role)
  }

  async function fetchCurrentUser() {
    try {
      // 两个请求并行：权限拿失败也不能挡住用户信息
      const [user, p] = await Promise.all([
        getCurrentUser(),
        getMyPerms().catch(() => [] as string[]),
      ])
      currentUser.value = user
      perms.value = p
    } catch {
      currentUser.value = null
      perms.value = []
    }
    loaded.value = true
  }

  return {
    currentUser, perms, loaded, oaRoles,
    isOaAdmin, isOaManager, hasPerm, hasOaRole, fetchCurrentUser,
  }
})
