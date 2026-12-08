import { defineStore } from 'pinia'
import { ref } from 'vue'
import { getMyPerms } from '@/api/access'

/**
 * WMS 权限集合（事实源：后端 `GET /api/wms/my-perms`）。
 *
 * 与其它系统不同的一点：WMS 的**读端点对所有登录用户开放**（仓内查库存、看台账
 * 是日常动作，加固时刻意不收紧），所以侧边栏菜单**不按权限隐藏**——否则会出现
 * 「菜单藏起来了，但接口其实能调」或反过来「看得到页面却点不动」的不一致。
 *
 * 因此这里只用于**操作按钮**的显隐：写动作一律按 `wms:*:manage` 判定，
 * 与后端 [RequirePermission] 同一套码。
 */
export const useWmsPermsStore = defineStore('wmsPerms', () => {
  const perms = ref<string[]>([])
  const loaded = ref(false)

  function hasPerm(perm: string): boolean {
    return perms.value.includes('*') || perms.value.includes(perm)
  }

  async function fetchPerms() {
    try {
      perms.value = await getMyPerms()
    } catch {
      perms.value = []
    } finally {
      loaded.value = true
    }
  }

  return { perms, loaded, hasPerm, fetchPerms }
})
