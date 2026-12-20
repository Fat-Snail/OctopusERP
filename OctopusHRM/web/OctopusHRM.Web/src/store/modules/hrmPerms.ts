import { defineStore } from 'pinia'
import { ref } from 'vue'
import { getMyPerms, getMyFieldAccess } from '@/api/access'

/**
 * HRM 权限集合（事实源：后端 `GET /api/hrm/my-perms`）。
 *
 * HRM 的页面读取与写动作都受权限控制：侧边栏、路由守卫与后端 RequirePermission 使用同一套权限码，
 * 不能只隐藏菜单而让普通成员通过 URL 或接口读到员工/薪资数据。
 * 拉取失败时按空集处理（fail-closed：宁可不给按钮，也不给错按钮）。
 */
export const useHrmPermsStore = defineStore('hrmPerms', () => {
  const perms = ref<string[]>([])
  // 敏感字段默认不可见；拉取失败也维持 false（fail-closed）。
  const canViewSensitive = ref(false)
  const loaded = ref(false)

  function hasPerm(perm: string): boolean {
    return perms.value.includes('*') || perms.value.includes(perm)
  }

  async function fetchPerms() {
    try {
      perms.value = await getMyPerms()
    } catch {
      perms.value = []
    }
    try {
      canViewSensitive.value = (await getMyFieldAccess()).canViewSensitive
    } catch {
      canViewSensitive.value = false
    } finally {
      loaded.value = true
    }
  }

  return { perms, canViewSensitive, loaded, hasPerm, fetchPerms }
})
