import { defineStore } from 'pinia'
import { ref, computed } from 'vue'
import { oidcService } from '@/services/oidcService'
import type { OidcUserClaims } from '@/services/oidcService'
import { getMe } from '@/api/access'

export const useUserStore = defineStore('user', () => {
  const user = ref<OidcUserClaims | null>(oidcService.getUser())
  const tenant = ref('')
  const tenantId = ref<number | null>(null)
  const dept = ref('')
  const scopeLabel = ref('')
  const mesRoles = ref<string[]>([])
  let loadedFor = ''

  const isLoggedIn = computed(() => oidcService.isLoggedIn())
  const userName = computed(() => user.value?.name ?? '')
  const email = computed(() => user.value?.email ?? '')
  const roles = computed(() => user.value?.roles ?? [])

  function refreshUser() {
    user.value = oidcService.getUser()
    if (user.value?.sub !== loadedFor) {
      tenant.value = ''
      tenantId.value = null
      dept.value = ''
      scopeLabel.value = ''
      mesRoles.value = []
      loadedFor = ''
    }
  }

  /** 拉取 UMC 身份上下文中的租户/部门/数据范围；失败时保持空值，不伪造。 */
  async function fetchMe() {
    refreshUser()
    if (!user.value || loadedFor === user.value.sub) return
    try {
      const profile = await getMe()
      loadedFor = user.value.sub
      tenant.value = profile.tenant ?? ''
      tenantId.value = profile.tenantId ?? null
      dept.value = profile.dept ?? ''
      scopeLabel.value = profile.scopeLabel ?? ''
      mesRoles.value = profile.mesRoles ?? []
    } catch {
      // 不阻断页面加载
    }
  }

  return {
    user, isLoggedIn, userName, email, roles,
    tenant, tenantId, dept, scopeLabel, mesRoles,
    refreshUser, fetchMe,
  }
})
