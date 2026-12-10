import { defineStore } from 'pinia'
import { ref } from 'vue'
import { getMyPerms } from '@/api/access'

/**
 * OMS 权限集合（事实源：后端 `GET /api/oms/my-perms`）。
 *
 * 口径与 CRM/WMS 一致：**读端点对所有登录用户开放**，所以侧边栏不按权限隐藏，
 * 只有写动作按钮受控 —— 避免出现「菜单藏了但接口能调」或「看得到页面却点不动」的反差。
 * 拉取失败时按空集处理（fail-closed：宁可不给按钮，也不给错按钮）。
 */
export const useOmsPermsStore = defineStore('omsPerms', () => {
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
