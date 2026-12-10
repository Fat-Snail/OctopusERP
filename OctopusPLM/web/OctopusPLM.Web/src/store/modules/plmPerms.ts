import { defineStore } from 'pinia'
import { ref } from 'vue'
import { getMyPerms } from '@/api/access'

/**
 * PLM 权限集合（事实源：后端 `GET /api/plm/my-perms`）。
 *
 * 口径与 CRM/WMS/FIN 一致：**读端点对所有登录用户开放**（商品/类目/物料查看是日常），
 * 所以侧边栏不按权限隐藏，只有写动作按钮受控。
 * 拉取失败按空集处理（fail-closed：宁可不给按钮，也不给错按钮）。
 */
export const usePlmPermsStore = defineStore('plmPerms', () => {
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
