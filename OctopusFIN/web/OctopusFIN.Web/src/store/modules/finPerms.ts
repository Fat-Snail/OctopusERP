import { defineStore } from 'pinia'
import { ref } from 'vue'
import { getMyPerms } from '@/api/index'

/**
 * FIN 权限集合。
 *
 * 事实源是后端 `GET /api/fin/my-perms`（与 [RequirePermission] 同一套码），
 * 前端不再用「角色名是不是 admin」去猜能干什么——那样藏起来的菜单只是体验，
 * 真正的边界在后端；两边共用一份清单才能保证「看得见的一定能点，点得了的一定看得见」。
 */
export const useFinPermsStore = defineStore('finPerms', () => {
  const perms = ref<string[]>([])
  const loaded = ref(false)

  function hasPerm(perm: string): boolean {
    return perms.value.includes('*') || perms.value.includes(perm)
  }

  async function fetchPerms() {
    try {
      perms.value = await getMyPerms()
    } catch {
      // 拉不到权限时按「无权限」处理：菜单收起，但后端仍是最终边界
      perms.value = []
    } finally {
      loaded.value = true
    }
  }

  function reset() {
    perms.value = []
    loaded.value = false
  }

  return { perms, loaded, hasPerm, fetchPerms, reset }
})
